using System.Collections.Generic;

namespace PvpStats.Helpers;

/// <summary>
/// What the scoreboard's HP Restored counts, for splitting it by source.
/// Checked against a few hundred logged matches: a heal counts in full,
/// overheal included, for whoever cast it, with the exceptions below.
/// </summary>
public static class HealingData {
    /// <summary>Every job has it.</summary>
    public const uint Recuperate = 29711;

    /// <summary>The heal a hit on a claimed player gives back counts for the claimed player, not the Paladin or the attacker.</summary>
    public const uint SacredClaim = 3025;
    public const uint SacredClaimHeal = 3000;

    /// <summary>Its heal counts for nobody.</summary>
    public const uint SoleSurvivor = 1306;

    /// <summary>Added to a status id so it can share a dictionary with action ids.</summary>
    public const uint StatusOffset = 1000000;

    /// <summary>
    /// Statuses that heal on the shared tick, and what one tick usually
    /// restores. That tick arrives as one number per player with no source,
    /// so it is split between the ones the player has by these amounts.
    /// </summary>
    public static readonly IReadOnlyDictionary<uint, double> Ticks = new Dictionary<uint, double> {
        { 2038, 4000 }, //Temperance
        { 3099, 3000 }, //Diurnal Benefic
        { 2862, 6000 }, //Crest of Time Returned
        { 3037, 5000 }, //Salted Earth
        { 3230, 4000 }, //Everlasting Flight
        { 3189, 5000 }, //Meisui
        { 3752, 5000 }, //Oasal Balm, the Red Sands oasis: nobody's heal
        { 3753, 7500 }, //Oasal Balm
    };
}
