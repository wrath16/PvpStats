using System.Collections.Generic;

namespace PvpStats.Types.Action;

//damage prevented by this player's mitigation, on themselves, allies or enemies
//direct hits only, no DoTs. hits nullified by Mesotes use the action's typical damage
public class MitigationAnalytics {
    public double Mitigated { get; set; }
    //by status id
    public Dictionary<uint, double> Statuses { get; set; } = [];
}
