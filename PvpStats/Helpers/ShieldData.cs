using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PvpStats.Helpers;

/// <summary>What the shield tracker needs to know about barrier statuses.</summary>
internal static partial class ShieldData {
    /// <summary>Spawn-room invulnerability; everyone has it until the gates open.</summary>
    public const uint Invincibility = 895;

    /// <summary>
    /// Companion status -> the barrier it puts back up each time one of its
    /// stacks is spent. Sage's Haima (PvP) is the only one in PvP.
    /// </summary>
    public static readonly IReadOnlyDictionary<uint, uint> RestoredBy = new Dictionary<uint, uint> {
        { 3111, 3110 }, //Haimatinon -> Haima
    };

    /// <summary>
    /// Action -> the barrier its user gives up by using it. Tempera Grassa
    /// takes Tempera Coat off the Pictomancer and shares a smaller barrier
    /// with the party instead; the rest of the Coat is not absorbed damage.
    /// </summary>
    public static readonly IReadOnlyDictionary<uint, uint> ReplacedByAction = new Dictionary<uint, uint> {
        { 39212, 4114 }, //Tempera Grassa -> Tempera Coat
    };

    //Which barrier a hit eats first when a player has several, highest priority
    //first. They are not used in the order they were applied: like PvE, each
    //has a fixed place in the queue. This order was measured from combat logs,
    //not read from game data: in about 4,100 cases where one barrier broke
    //while another was still up, the one that broke was the older of the two
    //only 53% of the time, while this single order explains 94% of them.
    //Barriers seen only a handful of times are placed roughly; any that are
    //not listed are used after these, oldest first.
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

    public static readonly IReadOnlyDictionary<uint, int> Priority = BuildPriority();

    private static Dictionary<uint, int> BuildPriority() {
        Dictionary<uint, int> priority = [];
        for(int i = 0; i < PriorityOrder.Length; i++) {
            priority[PriorityOrder[i]] = i;
        }
        return priority;
    }

    //"A magicked barrier is nullifying damage.", "Lithified flesh is absorbing damage.", ...
    [GeneratedRegex(@"nullif\w* (?:all |most |some )?damage(?! taken for)|barrier is|absorb\w* (?:all |most |some )?damage|barrier that|creating a barrier|barrier which", RegexOptions.IgnoreCase)]
    private static partial Regex BarrierDescription();

    /// <summary>Every status the game describes as a damage-absorbing barrier.</summary>
    public static HashSet<uint> FindBarrierStatuses(IDataManager dataManager) {
        HashSet<uint> barriers = [];
        foreach(var status in dataManager.GetExcelSheet<Status>()) {
            if(status.RowId == 0 || status.Name.IsEmpty) continue;
            if(RestoredBy.ContainsKey(status.RowId)) continue;
            if(BarrierDescription().IsMatch(status.Description.ExtractText())) {
                barriers.Add(status.RowId);
            }
        }
        return barriers;
    }
}
