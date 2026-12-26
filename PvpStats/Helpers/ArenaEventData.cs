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

    public static readonly HashSet<uint> Actions = [
        TurbulenceFeather, TurbulenceLaunch, Tsujigiri, Onmyojutsu, WellPaid, TatamiTwist, Devour, HundredThousandNeedles, TherapeuticNeedles, Landslip,
    ];

    //statuses
    public const uint Hardcore = 2994;
    public const uint Mini = 3518;
    public const uint HeatWave = 3754;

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
