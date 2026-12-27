using System.Collections.Generic;

namespace PvpStats.Helpers;

public enum ArenaEventKind {
    //Volcanic Heart: the first bomb core of an eruption appears
    Eruption = 0,
    //a player picked up the orb a bomb left behind. Value is their Hardcore stacks
    BombCore = 1,
    //Cloud Nine: black chocobo feathers appear, 20s before everyone is launched
    Feathers = 2,
    //the launch. Players are those who caught a feather
    Turbulence = 3,
    //Clockwork Castletown: Kageyama starts throwing gold and the two automata set off
    PneumaticParade = 4,
    //the Clockwork Yojimbo's slash. Players are those it hit
    Tsujigiri = 5,
    //the Clockwork Onmyoji's gaze. Players are those it shrank
    Onmyojutsu = 6,
    //Red Sands: everyone takes damage over time for 40s while geysers heal at the sandpits
    HeatWave = 7,
    //a sandpit creature. Players are those it caught; Value is the damage each took from the Sabotender
    Antlion = 8,
    Sabotender = 9,
    Acutender = 10,
    //Clockwork Castletown: a trick floor flipped under someone. Players are those it threw
    TatamiTwist = 11,
}

/// <summary>Something an arena event puts on the map, for the replay.</summary>
public enum ReplayMarkerKind {
    Bomb = 0,
    //the orb a bomb leaves behind: Hardcore and limit gauge
    BombOrb = 1,
    Feather = 2,
    Tornado = 3,
    //the green orbs after a turbulence: Swift Sprint
    SwiftOrb = 4,
    Yojimbo = 5,
    Onmyoji = 6,
    //Kageyama's piles of gold: limit gauge
    Gold = 7,
    Antlion = 8,
    Sabotender = 9,
    Acutender = 10,
    //one of the NPCs above casting. Id is the action
    Cast = 11,
    //a trick floor: a square mat that flips a few seconds after someone steps on it
    TrickFloor = 12,
    //one flip of a trick floor, at Start
    Flip = 13,
    //one of a heat wave's healing circles: on the ground from Start, heals at End
    GeyserCircle = 14,
}

/// <summary>
/// The arena events of Crystalline Conflict, as the game shows them to the
/// client: nothing announces one, so each is recognised by the NPC that
/// appears, the action it uses or the status it leaves. Ids and timings were
/// read from combat logs of 173 matches in December 2026.
/// </summary>
public static class ArenaEventData {
    //BNpcName ids
    public const uint BombCoreNameId = 11351;
    public const uint FeatherNameId = 11353;
    public const uint TrickFloorNameId = 12317;
    public const uint GeyserNameId = 12674;

    //actions
    public const uint TurbulenceFeather = 28727;    //launched from a feather: Blackfeather Boost, no fall damage
    public const uint TurbulenceLaunch = 28728;     //launched without one
    public const uint Tsujigiri = 32365;
    public const uint Onmyojutsu = 32366;
    public const uint WellPaid = 32367;
    public const uint TatamiTwist = 32364;
    public const uint Devour = 35751;
    public const uint HundredThousandNeedles = 35752;
    public const uint TherapeuticNeedles = 35753;
    public const uint Landslip = 35754;
    public const uint SandpearlShroud = 35755;      //a geyser's healing circle

    public static readonly HashSet<uint> Actions = [
        TurbulenceFeather, TurbulenceLaunch, Tsujigiri, Onmyojutsu, WellPaid, TatamiTwist, Devour, HundredThousandNeedles, TherapeuticNeedles, Landslip,
    ];

    /// <summary>BNpcName id -> what it is on the replay.</summary>
    public static readonly Dictionary<uint, ReplayMarkerKind> MarkerNpcs = new() {
        { BombCoreNameId, ReplayMarkerKind.Bomb },
        { FeatherNameId, ReplayMarkerKind.Feather },
        { 11352, ReplayMarkerKind.Tornado },    //Turbulence
        { 12278, ReplayMarkerKind.Yojimbo },
        { 12279, ReplayMarkerKind.Onmyoji },
        { 12522, ReplayMarkerKind.Antlion },
        { 12521, ReplayMarkerKind.Sabotender },
        { 12523, ReplayMarkerKind.Acutender },
        { TrickFloorNameId, ReplayMarkerKind.TrickFloor },
    };

    /// <summary>Event object base id -> what it is on the replay.</summary>
    public static readonly Dictionary<uint, ReplayMarkerKind> MarkerObjects = new() {
        { 0x1EB6A2, ReplayMarkerKind.BombOrb },
        { 0x1EBCCA, ReplayMarkerKind.SwiftOrb },
        { 0x1EB863, ReplayMarkerKind.Gold },
    };

    /// <summary>These move, or wait off the field until their event, so their path is kept.</summary>
    public static bool Moves(ReplayMarkerKind kind) => kind is ReplayMarkerKind.Feather or ReplayMarkerKind.Tornado or ReplayMarkerKind.Yojimbo or ReplayMarkerKind.Onmyoji
        or ReplayMarkerKind.Antlion or ReplayMarkerKind.Sabotender or ReplayMarkerKind.Acutender;

