using System.Collections.Generic;

namespace PvpStats.Helpers;

public enum KeyActionKind {
    Defensive = 0,
    //stun, silence, deep freeze, transformation, knockback
    CrowdControl = 1,
    //bind and heavy
    Hinder = 2,
    Guard = 3,
    //Shield Smite or Chain Stratagem on Guard
    GuardCrack = 4,
    //damage taken debuff on an enemy
    Vulnerability = 5,
    MedicineKit = 6,
    //damage buff on allies
    Amplification = 7,
}

//actions shown on the timeline besides limit breaks
//defensives are listed by hand, crowd control is detected by the statuses below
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

    //hits enemies, but the damage reduction goes to the dancer and their Dance Partner
    public const uint FanDance = 29428;
    public const uint FanDanceStatus = 2052;

    public const uint Expedient = 29236;
    public const uint StarPrism = 39216;
    //buff for nearby allies, right after Star Prism hits
    public const uint StarPrismAllies = 39217;
    public const uint SaberDanceStatus = 2022;

    //action -> damage buff it gives allies. Celestial River and Final Fantasia are already shown as limit breaks
    public static readonly Dictionary<uint, uint> Amplifications = new() {
        { Expedient, 3093 },
        { 41494, 2282 }, //Embolden
        { 29420, SaberDanceStatus }, //Saber Dance
        { 41472, SaberDanceStatus }, //Dance of the Dawn
        { StarPrismAllies, 4119 },
    };

    //the Dance Partner gets the status shortly after the hit
    public const double SaberDanceSeconds = 2;

    public static readonly HashSet<uint> GuardActions = [
        29054, //Guard
        29735, //Guard
        29056, //Purify
    ];

    //halve Guard instead of applying their usual effect
    public static readonly HashSet<uint> GuardCrackActions = [
        41430, //Shield Smite
        29716, //Chain Stratagem
    ];

    //max time between the hit and Guard being seen halved
    public const double GuardCrackSeconds = 1.0;
    //the same action shows up on use and on hit. only the first has the full animation lock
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

    //damage taken debuffs. Miracle of Nature is left out since it's crowd control, and Relentless Shrapnel since it's from a limit break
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

    //knockbacks and draw-ins
    public static bool IsDisplacement(byte effectType) => effectType >= 32 && effectType <= 35;

    //same player and action within this time is one use
    public const double MergeSeconds = 1.5;
}
