using System.Collections.Generic;

namespace PvpStats.Types.Action;

//shields aren't on the scoreboard, so these are worked out from each player's shield bar
//the bar is in whole percent, so a single shield can be off by up to 0.5% of the target's max HP
public class ShieldAnalytics {
    //to anyone, including themselves
    public double Given { get; set; }
    //part of Given that absorbed damage
    public double Effective { get; set; }
    //by shields from anyone
    public double Absorbed { get; set; }
    //damage dealt that was absorbed by enemy shields. null for older matches
    public double? Blocked { get; set; }
    //by status id
    public Dictionary<uint, ShieldStatusAnalytics> Statuses { get; set; } = [];
}

public class ShieldStatusAnalytics {
    public double Given { get; set; }
    public double Effective { get; set; }
    //once per target
    public int Applications { get; set; }
}
