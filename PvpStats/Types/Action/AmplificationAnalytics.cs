using System.Collections.Generic;

namespace PvpStats.Types.Action;

//extra damage other players dealt because of this player's buffs and debuffs (Embolden, Chain Stratagem etc.)
//direct hits only, no DoTs
public class AmplificationAnalytics {
    public double Amplified { get; set; }
    //by status id
    public Dictionary<uint, double> Statuses { get; set; } = [];
}
