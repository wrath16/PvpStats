using System.Collections.Generic;

namespace PvpStats.Types.Action;

/// <summary>
/// Extra damage other players dealt in a match because of this player's
/// damage amplifications: a Toxikon or Chain Stratagem on an enemy, an
/// Embolden or Frontline March on an ally. Worked out per hit from the
/// damage dealt and the amplifications in play, so it covers direct hits
/// only, not damage over time. The player's own hits are not counted.
/// </summary>
public class AmplificationAnalytics {
    public double Amplified { get; set; }
    /// <summary>Per status id.</summary>
    public Dictionary<uint, double> Statuses { get; set; } = [];
}
