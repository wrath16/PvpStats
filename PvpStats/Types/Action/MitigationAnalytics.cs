using System.Collections.Generic;

namespace PvpStats.Types.Action;

/// <summary>
/// Damage a player's mitigation prevented in a match, on anyone: their own
/// Guard, a Phalanx on the party, a Horrid Roar on an enemy. Worked out per
/// hit from the damage that got through and the reductions in play, so it
/// covers direct hits only, not damage over time. A hit that Mesotes or
/// Hallowed Ground nullified has no damage to work from and counts as what that action
/// usually does.
/// </summary>
public class MitigationAnalytics {
    public double Mitigated { get; set; }
    /// <summary>Per status id.</summary>
    public Dictionary<uint, double> Statuses { get; set; } = [];
}
