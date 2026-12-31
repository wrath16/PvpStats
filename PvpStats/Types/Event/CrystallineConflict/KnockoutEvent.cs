using LiteDB;
using PvpStats.Types.Player;
using System;

namespace PvpStats.Types.Event.CrystallineConflict;
public class KnockoutEvent : MatchEvent {

    public override int SortPriority => 1;

    public PlayerAlias Victim { get; set; }
    public PlayerAlias? CreditedKiller { get; set; }
    public uint? KillerNameId { get; set; }
    public BattleCharaSnapshot? CreditedKillerSnapshot { get; set; }
    public BattleCharaSnapshot? VictimSnapshot { get; set; }
    //MP is already 0 in VictimSnapshot, since it's taken after death
    public uint? VictimLastAliveMP { get; set; }
    public DateTime? VictimLastGuard { get; set; }

    //need this because doesn't work with player alias for some reason
    [BsonCtor]
    public KnockoutEvent(DateTime timestamp) : base(timestamp) {
    }

    public KnockoutEvent(DateTime timestamp, PlayerAlias victim) : base(timestamp) {
        Victim = victim;
    }

    public KnockoutEvent(PlayerAlias victim) : base(DateTime.UtcNow) {
        Victim = victim;
    }
}
