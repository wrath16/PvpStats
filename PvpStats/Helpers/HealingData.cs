using System;
using System.Collections.Generic;
using System.Linq;

namespace PvpStats.Helpers;

/// <summary>
/// What the scoreboard's HP Restored counts, for splitting it by source.
/// Checked against a few hundred logged matches: a heal counts in full,
/// overheal included, for whoever cast it, with the exceptions below.
/// </summary>
public static class HealingData {
    /// <summary>Every job has these two, so the scoreboard can leave them out of HP Restored.</summary>
    public const uint Recuperate = 29711;
    public const uint Elixir = 29055;

    public static bool IsCommon(uint sourceKey) => sourceKey == Recuperate || sourceKey == Elixir;

    /// <summary>What Recuperate and Standard-issue Elixir restored.</summary>
    public static double CommonShare(IReadOnlyDictionary<uint, double> sources)
        => sources.GetValueOrDefault(Recuperate) + sources.GetValueOrDefault(Elixir);

    /// <summary>HP restored without overheal, with or without those two.</summary>
    public static double Effective(IReadOnlyDictionary<uint, double>? sources, bool countCommon)
        => sources == null ? 0 : sources.Where(x => countCommon || !IsCommon(x.Key)).Sum(x => x.Value);

    /// <summary>The heal a hit on a claimed player gives back counts for the claimed player, not the Paladin or the attacker.</summary>
    public const uint SacredClaim = 3025;
    public const uint SacredClaimHeal = 3000;

    /// <summary>Its heal counts for nobody.</summary>
    public const uint SoleSurvivor = 1306;

    /// <summary>
    /// Statuses that cut the healing their holder receives. Each takes 15%
    /// and they multiply: a 16,000 Recuperate lands for 13,600 under one and
    /// 11,560 under two.
    /// </summary>
    public static readonly IReadOnlySet<uint> HealingDown = new HashSet<uint> {
        1306, //Sole Survivor
        3090, //Biolytic
        4111, //Clawed Muse
    };

    public const double HealingDownAmount = 0.15;

    /// <summary>What a heal that landed for this much lost to that many healing reductions.</summary>
    public static double Reduced(double amount, int reductions)
        => reductions <= 0 ? 0 : amount * (Math.Pow(1 / (1 - HealingDownAmount), reductions) - 1);

    /// <summary>
    /// Heals the reductions were seen to cut, in logged matches. Heals that
    /// come from damage dealt or a share of max HP (Bloodcoil, Standard-issue
    /// Elixir, Sacred Claim and so on) are not cut and are left out, as is
    /// anything not seen under a reduction yet.
    /// </summary>
    public static readonly IReadOnlySet<uint> ReducibleActions = new HashSet<uint> {
        Recuperate,
        29224, //Cure II
        29225, //Cure III
        29232, //Adloquium
        29243, 29247, //Aspected Benefic
        41504, //Lady of Crowns
        29429, //Curing Waltz
        41501, //Accession
        43255, //Haelan
        29508, //Meisui
        41495, //Prefulgence
        41498, //Southern Cross
        39198, //Holy in White
        39217, //Star Prism
        29062, //Holy Spirit
        42194, //Confiteor
        29071, 29072, 29073, //Blade of Faith, Truth, Valor
        41454, 41455, //Tendo Setsugekka, Tendo Kaeshi Setsugekka
    };

    /// <summary>
    /// Statuses that heal on a tick of their own. Like the shared tick, they
    /// keep the reductions their target had when they were applied.
    /// </summary>
    public static readonly IReadOnlySet<uint> OwnTicks = new HashSet<uint> {
        4296, //Catharsis of Corundum
        3111, //Haimatinon
        3104, //Macrocosmos
        2604, //Kardia
        3230, //Everlasting Flight
    };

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
