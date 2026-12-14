using System;
using System.Collections.Generic;

namespace PvpStats.Helpers;

/// <summary>
/// Statuses that cut damage in PvP, and the sum that turns a hit into the
/// damage those statuses prevented. Reductions come from the action tooltips
/// and were checked against a few hundred logged matches: the same action's
/// damage with and without each status differs by exactly the tooltip value.
/// </summary>
public static class MitigationData {
    /// <param name="Reduction">Share of damage removed, per stack when <paramref name="PerStack"/>.</param>
    /// <param name="OnAttacker">The status sits on the attacker and lowers the damage they deal.</param>
    /// <param name="SourceOnly">Only applies to hits between the holder and whoever applied it.</param>
    public readonly record struct Entry(double Reduction, bool OnAttacker = false, bool SourceOnly = false, bool PerStack = false);

    public readonly record struct StatusOn(uint StatusId, uint Source, int Stacks);

    public readonly record struct Share(uint Source, uint StatusId, double Amount);

    public const uint Guard = 3054;
    /// <summary>Guard while Shield Smite or Chain Stratagem has halved it.</summary>
    public const uint GuardHalved = 3673;

    /// <summary>What Guard, in either form, prevented.</summary>
    public static double GuardShare(IReadOnlyDictionary<uint, double> statuses)
        => statuses.GetValueOrDefault(Guard) + statuses.GetValueOrDefault(GuardHalved);

    /// <summary>
    /// A hit this large on a guarding player ignored Guard (Enchanted Riposte,
    /// Seiton Tenchu and so on): at 99% off, nothing that respects Guard gets
    /// near it.
    /// </summary>
    public const uint GuardIgnoredAbove = 1200;

    /// <summary>
    /// Statuses that nullify hits outright instead of reducing them. Mesotes
    /// (Sage's limit break) does it for allies in the circle against enemies
    /// who are not under its Lype. Such a hit arrives marked as nullified with
    /// no damage, so what it would have done is taken from
    /// <see cref="TypicalDamageData"/>.
    /// </summary>
    public static readonly IReadOnlySet<uint> Nullifying = new HashSet<uint> {
        3119, //Mesotes
    };

    /// <summary>
    /// Whether a damage effect was nullified by an invulnerability: no damage,
    /// and the game's marker for it. A hit a barrier soaked whole, or one that
    /// Guard cut, also reads zero but is marked differently.
    /// </summary>
    public static bool IsNullified(byte param0, uint amount) => amount == 0 && (param0 & 0x0F) == 0x01;

    /// <summary>Whether a damage effect landed with nothing odd about it, for learning what an action usually does.</summary>
    public static bool IsPlainHit(byte param0, uint amount) => amount > 0 && (param0 & 0x0F) == 0;

    public static readonly IReadOnlyDictionary<uint, Entry> Statuses = new Dictionary<uint, Entry> {
        //damage taken down, on the player being hit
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
        //damage dealt down, on the attacker
        { 3106, new(0.10, OnAttacker: true, PerStack: true) }, //Celestial Tide, 3 stacks falling to 1
        { 3179, new(0.50, OnAttacker: true, SourceOnly: true) }, //Horrid Roar
        { 4333, new(0.33, OnAttacker: true) }, //Lethargy
        { 3256, new(0.10, OnAttacker: true) }, //Orogeny
        { 3232, new(0.50, OnAttacker: true) }, //Revelation
        { 3242, new(0.15, OnAttacker: true, SourceOnly: true) }, //Monomachy
    };

    /// <summary>
    /// Damage the statuses in play prevented, split between whoever applied
    /// them. Reductions multiply, so the hit would have been
    /// damage / product(1 - r) without them; the difference is shared out by
    /// each status's log weight, which keeps the split independent of order.
    /// </summary>
    /// <param name="damage">Damage that got through, barriers included.</param>
    /// <param name="onTarget">Statuses on the player hit.</param>
    /// <param name="onAttacker">Statuses on the attacker, or null when unknown.</param>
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
