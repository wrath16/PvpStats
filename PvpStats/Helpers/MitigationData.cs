using System;
using System.Collections.Generic;

namespace PvpStats.Helpers;

//PvP damage reductions. values are from the tooltips, checked against combat logs
public static class MitigationData {
    //Reduction is per stack if PerStack. OnAttacker: debuff on the attacker
    //SourceOnly: only between the holder and whoever applied it
    public readonly record struct Entry(double Reduction, bool OnAttacker = false, bool SourceOnly = false, bool PerStack = false);

    public readonly record struct StatusOn(uint StatusId, uint Source, int Stacks);

    public readonly record struct Share(uint Source, uint StatusId, double Amount);

    public const uint Guard = 3054;
    //after Shield Smite or Chain Stratagem
    public const uint GuardHalved = 3673;

    //damage prevented by Guard, normal or halved
    public static double GuardShare(IReadOnlyDictionary<uint, double> statuses)
        => statuses.GetValueOrDefault(Guard) + statuses.GetValueOrDefault(GuardHalved);

    //anything above this on a guarding player ignored Guard (Enchanted Riposte, Seiton Tenchu etc.)
    public const uint GuardIgnoredAbove = 1200;

    //invulnerabilities. the game reports 0 damage for these, so TypicalDamageData is used instead
    //Mesotes only works against enemies without Lype
    public static readonly IReadOnlySet<uint> Nullifying = new HashSet<uint> {
        3119, //Mesotes
    };

    //0 damage and flagged as invulnerable. fully absorbed or guarded hits are also 0 but have a different flag
    public static bool IsNullified(byte param0, uint amount) => amount == 0 && (param0 & 0x0F) == 0x01;

    //normal hit, usable for typical damage
    public static bool IsPlainHit(byte param0, uint amount) => amount > 0 && (param0 & 0x0F) == 0;

    public static readonly IReadOnlyDictionary<uint, Entry> Statuses = new Dictionary<uint, Entry> {
        //reductions on the target
        { Guard, new(0.99) },
        { GuardHalved, new(0.50) },
        { 2282, new(0.08) }, //Embolden
        { 1452, new(0.10) }, //Lady of Crowns
        { 4320, new(0.50) }, //Forte
        { 1415, new(0.10) }, //Protect
        { 3088, new(0.10) }, //Catalyze
        { 5531, new(0.15) }, //Mountain Buster
        { 3224, new(0.25) }, //Radiant Aegis
        { 3037, new(0.20) }, //Salted Earth
        { 2052, new(0.20) }, //Fan Dance
        { 1240, new(0.33) }, //Chiten
        { 4117, new(0.25) }, //Chocobastion
        { 4295, new(0.10) }, //Heart of Corundum
        { 2178, new(0.25) }, //Warden's Grace
        { 4096, new(0.50) }, //Hardened Scales
        { 4316, new(0.20) }, //Wreath of Ice
        { 3188, new(0.15) }, //Shield Oath
        { 4304, new(0.15) }, //Doton
        { 3210, new(0.33) }, //Phalanx
        { 3162, new(0.25) }, //Honing Dance
        { 3052, new(0.25) }, //Relentless Rush
        //debuffs on the attacker
        { 3106, new(0.10, OnAttacker: true, PerStack: true) }, //Celestial Tide, 3 stacks falling to 1
        { 3179, new(0.50, OnAttacker: true, SourceOnly: true) }, //Horrid Roar
        { 4333, new(0.33, OnAttacker: true) }, //Lethargy
        { 3256, new(0.10, OnAttacker: true) }, //Orogeny
        { 3232, new(0.50, OnAttacker: true) }, //Revelation
        { 3242, new(0.15, OnAttacker: true, SourceOnly: true) }, //Monomachy
    };

    //splits the prevented damage between whoever applied each status
    //unmitigated damage is damage / product(1 - r), shared by log weight so order doesn't matter
    //damage includes shields. onAttacker is null if unknown
    public static void Split(double damage, uint attacker, uint target, IEnumerable<StatusOn> onTarget, IEnumerable<StatusOn>? onAttacker, List<Share> results) {
        results.Clear();
        if(damage <= 0) return;
        double totalWeight = 0;
        void Consider(StatusOn status, bool attackerSide, uint other) {
            if(!Statuses.TryGetValue(status.StatusId, out var entry) || entry.OnAttacker != attackerSide) return;
            if(entry.SourceOnly && status.Source != other) return;
            if(status.StatusId == Guard && damage > GuardIgnoredAbove) return;
            double reduction = entry.PerStack ? entry.Reduction * Math.Max(1, status.Stacks) : entry.Reduction;
            reduction = Math.Clamp(reduction, 0, 0.99);
            if(reduction <= 0) return;
            double weight = -Math.Log(1 - reduction);
            totalWeight += weight;
            results.Add(new(status.Source, status.StatusId, weight));
        }
        foreach(var status in onTarget) Consider(status, false, attacker);
        if(onAttacker != null) {
            foreach(var status in onAttacker) Consider(status, true, target);
        }
        if(results.Count == 0) return;
        //exp(totalWeight) = 1 / product(1 - r)
        double prevented = damage * (Math.Exp(totalWeight) - 1);
        for(int i = 0; i < results.Count; i++) {
            results[i] = results[i] with { Amount = prevented * results[i].Amount / totalWeight };
        }
    }
}
