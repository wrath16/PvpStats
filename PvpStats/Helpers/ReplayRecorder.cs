using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using PvpStats.Types.Action;
using PvpStats.Types.Match.Timeline;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PvpStats.Helpers;

/// <summary>
/// Collects replay samples during a match. A sample is only kept when
/// something changed, so standing still costs nothing. Safe to write to from
/// the game thread while another thread saves.
/// </summary>
internal class ReplayRecorder {
    /// <summary>Seconds between samples.</summary>
    public const double Interval = 0.2;
    //respawns and teleports are further than anyone walks between samples
    private const float JumpDistance = 30f;

    private sealed class Track {
        public readonly MemoryStream Stream = new();
        public readonly BinaryWriter Writer;
        public ReplayCodec.PlayerSample Last;
        public bool Any;
        public uint MaxHp;
        public Track() {
            Writer = new(Stream);
        }
    }

    private readonly object _lock = new();
    private readonly Dictionary<string, Track> _players = [];
    private readonly MemoryStream _crystal = new();
    private readonly BinaryWriter _crystalWriter;
    private ReplayCodec.CrystalSample _lastCrystal;
    private bool _anyCrystal;
    private readonly List<ReplayPickup> _pickups = [];
    private readonly List<ReplayMarker> _markers = [];
    //object id -> its marker while it is on the field, and when it was last seen
    private readonly Dictionary<ulong, (ReplayMarker Marker, float Seen)> _live = [];
    //object id -> the cast being followed
    private readonly Dictionary<ulong, ReplayMarker> _casts = [];
    //player alias -> their circle on the ground, and whether its status has been seen on them yet
    private readonly Dictionary<string, (ReplayMarker Marker, bool Seen)> _circles = [];
    private readonly List<ReplayElixir> _elixirs = [];
    //player alias -> the Standard-issue Elixir they are casting
    private readonly Dictionary<string, ReplayElixir> _drinking = [];
    private readonly LimitGaugeTrack _limitGauge = new();
    private readonly LimitGaugeReader _limitGaugeReader = new();
    //seconds between kept positions of something that moves
    private const float PathInterval = 1f;
    //feathers turn sharp corners
    private const float FeatherPathInterval = 0.4f;

    public DateTime Start { get; }

    public ReplayRecorder(DateTime start) {
        Start = start;
        _crystalWriter = new(_crystal);
    }

    public void AddPlayer(string alias, uint maxHp, ReplayCodec.PlayerSample sample) {
        lock(_lock) {
            if(!_players.TryGetValue(alias, out var track)) {
                track = new();
                _players[alias] = track;
            }
            track.MaxHp = Math.Max(track.MaxHp, maxHp);
            var last = track.Last;
            if(track.Any && ReplayCodec.PackTime(sample.Time) == ReplayCodec.PackTime(last.Time)) {
                return;
            }
            bool changed = !track.Any
                || MathF.Abs(sample.X - last.X) > 0.02f
                || MathF.Abs(sample.Z - last.Z) > 0.02f
                || MathF.Abs(sample.Rotation - last.Rotation) > 0.05f
                || sample.Hp != last.Hp
                || sample.Mp / 100 != last.Mp / 100
                || sample.Shield != last.Shield;
            if(!changed) return;
            ReplayCodec.Write(track.Writer, sample);
            track.Last = sample;
            track.Any = true;
        }
    }

    /// <summary>Read everyone's limit gauge. Game thread only.</summary>
    public void SampleLimitGauges(IGameGui gameGui, float time, IReadOnlyDictionary<string, IPlayerCharacter> players, string? localAlias) {
        lock(_lock) {
            _limitGaugeReader.Update(gameGui, _limitGauge, time, players, localAlias);
        }
    }

    public string DescribeLimitGauges() {
        lock(_lock) {
            return _limitGaugeReader.Describe(_limitGauge);
        }
    }

