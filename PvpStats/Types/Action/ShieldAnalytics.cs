using System.Collections.Generic;

namespace PvpStats.Types.Action;

/// <summary>
/// One player's barriers in a match. The scoreboard counts neither the
/// barriers a player hands out nor the damage they soak, so these are worked
/// out from each player's shield gauge. The game only exposes that gauge as a
/// whole percentage of max HP, so a single barrier can be off by up to half a
/// percent of the shielded player's max HP while totals stay unbiased.
/// </summary>
public class ShieldAnalytics {
    /// <summary>Barrier this player put on anyone, themselves included.</summary>
    public double Given { get; set; }
    /// <summary>Of <see cref="Given"/>, what went on to absorb damage.</summary>
    public double Effective { get; set; }
    /// <summary>Damage barriers absorbed for this player, whoever cast them.</summary>
    public double Absorbed { get; set; }
    /// <summary>Damage this player dealt that other players' barriers absorbed. Null for matches recorded before this was kept.</summary>
    public double? Blocked { get; set; }
    /// <summary>Per barrier status id.</summary>
    public Dictionary<uint, ShieldStatusAnalytics> Statuses { get; set; } = [];
}

public class ShieldStatusAnalytics {
    public double Given { get; set; }
    public double Effective { get; set; }
    /// <summary>Times the status was put on someone (once per target).</summary>
    public int Applications { get; set; }
}
