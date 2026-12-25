using System;
using System.Collections.Generic;
using System.Linq;

namespace PvpStats.Managers.Game;

/// <summary>
/// Follows every player's shields from one frame to the next and reports
/// who gave how much and how much of it absorbed damage.
///
/// The game keeps a single shield bar per character, as a whole percentage
/// of max HP, plus the shield statuses themselves with their caster and time
/// remaining. An increase in the shield bar is credited to the shield status that just
/// went up. A fall is damage absorbed, unless the shield simply timed out.
/// When several shields are up they are not used in the order they were
/// applied but in a fixed priority, as in PvE.
///
/// This class has no game dependencies so it can be exercised offline.
/// </summary>
internal class ShieldTracker {
    public readonly record struct StatusState(uint Id, uint SourceId, float Remaining, ushort Stacks);

    /// <summary>A shield status went up (or was put back up) on someone.</summary>
    public Action<uint, uint>? OnApplied;                 //giver, status
    /// <summary>Shield given, in HP.</summary>
    public Action<uint, uint, double>? OnGiven;           //giver, status, amount
    /// <summary>Damage absorbed, in HP. Giver and status are 0 if unknown.</summary>
    public Action<uint, uint, uint, double>? OnAbsorbed;  //target, giver, status, amount

    //Assumption: a shield that vanishes with more than ExpiryWindow left did not time out
    private const float ExpiryWindow = 0.75f;
    //how long an increase in the shield bar waits for its status to show up, and vice versa
    private const double LinkWindow = 0.5;
    //differences in the shield bar smaller than this (in percent) are rounding noise and are ignored
    private const double Epsilon = 0.01;
    //the shield bar is in whole percent, so an increase smaller than this is rounding, not a new shield
    private const double RoundingPct = 1.0;
    //how far apart a shield being swapped out and its status going away can be seen
    private const double ReplaceWindow = 1.0;

    private class Shield {
        public uint StatusId;
        public uint Giver;
        //shield left, in percent of the owner's max HP
        public double Pct;
        //its size when last full, for shields that restore themselves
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
        //shields that broke and were counted as absorbed. kept for a moment so Replaced() can undo it
        //if the shield turns out to have been swapped instead
        public List<(uint StatusId, uint Giver, double Amount, double Age)> Breaks = [];
    }

    private readonly Func<uint, bool> _isBarrier;
    private readonly IReadOnlyDictionary<uint, int> _priority;
    //companion status -> the shield it restores each time a stack is spent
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
        //its status may already have been seen going away and taken for a break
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

    /// <param name="shieldPercentage">The game's shield bar, 0-100.</param>
    /// <param name="statuses">Every status on the character, sources already resolved to players.</param>
    /// <param name="deltaSeconds">Time since the last call for this character.</param>
    /// <param name="count">False to follow the shields without reporting (once the match is over).</param>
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
        foreach(var shield in actor.Shields) {
            if(shield.Gone >= 0) shield.Gone += deltaSeconds;
            if(shield.Unexplained >= 0) shield.Unexplained += deltaSeconds;
        }

        //shields that went up or were refreshed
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
            //a shield that restores itself is handled below, off its companion's stacks
            if(!isNew && _restoredBy.Values.Contains(status.Id)) continue;
            if(count && key.Source != 0) OnApplied?.Invoke(key.Source, key.Id);
            //an increase that showed up just before its status
            var waiting = actor.Shields.FirstOrDefault(x => x.Unexplained >= 0 && x.Unexplained <= LinkWindow);
            if(waiting != null) {
                //this small is only rounding; the shield itself is still to come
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

        //shields that were broken and put themselves back up: each stack the
        //companion status lost is one full shield absorbed and one more given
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

        //shield statuses from last frame that are gone now: each either broke or expired
        foreach(var (key, previous) in actor.Statuses) {
            if(!_isBarrier(key.Id) || current.ContainsKey(key)) continue;
            var shield = actor.Shields.FirstOrDefault(x => x.StatusId == key.Id && x.Giver == key.Source);
            if(shield == null) continue;
            shield.Gone = 0;
            if(hp > 0 && previous.Remaining > ExpiryWindow && !actor.Replaced.ContainsKey(key.Id)) shield.Broken = true;
            else shield.Expired = true;
        }
        actor.Statuses = current;

        //Assumption: the shield bar is truncated, so a non-zero reading is on average half a percent short
        double level = shieldPercentage > 0 ? shieldPercentage + 0.5 : 0;
        double difference = level - actor.Shields.Sum(x => x.Pct);

        //the shield bar no longer matches what the entries add up to: work out what was given or lost
        if(difference > Epsilon) {
            if(actor.Gains.Count > 0) {
                //the status that went up last takes the increase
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
                //died with it up
                actor.Shields.Clear();
                lost = 0;
            }
            //what timed out was not absorbed
            foreach(var shield in actor.Shields.Where(x => x.Expired)) {
                double use = Math.Min(shield.Pct, lost);
                shield.Pct -= use;
                lost -= use;
            }
            //the rest was: the shield that just broke first, then by priority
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
