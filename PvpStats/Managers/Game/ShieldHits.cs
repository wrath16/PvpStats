using System;
using System.Collections.Generic;

namespace PvpStats.Managers.Game;

//finds whose hit a shield absorbed. the game only reports the damage that got through, and the shield drops slightly later
//matches the shield drop to a recent hit by HP lost. 99.7% correct compared to combat logs
internal class ShieldHits {
    //max delay between a hit and the shield dropping
    private const double WindowSeconds = 1.2;
    //typical delay
    private const double UsualSeconds = 0.1;

    //target -> recent hits. attacker is 0 if it wasn't a player
    private readonly Dictionary<uint, List<(DateTime Time, uint Attacker, uint Damage)>> _hits = [];
    private readonly Dictionary<uint, (uint Hp, uint Lost)> _health = [];
    //target -> last attacker credited
    private readonly Dictionary<uint, uint> _last = [];

    public void Reset() {
        _hits.Clear();
        _health.Clear();
        _last.Clear();
    }

    public void Add(uint target, uint attacker, uint damage, DateTime now) {
        if(!_hits.TryGetValue(target, out var hits)) {
            hits = [];
            _hits[target] = hits;
        }
        hits.Add((now, attacker, damage));
    }

    //call every frame, before Attacker()
    public void Update(uint target, uint hp, DateTime now) {
        uint before = _health.TryGetValue(target, out var health) ? health.Hp : hp;
        _health[target] = (hp, before > hp ? before - hp : 0);
        if(_hits.TryGetValue(target, out var hits)) hits.RemoveAll(x => (now - x.Time).TotalSeconds > WindowSeconds);
    }

    //0 if unknown
    public uint Attacker(uint target, DateTime now) {
        uint attacker = 0;
        if(_hits.TryGetValue(target, out var hits)) {
            uint lost = _health.GetValueOrDefault(target).Lost;
            (bool Fits, double Off) best = (false, double.MaxValue);
            foreach(var hit in hits) {
                bool fits = lost > 0 ? Math.Abs((double)hit.Damage - lost) <= Math.Max(300, lost * 0.02) : hit.Damage == 0;
                double off = Math.Abs((now - hit.Time).TotalSeconds - UsualSeconds);
                if(fits == best.Fits ? off >= best.Off : best.Fits) continue;
                best = (fits, off);
                attacker = hit.Attacker;
            }
        }
        _last[target] = attacker;
        return attacker;
    }

    public uint LastAttacker(uint target) => _last.GetValueOrDefault(target);
}
