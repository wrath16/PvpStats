using LiteDB;
using PvpStats.Helpers;
using System;
using System.Collections.Generic;

namespace PvpStats.Types.Event.CrystallineConflict;

public class KeyActionEvent : MatchEvent {
    public uint ActionId { get; set; }
    public KeyActionKind Kind { get; set; }
    //"Name World"
    public string Actor { get; set; } = "";
    public List<string> Targets { get; set; } = [];
    //crowd control status, 0 if it's only a knockback
    public uint StatusId { get; set; }

    [BsonCtor]
    public KeyActionEvent(DateTime timestamp) : base(timestamp) {
    }
}
