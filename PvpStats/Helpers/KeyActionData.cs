using System.Collections.Generic;

namespace PvpStats.Helpers;

public enum KeyActionKind {
    Defensive = 0,
    //stun, silence, deep freeze, transformation, forced movement
    CrowdControl = 1,
    //bind and heavy
    Hinder = 2,
    Guard = 3,
    //Shield Smite or Chain Stratagem halving an enemy's Guard
    GuardCrack = 4,
    //a debuff that raises the damage an enemy takes
    Vulnerability = 5,
    //a medicine kit picked up off the ground
    MedicineKit = 6,
    //raises the damage allies deal
    Amplification = 7,
}

/// <summary>
/// Which actions get their own line on the match timeline besides limit
/// breaks. Defensive cooldowns are listed by hand. Crowd control is not: any
/// action that lands one of the statuses below on an enemy counts, so new or
/// reworked actions are picked up without touching this file.
/// </summary>
public static class KeyActionData {
    public static readonly HashSet<uint> Defensives = [
        29066, //Guardian
        29067, //Holy Sheltron
        29082, //Bloodwhetting
        29093, //the Blackest Night
        41443, //Heart of Corundum
        29227, //Aquaveil
        29237, //Summon Seraph
        29253, //Macrocosmos
        29482, //Riddle of Earth
        29496, //Horrid Roar
        29512, //Huton
        29514, //Doton
        29508, //Meisui
        29533, //Hissatsu: Chiten
        29536, //Meikyo Shisui
        29552, //Arcane Crest
        39185, //Snake Scales
        29400, //the Warden's Paean
        29428, //Fan Dance
        29429, //Curing Waltz
        41478, //Wreath of Ice
        29670, //Radiant Aegis
        41496, //Forte
        39211, //Tempera Coat
        39212, //Tempera Grassa
    ];

    //hits enemies, but its damage reduction goes to the dancer and their Dance Partner
    public const uint FanDance = 29428;
    public const uint FanDanceStatus = 2052;

    public const uint Expedient = 29236;
    public const uint StarPrism = 39216;
    /// <summary>Gives allies nearby the damage of <see cref="StarPrism"/>, just after it hits.</summary>
    public const uint StarPrismAllies = 39217;
    public const uint SaberDanceStatus = 2022;

    /// <summary>
    /// Actions that raise the damage allies deal, and the status that does it. Celestial
    /// River and Final Fantasia do too, but the timeline already has limit breaks.
    /// </summary>
    public static readonly Dictionary<uint, uint> Amplifications = new() {
        { Expedient, 3093 },
        { 41494, 2282 }, //Embolden
        { 29420, SaberDanceStatus }, //Saber Dance
        { 41472, SaberDanceStatus }, //Dance of the Dawn
        { StarPrismAllies, 4119 },
    };

    //these hit enemies, and the Dance Partner gets the status shortly after
    public const double SaberDanceSeconds = 2;

    public static readonly HashSet<uint> GuardActions = [
        29054, //Guard
        29735, //Guard
        29056, //Purify
    ];

    //used on an enemy in Guard these halve it, and do not apply their usual effect
    public static readonly HashSet<uint> GuardCrackActions = [
        41430, //Shield Smite
        29716, //Chain Stratagem
    ];

    /// <summary>How long before a Guard is seen halved the action that did it can have landed.</summary>
    public const double GuardCrackSeconds = 1.0;
    /// <summary>An action is seen when it is used and again when it lands. Only the first has the full animation lock.</summary>
    public const float UseAnimationLock = 0.5f;

    public static readonly HashSet<uint> HardControl = [
        1343, //Stun
        1347, //Silence
        1348, //Sleep
        3219, //Deep Freeze
        3085, //Miracle of Nature
        3023, //Hysteria
        3024, //Seduced
        3021, //Unguarded
    ];

    //debuffs that raise damage taken: any action that lands one on an enemy counts.
    //Miracle of Nature does too but is crowd control first, and Relentless Shrapnel
    //comes from a limit break, which the timeline already has
    public static readonly HashSet<uint> Vulnerabilities = [
        3154, //Chain Saw
        4283, //Shield Smite
        3029, //Onslaught
        1406, //Chain Stratagem
        1451, //Lord of Crowns
        3113, //Toxikon
        4303, //Dokumori
        4111, //Clawed Muse
    ];

    public static readonly HashSet<uint> SoftControl = [
        1344, //Heavy
        1345, //Bind
    ];

    //knockback and draw-in action effects
    public static bool IsDisplacement(byte effectType) => effectType >= 32 && effectType <= 35;

    /// <summary>Events closer together than this from one player's one action are the same use.</summary>
    public const double MergeSeconds = 1.5;
}