    public void AddCrystal(ReplayCodec.CrystalSample sample) {
        lock(_lock) {
            if(_anyCrystal && (ReplayCodec.PackTime(sample.Time) == ReplayCodec.PackTime(_lastCrystal.Time)
                || MathF.Abs(sample.X - _lastCrystal.X) <= 0.02f && MathF.Abs(sample.Z - _lastCrystal.Z) <= 0.02f)) {
                return;
            }
            ReplayCodec.Write(_crystalWriter, sample);
            _lastCrystal = sample;
            _anyCrystal = true;
        }
    }

    public void AddPickup(string alias, float time, float x, float z) {
        lock(_lock) {
            _pickups.Add(new() { Player = alias, Time = time, X = x, Z = z });
        }
    }

    /// <summary>An arena object is on the field this sample.</summary>
    public void SeeMarker(ulong id, ReplayMarkerKind kind, float time, float x, float z) {
        lock(_lock) {
            if(!_live.TryGetValue(id, out var live) || live.Marker.Kind != kind) {
                live = (new() { Kind = kind, Start = time, X = x, Z = z, Path = ArenaEventData.Moves(kind) ? [time, x, z] : null }, time);
                _markers.Add(live.Marker);
            }
            live.Marker.End = time;
            var path = live.Marker.Path;
            if(path != null && time - path[^3] >= (kind == ReplayMarkerKind.Feather ? FeatherPathInterval : PathInterval) - 0.05f && (MathF.Abs(path[^2] - x) > 0.1f || MathF.Abs(path[^1] - z) > 0.1f)) {
                path.Add(time);
                path.Add(x);
                path.Add(z);
            }
            _live[id] = (live.Marker, time);
        }
    }

    /// <summary>A trick floor flipped. Kept once per flip: it arrives as a packet per player thrown.</summary>
    public void AddFlip(float time, float x, float z) {
        lock(_lock) {
            if(_markers.Any(m => m.Kind == ReplayMarkerKind.Flip && MathF.Abs(m.Start - time) < 1f && MathF.Abs(m.X - x) < 1f && MathF.Abs(m.Z - z) < 1f)) return;
            _markers.Add(new() { Kind = ReplayMarkerKind.Flip, Start = time, End = time + ArenaEventData.TrickFloorFlipSeconds, X = x, Z = z });
        }
    }

    /// <summary>
    /// An arena NPC is casting. Each cast is kept once, where it was last seen: one that has
    /// just moved is still in its old place when the cast begins.
    /// </summary>
    public void SeeCast(ulong id, ReplayMarkerKind kind, uint actionId, float start, float end, float x, float z) {
        lock(_lock) {
            if(_casts.TryGetValue(id, out var cast) && start < cast.End - 0.05f) {
                cast.X = x;
                cast.Z = z;
                return;
            }
            cast = new() { Kind = kind, Id = actionId, Start = start, End = end, X = x, Z = z };
            _casts[id] = cast;
            _markers.Add(cast);
        }
    }

    /// <summary>A limit break, Seraph or turret put a circle on the ground, or moved it. Kept once per use, however many packets it takes.</summary>
    public void AddLimitCircle(string alias, uint actionId, float time, float x, float z) {
        lock(_lock) {
            float seconds = LimitCircleData.Circles[actionId].Seconds;
            ReplayMarker? Last(uint id) => _markers.FindLast(m => m.Kind == ReplayMarkerKind.LimitCircle && m.Player == alias && m.Id == id && time < m.Start + seconds);
            if(Last(actionId) != null) return;
            float end = time + seconds;
            if(actionId == (uint)LimitBreak.Mesotes2 && Last((uint)LimitBreak.Mesotes) is { } moved) {
                moved.End = Math.Min(moved.End, time);
                end = moved.Start + seconds;
            }
            ReplayMarker marker = new() { Kind = ReplayMarkerKind.LimitCircle, Id = actionId, Start = time, End = end, X = x, Z = z, Player = alias };
            _markers.Add(marker);
            //these have the status before the circle is there, so losing it right after counts too
            _circles[alias] = (marker, actionId is (uint)LimitBreak.Mesotes2 or LimitCircleData.SummonSeraph or LimitCircleData.BishopAutoturret);
        }
    }

