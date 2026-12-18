using System;
using System.Collections.Generic;
using System.Linq;

namespace PvpStats.Helpers;

/// <summary>
/// Follows every player's barriers from one frame to the next and reports
/// who gave how much and how much of it absorbed damage.
///
/// The game keeps a single shield gauge per character, as a whole percentage
/// of max HP, plus the barrier statuses themselves with their caster and time
/// remaining. A rise in the gauge is credited to the barrier status that just
/// went up. A fall is damage absorbed, unless the barrier simply timed out.
/// When several barriers are up they are not used in the order they were
/// applied but in a fixed priority, as in PvE.
///
/// This class has no game dependencies so it can be exercised offline.
/// </summary>
internal class ShieldTracker {
    public readonly record struct StatusState(uint Id, uint SourceId, float Remaining, ushort Stacks);

    /// <summary>A barrier status went up (or was put back up) on someone.</summary>
    public Action<uint, uint>? OnApplied;                 //giver, status
    /// <summary>Barrier given, in HP.</summary>
    public Action<uint, uint, double>? OnGiven;           //giver, status, amount
    /// <summary>Damage absorbed, in HP. Giver and status are 0 if unknown.</summary>
    public Action<uint, uint, uint, double>? OnAbsorbed;  //target, giver, status, amount

    //a status that vanishes with more than this left did not time out
    private const float ExpiryWindow = 0.75f;
    //how long a rise waits for its status and vice versa
    private const double LinkWindow = 0.5;
    private const double Epsilon = 0.01;
    //the gauge is in whole percent, so rises smaller than this are rounding
    private const double Sliver = 1.0;
    //how far apart a barrier being swapped out and its status going away can be seen
    private const double ReplaceWindow = 1.0;

    private class Pool {
        public uint StatusId;
        public uint Giver;
        //shield left, in percent of the owner's max HP
        public double Pct;
        //its size when last full, for barriers that restore themselves
        public double Size;
        public long Order;
        public bool Broken;
        public bool Expired;
        //seconds since its status went away
        public double Gone = -1;
        //seconds since it appeared with no status to explain it
        public double Unexplained = -1;
    }

    private class Actor {
        public List<Pool> Pools = [];
        public Dictionary<(uint Id, uint Source), StatusState> Statuses = [];
        public List<(uint Id, uint Source, double Age)> Gains = [];
        //barriers their owner just swapped for another: status -> seconds since
        public Dictionary<uint, double> Replaced = [];
        //what was counted as absorbed from barriers that broke, in case one turns out to have been swapped
        public List<(uint StatusId, uint Giver, double Amount, double Age)> Breaks = [];
    }

    private readonly Func<uint, bool> _isBarrier;
    private readonly IReadOnlyDictionary<uint, int> _priority;
    //companion status -> the barrier it restores each time a stack is spent
    private readonly IReadOnlyDictionary<uint, uint> _restoredBy;
    private readonly Dictionary<uint, Actor> _actors = [];
    private long _order;

    public ShieldTracker(Func<uint, bool> isBarrier, IReadOnlyDictionary<uint, int> priority, IReadOnlyDictionary<uint, uint> restoredBy) {
        _isBarrier = isBarrier;
        _priority = priority;
        _restoredBy = restoredBy;
    }

    public void Reset() {
        _actors.Clear();
        _order = 0;
    }

    /// <summary>
    /// The character swapped this barrier for another one
    /// What was left of it was given up, not absorbed.
    /// As of DawnTrail, only Tempera Coat recast as Tempera Grassa will be categorize as replaced.
    /// </summary>
    public void Replaced(uint entityId, uint statusId) {
        if(!_actors.TryGetValue(entityId, out var actor)) return;
        actor.Replaced[statusId] = 0;
        //its status may already have been seen going away and taken for a break
        foreach(var pool in actor.Pools.Where(x => x.StatusId == statusId && x.Broken)) {
            pool.Broken = false;
            pool.Expired = true;
        }
        //Removing the swapped shield remaining potency from Absorbed
        //Also removing it from the Breaks dict
        for(int i = actor.Breaks.Count - 1; i >= 0; i--) {
            var broke = actor.Breaks[i];
            if(broke.StatusId != statusId) continue;
            OnAbsorbed?.Invoke(entityId, broke.Giver, broke.StatusId, -broke.Amount);
            actor.Breaks.RemoveAt(i);
        }
    }

