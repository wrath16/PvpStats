using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

namespace PvpStats.Helpers;

internal static class ShieldData {
    //status -> shield it restores when a stack is used. only Haima in PvP
    public static readonly IReadOnlyDictionary<uint, uint> RestoredBy = new Dictionary<uint, uint> {
        { 3111, 3110 }, //Haimatinon -> Haima
    };

    //action -> shield it removes. Tempera Grassa swaps out Tempera Coat, which shouldn't count as absorbed
    public static readonly IReadOnlyDictionary<uint, uint> ReplacedByAction = new Dictionary<uint, uint> {
        { 39212, 4114 }, //Tempera Grassa -> Tempera Coat
    };

    //order shields are consumed in, highest priority first. not the order they were applied in
    //worked out from ~4,100 logged cases of one shield breaking while another was up (94% match)
    //rarely seen shields are a guess. shields missing here aren't tracked
    private static readonly uint[] PriorityOrder = [
        4320, //Forte
        4115, //Tempera Grassa
        1308, //Blackest Night
        4097, //Armored Scales
        2861, //Crest of Time Borrowed
        4114, //Tempera Coat
        3109, //Eukrasian Diagnosis
        3110, //Haima
        3173, //Thunderclap
        3156, //Aether Mortar
        3097, //Seraphic Veil
        3164, //Honing Ovation
        3047, //Hypervelocity
        3048, //Jugular Rip
        4330, //Epicycle
        4481, //Stoneskin II
        3098, //Consolation
        3199, //Ogi Namikiri
        3234, //Enchanted Riposte
        3049, //Abdomen Tear
        3050, //Eye Gouge
        3751, //Needle Veil
        4294, //Fated Brand
        2011, //Shade Shift
        3200, //Kaeshi: Namikiri
        3181, //Sky Shatter
        3086, //Aquaveil
        3031, //Stem the Tide
        3235, //Enchanted Zwerchhau
        3026, //Holy Sheltron
        3221, //Burst
        3236, //Enchanted Redoublement
        3100, //Nocturnal Benefic
        3087, //Galvanize
        3224, //Radiant Aegis
        3186, //Huton
    ];

    public static readonly IReadOnlyDictionary<uint, int> Priority = PriorityOrder.Select((item, i) => (item, i))
         .ToFrozenDictionary(x => x.item, x => x.i);

    public static bool IsBarrier(uint statusId) => Priority.ContainsKey(statusId);
}
