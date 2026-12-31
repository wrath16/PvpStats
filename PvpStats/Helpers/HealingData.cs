using System;
using System.Collections.Generic;
using System.Linq;

namespace PvpStats.Helpers;

//splits HP Restored by source. the scoreboard counts full heals including overheal for the caster, except where noted below
public static class HealingData {
    //every job has these
    public const uint Recuperate = 29711;
    public const uint Elixir = 29055;

    public static bool IsCommon(uint sourceKey) => sourceKey == Recuperate || sourceKey == Elixir;

    //from Recuperate and Standard-issue Elixir
    public static double CommonShare(IReadOnlyDictionary<uint, double> sources)
        => sources.GetValueOrDefault(Recuperate) + sources.GetValueOrDefault(Elixir);

    //without overheal
    public static double Effective(IReadOnlyDictionary<uint, double>? sources, bool countCommon)
        => sources == null ? 0 : sources.Where(x => countCommon || !IsCommon(x.Key)).Sum(x => x.Value);

    //counts for the player who gets healed, not the Paladin or the attacker
    public const uint SacredClaim = 3025;
    public const uint SacredClaimHeal = 3000;

    //not counted for anyone
    public const uint SoleSurvivor = 1306;

    //15% healing reduction each, multiplicative
    public static readonly IReadOnlySet<uint> HealingDown = new HashSet<uint> {
        1306, //Sole Survivor
        3090, //Biolytic
        4111, //Clawed Muse
    };

    public const double HealingDownAmount = 0.15;

    //HP lost to healing reductions
    public static double Reduced(double amount, int reductions)
        => reductions <= 0 ? 0 : amount * (Math.Pow(1 / (1 - HealingDownAmount), reductions) - 1);

    //heals affected by the reductions above, from combat logs. heals based on damage dealt or % of max HP (Bloodcoil, Elixir, Sacred Claim) aren't affected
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

    //these have their own tick. reductions are snapshotted when the status is applied
    public static readonly IReadOnlySet<uint> OwnTicks = new HashSet<uint> {
        4296, //Catharsis of Corundum
        3111, //Haimatinon
        3104, //Macrocosmos
        2604, //Kardia
        3230, //Everlasting Flight
    };

    //keeps status ids separate from action ids in the same dictionary
    public const uint StatusOffset = 1000000;

    //status -> usual heal per tick. the game sends one combined tick with no source, so it's split using these
    public static readonly IReadOnlyDictionary<uint, double> Ticks = new Dictionary<uint, double> {
        { 2038, 4000 }, //Temperance
        { 3099, 3000 }, //Diurnal Benefic
        { 2862, 6000 }, //Crest of Time Returned
        { 3037, 5000 }, //Salted Earth
        { 3230, 4000 }, //Everlasting Flight
        { 3189, 5000 }, //Meisui
        { 3752, 5000 }, //Oasal Balm (Red Sands oasis), no caster
        { 3753, 7500 }, //Oasal Balm
    };
}
