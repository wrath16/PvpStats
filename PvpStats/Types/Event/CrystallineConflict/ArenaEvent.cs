using LiteDB;
using PvpStats.Helpers;
using System;
using System.Collections.Generic;

namespace PvpStats.Types.Event.CrystallineConflict;

/// <summary>An arena event (eruption, turbulence, pneumatic parade, heat wave, sandpit creature) for the timeline.</summary>
public class ArenaEvent : MatchEvent {
    public ArenaEventKind Kind { get; set; }
    /// <summary>Player aliases ("Name World") it affected, if it singles any out.</summary>
    public List<string> Players { get; set; } = [];
    /// <summary>Hardcore stacks for a bomb core, damage per player for the Sabotender, otherwise 0.</summary>
    public uint Value { get; set; }

    [BsonCtor]
    public ArenaEvent(DateTime timestamp) : base(timestamp) {
    }
}
