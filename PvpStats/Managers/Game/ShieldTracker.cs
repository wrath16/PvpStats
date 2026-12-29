using System;
using System.Collections.Generic;
using System.Linq;

namespace PvpStats.Managers.Game;

//tracks who gave each shield and how much of it absorbed damage
//the game only has one shield bar per character (whole percent of max HP) plus the shield statuses
//increases go to the status that was just applied. decreases are absorbed damage, unless the shield expired
//with several shields up, they're used in ShieldData's priority order
internal class ShieldTracker {
    public readonly record struct StatusState(uint Id, uint SourceId, float Remaining, ushort Stacks);

    public Action<uint, uint>? OnApplied;                 //giver, status
    //in HP
    public Action<uint, uint, double>? OnGiven;           //giver, status, amount
    //in HP. giver and status are 0 if unknown
    public Action<uint, uint, uint, double>? OnAbsorbed;  //target, giver, status, amount

    //assumption: a shield that disappears with more than this left didn't time out
    private const float ExpiryWindow = 0.75f;
    //max time between the bar going up and the status appearing, either way round
    private const double LinkWindow = 0.5;
    //smaller differences (in percent) are rounding noise
    private const double Epsilon = 0.01;
    //the bar is in whole percent, so smaller increases aren't a new shield
    private const double RoundingPct = 1.0;
    //max time between a shield being swapped and its status disappearing
    private const double ReplaceWindow = 1.0;

    private class Shield {
        public uint StatusId;
        public uint Giver;
        //remaining, in percent of max HP
        public double Pct;
        //full size, for shields that restore themselves
        public double Size;
        public long Order;
        public bool Broken;
        public bool Expired;
        //seconds since the status disappeared
        public double Gone = -1;
        //seconds since it appeared without a status
        public double Unexplained = -1;
    }

    private class Actor {
        //what is left of each shield on this player. an entry is added when the shield bar goes up:
        //    1. if a status in Gains is waiting, it takes the increase, and the entry knows its status and giver
        //    2. if not, the increase is kept as an unexplained entry (Unexplained = 0)
        //an unexplained entry can be claimed within LinkWindow by a status that shows up,
        //or merged into the entry that status already has
        public List<Shield> Shields = [];
        //the statuses on this player last frame. compared with this frame's
        //to tell which are newly applied and which are gone (broken or expired)
        public Dictionary<(uint Id, uint Source), StatusState> Statuses = [];
        //shield statuses that just went up and are waiting for the shield bar to go up.
        //the next increase in the bar goes to the latest one.
        //entries made this way always know their status (Unexplained = -1)
        public List<(uint Id, uint Source, double Age)> Gains = [];
        //shields their owner just swapped for another: status -> seconds since
        public Dictionary<uint, double> Replaced = [];
        //broken shields already counted as absorbed. kept briefly so Replaced() can undo it
        public List<(uint StatusId, uint Giver, double Amount, double Age)> Breaks = [];
    }

