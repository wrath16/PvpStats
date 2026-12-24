using PvpStats.Types.Match.Timeline;
using System;
using System.Collections.Generic;
using System.IO;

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
            recording.Pickups = [.. _pickups];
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