    /// <summary>A circle goes early if its user loses the status for it, as in a knockout.</summary>
    public void SeeStatuses(string alias, float time, IEnumerable<uint> statuses) {
        lock(_lock) {
            if(!_circles.TryGetValue(alias, out var circle)) return;
            if(statuses.Contains(LimitCircleData.Circles[circle.Marker.Id].Status)) {
                _circles[alias] = (circle.Marker, true);
            } else if(circle.Seen) {
                circle.Marker.End = Math.Min(circle.Marker.End, time);
                _circles.Remove(alias);
            }
        }
    }

    /// <summary>Whether a player is casting Standard-issue Elixir this sample, and when that cast began.</summary>
    public void SeeElixir(string alias, float time, float? start) {
        lock(_lock) {
            if(_drinking.TryGetValue(alias, out var elixir)) {
                elixir.End = time;
                //a cast that began later is another one
                if(start == null || start > elixir.Start + 0.3f) {
                    if(start != null) elixir.End = start.Value;
                    _drinking.Remove(alias);
                }
            }
            if(start == null || _drinking.ContainsKey(alias)) return;
            elixir = new() { Player = alias, Start = start.Value, End = time };
            _drinking[alias] = elixir;
            _elixirs.Add(elixir);
        }
    }

    /// <summary>Forget whatever was not seen this sample: it has left the field, and its id may be used again.</summary>
    public void EndSample(float time) {
        lock(_lock) {
            foreach(var id in _live.Keys.ToList()) {
                if(_live[id].Seen < time - 0.5f) _live.Remove(id);
            }
        }
    }

    /// <summary>A copy of everything recorded so far.</summary>
    public ReplayRecording Snapshot() {
        lock(_lock) {
            ReplayRecording recording = new() { Start = Start };
            foreach(var (alias, track) in _players) {
                track.Writer.Flush();
                recording.Players[alias] = track.Stream.ToArray();
                recording.MaxHp[alias] = track.MaxHp;
            }
            _crystalWriter.Flush();
            recording.Crystal = _anyCrystal ? _crystal.ToArray() : null;
            recording.LimitGauge = _limitGauge.Pack();
            recording.Pickups = [.. _pickups];
            recording.Markers = [.. _markers.Select(x => new ReplayMarker {
                Kind = x.Kind, Id = x.Id, Start = x.Start, End = x.End, X = x.X, Z = x.Z, Path = x.Path == null ? null : [.. x.Path], Player = x.Player,
            })];
            recording.Elixirs = [.. _elixirs.Select(x => new ReplayElixir { Player = x.Player, Start = x.Start, End = x.End })];
            return recording;
        }
    }

    /// <summary>
    /// Where a player was at a time, moving only between consecutive samples:
    /// a longer gap means they stood still, and a long jump is a respawn.
    /// </summary>
    public static (float X, float Z, float Rotation) Interpolate(List<ReplayCodec.PlayerSample> samples, int index, float time) {
        var a = samples[index];
        if(index + 1 >= samples.Count) return (a.X, a.Z, a.Rotation);
        var b = samples[index + 1];
        float dx = b.X - a.X, dz = b.Z - a.Z;
        if(dx * dx + dz * dz > JumpDistance * JumpDistance) return (a.X, a.Z, a.Rotation);
        float from = Math.Max(a.Time, b.Time - (float)Interval - 0.1f);
        if(time <= from) return (a.X, a.Z, a.Rotation);
        float k = Math.Clamp((time - from) / Math.Max(0.01f, b.Time - from), 0, 1);
        float turn = b.Rotation - a.Rotation;
        while(turn > MathF.PI) turn -= MathF.Tau;
        while(turn < -MathF.PI) turn += MathF.Tau;
        return (a.X + dx * k, a.Z + dz * k, a.Rotation + turn * k);
    }
}
