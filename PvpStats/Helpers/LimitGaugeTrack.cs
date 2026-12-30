using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PvpStats.Helpers;

//limit gauges over a match. the local player's is exact, the rest come from the director or the team list bars
//both are checked against the local player's gauge, and nothing is saved if they don't match
internal sealed class LimitGaugeTrack {
    public readonly record struct Sample(float Time, byte Percent);

    public const int SampleSize = 3;
    //bars are ~40px wide and lag a bit behind the real value
    private const int Tolerance = 8;
    private const int MinimumChecks = 25;
    private const float MinimumAgreement = 0.8f;
    //max gap between the fill and its frame, in percent
    private const int MaximumInset = 25;
    //min distinct 10% steps seen, so a stuck bar doesn't pass
    private const int MinimumTenths = 4;

    private readonly Dictionary<string, List<Sample>> _exact = [];
    private readonly Dictionary<string, List<Sample>> _bars = [];
    private readonly Dictionary<string, List<Sample>> _data = [];

    //whole percent, and can update slightly before or after the exact gauge
    private const int DataTolerance = 3;
    private const float DataMinimumAgreement = 0.9f;
    private const int MinimumComparisons = 10;
    private const float MinimumNear = 0.7f;
    //(director value, exact gauge) -> count
    private readonly Dictionary<(byte Data, byte Exact), int> _dataChecks = [];
    //saw a value over 100, so it isn't a percentage
    private bool _dataOutOfRange;

    //(bar fill, exact gauge) -> count
    private readonly Dictionary<(byte Filled, byte Exact), int> _checks = [];

    //fill at 0% and 100%, and how often the bar matched the exact gauge
    public readonly record struct Scale(int Empty, int Full, int Agreed, int Checks, int Tenths) {
        public bool Trusted => Checks >= MinimumChecks && Tenths >= MinimumTenths && Agreed >= Checks * MinimumAgreement;
        public byte PercentOf(byte filled) => (byte)Math.Clamp(MathF.Round((filled - Empty) * 100f / (Full - Empty)), 0, 100);
    }

    //bar fill in percent. the fill layer is hidden when empty
    public static byte? FilledOf(float? widthA, float? widthB) {
        float a = widthA ?? 0, b = widthB ?? 0;
        float frame = Math.Max(a, b);
        if(!float.IsFinite(a) || !float.IsFinite(b) || frame <= 2f) return null;
        return (byte)Math.Clamp(MathF.Round(Math.Min(a, b) / frame * 100f), 0, 100);
    }

    //handles the game's shortened name settings
    public static bool NameMatches(string shown, string fullName) {
        if(shown.Length == 0) return false;
        if(shown == fullName) return true;
        var parts = fullName.Split(' ');
        if(parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0) return false;
        return shown == $"{parts[0][0]}. {parts[1]}" || shown == $"{parts[0]} {parts[1][0]}." || shown == $"{parts[0][0]}. {parts[1][0]}.";
    }

    public void AddExact(string alias, float time, byte percent) => Add(_exact, alias, time, percent);

    public void AddBar(string alias, float time, byte filled) => Add(_bars, alias, time, filled);

    //local player's bar vs exact gauge
    public void Check(byte filled, byte exact) {
        _checks[(filled, exact)] = _checks.GetValueOrDefault((filled, exact)) + 1;
    }

    public void AddData(string alias, float time, byte percent) {
        if(percent > 100) {
            _dataOutOfRange = true;
            return;
        }
        Add(_data, alias, time, percent);
    }

    //local player's director value vs exact gauge
    public void CheckData(byte data, byte exact) {
        _dataChecks[(data, exact)] = _dataChecks.GetValueOrDefault((data, exact)) + 1;
    }

    private (int Agreed, int Checks, int Tenths) DataAgreement() => (
        _dataChecks.Where(x => Math.Abs(x.Key.Data - x.Key.Exact) <= DataTolerance).Sum(x => x.Value),
        _dataChecks.Values.Sum(),
        _dataChecks.Keys.Select(x => x.Exact / 10).Distinct().Count());

    public bool DataTrusted {
        get {
            var (agreed, checks, tenths) = DataAgreement();
            return !_dataOutOfRange && checks >= MinimumChecks && tenths >= MinimumTenths && agreed >= checks * DataMinimumAgreement;
        }
    }

    //director value vs bar for another player, since the game might not fill in the enemy team
    private (int Near, int Compared) CompareWithBar(string alias, Scale scale) {
        if(!_bars.TryGetValue(alias, out var bars) || !_data.TryGetValue(alias, out var data)) return (0, 0);
        int near = 0, compared = 0;
        foreach(var bar in bars) {
            int index = data.FindLastIndex(x => x.Time <= bar.Time);
            if(index < 0) continue;
            compared++;
            if(Math.Abs(scale.PercentOf(bar.Percent) - data[index].Percent) <= 2 * Tolerance) near++;
        }
        return (near, compared);
    }

    //true if a player's bar is reliable and contradicts the director value
    private bool BarDisagrees(string alias, Scale scale) {
        if(!scale.Trusted) return false;
        var (near, compared) = CompareWithBar(alias, scale);
        return compared >= MinimumComparisons && near < compared * MinimumNear;
    }

    //best fit for the local player's bar. full frame width wins ties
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
                    //cap the error so one lagging sample doesn't dominate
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
        var (agreed, checks, tenths) = DataAgreement();
        var comparisons = _data.Keys.Select(x => CompareWithBar(x, scale)).ToList();
        return $"own match data agreed {agreed}/{checks} over {tenths} tenths{(_dataOutOfRange ? ", some over 100" : "")}, {(DataTrusted ? "used" : "not used")}; "
            + $"others' match data near their bars {string.Join(" ", comparisons.Select(x => $"{x.Near}/{x.Compared}"))}; own bar agreed {scale.Agreed}/{scale.Checks} over {scale.Tenths} tenths with {scale.Empty}-{scale.Full}% as empty-full, bars {(scale.Trusted ? "good" : "not good")}";
    }

    private static void Add(Dictionary<string, List<Sample>> tracks, string alias, float time, byte percent) {
        if(!tracks.TryGetValue(alias, out var track)) {
            track = [];
            tracks[alias] = track;
        }
        if(track.Count > 0 && (track[^1].Percent == percent || ReplayCodec.PackTime(track[^1].Time) == ReplayCodec.PackTime(time))) return;
        track.Add(new(time, percent));
    }

    //player alias -> packed samples
    public Dictionary<string, byte[]>? Pack() {
        Dictionary<string, byte[]> packed = [];
        var scale = FindScale();
        if(DataTrusted) {
            foreach(var (alias, track) in _data) {
                if(!BarDisagrees(alias, scale)) packed[alias] = Write(track);
            }
        }
        if(scale.Trusted) {
            foreach(var (alias, track) in _bars.Where(x => !packed.ContainsKey(x.Key))) packed[alias] = Write([.. track.Select(x => x with { Percent = scale.PercentOf(x.Percent) })]);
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
