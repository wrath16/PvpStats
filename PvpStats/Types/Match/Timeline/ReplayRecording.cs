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
    /// <summary>
    /// Player alias -> packed limit gauge (see <see cref="Helpers.LimitGaugeTrack"/>).
    /// Null for matches recorded before this was kept; players whose gauge could not be read are missing.
    /// </summary>
    public Dictionary<string, byte[]>? LimitGauge { get; set; }
    /// <summary>The tactical crystal's packed samples.</summary>
    public byte[]? Crystal { get; set; }
    /// <summary>Medicine kits picked up, in order. Null for matches recorded before these were kept.</summary>
    public List<ReplayPickup>? Pickups { get; set; }
    /// <summary>Null for matches recorded before these were kept.</summary>
    public List<ReplayMarker>? Markers { get; set; }
    /// <summary>Every Standard-issue Elixir cast, finished or not, in order. Null for matches recorded before these were kept.</summary>
    public List<ReplayElixir>? Elixirs { get; set; }
}

/// <summary>A player casting Standard-issue Elixir. Times are seconds since <see cref="ReplayRecording.Start"/>.</summary>
public class ReplayElixir {
    /// <summary>Player alias.</summary>
    public string Player { get; set; } = "";
    public float Start { get; set; }
    public float End { get; set; }
}

/// <summary>Something an arena event put on the map: a bomb, an orb, a tornado, a creature, or one of them casting.</summary>
public class ReplayMarker {
    public Helpers.ReplayMarkerKind Kind { get; set; }
    /// <summary>The action, for a cast or a limit break's, Seraph's or turret's circle.</summary>
    public uint Id { get; set; }
    /// <summary>Seconds since <see cref="ReplayRecording.Start"/> it was first and last seen. For a cast, when it starts and lands.</summary>
    public float Start { get; set; }
    public float End { get; set; }
    /// <summary>Where it first was.</summary>
    public float X { get; set; }
    public float Z { get; set; }
    /// <summary>For things that move: time, X, Z, repeated.</summary>
    public List<float>? Path { get; set; }
    /// <summary>For a limit break's, Seraph's or turret's circle: the alias of who used it.</summary>
    public string? Player { get; set; }
}

/// <summary>A medicine kit picked up off the ground.</summary>
public class ReplayPickup {
    /// <summary>Seconds since <see cref="ReplayRecording.Start"/>.</summary>
    public float Time { get; set; }
    /// <summary>Player alias.</summary>
    public string Player { get; set; } = "";
    /// <summary>Where the player was standing.</summary>
    public float X { get; set; }
    public float Z { get; set; }
}
