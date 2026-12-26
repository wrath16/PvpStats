using LiteDB;
using PvpStats.Helpers;
using System;
using System.Collections.Generic;

namespace PvpStats.Types.Event.CrystallineConflict;

/// <summary>A defensive cooldown or crowd control landing, for the timeline.</summary>
public class KeyActionEvent : MatchEvent {
    public uint ActionId { get; set; }
    public KeyActionKind Kind { get; set; }
    /// <summary>Player alias ("Name World").</summary>
    public string Actor { get; set; } = "";
    /// <summary>Other players it landed on.</summary>
    public List<string> Targets { get; set; } = [];
    /// <summary>The control status applied, 0 for forced movement alone.</summary>
    public uint StatusId { get; set; }

    [BsonCtor]
    public KeyActionEvent(DateTime timestamp) : base(timestamp) {
    }
}
