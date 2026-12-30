using System;
using System.Collections.Generic;

namespace PvpStats.Types.Match.Timeline;

//positions during a match, ~150 KB for 5 minutes. see ReplayCodec for the format
public class ReplayRecording {
    //sample times are relative to this
    public DateTime Start { get; set; }
    //player alias -> packed samples
    public Dictionary<string, byte[]> Players { get; set; } = [];
    public Dictionary<string, uint> MaxHp { get; set; } = [];
    //player alias -> packed samples, see LimitGaugeTrack. players that couldn't be read are missing. null for older matches
    public Dictionary<string, byte[]>? LimitGauge { get; set; }
    public byte[]? Crystal { get; set; }
    //null for older matches
    public List<ReplayPickup>? Pickups { get; set; }
    //null for older matches
    public List<ReplayMarker>? Markers { get; set; }
    //includes interrupted casts. null for older matches
    public List<ReplayElixir>? Elixirs { get; set; }
}

//times are in seconds since ReplayRecording.Start
public class ReplayElixir {
    public string Player { get; set; } = "";
    public float Start { get; set; }
    public float End { get; set; }
}

//anything arena events put on the map, and ground circles
public class ReplayMarker {
    public Helpers.ReplayMarkerKind Kind { get; set; }
    //action id, for casts and ground circles
    public uint Id { get; set; }
    //first and last seen, or start and end of a cast
    public float Start { get; set; }
    public float End { get; set; }
    //first position
    public float X { get; set; }
    public float Z { get; set; }
    //time, X, Z repeated. only for markers that move
    public List<float>? Path { get; set; }
    //caster of a ground circle, or who took a pile of gold. null if unknown
    public string? Player { get; set; }
}

public class ReplayPickup {
    //seconds since ReplayRecording.Start
    public float Time { get; set; }
    public string Player { get; set; } = "";
    //position of the player, not the kit
    public float X { get; set; }
    public float Z { get; set; }
}
