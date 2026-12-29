using System.Collections.Generic;

namespace PvpStats.Types.Action;

//HP Restored by source. should roughly add up to the scoreboard's number
public class HealingAnalytics {
    public double Healed { get; set; }
    //by action id, or status id + HealingData.StatusOffset
    public Dictionary<uint, double> Sources { get; set; } = [];
    //without overheal. null for older matches
    public Dictionary<uint, double>? EffectiveSources { get; set; }
    //healing on other players prevented by this player's healing reductions, by status id. null for older matches
    public Dictionary<uint, double>? ReducedStatuses { get; set; }
}
