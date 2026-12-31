using System.Collections.Generic;

namespace PvpStats.Helpers;

public enum ArenaEventKind {
    //Volcanic Heart: first bomb core of an eruption spawns
    Eruption = 0,
    //orb picked up. Value is Hardcore stacks
    BombCore = 1,
    //Cloud Nine: black chocobo feathers spawn, 20s before the launch
    Feathers = 2,
    //launch. Players are those who caught a feather
    Turbulence = 3,
    //Clockwork Castletown: Kageyama and the two automata
    PneumaticParade = 4,
    //Clockwork Yojimbo's slash. Players are those hit
    Tsujigiri = 5,
    //Clockwork Onmyoji's gaze. Players are those shrunk
    Onmyojutsu = 6,
    //Red Sands: 40s DoT on everyone, geysers heal at the sandpits
    HeatWave = 7,
    //sandpit creatures. Players are those hit, Value is damage per player (Sabotender only)
    Antlion = 8,
    Sabotender = 9,
    Acutender = 10,
    //Clockwork Castletown: trick floor flipped. Players are those thrown
    TatamiTwist = 11,
}

//things drawn on the replay map during arena events
public enum ReplayMarkerKind {
    Bomb = 0,
    //left behind by bombs, gives Hardcore and limit gauge
    BombOrb = 1,
    Feather = 2,
    Tornado = 3,
    //green orbs after a turbulence, gives Swift Sprint
    SwiftOrb = 4,
    Yojimbo = 5,
    Onmyoji = 6,
    //dropped by Kageyama, gives limit gauge
    Gold = 7,
    Antlion = 8,
    Sabotender = 9,
    Acutender = 10,
    //cast by one of the NPCs above. Id is the action
    Cast = 11,
    //square mat that flips a few seconds after being stepped on
    TrickFloor = 12,
    //trick floor flipping at Start
    Flip = 13,
    //heat wave healing circle. appears at Start, heals at End
    GeyserCircle = 14,
    //ground circle from PersistentAreaEffectData. Id is the action
    //not just limit breaks, but renaming it would break saved matches
    LimitCircle = 15,
}

//the client gets no event for these, so they're detected by NPC, action or status
//ids and timings are from the logs of 173 matches (Dec 2026)
public static class ArenaEventData {
    //BNpcName ids
    public const uint BombCoreNameId = 11351;
    public const uint FeatherNameId = 11353;
    public const uint TrickFloorNameId = 12317;
    public const uint GeyserNameId = 12674;

    //actions
    public const uint TurbulenceFeather = 28727;    //launched with a feather: Blackfeather Boost, no fall damage
    public const uint TurbulenceLaunch = 28728;     //launched without a feather
    public const uint Tsujigiri = 32365;
    public const uint Onmyojutsu = 32366;
    public const uint WellPaid = 32367;
    public const uint TatamiTwist = 32364;
    public const uint Devour = 35751;
    public const uint HundredThousandNeedles = 35752;
    public const uint TherapeuticNeedles = 35753;
    public const uint Landslip = 35754;
    public const uint SandpearlShroud = 35755;      //geyser healing circle

    public static readonly HashSet<uint> Actions = [
        TurbulenceFeather, TurbulenceLaunch, Tsujigiri, Onmyojutsu, WellPaid, TatamiTwist, Devour, HundredThousandNeedles, TherapeuticNeedles, Landslip,
    ];

    //BNpcName id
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

    //event object base id
    public static readonly Dictionary<uint, ReplayMarkerKind> MarkerObjects = new() {
        { 0x1EB6A2, ReplayMarkerKind.BombOrb },
        { 0x1EBCCA, ReplayMarkerKind.SwiftOrb },
        { 0x1EB863, ReplayMarkerKind.Gold },
    };

    //markers that need their path saved
    public static bool Moves(ReplayMarkerKind kind) => kind is ReplayMarkerKind.Feather or ReplayMarkerKind.Tornado or ReplayMarkerKind.Yojimbo or ReplayMarkerKind.Onmyoji
        or ReplayMarkerKind.Antlion or ReplayMarkerKind.Sabotender or ReplayMarkerKind.Acutender;

    //flips about 5s after being stepped on, but the client only gets the flip itself. this is how long the flip is shown
    public const float TrickFloorFlipSeconds = 1f;
    //turns purple this long before it flips
    public const float TrickFloorPurpleSeconds = 3f;
    //half the width of a square mat
    public const float TrickFloorHalfSize = 5f;

    //spawn to explosion
    public const float BombFuseSeconds = 8.8f;
    //spawn to landing
    public const float BombImpactSeconds = 3.7f;
    public const float BombImpactRadius = 5f;
    //explosion is a cross (N-S and E-W) through the bomb that ignores walls. width estimated from who got hit
    public const float BombLineHalfWidth = 5f;
    //cast time of both hits
    public const float BombTelegraphSeconds = 3f;

    //casts drawn on the replay. the gaze covers too much of the map to be worth drawing
    public static readonly Dictionary<uint, (ReplayMarkerKind Caster, string Name, float Radius)> Casts = new() {
        { Tsujigiri, (ReplayMarkerKind.Yojimbo, "Tsujigiri", 15f) },
        { Onmyojutsu, (ReplayMarkerKind.Onmyoji, "Onmyojutsu", 0) },
        { HundredThousandNeedles, (ReplayMarkerKind.Sabotender, "100,000 Needles", 22f) },
        { TherapeuticNeedles, (ReplayMarkerKind.Acutender, "Therapeutic Needles", 22f) },
        { Landslip, (ReplayMarkerKind.Antlion, "Landslip", 22f) },
        { Devour, (ReplayMarkerKind.Antlion, "Devour", 6f) },
    };

    //these NPCs are always in the object table, so only show them during their casts
    public static bool IsSandpitCreature(ReplayMarkerKind kind) => kind is ReplayMarkerKind.Antlion or ReplayMarkerKind.Sabotender or ReplayMarkerKind.Acutender;
    //both casts start at once
    public const float DevourAfterLandslipSeconds = 2f;

    //feathers spawning to launch
    public const float FeatherSeconds = 20f;
    //tornadoes despawn this long after the launch
    public const float TornadoSeconds = 36f;
    //caught feathers despawn after 23s, the rest after 25s
    public const float FeatherCaughtSeconds = 24f;
    //orbs and gold stay in the object table this long after pickup
    public const float TakenSeconds = 3.1f;
    public static bool IsTaken(ReplayMarkerKind kind) => kind is ReplayMarkerKind.BombOrb or ReplayMarkerKind.SwiftOrb or ReplayMarkerKind.Gold;
    public const float HeatWaveLength = 40f;
    //same radius for the geyser and its healing circles
    public const float GeyserRadius = 2f;
    //end of cast to heal
    public const float GeyserCircleDelay = 0.3f;
    //Red Sands
    public static readonly (float X, float Z)[] Sandpits = [(52f, 8f), (-52f, -8f)];

    //statuses
    public const uint Hardcore = 2994;
    public const uint Mini = 3518;
    //also ends on death. Purify doesn't remove it
    public const float MiniSeconds = 15f;
    public const uint HeatWave = 3754;
    public const uint BlackfeatherBoost = 2995;

    //bombs or feathers seen within this time are the same event
    public const double WaveSeconds = 100;
    //parade lasts 55s, the next one is at least 100s after the first
    public const double ParadeSeconds = 90;
    //lasts 40s. respawning players get the status again
    public const double HeatWaveSeconds = 60;
    //one action can arrive in several packets
    public const double ActionSeconds = 3;
    //Landslip and Devour are 2s apart
    public const double AntlionSeconds = 10;
}
