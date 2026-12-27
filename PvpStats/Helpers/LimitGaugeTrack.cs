using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PvpStats.Helpers;

/// <summary>
/// Everyone's limit gauge over a match. Your own is read exactly; the other nine
/// come from the bars in the game's team lists. Your own bar there is compared with your
/// exact gauge, both to learn which widths are empty and full and to check the bars can be
/// trusted, so a changed game layout records nothing rather than wrong values.
/// No game dependencies.
/// </summary>
internal sealed class LimitGaugeTrack {
    public readonly record struct Sample(float Time, byte Percent);

    public const int SampleSize = 3;
    //a bar is about 40 pixels wide and catches up with the real value a moment late
    private const int Tolerance = 8;
    private const int MinimumChecks = 25;
    private const float MinimumAgreement = 0.8f;
    //how far the ends of the fill may sit inside its frame, in percent of the frame
    private const int MaximumInset = 25;
    //your gauge has to have been seen in this many different tenths, or a stuck bar could pass
    private const int MinimumTenths = 4;

    private readonly Dictionary<string, List<Sample>> _exact = [];
    private readonly Dictionary<string, List<Sample>> _bars = [];

    //(your bar's fill, your exact gauge) -> times seen
    private readonly Dictionary<(byte Filled, byte Exact), int> _checks = [];

    /// <summary>Which fill is an empty gauge and which a full one, and how often your own bar then agreed.</summary>
    public readonly record struct Scale(int Empty, int Full, int Agreed, int Checks, int Tenths) {
        public bool Trusted => Checks >= MinimumChecks && Tenths >= MinimumTenths && Agreed >= Checks * MinimumAgreement;
        public byte PercentOf(byte filled) => (byte)Math.Clamp(MathF.Round((filled - Empty) * 100f / (Full - Empty)), 0, 100);
    }

    /// <summary>
    /// How much of a bar's frame is filled, in percent, from its two layers.
    /// The fill is hidden when empty. Null if neither is showing.
    /// </summary>
    public static byte? FilledOf(float? widthA, float? widthB) {
        float a = widthA ?? 0, b = widthB ?? 0;
        float frame = Math.Max(a, b);
        if(!float.IsFinite(a) || !float.IsFinite(b) || frame <= 2f) return null;
        return (byte)Math.Clamp(MathF.Round(Math.Min(a, b) / frame * 100f), 0, 100);
    }

    /// <summary>Whether a name in the team list is this player, allowing for the game's shortened name settings.</summary>
    public static bool NameMatches(string shown, string fullName) {
        if(shown.Length == 0) return false;
        if(shown == fullName) return true;
        var parts = fullName.Split(' ');
        if(parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0) return false;
        return shown == $"{parts[0][0]}. {parts[1]}" || shown == $"{parts[0]} {parts[1][0]}." || shown == $"{parts[0][0]}. {parts[1][0]}.";
    }

    public void AddExact(string alias, float time, byte percent) => Add(_exact, alias, time, percent);

    public void AddBar(string alias, float time, byte filled) => Add(_bars, alias, time, filled);

    /// <summary>Your own bar next to your exact gauge.</summary>
    public void Check(byte filled, byte exact) {
        _checks[(filled, exact)] = _checks.GetValueOrDefault((filled, exact)) + 1;
    }

    /// <summary>The scale your own bar fits best. The plain one, frame edge to frame edge, wins a tie.</summary>
    public Scale FindScale() {
        int checks = _checks.Values.Sum();
        int tenths = _checks.Keys.Select(x => x.Exact / 10).Distinct().Count();
        Scale best = new(0, 100, 0, checks, tenths);
        long bestError = long.MaxValue;
        for(int inset = 0; inset <= 2 * MaximumInset; inset++) {
            for(int empty = Math.Max(0, inset - MaximumInset); empty <= Math.Min(inset, MaximumInset); empty++) {
                Scale scale = new(empty, 100 - (inset - empty), 0, checks, tenths);
                int agreed = 0;
                long error = 0;
                foreach(var ((filled, exact), times) in _checks) {
                    int off = Math.Abs(scale.PercentOf(filled) - exact);
                    if(off <= Tolerance) agreed += times;
                    //one bar that is far behind should not count for more than being wrong
                    error += (long)Math.Min(off, 2 * Tolerance) * times;
                }
                if(error < bestError) {
                    bestError = error;
                    best = scale with { Agreed = agreed };
                }
            }
        }
        return best;
    }

    public string Describe() {
        var scale = FindScale();
        return $"own bar agreed {scale.Agreed}/{scale.Checks} over {scale.Tenths} tenths with {scale.Empty}-{scale.Full}% as empty-full, others {(scale.Trusted ? "kept" : "dropped")}";
    }

    private static void Add(Dictionary<string, List<Sample>> tracks, string alias, float time, byte percent) {
        if(!tracks.TryGetValue(alias, out var track)) {
            track = [];
            tracks[alias] = track;
        }
        if(track.Count > 0 && (track[^1].Percent == percent || ReplayCodec.PackTime(track[^1].Time) == ReplayCodec.PackTime(time))) return;
        track.Add(new(time, percent));
    }

    /// <summary>Player alias -> packed samples, or null if nothing was read.</summary>
    public Dictionary<string, byte[]>? Pack() {
        Dictionary<string, byte[]> packed = [];
        var scale = FindScale();
        if(scale.Trusted) {
            foreach(var (alias, track) in _bars) packed[alias] = Write([.. track.Select(x => x with { Percent = scale.PercentOf(x.Percent) })]);
        }
        foreach(var (alias, track) in _exact) packed[alias] = Write(track);
        return packed.Count > 0 ? packed : null;
    }

    private static byte[] Write(List<Sample> track) {
        using var stream = new MemoryStream(track.Count * SampleSize);
        using var writer = new BinaryWriter(stream);
        foreach(var sample in track) {
            writer.Write(ReplayCodec.PackTime(sample.Time));
            writer.Write(sample.Percent);
        }
        writer.Flush();
        return stream.ToArray();
    }

    public static List<Sample> Read(byte[]? data) {
        List<Sample> samples = [];
        for(int i = 0; i + SampleSize <= (data?.Length ?? 0); i += SampleSize) {
            samples.Add(new(BitConverter.ToUInt16(data!, i) / 10f, data![i + 2]));
        }
        return samples;
    }
}
