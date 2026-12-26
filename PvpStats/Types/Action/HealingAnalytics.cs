using System.Collections.Generic;

namespace PvpStats.Types.Action;

/// <summary>
/// Where one player's HP Restored came from in a match. The scoreboard only
/// has the total; this follows the same counting, so it adds up to that
/// number give or take.
/// </summary>
public class HealingAnalytics {
    public double Healed { get; set; }
    /// <summary>Per action id, or status id plus <see cref="Helpers.HealingData.StatusOffset"/>.</summary>
    public Dictionary<uint, double> Sources { get; set; } = [];
    /// <summary>The same without overheal. Null for matches recorded before this was tracked.</summary>
    public Dictionary<uint, double>? EffectiveSources { get; set; }
    /// <summary>
    /// Healing on other players that this player's healing reductions took away,
    /// per status id. Null for matches recorded before this was tracked.
    /// </summary>
    public Dictionary<uint, double>? ReducedStatuses { get; set; }
}
