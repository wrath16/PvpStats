using System;
using System.Collections.Generic;

namespace PvpStats.Helpers;

/// <summary>
/// Statuses that raise damage in PvP, and the sum that turns a hit into the
/// extra damage each one added. The bonuses come from the action tooltips
/// and were checked against a few hundred logged matches: the same action's
/// damage with and without each status differs by exactly the tooltip value,
/// and several at once multiply.
/// </summary>
public static class AmplificationData {
    /// <param name="Bonus">Extra damage as a share, per stack when <paramref name="PerStack"/>.</param>
    /// <param name="OnAttacker">A buff on the attacker; otherwise a debuff on the player being hit.</param>
    public readonly record struct Entry(double Bonus, bool OnAttacker = false, bool PerStack = false);

    public static readonly IReadOnlyDictionary<uint, Entry> Statuses = new Dictionary<uint, Entry> {
        //damage taken up, on the player being hit
        { 3053, new(0.05, PerStack: true) }, //Relentless Shrapnel
        { 3154, new(0.20) }, //Chain Saw
        { 3085, new(0.20) }, //Miracle of Nature
        { 4283, new(0.10) }, //Shield Smite
        { 3029, new(0.10) }, //Onslaught
        { 1406, new(0.10) }, //Chain Stratagem
        { 1451, new(0.10) }, //Lord of Crowns
        { 3113, new(0.10) }, //Toxikon
        { 4303, new(0.10) }, //Dokumori
        { 4111, new(0.10) }, //Clawed Muse
        //damage dealt up, on the attacker
        { 3105, new(0.10, OnAttacker: true, PerStack: true) }, //Celestial River
        { 3145, new(0.10, OnAttacker: true) }, //Heroes' Fantasia, from Final Fantasia
        { 3139, new(0.05, OnAttacker: true) }, //Frontline March
        { 4119, new(0.10, OnAttacker: true) }, //Star Prism
        { 3093, new(0.10, OnAttacker: true) }, //Desperate Measures
        { 2282, new(0.08, OnAttacker: true) }, //Embolden
        { 2022, new(0.10, OnAttacker: true) }, //Saber Dance
    };

    /// <summary>
    /// The part of a hit that the amplifications in play added, split between
    /// whoever applied each one. What the attacker's own amplifications added
    /// is theirs already and is left out.
    /// </summary>
    public static void Split(double damage, uint attacker, IEnumerable<MitigationData.StatusOn> onTarget, IEnumerable<MitigationData.StatusOn>? onAttacker, List<MitigationData.Share> results) {
        results.Clear();
        if(damage <= 0) return;
        double totalWeight = 0;
        void Consider(MitigationData.StatusOn status, bool attackerSide) {
            if(!Statuses.TryGetValue(status.StatusId, out var entry) || entry.OnAttacker != attackerSide) return;
            double bonus = entry.PerStack ? entry.Bonus * Math.Max(1, status.Stacks) : entry.Bonus;
            if(bonus <= 0) return;
            double weight = Math.Log(1 + bonus);
            totalWeight += weight;
            results.Add(new(status.Source, status.StatusId, weight));
        }
        foreach(var status in onTarget) Consider(status, false);
        if(onAttacker != null) {
            foreach(var status in onAttacker) Consider(status, true);
        }
        if(results.Count == 0) return;
        //exp(-totalWeight) = 1 / product(1 + bonus)
        double added = damage * (1 - Math.Exp(-totalWeight));
        for(int i = results.Count - 1; i >= 0; i--) {
            if(results[i].Source == attacker || results[i].Source == 0) {
                results.RemoveAt(i);
            } else {
                results[i] = results[i] with { Amount = added * results[i].Amount / totalWeight };
            }
        }
    }
}