    private readonly Func<uint, bool> _isBarrier;
    private readonly IReadOnlyDictionary<uint, int> _priority;
    //status -> shield it restores when a stack is used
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
    /// The character swapped this shield for another one
    /// What was left of it was given up, not absorbed.
    /// As of DawnTrail, only Tempera Coat recast as Tempera Grassa will be categorize as replaced.
    /// </summary>
    public void Replaced(uint entityId, uint statusId) {
        if(!_actors.TryGetValue(entityId, out var actor)) return;
        actor.Replaced[statusId] = 0;
        //may have been counted as a break already
        foreach(var shield in actor.Shields.Where(x => x.StatusId == statusId && x.Broken)) {
            shield.Broken = false;
            shield.Expired = true;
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

    //shieldPercentage is 0-100. statuses need sources resolved to players
    //count is false once the match is over, to keep tracking without reporting
    public void Update(uint entityId, uint maxHp, uint hp, byte shieldPercentage, IReadOnlyList<StatusState> statuses, double deltaSeconds, bool count) {
        if(!_actors.TryGetValue(entityId, out var actor)) {
            actor = new();
            _actors[entityId] = actor;
        }
        double Hp(double pct) => pct * maxHp / 100d;
        void Given(Shield shield, double pct) {
            if(count && shield.Giver != 0) OnGiven?.Invoke(shield.Giver, shield.StatusId, Hp(pct));
        }
        void Absorbed(Shield? shield, double pct) {
            if(count) OnAbsorbed?.Invoke(entityId, shield?.Giver ?? 0, shield?.StatusId ?? 0, Hp(pct));
        }

        var current = new Dictionary<(uint Id, uint Source), StatusState>();
        foreach(var status in statuses) {
            current[(status.Id, status.SourceId)] = status;
        }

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
        foreach(var shield in actor.Shields) {
            if(shield.Gone >= 0) shield.Gone += deltaSeconds;
            if(shield.Unexplained >= 0) shield.Unexplained += deltaSeconds;
        }

        //new or refreshed shields
        foreach(var (key, status) in current) {
            if(!_isBarrier(status.Id)) continue;
            bool isNew = !actor.Statuses.TryGetValue(key, out var previous);
            if(!isNew && status.Remaining <= previous.Remaining + 1f) continue;
            var existing = actor.Shields.FirstOrDefault(x => x.StatusId == key.Id && x.Giver == key.Source);
            if(existing != null) {
                existing.Broken = false;
                existing.Expired = false;
                existing.Gone = -1;
            }
            //handled below through the companion status
            if(!isNew && _restoredBy.Values.Contains(status.Id)) continue;
            if(count && key.Source != 0) OnApplied?.Invoke(key.Source, key.Id);
            //the bar went up just before the status appeared
            var waiting = actor.Shields.FirstOrDefault(x => x.Unexplained >= 0 && x.Unexplained <= LinkWindow);
            if(waiting != null) {
                //just rounding, the real increase is still to come
                if(waiting.Pct < RoundingPct) actor.Gains.Add((key.Id, key.Source, 0));
                waiting.Unexplained = -1;
                if(existing != null) {
                    existing.Pct += waiting.Pct;
                    existing.Size = Math.Max(existing.Size, existing.Pct);
                    actor.Shields.Remove(waiting);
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

        //self-restoring shields: each stack lost is one shield absorbed and one given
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
                var shield = actor.Shields.FirstOrDefault(x => x.StatusId == barrierId && x.Giver == key.Source);
                if(shield == null || shield.Size <= Epsilon) continue;
                for(int i = 0; i < spent; i++) {
                    Absorbed(shield, shield.Pct);
                    shield.Pct = shield.Size;
                    Given(shield, shield.Size);
                    if(count && shield.Giver != 0) OnApplied?.Invoke(shield.Giver, shield.StatusId);
                }
            }
        }

        //shields that broke or expired since last frame
        foreach(var (key, previous) in actor.Statuses) {
            if(!_isBarrier(key.Id) || current.ContainsKey(key)) continue;
            var shield = actor.Shields.FirstOrDefault(x => x.StatusId == key.Id && x.Giver == key.Source);
            if(shield == null) continue;
            shield.Gone = 0;
            if(hp > 0 && previous.Remaining > ExpiryWindow && !actor.Replaced.ContainsKey(key.Id)) shield.Broken = true;
            else shield.Expired = true;
        }
        actor.Statuses = current;

        //assumption: the bar is rounded down, so it's 0.5 short on average
        double level = shieldPercentage > 0 ? shieldPercentage + 0.5 : 0;
        double difference = level - actor.Shields.Sum(x => x.Pct);

        //bar doesn't match the tracked total, so something was given or absorbed
        if(difference > Epsilon) {
            if(actor.Gains.Count > 0) {
                //latest status gets the increase
                var gain = actor.Gains[^1];
                actor.Gains.RemoveAt(actor.Gains.Count - 1);
                var shield = actor.Shields.FirstOrDefault(x => x.StatusId == gain.Id && x.Giver == gain.Source);
                if(shield == null) {
                    shield = new() { StatusId = gain.Id, Giver = gain.Source, Order = _order++ };
                    actor.Shields.Add(shield);
                }
                shield.Pct += difference;
                shield.Size = Math.Max(shield.Size, shield.Pct);
                Given(shield, difference);
            } else {
                var waiting = actor.Shields.FirstOrDefault(x => x.Unexplained >= 0);
                if(waiting == null) {
                    waiting = new() { Order = _order++, Unexplained = 0 };
                    actor.Shields.Add(waiting);
                }
                waiting.Pct += difference;
            }
        } else if(difference < -Epsilon) {
            double lost = Math.Abs(difference);
            if(hp == 0) {
                //died with shields up
                actor.Shields.Clear();
                lost = 0;
            }
            //expired, not absorbed
            foreach(var shield in actor.Shields.Where(x => x.Expired)) {
                double use = Math.Min(shield.Pct, lost);
                shield.Pct -= use;
                lost -= use;
            }
            //the rest was absorbed: broken shields first, then by priority
            foreach(var shield in actor.Shields.Where(x => !x.Expired)
                .OrderByDescending(x => x.Broken)
                .ThenBy(x => _priority.TryGetValue(x.StatusId, out int rank) ? rank : int.MaxValue)
                .ThenBy(x => x.Order)) {
                if(lost <= Epsilon) break;
                double use = Math.Min(shield.Pct, lost);
                if(use <= 0) continue;
                shield.Pct -= use;
                lost -= use;
                Absorbed(shield, use);
                if(count && shield.Broken) actor.Breaks.Add((shield.StatusId, shield.Giver, Hp(use), 0));
            }
            if(lost > Epsilon && hp > 0) Absorbed(null, lost);
        }

        actor.Shields.RemoveAll(x => {
            bool depleted = x.Pct <= Epsilon;
            bool isGone = x.Gone >= 0;
            bool noStatus = x.StatusId == 0;
            bool goneTooLong = x.Gone > LinkWindow;
            bool unexplainedTooLong = x.Unexplained > LinkWindow;
            return goneTooLong || depleted && (isGone || noStatus || unexplainedTooLong);
        });
    }
}