    /// <summary>
    /// A trick floor flips about 5s after someone steps on it, but the game tells the client
    /// nothing of the wait, only the flip. So only the flip is shown, for this long.
    /// </summary>
    public const float TrickFloorFlipSeconds = 1f;
    /// <summary>It is purple this long before it flips.</summary>
    public const float TrickFloorPurpleSeconds = 3f;
    /// <summary>The mats are squares this far from middle to edge, side by side in a cross.</summary>
    public const float TrickFloorHalfSize = 5f;

    /// <summary>A bomb explodes this long after it appears.</summary>
    public const float BombFuseSeconds = 8.8f;
    /// <summary>It lands first, hitting a small circle around itself this long after it appears.</summary>
    public const float BombImpactSeconds = 3.7f;
    public const float BombImpactRadius = 5f;
    /// <summary>
    /// The explosion is a cross: one line east-west and one north-south through the bomb, right
    /// across the arena and through walls. Players hit stood within about this far of a line's middle.
    /// </summary>
    public const float BombLineHalfWidth = 5f;
    /// <summary>How long before each of the two the game shows where it will hit: their cast time.</summary>
    public const float BombTelegraphSeconds = 3f;

    /// <summary>The casts the replay shows: who uses it, its name, and how far it reaches. The gaze reaches too far to be worth drawing.</summary>
    public static readonly Dictionary<uint, (ReplayMarkerKind Caster, string Name, float Radius)> Casts = new() {
        { Tsujigiri, (ReplayMarkerKind.Yojimbo, "Tsujigiri", 15f) },
        { Onmyojutsu, (ReplayMarkerKind.Onmyoji, "Onmyojutsu", 0) },
        { HundredThousandNeedles, (ReplayMarkerKind.Sabotender, "100,000 Needles", 22f) },
        { TherapeuticNeedles, (ReplayMarkerKind.Acutender, "Therapeutic Needles", 22f) },
        { Landslip, (ReplayMarkerKind.Antlion, "Landslip", 22f) },
        { Devour, (ReplayMarkerKind.Antlion, "Devour", 6f) },
    };

    /// <summary>
    /// The sandpit creatures. The client has them all match long, hidden and often still in the pit,
    /// so they are only shown around their casts: from about 2s before until the cast lands.
    /// </summary>
    public static bool IsSandpitCreature(ReplayMarkerKind kind) => kind is ReplayMarkerKind.Antlion or ReplayMarkerKind.Sabotender or ReplayMarkerKind.Acutender;
    public const float CreatureBeforeSeconds = 2f;

    /// <summary>Everyone is launched this long after the feathers appear.</summary>
    public const float FeatherSeconds = 20f;
    /// <summary>The tornadoes are gone this long after the launch.</summary>
    public const float TornadoSeconds = 36f;
    /// <summary>A feather someone caught is gone 23s after it appears, any other after 25s.</summary>
    public const float FeatherCaughtSeconds = 24f;
    /// <summary>
    /// Until the launch each feather goes round one of these loops, either way: left, top, right and
    /// bottom, in yalms.
    /// </summary>
    public static readonly (float X0, float Z0, float X1, float Z1)[] FeatherLoops = [
        (-78.7f, 8.7f, -60.1f, 30f), (-28f, 0, 0, 17.1f), (0, -17.1f, 28f, 0), (60.1f, -30f, 78.7f, -8.7f),
    ];
    /// <summary>An orb or a pile of gold stays in the object table this long after someone takes it.</summary>
    public const float TakenSeconds = 3.1f;
    public static bool IsTaken(ReplayMarkerKind kind) => kind is ReplayMarkerKind.BombOrb or ReplayMarkerKind.SwiftOrb or ReplayMarkerKind.Gold;
    /// <summary>A heat wave, and its geysers at the two sandpits, last this long.</summary>
    public const float HeatWaveLength = 40f;
    /// <summary>The geyser itself, in the middle of the sandpit, hits and knocks back this far out. Its healing circles are the same size.</summary>
    public const float GeyserRadius = 2f;
    /// <summary>A healing circle heals this long after its cast ends.</summary>
    public const float GeyserCircleDelay = 0.3f;
    /// <summary>The Red Sands sandpits, where the geysers and creatures come up.</summary>
    public static readonly (float X, float Z)[] Sandpits = [(52f, 8f), (-52f, -8f)];

    //statuses
    public const uint Hardcore = 2994;
    public const uint Mini = 3518;
    public const uint HeatWave = 3754;
    public const uint BlackfeatherBoost = 2995;

    /// <summary>A wave of bombs or a set of feathers is one event: they are present for well under this long, and the next comes later.</summary>
    public const double WaveSeconds = 100;
    /// <summary>The parade lasts 55s, and a second one starts at least 100s after the first.</summary>
    public const double ParadeSeconds = 90;
    /// <summary>A heat wave lasts 40s. A player who respawns during it gets the status again.</summary>
    public const double HeatWaveSeconds = 60;
    /// <summary>An action reaches its targets over a few packets.</summary>
    public const double ActionSeconds = 3;
    /// <summary>The antlion's Landslip and Devour are 2s apart.</summary>
    public const double AntlionSeconds = 10;
}
