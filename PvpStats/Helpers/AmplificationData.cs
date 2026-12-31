using System;
using System.Collections.Generic;

namespace PvpStats.Helpers;

//PvP damage buffs and debuffs. values are from the tooltips, checked against combat logs. they stack multiplicatively
public static class AmplificationData {
    //Bonus is per stack if PerStack. OnAttacker: buff on the attacker, otherwise debuff on the target
    public readonly record struct Entry(double Bonus, bool OnAttacker = false, bool PerStack = false);

    public static readonly IReadOnlyDictionary<uint, Entry> Statuses = new Dictionary<uint, Entry> {
        //debuffs on the target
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
        //buffs on the attacker
        { 3105, new(0.10, OnAttacker: true, PerStack: true) }, //Celestial River
        { 3145, new(0.10, OnAttacker: true) }, //Heroes' Fantasia, from Final Fantasia
        { 3139, new(0.05, OnAttacker: true) }, //Frontline March
        { 4119, new(0.10, OnAttacker: true) }, //Star Prism
        { 3093, new(0.10, OnAttacker: true) }, //Desperate Measures
        { 2282, new(0.08, OnAttacker: true) }, //Embolden
        { 2022, new(0.10, OnAttacker: true) }, //Saber Dance
    };

    //splits the extra damage of a hit between whoever applied each status. skips the attacker's own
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
