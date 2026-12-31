using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using PvpStats.Types.Action;
using PvpStats.Types.Match.Timeline;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace PvpStats.Helpers;

//records replay samples during a match. unchanged samples are skipped
//locked, since saving happens on another thread
internal class ReplayRecorder {
    //in seconds
    public const double Interval = 0.2;
    //anything further between two samples is a respawn or teleport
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
    //X and Z are the player's
    private readonly List<ReplayPickup> _goldPickups = [];
    //object id -> marker and when it was last seen
    private readonly Dictionary<ulong, (ReplayMarker Marker, float Seen)> _live = [];
    //object id -> current cast
    private readonly Dictionary<ulong, ReplayMarker> _casts = [];
    //player alias -> their circle, and whether the status has been seen yet
    private readonly Dictionary<string, (ReplayMarker Marker, bool Seen)> _circles = [];
    private readonly List<ReplayElixir> _elixirs = [];
    //player alias -> the Standard-issue Elixir they are casting
    private readonly Dictionary<string, ReplayElixir> _drinking = [];
    private readonly LimitGaugeTrack _limitGauge = new();
    private readonly LimitGaugeReader _limitGaugeReader = new();
    //seconds between kept positions of something that moves
    private const float PathInterval = 1f;
    //feathers turn sharply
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

    //game thread only
    public void SampleLimitGauges(IGameGui gameGui, float time, IReadOnlyDictionary<string, IPlayerCharacter> players, string? localAlias, IReadOnlyDictionary<string, byte> matchData) {
        lock(_lock) {
            _limitGaugeReader.Update(gameGui, _limitGauge, time, players, localAlias, matchData);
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

    public void AddGoldPickup(string alias, float time, float x, float z) {
        lock(_lock) {
            _goldPickups.Add(new() { Player = alias, Time = time, X = x, Z = z });
        }
    }

    private void AssignGold() {
        var piles = _markers.Where(x => x.Kind == ReplayMarkerKind.Gold).ToList();
        var assigned = GoldPileData.Assign([.. piles.Select(x => (x.End - ArenaEventData.TakenSeconds, new Vector2(x.X, x.Z)))], [.. _goldPickups.Select(x => (x.Time, new Vector2(x.X, x.Z)))]);
        for(int i = 0; i < piles.Count; i++) piles[i].Player = assigned[i] >= 0 ? _goldPickups[assigned[i]].Player : null;
    }

    //for the log. null on other arenas
    public string? DescribeGold() {
        lock(_lock) {
            AssignGold();
            var piles = _markers.Where(x => x.Kind == ReplayMarkerKind.Gold).ToList();
            return piles.Count + _goldPickups.Count == 0 ? null : $"Gold: {piles.Count} piles, {_goldPickups.Count} pickups, {piles.Count(x => x.Player != null)} matched";
        }
    }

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

    //the game sends one packet per player thrown, so duplicates are skipped
    public void AddFlip(float time, float x, float z) {
        lock(_lock) {
            if(_markers.Any(m => m.Kind == ReplayMarkerKind.Flip && MathF.Abs(m.Start - time) < 1f && MathF.Abs(m.X - x) < 1f && MathF.Abs(m.Z - z) < 1f)) return;
            _markers.Add(new() { Kind = ReplayMarkerKind.Flip, Start = time, End = time + ArenaEventData.TrickFloorFlipSeconds, X = x, Z = z });
        }
    }

    //saves each cast once, at the last position seen, since the NPC may have only just moved when it starts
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

    //ignores repeat packets of the same use
    public void AddLimitCircle(string alias, uint actionId, float time, float x, float z) {
        lock(_lock) {
            float seconds = PersistentAreaEffectData.Circles[actionId].Seconds;
            ReplayMarker? Last(uint id) => _markers.FindLast(m => m.Kind == ReplayMarkerKind.LimitCircle && m.Player == alias && m.Id == id && time < m.Start + seconds);
            if(Last(actionId) != null) return;
            float end = time + seconds;
            if(actionId == (uint)LimitBreak.Mesotes2 && Last((uint)LimitBreak.Mesotes) is { } moved) {
                moved.End = Math.Min(moved.End, time);
                end = moved.Start + seconds;
            }
            ReplayMarker marker = new() { Kind = ReplayMarkerKind.LimitCircle, Id = actionId, Start = time, End = end, X = x, Z = z, Player = alias };
            _markers.Add(marker);
            //these get the status before the circle appears
            _circles[alias] = (marker, actionId is (uint)LimitBreak.Mesotes2 or PersistentAreaEffectData.SummonSeraph or PersistentAreaEffectData.BishopAutoturret);
        }
    }

    //ends the circle early if the caster loses the status, e.g. on death
    public void SeeStatuses(string alias, float time, IEnumerable<uint> statuses) {
        lock(_lock) {
            if(!_circles.TryGetValue(alias, out var circle)) return;
            if(statuses.Contains(PersistentAreaEffectData.Circles[circle.Marker.Id].Status)) {
                _circles[alias] = (circle.Marker, true);
            } else if(circle.Seen) {
                circle.Marker.End = Math.Min(circle.Marker.End, time);
                _circles.Remove(alias);
            }
        }
    }

    //start is when the cast began, null if not casting
    public void SeeElixir(string alias, float time, float? start) {
        lock(_lock) {
            if(_drinking.TryGetValue(alias, out var elixir)) {
                elixir.End = time;
                //new cast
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

    //drops anything not seen this sample. object ids get reused
    public void EndSample(float time) {
        lock(_lock) {
            foreach(var id in _live.Keys.ToList()) {
                if(_live[id].Seen < time - 0.5f) _live.Remove(id);
            }
        }
    }

    public ReplayRecording Snapshot() {
        lock(_lock) {
            ReplayRecording recording = new() { Start = Start };
            AssignGold();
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

    //only interpolates between consecutive samples. a longer gap means standing still, a long jump is a respawn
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
