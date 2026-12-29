using PvpStats.Types.Match;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PvpStats.Helpers;

//medicine kit positions. the game only says who picked one up, so pickups are matched to the nearest kit
public static class MedicineKitData {
    //after the gates open
    public const float SpawnSeconds = 30f;
    public const float RespawnSeconds = 30f;
    //max distance to match a pickup to a kit. kits are at least 28y apart, and all but one of 574 logged pickups were within 17y
    public const float SnapDistance = 25f;

    //X and Z, from the logs of 661 matches (Dec 2026, kit base id 2012832). arenas missing here fall back to grouping pickups
    public static readonly Dictionary<CrystallineConflictMap, Vector2[]> Spots = new() {
        { CrystallineConflictMap.Palaistra, [new(-70f, -10f), new(-50f, 30f), new(-21.9f, 10f), new(21.9f, -10f), new(50f, -30f), new(70f, 10f)] }, //76 matches
        { CrystallineConflictMap.VolcanicHeart, [new(-60f, 10f), new(-30f, -20f), new(30f, -20f), new(60f, 10f)] }, //76 matches
        { CrystallineConflictMap.CloudNine, [new(-78.5f, 18f), new(-14f, 17f), new(14f, -17f), new(78.5f, -18f)] }, //124 matches
        { CrystallineConflictMap.ClockworkCastleTown, [new(-60f, -23f), new(-30f, 0f), new(30f, 0f), new(60f, 23f)] }, //117 matches
        { CrystallineConflictMap.RedSands, [new(-79f, -53.5f), new(0f, -50f), new(0f, 50f), new(79f, 53.5f)] }, //94 matches
        { CrystallineConflictMap.BaysideBattleground, [new(50f, 90f), new(70f, 70f), new(95f, 120f), new(105f, 80f), new(130f, 130f), new(150f, 110f)] }, //97 matches
        { CrystallineConflictMap.ArcheiaHarmonias, [new(40f, 147.5f), new(81f, 100f), new(119f, 100f), new(160f, 52.5f)] }, //77 matches
    };

    //kit index for each pickup, or -1. pickups must be sorted by time. picks the nearest kit that isn't on cooldown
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
            //1s of slack for latency
            int free = near.FindIndex(x => time - last[x] >= RespawnSeconds - 1f);
            result[i] = near[free >= 0 ? free : 0];
            last[result[i]] = time;
        }
        return result;
    }
}
