using System.Collections.Generic;

namespace PvpStats.Types.Action;

/// <summary>
/// Damage a player's mitigation prevented in a match, on anyone: their own
/// Guard, a Phalanx on the party, a Horrid Roar on an enemy. Worked out per
/// hit from the damage that got through and the reductions in play, so it
/// covers direct hits only, not damage over time or attacks an invulnerability
/// nullified outright.
/// </summary>
public class MitigationAnalytics {
    public double Mitigated { get; set; }
    /// <summary>Per status id.</summary>
    public Dictionary<uint, double> Statuses { get; set; } = [];
    /// <summary>
    /// Of <see cref="Mitigated"/>, the part worked out from damage a barrier
    /// absorbed rather than damage that reached HP.
    /// </summary>
    public double OnShields { get; set; }
    /// <summary>Of <see cref="Statuses"/>, the same part per status id.</summary>
    public Dictionary<uint, double> ShieldStatuses { get; set; } = [];
}
