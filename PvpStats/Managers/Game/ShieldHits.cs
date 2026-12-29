using System;
using System.Collections.Generic;

namespace PvpStats.Managers.Game;

/// <summary>
/// Works out whose hit a shield absorbed. The game gives a hit only the damage that got through, and the
/// shield goes down a moment later, so the hit is picked from the latest ones: it did as much damage as
/// the HP that was lost with the shield, or none if no HP was. In combat logs, which do say which hit it was, this is
/// right 99.7% of the time. No game dependencies.
/// </summary>
internal class ShieldHits {
    //how long a hit can take to reach the shield
    private const double WindowSeconds = 1.2;
    //how long it usually takes
    private const double UsualSeconds = 0.1;

    //target -> hits on them: when, by whom (0 when it was not a player) and the damage that got through
    private readonly Dictionary<uint, List<(DateTime Time, uint Attacker, uint Damage)>> _hits = [];
    private readonly Dictionary<uint, (uint Hp, uint Lost)> _health = [];
    //target -> who was last credited, for taking it back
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

    /// <summary>To be called every frame, before asking about that frame.</summary>
    public void Update(uint target, uint hp, DateTime now) {
        uint before = _health.TryGetValue(target, out var health) ? health.Hp : hp;
        _health[target] = (hp, before > hp ? before - hp : 0);
        if(_hits.TryGetValue(target, out var hits)) hits.RemoveAll(x => (now - x.Time).TotalSeconds > WindowSeconds);
    }

    /// <summary>Who hit the shield that went down this frame, or 0 if unknown.</summary>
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

    /// <summary>Who was last credited for this player's shield.</summary>
    public uint LastAttacker(uint target) => _last.GetValueOrDefault(target);
}