    /// <param name="shieldPercentage">The game's shield gauge, 0-100.</param>
    /// <param name="statuses">Every status on the character, sources already resolved to players.</param>
    /// <param name="deltaSeconds">Time since the last call for this character.</param>
    /// <param name="count">False to follow the barriers without reporting (before the gates open).</param>
    public void Update(uint entityId, uint maxHp, uint hp, byte shieldPercentage, IReadOnlyList<StatusState> statuses, double deltaSeconds, bool count) {
        if(!_actors.TryGetValue(entityId, out var actor)) {
            actor = new();
            _actors[entityId] = actor;
        }
        double Hp(double pct) => pct * maxHp / 100d;
        void Given(Pool pool, double pct) {
            if(count && pool.Giver != 0) OnGiven?.Invoke(pool.Giver, pool.StatusId, Hp(pct));
        }
        void Absorbed(Pool? pool, double pct) {
            if(count) OnAbsorbed?.Invoke(entityId, pool?.Giver ?? 0, pool?.StatusId ?? 0, Hp(pct));
        }

        var current = new Dictionary<(uint Id, uint Source), StatusState>();
        foreach(var status in statuses) {
            current[(status.Id, status.SourceId)] = status;
        }

        //age what is waiting
        for(int i = actor.Gains.Count - 1; i >= 0; i--) {
            var gain = actor.Gains[i];
            gain.Age += deltaSeconds;
            if(gain.Age > LinkWindow) actor.Gains.RemoveAt(i);
            else actor.Gains[i] = gain;
        }
        foreach(var statusId in actor.Replaced.Keys.ToList()) {
            double age = actor.Replaced[statusId] + deltaSeconds;
            if(age > ReplaceWindow) actor.Replaced.Remove(statusId);
            else actor.Replaced[statusId] = age;
        }
        for(int i = actor.Breaks.Count - 1; i >= 0; i--) {
            var broke = actor.Breaks[i];
            broke.Age += deltaSeconds;
            if(broke.Age > ReplaceWindow) actor.Breaks.RemoveAt(i);
            else actor.Breaks[i] = broke;
        }
        foreach(var pool in actor.Pools) {
            if(pool.Gone >= 0) pool.Gone += deltaSeconds;
            if(pool.Unexplained >= 0) pool.Unexplained += deltaSeconds;
        }

        //barriers that went up or were refreshed
        foreach(var (key, status) in current) {
            if(!_isBarrier(status.Id)) continue;
            bool isNew = !actor.Statuses.TryGetValue(key, out var previous);
            if(!isNew && status.Remaining <= previous.Remaining + 1f) continue;
            var existing = actor.Pools.FirstOrDefault(x => x.StatusId == key.Id && x.Giver == key.Source);
            if(existing != null) {
                existing.Broken = false;
                existing.Expired = false;
                existing.Gone = -1;
            }
            //a barrier that restores itself is handled below, off its companion's stacks
            if(!isNew && _restoredBy.Values.Contains(status.Id)) continue;
            if(count && key.Source != 0) OnApplied?.Invoke(key.Source, key.Id);
            //a rise that showed up just before its status
            var waiting = actor.Pools.FirstOrDefault(x => x.Unexplained >= 0 && x.Unexplained <= LinkWindow);
            if(waiting != null) {
                //a sliver is only the gauge's rounding; the barrier itself is still to come
                if(waiting.Pct < Sliver) actor.Gains.Add((key.Id, key.Source, 0));
                waiting.Unexplained = -1;
                if(existing != null) {
                    existing.Pct += waiting.Pct;
                    existing.Size = Math.Max(existing.Size, existing.Pct);
                    actor.Pools.Remove(waiting);
                    Given(existing, waiting.Pct);
                } else {
                    waiting.StatusId = key.Id;
                    waiting.Giver = key.Source;
                    waiting.Size = waiting.Pct;
                    Given(waiting, waiting.Pct);
                }
            } else {
                actor.Gains.Add((key.Id, key.Source, 0));
            }
        }

        //barriers that were broken and put themselves back up: each stack the
        //companion status lost is one full barrier absorbed and one more given
        foreach(var (companionId, barrierId) in _restoredBy) {
            foreach(var (key, previous) in actor.Statuses) {
                if(key.Id != companionId) continue;
                int stacksNow;
                if(current.TryGetValue(key, out var now)) {
                    stacksNow = now.Stacks;
                } else if(hp > 0 && previous.Remaining > ExpiryWindow) {
                    stacksNow = 0;
                } else {
                    continue;
                }
                int spent = previous.Stacks - stacksNow;
                if(spent <= 0 || !current.ContainsKey((barrierId, key.Source))) continue;
                var pool = actor.Pools.FirstOrDefault(x => x.StatusId == barrierId && x.Giver == key.Source);
                if(pool == null || pool.Size <= Epsilon) continue;
                for(int i = 0; i < spent; i++) {
                    Absorbed(pool, pool.Pct);
                    pool.Pct = pool.Size;
                    Given(pool, pool.Size);
                    if(count && pool.Giver != 0) OnApplied?.Invoke(pool.Giver, pool.StatusId);
                }
            }
        }

        //barriers whose status went away
        foreach(var (key, previous) in actor.Statuses) {
            if(!_isBarrier(key.Id) || current.ContainsKey(key)) continue;
            var pool = actor.Pools.FirstOrDefault(x => x.StatusId == key.Id && x.Giver == key.Source);
            if(pool == null) continue;
            pool.Gone = 0;
            if(hp > 0 && previous.Remaining > ExpiryWindow && !actor.Replaced.ContainsKey(key.Id)) pool.Broken = true;
            else pool.Expired = true;
        }
        actor.Statuses = current;

        //the gauge is truncated, so a non-zero reading is on average half a percent short
        double level = shieldPercentage > 0 ? shieldPercentage + 0.5 : 0;
        double difference = level - actor.Pools.Sum(x => x.Pct);

        if(difference > Epsilon) {
            if(actor.Gains.Count > 0) {
                var gain = actor.Gains[^1];
                actor.Gains.RemoveAt(actor.Gains.Count - 1);
                var pool = actor.Pools.FirstOrDefault(x => x.StatusId == gain.Id && x.Giver == gain.Source);
                if(pool == null) {
                    pool = new() { StatusId = gain.Id, Giver = gain.Source, Order = _order++ };
                    actor.Pools.Add(pool);
                }
                pool.Pct += difference;
                pool.Size = Math.Max(pool.Size, pool.Pct);
                Given(pool, difference);
            } else {
                var waiting = actor.Pools.FirstOrDefault(x => x.Unexplained >= 0);
                if(waiting == null) {
                    waiting = new() { Order = _order++, Unexplained = 0 };
                    actor.Pools.Add(waiting);
                }
                waiting.Pct += difference;
            }
        } else if(difference < -Epsilon) {
            double lost = -difference;
            if(hp == 0) {
                //died with it up
                actor.Pools.Clear();
                lost = 0;
            }
            //what timed out was not absorbed
            foreach(var pool in actor.Pools.Where(x => x.Expired)) {
                double use = Math.Min(pool.Pct, lost);
                pool.Pct -= use;
                lost -= use;
            }
            //the rest was: the barrier that just broke first, then by priority
            foreach(var pool in actor.Pools.Where(x => !x.Expired)
                .OrderByDescending(x => x.Broken)
                .ThenBy(x => _priority.TryGetValue(x.StatusId, out int rank) ? rank : int.MaxValue)
                .ThenBy(x => x.Order)) {
                if(lost <= Epsilon) break;
                double use = Math.Min(pool.Pct, lost);
                if(use <= 0) continue;
                pool.Pct -= use;
                lost -= use;
                Absorbed(pool, use);
                if(count && pool.Broken) actor.Breaks.Add((pool.StatusId, pool.Giver, Hp(use), 0));
            }
            if(lost > Epsilon && hp > 0) Absorbed(null, lost);
        }

        actor.Pools.RemoveAll(x => x.Pct <= Epsilon && (x.Gone >= 0 || x.StatusId == 0)
            || x.Gone > LinkWindow
            || x.Unexplained > LinkWindow && x.Pct <= Epsilon);
    }
}
