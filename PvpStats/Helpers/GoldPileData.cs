using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PvpStats.Helpers;

//the piles of gold on the Clockwork Castletown
public static class GoldPileData {
    //actor control 0x94 with this source names the player who took a pile, but not the pile (thanks to mrblip)
    public const uint PickupSource = 0x695;
    //pile pickup times are within 0.25s of the game's own
    private const float MaxDelay = 0.75f;
    private const float MaxDistance = 8f;

    //pickup index for each pile, or -1. nearest pairs first, since two piles can go at once
    public static int[] Assign(IReadOnlyList<(float Taken, Vector2 Position)> piles, IReadOnlyList<(float Time, Vector2 Position)> pickups) {
        var result = Enumerable.Repeat(-1, piles.Count).ToArray();
        HashSet<int> used = [];
        var pairs = Enumerable.Range(0, piles.Count)
            .SelectMany(x => Enumerable.Range(0, pickups.Count).Select(y => (Pile: x, Pickup: y, Distance: Vector2.Distance(piles[x].Position, pickups[y].Position))))
            .Where(x => x.Distance <= MaxDistance && MathF.Abs(piles[x.Pile].Taken - pickups[x.Pickup].Time) <= MaxDelay)
            .OrderBy(x => x.Distance);
        foreach(var (pile, pickup, _) in pairs) {
            if(result[pile] >= 0 || !used.Add(pickup)) continue;
            result[pile] = pickup;
        }
        return result;
    }
}
