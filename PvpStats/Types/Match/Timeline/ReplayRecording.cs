using System;
using System.Collections.Generic;

namespace PvpStats.Types.Match.Timeline;

/// <summary>
/// Where everyone was during a match, for playing it back. Tracks are packed
/// byte arrays (see <see cref="Helpers.ReplayCodec"/>) to keep the database
/// small: about 150 KB for a five minute match.
/// </summary>
public class ReplayRecording {
    /// <summary>What sample times are relative to.</summary>
    public DateTime Start { get; set; }
    /// <summary>Player alias -> packed samples.</summary>
    public Dictionary<string, byte[]> Players { get; set; } = [];
    public Dictionary<string, uint> MaxHp { get; set; } = [];
    /// <summary>The tactical crystal's packed samples.</summary>
    public byte[]? Crystal { get; set; }
}
