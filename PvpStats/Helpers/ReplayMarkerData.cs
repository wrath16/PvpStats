using System.Collections.Generic;

namespace PvpStats.Helpers;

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
/// The arena events of Crystalline Conflict, for the replay. Nothing announces one, so each is
/// recognised by the NPCs and objects it puts on the field and what they cast.
/// </summary>
public static class ReplayMarkerData {
    //BNpcName ids
    public const uint BombCoreNameId = 11351;
    public const uint FeatherNameId = 11353;
    public const uint TrickFloorNameId = 12317;
    public const uint GeyserNameId = 12674;

    //actions
    public const uint Tsujigiri = 32365;
    public const uint Onmyojutsu = 32366;
    public const uint TatamiTwist = 32364;
    public const uint Devour = 35751;
    public const uint HundredThousandNeedles = 35752;
    public const uint TherapeuticNeedles = 35753;
    public const uint Landslip = 35754;
    public const uint SandpearlShroud = 35755;      //a geyser's healing circle

    //statuses
    public const uint HeatWave = 3754;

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
    public static bool Moves(ReplayMarkerKind kind) => kind is ReplayMarkerKind.Tornado or ReplayMarkerKind.Yojimbo or ReplayMarkerKind.Onmyoji
        or ReplayMarkerKind.Antlion or ReplayMarkerKind.Sabotender or ReplayMarkerKind.Acutender;

    /// <summary>
    /// A trick floor flips about 5s after someone steps on it, but the game tells the client
    /// nothing of the wait, only the flip. So only the flip is shown, for this long.
    /// </summary>
    public const float TrickFloorFlipSeconds = 1f;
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
    /// so they are only shown around their casts: up about 2s before, and gone about 4s after.
    /// </summary>
    public static bool IsSandpitCreature(ReplayMarkerKind kind) => kind is ReplayMarkerKind.Antlion or ReplayMarkerKind.Sabotender or ReplayMarkerKind.Acutender;
    public const float CreatureBeforeSeconds = 2f;
    public const float CreatureAfterSeconds = 4f;

    /// <summary>Everyone is launched this long after the feathers appear.</summary>
    public const float FeatherSeconds = 20f;
    /// <summary>A heat wave, and its geysers at the two sandpits, last this long.</summary>
    public const float HeatWaveLength = 40f;
    /// <summary>The geyser itself, in the middle of the sandpit, hits and knocks back this far out. Its healing circles are the same size.</summary>
    public const float GeyserRadius = 2f;
    /// <summary>A healing circle heals this long after its cast ends.</summary>
    public const float GeyserCircleDelay = 0.3f;
    /// <summary>The Red Sands sandpits, where the geysers and creatures come up.</summary>
    public static readonly (float X, float Z)[] Sandpits = [(52f, 8f), (-52f, -8f)];
}
