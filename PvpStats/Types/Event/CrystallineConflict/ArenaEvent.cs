using LiteDB;
using PvpStats.Helpers;
using System;
using System.Collections.Generic;

namespace PvpStats.Types.Event.CrystallineConflict;

public class ArenaEvent : MatchEvent {
    public ArenaEventKind Kind { get; set; }
    //affected players, "Name World"
    public List<string> Players { get; set; } = [];
    //Hardcore stacks for bomb cores, damage per player for the Sabotender, otherwise 0
    public uint Value { get; set; }

    [BsonCtor]
    public ArenaEvent(DateTime timestamp) : base(timestamp) {
    }
}
