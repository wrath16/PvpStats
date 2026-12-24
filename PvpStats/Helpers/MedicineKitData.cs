using PvpStats.Types.Match;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PvpStats.Helpers;

/// <summary>
/// Where the medicine kits are on each arena. They never move, but the game
/// only reports who picked one up, so a pickup is matched to the kit nearest
/// the player.
/// </summary>
public static class MedicineKitData {
    /// <summary>The first ones appear this long after the gates open.</summary>
    public const float SpawnSeconds = 30f;
    /// <summary>One comes back this long after it is picked up.</summary>
    public const float RespawnSeconds = 30f;
    /// <summary>
    /// A pickup further than this from every kit is not matched to any. Kits
    /// are at least 28 yalms apart, and of 574 recorded pickups 95% were
    /// within 8 yalms of one and all but one within 17.
    /// </summary>
    public const float SnapDistance = 25f;

    /// <summary>
    /// World X and Z of every kit. An arena left out falls back to grouping the pickups.
    /// Read from combat logs of 661 matches in December 2026: each is where the kit
    /// object (base id 2012832) appeared, the same place every time. All of them first
    /// appear 30.0s after the gates open.
    /// </summary>
    public static readonly Dictionary<CrystallineConflictMap, Vector2[]> Spots = new() {
        { CrystallineConflictMap.Palaistra, [new(-70f, -10f), new(-50f, 30f), new(-21.9f, 10f), new(21.9f, -10f), new(50f, -30f), new(70f, 10f)] }, //76 matches
        { CrystallineConflictMap.VolcanicHeart, [new(-60f, 10f), new(-30f, -20f), new(30f, -20f), new(60f, 10f)] }, //76 matches
        { CrystallineConflictMap.CloudNine, [new(-78.5f, 18f), new(-14f, 17f), new(14f, -17f), new(78.5f, -18f)] }, //124 matches
        { CrystallineConflictMap.ClockworkCastleTown, [new(-60f, -23f), new(-30f, 0f), new(30f, 0f), new(60f, 23f)] }, //117 matches
        { CrystallineConflictMap.RedSands, [new(-79f, -53.5f), new(0f, -50f), new(0f, 50f), new(79f, 53.5f)] }, //94 matches
        { CrystallineConflictMap.BaysideBattleground, [new(50f, 90f), new(70f, 70f), new(95f, 120f), new(105f, 80f), new(130f, 130f), new(150f, 110f)] }, //97 matches
        { CrystallineConflictMap.ArcheiaHarmonias, [new(40f, 147.5f), new(81f, 100f), new(119f, 100f), new(160f, 52.5f)] }, //77 matches
    };

    /// <summary>
    /// Index into <paramref name="spots"/> for each pickup, or -1. Pickups must
    /// be in time order. The nearest kit wins, unless it is still coming back
    /// and another one in reach is not.
    /// </summary>
    public static int[] Assign(IReadOnlyList<Vector2> spots, IReadOnlyList<(float Time, Vector2 Position)> pickups) {
        var last = Enumerable.Repeat(float.NegativeInfinity, spots.Count).ToArray();
        var result = new int[pickups.Count];
        for(int i = 0; i < pickups.Count; i++) {
            var (time, position) = pickups[i];
            var near = Enumerable.Range(0, spots.Count)
                .Where(x => Vector2.Distance(spots[x], position) <= SnapDistance)
                .OrderBy(x => Vector2.Distance(spots[x], position))
                .ToList();
            result[i] = -1;
            if(near.Count == 0) continue;
            //a second of slack for the time the pickup took to reach us
            int free = near.FindIndex(x => time - last[x] >= RespawnSeconds - 1f);
            result[i] = near[free >= 0 ? free : 0];
            last[result[i]] = time;
        }
        return result;
    }
}
