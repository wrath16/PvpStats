using Dalamud.Game;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using Dalamud.Utility.Signatures;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using GameObjectId = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectId;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using Lumina.Excel.Sheets;
using PvpStats.Helpers;
using PvpStats.Services;
using PvpStats.Types.Action;
using PvpStats.Types.ClientStruct;
using PvpStats.Types.ClientStruct.Action;
using PvpStats.Types.Event;
using PvpStats.Types.Event.CrystallineConflict;
using PvpStats.Types.Match;
using PvpStats.Types.Match.Timeline;
using PvpStats.Types.Player;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;

namespace PvpStats.Managers.Game;
internal class CrystallineConflictMatchManager : IDisposable {

    private Plugin _plugin;
    private CrystallineConflictMatch? _currentMatch;
    private CrystallineConflictMatchTimeline? _currentMatchTimeline;
    private bool _scoreboardPayloadReceived;
    private float _lastEventTimer;
    public Dictionary<uint, Dictionary<ushort, HashSet<uint>>>? _castTargets;
    //entity id -> last MP seen while HP > 0
    private Dictionary<uint, uint> _lastAliveMP = [];
    //entity id -> last Guard cast
    private Dictionary<uint, DateTime> _lastGuardCast = [];
    private DateTime _lastUpdate;
    private DateTime _lastPrint = DateTime.MinValue;

    //p1 = director
    //p2 = results packet
    //p3 = results packet + offset (ref to specific variable?)
    //p4 = ???
    //replay
    private const uint TacticalCrystalNameId = 11350;
    private ReplayRecorder? _replayRecorder;
    private DateTime _lastReplaySample;
    //barriers
    private readonly ShieldTracker _shieldTracker;
    private readonly ShieldHits _shieldHits = new();
    //entity id -> alias, as players can leave the object table
    private Dictionary<uint, string> _playerAliases = [];
    private DateTime _lastShieldUpdate = DateTime.UtcNow;
    //the scoreboard doesn't count healing before the match starts
    private bool _gatesOpen;
    private readonly List<MitigationData.StatusOn> _targetMitigation = [];
    private readonly List<MitigationData.StatusOn> _attackerMitigation = [];
    private readonly List<MitigationData.Share> _mitigationShares = [];
    //fallback for actions missing from TypicalDamageData
    private readonly Dictionary<uint, (double Damage, int Hits)> _seenDamage = [];
    private (uint Target, DateTime Time, int Amount) _lastDamageTick;
    //(target, status, source) -> healing reductions active when the HoT was applied
    private readonly Dictionary<(uint, uint, uint), (float Remaining, List<(uint Source, uint StatusId)> Reductions)> _tickReductions = [];
    private readonly List<(uint Source, uint StatusId)> _healingDown = [];
    private readonly HashSet<(uint, uint, uint)> _ticksSeen = [];
    //recent Shield Smites and Chain Stratagems, to find who halved a Guard
    private readonly List<(DateTime Time, string Actor, uint ActionId, uint Target, bool Landed)> _guardCrackHits = [];
    //dancer -> last Saber Dance or Dance of the Dawn, until their Dance Partner gets the status
    private readonly Dictionary<uint, (DateTime Time, KeyActionEvent Event)> _saberDances = [];
    //players with halved Guard
    private readonly HashSet<uint> _guardHalved = [];

    //latest of each kind, to avoid duplicates
    private readonly Dictionary<ArenaEventKind, ArenaEvent> _lastArenaEvent = [];
    private readonly Dictionary<uint, ushort> _hardcoreStacks = [];
    private readonly HashSet<uint> _heatWave = [];
    private DateTime _lastArenaScan;

    private delegate void CCMatchEnd101Delegate(IntPtr p1, IntPtr p2, IntPtr p3, uint p4);
    [Signature("40 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 ?? ?? ?? ?? 48 81 EC ?? ?? ?? ?? 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 85 ?? ?? ?? ?? 0F B6 42", DetourName = nameof(CCMatchEnd101Detour))]
    private readonly Hook<CCMatchEnd101Delegate> _ccMatchEndHook;

    //40 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 ?? ?? ?? ?? 48 81 EC ?? ?? ?? ?? 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 45 ?? 4C 8B E1 
    [Signature("40 55 53 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 ?? ?? ?? ?? 48 81 EC ?? ?? ?? ?? 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 85 ?? ?? ?? ?? 4C 8B E1", DetourName = nameof(CCMatchEndSpectatorDetour))]
    private readonly Hook<CCMatchEnd101Delegate> _ccMatchEndSpectatorHook;

    private delegate void ProcessPacketActorControlDelegate(uint entityId, uint type, uint statusId, uint amount, uint a5, uint source, uint a7, uint a8, uint a10, uint a9, ulong targetEntityId, byte flag);
    [Signature("E8 ?? ?? ?? ?? 0F B7 0B 83 E9 64", DetourName = nameof(ProcessPacketActorControlDetour))]
    private readonly Hook<ProcessPacketActorControlDelegate> _processPacketActorControlHook = null!;

    private readonly Hook<ActionEffectHandler.Delegates.Receive>? _processPacketActionEffectHook;

    private delegate void ProcessKillDelegate(IntPtr agent, IntPtr killerPlayer, uint killStreak, IntPtr victimPlayer, uint localPlayerTeam);
    [Signature("40 55 53 41 54 41 55 41 57 48 8D 6C 24 ?? 48 81 EC ?? ?? ?? ?? 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 45 ?? 48 8B 01", DetourName = nameof(ProcessKillDetour))]
    private readonly Hook<ProcessKillDelegate> _processKillHook;

    private delegate void ProcessHoTDoTDelegate(IntPtr p1, IntPtr p2, uint p3, uint p4, int p5, uint p6, int p7);
    [Signature("48 8B C4 48 89 58 ?? 48 89 68 ?? 48 89 70 ?? 57 41 54 41 56 48 83 EC ?? 4C 89 78", DetourName = nameof(ProcessHoTDoTDetour))]
    private readonly Hook<ProcessHoTDoTDelegate> _processHoTDoTHook;

    //private delegate void SetAtkValuesDelegate(IntPtr addon, uint count, IntPtr data);
    //[Signature("E8 ?? ?? ?? ?? 48 8B 03 8B D7 4C 8B 83 ", DetourName = nameof(SetAtkValuesDetour))]
    //private readonly Hook<SetAtkValuesDelegate> _setAtkValuesHook;

    //private delegate short OpenAddonDelegate(IntPtr p1, uint p2, uint p3, IntPtr p4, IntPtr p5, IntPtr p6, short p7, int p8);
    //[Signature("E8 ?? ?? ?? ?? 83 67", DetourName = nameof(OpenAddonDetour))]
    //private readonly Hook<OpenAddonDelegate> _openAddonHook;

    private static readonly Regex TierRegex = new(@"\D+", RegexOptions.IgnoreCase);
    private static readonly Regex RiserRegex = new(@"\d+", RegexOptions.IgnoreCase);

    public CrystallineConflictMatchManager(Plugin plugin) {
        _plugin = plugin;

        _plugin.Framework.Update += OnFrameworkUpdate;
        _plugin.ClientState.TerritoryChanged += OnTerritoryChanged;
        _plugin.InteropProvider.InitializeFromAttributes(this);

        _shieldTracker = new(ShieldData.IsBarrier, ShieldData.Priority, ShieldData.RestoredBy) {
            OnApplied = (giver, statusId) => {
                if(GetShieldStatus(giver, statusId) is { } status) status.Applications++;
            },
            OnGiven = (giver, statusId, amount) => {
                if(GetShieldAnalytics(giver) is { } analytics) analytics.Given += amount;
                if(GetShieldStatus(giver, statusId) is { } status) status.Given += amount;
            },
            OnAbsorbed = (target, giver, statusId, amount) => {
                if(GetShieldAnalytics(target) is { } targetAnalytics) targetAnalytics.Absorbed += amount;
                AddAbsorbedMitigation(target, amount);
                //negative takes back a shield that wasn't absorbed after all
                uint attacker = amount < 0 ? _shieldHits.LastAttacker(target) : _shieldHits.Attacker(target, DateTime.UtcNow);
                if(attacker != 0 && GetShieldAnalytics(attacker) is { } attackerAnalytics) attackerAnalytics.Blocked = (attackerAnalytics.Blocked ?? 0) + amount;
                if(giver == 0) return;
                if(GetShieldAnalytics(giver) is { } analytics) analytics.Effective += amount;
                if(GetShieldStatus(giver, statusId) is { } status) status.Effective += amount;
            },
        };

        unsafe {
            _processPacketActionEffectHook = _plugin.InteropProvider.HookFromAddress<ActionEffectHandler.Delegates.Receive>(
                ActionEffectHandler.MemberFunctionPointers.Receive, this.ProcessPacketActionEffectDetour
            );
        }
        _plugin.Log.Debug($"cc match end 1 address: 0x{_ccMatchEndHook!.Address.ToString("X2")}");
        _plugin.Log.Debug($"cc match end 2 address: 0x{_ccMatchEndSpectatorHook!.Address.ToString("X2")}");
        _plugin.Log.Debug($"cc process kill address: 0x{_processKillHook!.Address.ToString("X2")}");
        _plugin.Log.Debug($"process actor control address: 0x{_processPacketActorControlHook!.Address.ToString("X2")}");
        _plugin.Log.Debug($"process action effect address: 0x{_processPacketActionEffectHook!.Address.ToString("X2")}");

        _ccMatchEndHook.Enable();
#if DEBUG
        _ccMatchEndSpectatorHook.Enable();
#endif
        _processKillHook.Enable();
        _processPacketActorControlHook.Enable();
        _processPacketActionEffectHook.Enable();
        _processHoTDoTHook.Enable();
    }

    public void Dispose() {
        _plugin.Framework.Update -= OnFrameworkUpdate;
        _plugin.ClientState.TerritoryChanged -= OnTerritoryChanged;
        _ccMatchEndHook.Dispose();
        _ccMatchEndSpectatorHook.Dispose();
        _processKillHook.Dispose();
        _processPacketActorControlHook.Dispose();
        _processPacketActionEffectHook.Dispose();
        _processHoTDoTHook.Dispose();
    }

    public bool IsMatchInProgress() {
        return _currentMatch != null;
    }

    private void StartMatch() {
        var dutyId = _plugin.GameState.GetCurrentDutyId();
        var territoryId = _plugin.ClientState.TerritoryType;

        _plugin.CCStatsEngine.RefreshQueue.QueueDataOperation(() => {
            _currentMatch = new() {
                DutyId = dutyId,
                TerritoryId = territoryId,
                Arena = MatchHelper.GetArena(territoryId),
                MatchType = MatchHelper.GetMatchType(dutyId),
                PluginVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(),
            };

            unsafe {
                if(Framework.Instance() != null) {
                    var gameVersion = Framework.Instance()->GameVersionString;
                    _currentMatch.GameVersion = gameVersion;

                    //new game patch since last plugin validation
                    if(gameVersion != ValidationManager.ValidatedGameVersion) {
                        _currentMatch.Flags |= CCValidationFlag.UnvalidatedGameVersion;
                    }
                }
            }

            _currentMatchTimeline = null;
            bool enhancedTracking = _plugin.Configuration.EnableEnhancedTrackingCC ?? true;
            if(_plugin.Configuration.EnableTimelineCC ?? true) {
                _currentMatchTimeline ??= new();
                _currentMatchTimeline.CrystalPosition = new();
                _currentMatchTimeline.TeamProgress = new() {
                    {CrystallineConflictTeamName.Astra, new() },
                    {CrystallineConflictTeamName.Umbra, new() },
                };
                _currentMatchTimeline.TeamMidProgress = new() {
                    {CrystallineConflictTeamName.Astra, new() },
                    {CrystallineConflictTeamName.Umbra, new() },
                };
                _currentMatchTimeline.Kills = new();
                _currentMatchTimeline.LimitBreakCasts = new();
                _currentMatchTimeline.LimitBreakEffects = new();
                _currentMatchTimeline.MapEvents = new();
                //off if enhanced tracking is disabled
                _currentMatchTimeline.KeyActions = enhancedTracking ? new() : null;
                _currentMatchTimeline.ArenaEvents = enhancedTracking ? new() : null;
            }

            if(_plugin.Configuration.EnableActionAnalyticsCC ?? true) {
                _currentMatchTimeline ??= new();
                _currentMatchTimeline.NameIdTargetedActionAnalytics = new();
                _currentMatchTimeline.PlayerTargetedActionAnalytics = new();
                _currentMatchTimeline.PlayerMedkitAnalytics = new();
                _currentMatchTimeline.PlayerShieldAnalytics = enhancedTracking ? new() : null;
                _currentMatchTimeline.PlayerMitigationAnalytics = enhancedTracking ? new() : null;
                _currentMatchTimeline.PlayerAmplificationAnalytics = enhancedTracking ? new() : null;
                _currentMatchTimeline.PlayerHealingAnalytics = enhancedTracking ? new() : null;
                _seenDamage.Clear();
                _lastDamageTick = default;
                _tickReductions.Clear();
                _currentMatchTimeline.PlayerTargetedStatusAnalytics = new();
                _currentMatchTimeline.NameIdTargetedStatusAnalytics = new();
            }

            _castTargets = [];
            _lastAliveMP = [];
            _lastGuardCast = [];
            _lastEventTimer = -1f;
            _scoreboardPayloadReceived = false;
            _replayRecorder = (_plugin.Configuration.EnableReplayCC ?? true) ? new(DateTime.UtcNow) : null;
            if(_replayRecorder != null) _currentMatchTimeline ??= new();
            _shieldTracker.Reset();
            _shieldHits.Reset();
            _playerAliases = [];
            _gatesOpen = false;
            _guardCrackHits.Clear();
            _saberDances.Clear();
            _guardHalved.Clear();
            _lastArenaEvent.Clear();
            _hardcoreStacks.Clear();
            _heatWave.Clear();
            _plugin.Log.Information($"starting new match on {_currentMatch.Arena}");
            _plugin.DataQueue.QueueDataOperation(async () => {
                await _plugin.CCCache.AddMatch(_currentMatch);
                if(_currentMatchTimeline != null) {
                    await _plugin.Storage.AddCCTimeline(_currentMatchTimeline);
                }
            });
        });
    }

    private unsafe void ProcessKillDetour(IntPtr agent, IntPtr killerPlayer, uint killStreak, IntPtr victimPlayer, uint localPlayerTeam) {
        try {
            var now = DateTime.UtcNow;
            Plugin.Log2.Debug($"kill feed detour occurred. killer: 0x{((CCPlayer*)killerPlayer)->EntityId:X2} kills: {killStreak} victim: 0x{((CCPlayer*)victimPlayer)->EntityId:X2} localPlayerTeam: {localPlayerTeam}");

            if(IsMatchInProgress() && _currentMatchTimeline != null && _currentMatchTimeline.Kills != null) {
                var killerObj = _plugin.ObjectTable.SearchByEntityId(((CCPlayer*)killerPlayer)->EntityId);
                var killerWorld = _plugin.DataManager.GetExcelSheet<World>().GetRow((killerObj as IPlayerCharacter).HomeWorld.RowId).Name.ToString();
                var killerAlias = (PlayerAlias)$"{killerObj.Name} {killerWorld}";
                var victimObj = _plugin.ObjectTable.SearchByEntityId(((CCPlayer*)victimPlayer)->EntityId);
                var victimWorld = _plugin.DataManager.GetExcelSheet<World>().GetRow((victimObj as IPlayerCharacter).HomeWorld.RowId).Name.ToString();
                var victimAlias = (PlayerAlias)$"{victimObj.Name} {victimWorld}";

                _currentMatchTimeline.Kills.Add(new(now, victimAlias) {
                    CreditedKiller = killerAlias,
                    CreditedKillerSnapshot = new(killerObj as IBattleChara),
                    VictimSnapshot = new(victimObj as IBattleChara),
                    VictimLastAliveMP = _lastAliveMP.TryGetValue(victimObj.EntityId, out var lastMP) ? lastMP : null,
                    VictimLastGuard = _lastGuardCast.TryGetValue(victimObj.EntityId, out var lastGuard) ? lastGuard : null,
                });
            }
        } finally {
            _processKillHook.Original(agent, killerPlayer, killStreak, victimPlayer, localPlayerTeam);
        }
    }

    private void ProcessPacketActorControlDetour(uint sourceEntityId, uint type, uint statusId, uint amount, uint effectSourceEntityId, uint source, uint a7, uint a8, uint a9, uint a10, ulong targetEntityId, byte flag) {
        try {
            if(!_plugin.DebugMode && (!IsMatchInProgress() || _currentMatchTimeline == null)) {
                return;
            }
            if(_plugin.DebugMode) {
                Plugin.Log2.Debug($"actor control: 0x{type:X2} {(ActorControlCategory)type} 0x{sourceEntityId:X2} StatusId: 0x{statusId:X2} Source: {source} Amount: {amount} a5: 0x{effectSourceEntityId:X2} a7: {a7} a8: {a8} a9: 0x{a9:X2} a10: 0x{a10:X2} targetEntityId: 0x{targetEntityId:X2} flag: {flag}");
            }
            //Plugin.Log2.Debug($"actor control: 0x{type:X2} {(ActorControlCategory)type} 0x{sourceEntityId:X2} StatusId: 0x{statusId:X2} Source: {source} Amount: {amount} a5: {a5} a7: {a7} a8: {a8} a9: {targetEntityId} flag: {flag}");

            var now = DateTime.UtcNow;
            if(type == (uint)ActorControlCategory.Death && _currentMatchTimeline?.Kills != null) {
                //Plugin.Log2.Debug($"0x{sourceEntityId:X2} was owned by: StatusId: 0x{statusId:X2} Source: {source} Amount: 0x{amount:X2} a5: {a5} a7: {a7} a8: {a8} a9: {targetEntityId} flag: {flag}");
                var victim = _plugin.ObjectTable.SearchByEntityId(sourceEntityId);
                var killer = _plugin.ObjectTable.SearchByEntityId(amount);
                var owner = _plugin.ObjectTable.SearchByEntityId((killer?.OwnerId ?? 0));
                Plugin.Log2.Debug($"Death detected: 0x{sourceEntityId:X2} {victim?.Name ?? ""} was deleted by: 0x{amount:X2} {killer?.Name ?? ""}, owner: 0x{killer?.OwnerId:X2} {owner?.Name ?? ""}");

                if(victim?.ObjectKind is ObjectKind.Pc) {
                    var victimWorld = _plugin.DataManager.GetExcelSheet<World>().GetRow((victim as IPlayerCharacter).HomeWorld.RowId).Name.ToString();
                    var victimAlias = (PlayerAlias)$"{victim.Name} {victimWorld}";

                    //find matching event and set
                    var matchingEvent = _currentMatchTimeline?.Kills.LastOrDefault(x => x.Victim.Equals(victimAlias)
                        && (now - x.Timestamp) <= TimeSpan.FromSeconds(8));

                    if(killer?.ObjectKind is ObjectKind.BattleNpc && owner == null) {
                        //add BNpc NameId in case of NPC killer (exclude pets)
                        uint? nameId = (killer as IBattleNpc)?.NameId;
                        if(matchingEvent != null) {
                            matchingEvent.KillerNameId = nameId;
                        } else {
                            Plugin.Log2.Warning($"No credited killer found for npc death for: {victimAlias}");
                            _currentMatchTimeline?.Kills.Add(new(now, victimAlias) {
                                KillerNameId = nameId,
                            });
                        }
                    } else if(killer?.ObjectKind is ObjectKind.Pc && killer.EntityId == victim.EntityId) {
                        //add suicide death
                        if(matchingEvent == null) {
                            Plugin.Log2.Warning($"No credited killer found for suicide death for: {victimAlias}");
                            _currentMatchTimeline?.Kills.Add(new(now, victimAlias) {
                            });
                        }
                    }
                }
            } else if(type == (uint)ActorControlCategory.ArenaPickup && source == GoldPileData.PickupSource) {
                if(_replayRecorder is { } recorder && !(_currentMatch?.IsCompleted ?? true) && _plugin.ObjectTable.SearchByEntityId(sourceEntityId) is IPlayerCharacter taker) {
                    var world = _plugin.DataManager.GetExcelSheet<World>().GetRow(taker.HomeWorld.RowId).Name.ToString();
                    recorder.AddGoldPickup(new PlayerAlias(taker.Name.ToString(), world), (float)(now - recorder.Start).TotalSeconds, taker.Position.X, taker.Position.Z);
                }
            } else if(type == (uint)ActorControlCategory.CCPot) {
                var player = _plugin.ObjectTable.SearchByEntityId(sourceEntityId);

                Plugin.Log2.Debug($"Potion detected: 0x{sourceEntityId:X2} {player?.Name ?? ""} 0x{type:X2} {(ActorControlCategory)type} StatusId: 0x{statusId:X2} Source: {source} Amount: {amount} a5: {effectSourceEntityId} a7: {a7} a8: {a8} a9: {targetEntityId} flag: {flag}");
                if(amount != 30000) {
                    Plugin.Log2.Warning($"Non-standard potion amount: {amount}");
                }
                var world = _plugin.DataManager.GetExcelSheet<World>().GetRow((player as IPlayerCharacter).HomeWorld.RowId).Name.ToString();
                var alias = (PlayerAlias)$"{player.Name} {world}";

                ActionAnalytics actionAnalytics = new() {
                    Impacts = 1,
                    Heal = amount
                };
                if(_replayRecorder is { } recorder && !(_currentMatch?.IsCompleted ?? true)) {
                    recorder.AddPickup(alias, (float)(DateTime.UtcNow - recorder.Start).TotalSeconds, player.Position.X, player.Position.Z);
                }
                if(!_scoreboardPayloadReceived) {
                    //medkits use the Standard-issue Elixir icon
                    _currentMatchTimeline?.KeyActions?.Add(new(DateTime.UtcNow) {
                        ActionId = (uint)KeyAction.Elixir,
                        Kind = KeyActionKind.MedicineKit,
                        Actor = alias,
                    });
                }

                if(_currentMatchTimeline?.PlayerMedkitAnalytics != null && !_scoreboardPayloadReceived) {
                    if(!_currentMatchTimeline.PlayerMedkitAnalytics.TryAdd(alias, actionAnalytics)) {
                        _currentMatchTimeline.PlayerMedkitAnalytics[alias] += actionAnalytics;
                    }
                }
            }
        } finally {
            _processPacketActorControlHook.Original(sourceEntityId, type, statusId, amount, effectSourceEntityId, source, a7, a8, a9, a10, targetEntityId, flag);
        }
    }

    private unsafe void ProcessPacketActionEffectDetour(uint casterEntityId, Character* casterPtr, Vector3* targetPos, ActionEffectHandler.Header* effectHeader, ActionEffectHandler.TargetEffects* effectArray, GameObjectId* effectTrail) {
        try {
            if(!_plugin.DebugMode && !IsMatchInProgress()) {
                return;
            }
            var director = (CrystallineConflictContentDirector*)EventFramework.Instance()->GetInstanceContentDirector();
            var now = DateTime.UtcNow;
            var actionId = effectHeader->SpellId;
            uint targets = effectHeader->NumTargets;
            uint? actorNameId = null;
            bool isPet = false;

            try {
                RecordArenaAction(now, actionId, targets, effectArray, effectTrail);
            } catch(Exception e) {
                Plugin.Log2.Error(e, $"Error in recording arena event");
            }

            var actor = _plugin.ObjectTable.SearchByEntityId(casterEntityId);
            var spell = _plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(ClientLanguage.English).GetRow(actionId);
            if(_plugin.DebugMode) {
                Plugin.Log2.Debug($"{actor?.Name} cast {spell.Name} {actionId} targets: {targets} display: {effectHeader->ActionType} " +
            $"hidden anim: {effectHeader->SourceSequence} counter: {effectHeader->GlobalSequence} rotation: {effectHeader->RotationInt} variation: {effectHeader->AnimationVariation}");
            }

            //for the replay
            if(actionId == ArenaEventData.TatamiTwist && actor != null && _replayRecorder is { } replayRecorder) {
                replayRecorder.AddFlip((float)(now - replayRecorder.Start).TotalSeconds, actor.Position.X, actor.Position.Z);
            }

            if(actor is not IBattleChara) return;
            if(actor is IPlayerCharacter && (actionId == (uint)KeyAction.Guard || actionId == (uint)KeyAction.Guard2)) {
                _lastGuardCast[actor.EntityId] = now;
            }
            if(actor is IBattleNpc) {
                //attempt to retrieve owner in case of pet (summoner)
                var owner = _plugin.ObjectTable.SearchByEntityId(actor?.OwnerId ?? 0);
                actorNameId = (actor as IBattleNpc)!.NameId;
                if(owner is IPlayerCharacter) {
                    actor = owner;
                    isPet = true;
                }
            }

            //Special case handle:
            //Player replaced a shield status with another shield
            //As of Dawntrail, only Pictomancer's converting Tempera Coat into Tempera Grassa will have this interaction
            //This is needed for proper shield absorption calculation
            if(actor is IPlayerCharacter && !isPet && ShieldData.ReplacedByAction.TryGetValue(actionId, out uint replacedBarrier)) {
                _shieldTracker.Replaced(actor.EntityId, replacedBarrier);
            }

            string? actorWorld = null;
            PlayerAlias? actorAlias = null;
            ActionEvent? actionEvent = null;
            if(actor is IPlayerCharacter) {
                actorWorld = _plugin.DataManager.GetExcelSheet<World>().GetRow((actor as IPlayerCharacter)!.HomeWorld.RowId).Name.ToString();
                actorAlias = (PlayerAlias)$"{(actor as IPlayerCharacter)!.Name} {actorWorld}";
                actionEvent = new(now, actionId, actorAlias) {
                    Variation = effectHeader->AnimationVariation,
                    NameIdActor = actorNameId,
                    Snapshots = new() {
                        {actorAlias, new(actor as IBattleChara) }
                    }
                };
                //the first packet is only the animation. the circle appears with the second, ~1s later (SGE, SCH) or ~2s (PCT)
                //moving Mesotes right as it expires does nothing, the status is already gone
                bool tooLate = actionId == (uint)LimitBreak.Mesotes2 && !((IPlayerCharacter)actor).StatusList.Any(x => x.StatusId == PersistentAreaEffectData.Circles[actionId].Status);
                if(!isPet && !tooLate && effectHeader->AnimationVariation != 0 && PersistentAreaEffectData.Circles.ContainsKey(actionId) && _replayRecorder is { } recorder && !(_currentMatch?.IsCompleted ?? true)) {
                    //the caster may have moved since. Doton has no position but is always under the ninja
                    var position = targetPos != null && actionId != PersistentAreaEffectData.Doton ? *targetPos : actor.Position;
                    recorder.AddLimitCircle(actorAlias, actionId, (float)(now - recorder.Start).TotalSeconds, position.X, position.Z);
                    Plugin.Log2.Debug($"ground circle: {spell.Name} {actionId} at {position} caster: {actor.Position} variation: {effectHeader->AnimationVariation}");
                }
            }

            TargetedActionAnalytics targetedActionAnalytics = new() {
                Casts = effectHeader->AnimationVariation == 0 ? 1 : 0,
            };
            Dictionary<string, ActionAnalytics> playerActionAnalytics = new();
            Dictionary<uint, ActionAnalytics> nameIdActionAnalytics = new();
            List<string> keyTargets = [];
            uint keyStatus = 0;
            uint keyVulnerability = 0;
            bool keyDisplaced = false;
            HashSet<uint>? targetEntityIds = null;
            if(_castTargets != null) {
                if(!_castTargets.TryGetValue(actor.EntityId, out var actionMap)) {
                    actionMap = new Dictionary<ushort, HashSet<uint>>();
                    _castTargets[actor.EntityId] = actionMap;
                }

                if(!actionMap.TryGetValue(actionId, out targetEntityIds)) {
                    targetEntityIds = new HashSet<uint>();
                    actionMap[actionId] = targetEntityIds;
                } else if(effectHeader->AnimationVariation == 0) {
                    targetEntityIds.Clear();
                }
            }

            for(var i = 0; i < targets; i++) {
                var actionTargetId = (uint)(effectTrail[i] & uint.MaxValue);
                var target = _plugin.ObjectTable.SearchByEntityId(actionTargetId);
                if(target is not IBattleChara || (target as IBattleChara) is null) continue;
                string? targetWorld = null;
                PlayerAlias? targetAlias = null;
                var targetSnapshot = new BattleCharaSnapshot(target as IBattleChara);
                uint targetDamage = 0;
                uint plainDamage = 0;
                bool wasHit = false;
                int nullifiedHits = 0;
                uint controlStatus = 0;
                uint vulnerabilityStatus = 0;
                bool displaced = false;

                //setup action analytics
                ActionAnalytics? actionAnalytics = null;
                if(target is IPlayerCharacter) {
                    targetWorld = _plugin.DataManager.GetExcelSheet<World>().GetRow((target as IPlayerCharacter)!.HomeWorld.RowId).Name.ToString();
                    targetAlias = (PlayerAlias)$"{(target as IPlayerCharacter)!.Name} {targetWorld}";
                    if(!playerActionAnalytics.TryGetValue(targetAlias, out actionAnalytics)) {
                        actionAnalytics = new();
                        playerActionAnalytics.TryAdd(targetAlias, actionAnalytics);
                    }
                } else if(target is IBattleNpc) {
                    if(!nameIdActionAnalytics.TryGetValue((target as IBattleNpc)!.NameId, out actionAnalytics)) {
                        actionAnalytics = new();
                        nameIdActionAnalytics.TryAdd((target as IBattleNpc)!.NameId, actionAnalytics);
                    }
                }

                //add unique target
                if(targetEntityIds?.Add(target.EntityId) ?? false) {
                    targetedActionAnalytics.Targets++;
                    actionAnalytics.Impacts = 1;
                }

                //Plugin.Log2.Debug($"{target.Name} HP: {playerSnapshot.CurrentHP}/{playerSnapshot.MaxHP} MP: {playerSnapshot.CurrentMP}/{playerSnapshot.MaxMP} shields: {playerSnapshot.ShieldPercents}");
                //string statuses = "";
                //foreach(var status in playerSnapshot.Statuses) {
                //    var data = _plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>().GetRow(status.StatusId);
                //    statuses += $"{data.Name}:{status.StatusId}:{status.Param}:{status.RemainingTime} ";
                //}
                //Plugin.Log2.Debug(statuses);

                for(var j = 0; j < 8; j++) {
                    ref var actionEffect = ref effectArray[i].Effects[j];
                    if(actionEffect.Type == 0)
                        continue;
                    //kek!
                    uint amount = actionEffect.Value;
                    if((actionEffect.Param4 & 0x40) == 0x40) {
                        amount += (uint)actionEffect.Param3 << 16;
                    }
                    //check for reflected effects onto the caster: chiten, lifesteal, etc.
                    bool isReflected = (actionEffect.Param4 & 0x80) == 0x80;
                    ActionAnalytics? reflectedActionAnalytics = null;
                    if(isReflected) {
                        if(actorAlias != null) {
                            if(!playerActionAnalytics.TryGetValue(actorAlias, out reflectedActionAnalytics)) {
                                reflectedActionAnalytics = new() {
                                    Impacts = 1
                                };
                                playerActionAnalytics.TryAdd(actorAlias, reflectedActionAnalytics);
                            }
                        } else if(actorNameId != null) {
                            if(!nameIdActionAnalytics.TryGetValue((uint)actorNameId, out reflectedActionAnalytics)) {
                                reflectedActionAnalytics = new() {
                                    Impacts = 1
                                };
                                nameIdActionAnalytics.TryAdd((uint)actorNameId, reflectedActionAnalytics);
                            }
                        }
                    }
                    if(_plugin.DebugMode) {
                        Plugin.Log2.Debug($"{target?.Name} was hit by {actionEffect.Type} p0: {actionEffect.Param0} p1: {actionEffect.Param1} p2: {actionEffect.Param2} " +
                        $"p3: {actionEffect.Param3} p4: {actionEffect.Param4} value: {actionEffect.Value} amount: {amount}");
                    }
                    switch((ActionEffectType)actionEffect.Type) {
                        case ActionEffectType.Damage:
                        case ActionEffectType.BlockedDamage:
                        case ActionEffectType.ParriedDamage:
                            if(isReflected) {
                                reflectedActionAnalytics!.Damage += amount;
                            } else {
                                actionAnalytics.Damage += amount;
                                targetDamage += amount;
                                //nullified hits don't touch the shield
                                wasHit |= !MitigationData.IsNullified(actionEffect.Param0, amount);
                                if(MitigationData.IsNullified(actionEffect.Param0, amount)) {
                                    nullifiedHits++;
                                } else if(MitigationData.IsPlainHit(actionEffect.Param0, amount)) {
                                    plainDamage += amount;
                                }
                            }
                            break;
                        case ActionEffectType.Heal:
                            if(isReflected) {
                                reflectedActionAnalytics!.Heal += amount;
                                ////sacred claim exempt damage
                                //if((target as IBattleChara).StatusList.Any(x => x.StatusId == 3025) && amount == 3000) {

                                //}
                            } else {
                                actionAnalytics.Heal += amount;
                            }
                            if(isReflected && amount == HealingData.SacredClaimHeal && HasStatus(target, HealingData.SacredClaim)) {
                                AddHealing(target.EntityId, HealingData.SacredClaim + HealingData.StatusOffset, amount, MissingHP(actor));
                            } else {
                                AddHealing(casterEntityId, actionId, amount, MissingHP(isReflected ? actor : target));
                                if(HealingData.ReducibleActions.Contains(actionId)) {
                                    AddHealingReduced(amount, ReadHealingDown(isReflected ? actor : target));
                                }
                            }
                            break;
                        case ActionEffectType.MpGain:
                            if(isReflected) {
                            reflectedActionAnalytics!.MPGain += amount;
                            } else {
                                actionAnalytics.MPGain += amount;
                            }
                            break;
                        case ActionEffectType.MpLoss:
                            if(isReflected) {
                                reflectedActionAnalytics!.MPDrain += amount;
                            } else {
                                actionAnalytics.MPDrain += amount;
                            }
                            break;
                        case ActionEffectType.ApplyStatusEffectTarget:
                            if(!isReflected) {
                                actionAnalytics.StatusHits++;
                                if(KeyActionData.HardControl.Contains(actionEffect.Value)
                                    || (controlStatus == 0 && KeyActionData.SoftControl.Contains(actionEffect.Value))) {
                                    controlStatus = actionEffect.Value;
                                } else if(vulnerabilityStatus == 0 && KeyActionData.Vulnerabilities.Contains(actionEffect.Value)) {
                                    vulnerabilityStatus = actionEffect.Value;
                                }
                            }
                            break;
                        default:
                            if(KeyActionData.IsDisplacement((byte)actionEffect.Type)) {
                                displaced = true;
                            }
                            break;
                        case ActionEffectType.StatusNoEffect:
                        case ActionEffectType.FullResistStatus:
                            if(!isReflected) {
                                actionAnalytics.StatusMisses++;
                            }
                            break;
                    }
                }

                if(wasHit && target is IPlayerCharacter && target.EntityId != actor.EntityId) {
                    _shieldHits.Add(target.EntityId, ResolvePlayerSource(actor.EntityId), targetDamage, now);
                }
                if(targetDamage > 0 && target is IPlayerCharacter && target.EntityId != actor.EntityId) {
                    AddMitigation(actor, isPet, (IBattleChara)target, targetDamage);
                    AddAmplification(actor, isPet, (IBattleChara)target, targetDamage);
                }
                if(target is IPlayerCharacter && target.EntityId != actor.EntityId) {
                    if(nullifiedHits > 0) {
                        AddNullifiedMitigation((IBattleChara)target, actionId);
                    } else if(plainDamage > 0 && plainDamage == targetDamage) {
                        var seen = _seenDamage.GetValueOrDefault(actionId);
                        _seenDamage[actionId] = (seen.Damage + plainDamage, seen.Hits + 1);
                    }
                }
                if(actorAlias != null && targetAlias != null && !isPet && target.EntityId != actor.EntityId) {
                    if(KeyActionData.GuardCrackActions.Contains(actionId)) {
                        _guardCrackHits.RemoveAll(x => (now - x.Time).TotalSeconds > KeyActionData.GuardCrackSeconds);
                        _guardCrackHits.Add((now, actorAlias, actionId, target.EntityId, effectHeader->AnimationLock < KeyActionData.UseAnimationLock));
                    }
                    if(KeyActionData.Amplifications.TryGetValue(actionId, out var amplifies)) {
                        if(amplifies != KeyActionData.SaberDanceStatus) keyTargets.Add(targetAlias);
                    } else if(KeyActionData.Defensives.Contains(actionId)) {
                        keyTargets.Add(targetAlias);
                    } else if(controlStatus != 0 || displaced) {
                        keyTargets.Add(targetAlias);
                        if(KeyActionData.HardControl.Contains(controlStatus) || keyStatus == 0) {
                            keyStatus = controlStatus;
                        }
                        keyDisplaced |= displaced;
                    } else if(vulnerabilityStatus != 0) {
                        keyTargets.Add(targetAlias);
                        if(keyVulnerability == 0) keyVulnerability = vulnerabilityStatus;
                    }
                }

                //snapshots for limit breaks
                if(actionEvent != null) {
                    if(targetAlias != null) {
                        actionEvent.Snapshots?.TryAdd(targetAlias, targetSnapshot);
                        actionEvent.PlayerTargets.Add(targetAlias);
                    } else if(target is IBattleNpc) {
                        var npcTarget = target as IBattleNpc;
                        //var bnpcName = _plugin.DataManager.GetExcelSheet<BNpcName>(ClientLanguage.English).GetRow(npcTarget.NameId);
                        actionEvent.NameIdTargets.Add(npcTarget.NameId);
                    } else {
                        Plugin.Log2.Warning($"{spell.Name} cast on unknown entity {target?.Name}");
                        continue;
                    }
                }
            }
            targetedActionAnalytics.PlayerAnalytics = playerActionAnalytics;
            targetedActionAnalytics.NameIdAnalytics = nameIdActionAnalytics;

            if(_currentMatchTimeline != null && !_scoreboardPayloadReceived) {
                if(actorAlias != null && _currentMatchTimeline.PlayerTargetedActionAnalytics != null) {
                    _currentMatchTimeline.PlayerTargetedActionAnalytics?.TryAdd(actorAlias, new());
                    _currentMatchTimeline.PlayerTargetedActionAnalytics?[actorAlias].TryAdd(actionId, new());
                    _currentMatchTimeline.PlayerTargetedActionAnalytics![actorAlias][actionId] += targetedActionAnalytics;
                } else if(actorNameId != null && _currentMatchTimeline.NameIdTargetedActionAnalytics != null) {
                    _currentMatchTimeline.NameIdTargetedActionAnalytics?.TryAdd((uint)actorNameId, new());
                    _currentMatchTimeline.NameIdTargetedActionAnalytics?[(uint)actorNameId].TryAdd(actionId, new());
                    _currentMatchTimeline.NameIdTargetedActionAnalytics![(uint)actorNameId][actionId] += targetedActionAnalytics;
                }
            }

            if(actorAlias != null && !isPet && !CombatHelper.IsLimitBreak(actionId)) {
                if(actionId == KeyActionData.FanDance) {
                    keyTargets = OthersWithStatus(KeyActionData.FanDanceStatus, casterEntityId);
                }
                var keyEvent = AddKeyAction(now, actionId, actorAlias, keyTargets, keyStatus, keyDisplaced, keyVulnerability);
                if(keyEvent != null && keyEvent.Kind == KeyActionKind.Amplification && keyEvent.StatusId == KeyActionData.SaberDanceStatus) {
                    _saberDances[casterEntityId] = (now, keyEvent);
                }
            }

            if(CombatHelper.IsLimitBreak(actionId) && actionEvent != null) {
                if(!_plugin.DebugMode) {
                    Plugin.Log2.Debug($"{actor?.Name} cast {spell.Name} {actionId} targets: {targets} display: {effectHeader->ActionType} " +
                    $"hidden anim: {effectHeader->SourceSequence} counter: {effectHeader->GlobalSequence} rotation: {effectHeader->RotationInt} variation: {effectHeader->AnimationVariation}");
                }
                if(effectHeader->AnimationVariation == 0) {
                    _currentMatchTimeline?.LimitBreakCasts?.Add(actionEvent);
                } else if(effectHeader->AnimationVariation == 2) {
                    _currentMatchTimeline?.LimitBreakEffects?.Add(actionEvent);
                } else {
                    Plugin.Log2.Warning($"{spell.Name} unknown variation: {effectHeader->AnimationVariation}");
                }
            }
        } finally {
            _processPacketActionEffectHook!.Original(casterEntityId, casterPtr, targetPos, effectHeader, effectArray, effectTrail);
        }
    }

    private unsafe void ProcessHoTDoTDetour(IntPtr targetStatusManager, IntPtr targetObj, uint statusId, uint enum1, int amount, uint sourceEntityId, int enum2) {
        try {
            if(!_plugin.DebugMode && !IsMatchInProgress()) {
                return;
            }
            uint? sourceNameId = null;
            var source = _plugin.ObjectTable.SearchByEntityId(sourceEntityId);
            var target = _plugin.ObjectTable.CreateObjectReference(targetObj);
            var status = _plugin.DataManager.GetExcelSheet<Status>().GetRow(statusId);
            if(source is IBattleNpc) {
                //attempt to retrieve owner in case of pet (summoner)
                var owner = _plugin.ObjectTable.SearchByEntityId(source?.OwnerId ?? 0);
                sourceNameId = (source as IBattleNpc)!.NameId;
                if(owner is IPlayerCharacter) {
                    source = owner;
                }
            }
            string? actorWorld = null;
            PlayerAlias? actorAlias = null;
            ActionEvent? actionEvent = null;
            if(source is IPlayerCharacter) {
                actorWorld = _plugin.DataManager.GetExcelSheet<World>().GetRow((source as IPlayerCharacter)!.HomeWorld.RowId).Name.ToString();
                actorAlias = (PlayerAlias)$"{(source as IPlayerCharacter)!.Name} {actorWorld}";
            }

            //p3 = 1306 for sole survivor hp+mp, 3111 for haimatinon, 3104 for microcosmos
            //enum1: 4 = heal, 3 = damage, 11 = mp gain
            //enum2: 0 = beneficial, -1 = detrimental
            if(_plugin.DebugMode) {
                Plugin.Log2.Debug($"hot/dot detected! p1: 0x{targetStatusManager:X2} p2: 0x{targetObj:X2}, p3: {statusId}, p4: {enum1}, p5: {amount}, p6: 0x{sourceEntityId:X2}, p7: {enum2}");
                var effect = enum1 switch {
                    3 => "DoT",
                    4 => "HoT",
                    5 => "MP",
                    _ => "???"
                };
                Plugin.Log2.Debug($"{source?.Name} to {target?.Name} {effect} {status.Name} {amount}");
            }

            if(enum1 == 0x3 && target is IPlayerCharacter) {
                _shieldHits.Add(target.EntityId, ResolvePlayerSource(sourceEntityId), (uint)Math.Max(0, amount), DateTime.UtcNow);
            }
            if(enum1 == 0x3 && amount > 0 && target != null) {
                _lastDamageTick = (target.EntityId, DateTime.UtcNow, amount);
            }
            if(enum1 == 0x4 && amount > 0) {
                double missing = MissingHP(target);
                //damage ticks arrive just before the heal tick
                if(target != null && target.EntityId == _lastDamageTick.Target && target is ICharacter { CurrentHp: > 0 }
                    && (DateTime.UtcNow - _lastDamageTick.Time).TotalMilliseconds < 50) {
                    missing += _lastDamageTick.Amount;
                }
                if(statusId == 0) {
                    AddTickHealing(target, amount, missing);
                } else if(statusId != HealingData.SoleSurvivor) {
                    AddHealing(sourceEntityId, statusId + HealingData.StatusOffset, amount, missing);
                    if(target != null && HealingData.OwnTicks.Contains(statusId)) {
                        AddHealingReduced(amount, TickReductions(target, statusId, sourceEntityId));
                    }
                }
            }

            if(statusId != 0) {
                TargetedActionAnalytics targetedActionAnalytics = new() {
                    Casts = 1,
                    Targets = 1,
                };
                ActionAnalytics actionAnalytics = new() {
                    Impacts = 1
                };
                switch(enum1) {
                    case 0x3:
                        actionAnalytics.Damage = amount;
                        break;
                    case 0x4:
                        actionAnalytics.Heal = amount;
                        break;
                    case 0xB:
                        actionAnalytics.MPGain = amount;
                        break;
                }

                if(target is IPlayerCharacter) {
                    var targetWorld = _plugin.DataManager.GetExcelSheet<World>().GetRow((target as IPlayerCharacter)!.HomeWorld.RowId).Name.ToString();
                    var targetAlias = (PlayerAlias)$"{(target as IPlayerCharacter)!.Name} {targetWorld}";
                    targetedActionAnalytics.PlayerAnalytics.Add(targetAlias, actionAnalytics);
                } else if(target is IBattleNpc) {
                    targetedActionAnalytics.NameIdAnalytics.Add((target as IBattleNpc)!.NameId, actionAnalytics);
                }

                if(_currentMatchTimeline != null && !_scoreboardPayloadReceived) {
                    //if(actorAlias != null && _currentMatchTimeline.PlayerTargetedStatusAnalytics != null) {
                    //    _currentMatchTimeline.PlayerTargetedStatusAnalytics?.TryAdd(actorAlias, new());
                    //    _currentMatchTimeline.PlayerTargetedStatusAnalytics?[actorAlias].TryAdd(statusId, new());
                    //    _currentMatchTimeline.PlayerTargetedStatusAnalytics![actorAlias][statusId] += targetedActionAnalytics;
                    //} else if(sourceNameId != null && _currentMatchTimeline.NameIdTargetedStatusAnalytics != null) {
                    //    _currentMatchTimeline.NameIdTargetedStatusAnalytics?.TryAdd((uint)sourceNameId, new());
                    //    _currentMatchTimeline.NameIdTargetedStatusAnalytics?[(uint)sourceNameId].TryAdd(statusId, new());
                    //    _currentMatchTimeline.NameIdTargetedStatusAnalytics![(uint)sourceNameId][statusId] += targetedActionAnalytics;
                    //}
                    if(actorAlias != null && _currentMatchTimeline.PlayerTargetedStatusAnalytics != null) {
                        var dict = _currentMatchTimeline.PlayerTargetedStatusAnalytics;
                        if(!dict.TryGetValue(actorAlias, out var statusDict)) {
                            statusDict = [];
                            dict[actorAlias] = statusDict;
                        }
                        if(!statusDict.TryGetValue(statusId, out var analytics)) {
                            analytics = new TargetedActionAnalytics();
                            statusDict[statusId] = analytics;
                        }
                        statusDict[statusId] += targetedActionAnalytics;
                    } else if(sourceNameId != null && _currentMatchTimeline.NameIdTargetedStatusAnalytics != null) {
                        var dict = _currentMatchTimeline.NameIdTargetedStatusAnalytics;
                        uint key = (uint)sourceNameId;
                        if(!dict.TryGetValue(key, out var statusDict)) {
                            statusDict = [];
                            dict[key] = statusDict;
                        }
                        if(!statusDict.TryGetValue(statusId, out var analytics)) {
                            analytics = new TargetedActionAnalytics();
                            statusDict[statusId] = analytics;
                        }
                        statusDict[statusId] += targetedActionAnalytics;
                    }
                }
            }

        } finally {
            _processHoTDoTHook.Original(targetStatusManager, targetObj, statusId, enum1, amount, sourceEntityId, enum2);
        }
    }

    private void CCMatchEnd101Detour(IntPtr p1, IntPtr p2, IntPtr p3, uint p4) {
        _plugin.Log.Debug("Match end detour occurred.");
#if DEBUG
        _plugin.Functions.CreateByteDump(p2, 0x400, "cc_match_results");
#endif
        _scoreboardPayloadReceived = true;
        if(_replayRecorder != null) Plugin.Log2.Information(_replayRecorder.DescribeLimitGauges());
        if(_replayRecorder?.DescribeGold() is { } gold) Plugin.Log2.Information(gold);

        CrystallineConflictResultsPacket resultsPacket;
        unsafe {
            resultsPacket = *(CrystallineConflictResultsPacket*)p2;
        }
        var matchEndTask = _plugin.DataQueue.QueueDataOperation(async () => {
            if(ProcessMatchResults(resultsPacket)) {
                await _plugin.CCCache.UpdateMatch(_currentMatch!);
                if(_currentMatchTimeline != null) {
                    if(_replayRecorder != null) _currentMatchTimeline.Replay = _replayRecorder.Snapshot();
                    await _plugin.Storage.UpdateCCTimeline(_currentMatchTimeline);
                }
                _ = _plugin.WindowManager.RefreshCCWindow();
            }
        });
        //matchEndTask.Result.ContinueWith(t => _plugin.WindowManager.RefreshCCWindow());
        _ccMatchEndHook.Original(p1, p2, p3, p4);
    }

    private void CCMatchEndSpectatorDetour(IntPtr p1, IntPtr p2, IntPtr p3, uint p4) {
        _plugin.Log.Debug("Spectated match end detour occurred.");
#if DEBUG
        _plugin.Functions.CreateByteDump(p2, 0x400, "spectated_cc_match_results");
#endif
        _scoreboardPayloadReceived = true;
        if(_replayRecorder != null) Plugin.Log2.Information(_replayRecorder.DescribeLimitGauges());
        if(_replayRecorder?.DescribeGold() is { } gold) Plugin.Log2.Information(gold);

        CrystallineConflictResultsPacket resultsPacket;
        unsafe {
            resultsPacket = *(CrystallineConflictResultsPacket*)p2;
        }
        var matchEndTask = _plugin.DataQueue.QueueDataOperation(async () => {
            if(ProcessMatchResults(resultsPacket)) {
                await _plugin.CCCache.UpdateMatch(_currentMatch!);
                if(_currentMatchTimeline != null) {
                    if(_replayRecorder != null) _currentMatchTimeline.Replay = _replayRecorder.Snapshot();
                    await _plugin.Storage.UpdateCCTimeline(_currentMatchTimeline);
                }
                _ = _plugin.WindowManager.RefreshCCWindow();
            }
        });
        //matchEndTask.Result.ContinueWith(t => _plugin.WindowManager.RefreshCCWindow());
        _ccMatchEndSpectatorHook.Original(p1, p2, p3, p4);
    }

    private void OnTerritoryChanged(uint territoryId) {
        var dutyId = _plugin.GameState.GetCurrentDutyId();
        _plugin.Log.Debug($"Territory changed: {territoryId}, Current duty: {dutyId}");
        if(MatchHelper.CrystallineConflictMapLookup.ContainsKey(territoryId)) {
            StartMatch();
        } else if(IsMatchInProgress()) {
            _plugin.DataQueue.QueueDataOperation(async () => {
                _plugin.Functions._opcodeMatchCount++;
                if(_currentMatchTimeline != null) {
                    if(_replayRecorder != null) _currentMatchTimeline.Replay = _replayRecorder.Snapshot();
                    await _plugin.Storage.UpdateCCTimeline(_currentMatchTimeline);
                }
                _currentMatch = null;
                _currentMatchTimeline = null;
                //_plugin.WindowManager.Refresh();
            });
        }
    }

    //returns true if successfully processed
    private bool ProcessMatchResults(CrystallineConflictResultsPacket resultsPacket) {
        if(!IsMatchInProgress()) {
            _plugin.Log.Error("trying to process match results on no match!");
            return false;
            //fallback for case where you load into a game after the match has completed creating a new match
            //this will trigger if you load in after a disconnect as the match as ending...
        } else if((DateTime.UtcNow - _currentMatch!.DutyStartTime).TotalSeconds < 10) {
            _plugin.Log.Error("double match detected.");
            return false;
        }

        _plugin.Log.Information("CC match has ended.");

        CrystallineConflictPostMatch postMatch = new();
        _currentMatch.LocalPlayer ??= _plugin.GameState.CurrentPlayer;
        _currentMatch.DataCenter ??= _plugin.GameState.DataCenterName;

        //set teams
        CrystallineConflictTeam teamAstra = new() {
            TeamName = CrystallineConflictTeamName.Astra,
            Progress = resultsPacket.AstraProgress / 10f,
        };
        CrystallineConflictPostMatchTeam teamAstraPost = new() {
            TeamName = CrystallineConflictTeamName.Astra,
            TeamStats = new(),
            Progress = resultsPacket.AstraProgress / 10f
        };
        CrystallineConflictPostMatchTeam teamUmbraPost = new() {
            TeamName = CrystallineConflictTeamName.Umbra,
            TeamStats = new(),
            Progress = resultsPacket.UmbraProgress / 10f
        };
        CrystallineConflictTeam teamUmbra = new() {
            TeamName = CrystallineConflictTeamName.Umbra,
            Progress = resultsPacket.UmbraProgress / 10f,
        };
        _currentMatch.Teams.Add(teamAstra.TeamName, teamAstra);
        _currentMatch.Teams.Add(teamUmbra.TeamName, teamUmbra);
        postMatch.Teams.Add(teamAstraPost.TeamName, teamAstraPost);
        postMatch.Teams.Add(teamUmbraPost.TeamName, teamUmbraPost);

        //set duration
        postMatch.MatchDuration = TimeSpan.FromSeconds(resultsPacket.MatchLength);
        _currentMatch.MatchEndTime = DateTime.UtcNow;
        _currentMatch.MatchStartTime = _currentMatch.MatchEndTime - postMatch.MatchDuration;

        //set rank change
        postMatch.RankBefore = new() {
            Tier = (ArenaTier)resultsPacket.ColosseumMatchRankIdBefore,
            Riser = resultsPacket.RiserBefore,
            Stars = resultsPacket.StarsBefore,
            Credit = resultsPacket.CreditBefore
        };
        postMatch.RankAfter = new() {
            Tier = (ArenaTier)resultsPacket.ColosseumMatchRankIdAfter,
            Riser = resultsPacket.RiserAfter,
            Stars = resultsPacket.StarsAfter,
            Credit = resultsPacket.CreditAfter
        };

        //set player stats
        for(int i = 0; i < resultsPacket.PlayerSpan.Length; i++) {
            var player = resultsPacket.PlayerSpan[i];
            //missing player?
            if(player.ClassJobId == 0) {
                _plugin.Log.Warning("invalid/missing player result.");
                continue;
            }

            CrystallineConflictPostMatchRow playerStats = new() {
                Team = player.Team == 0 ? CrystallineConflictTeamName.Astra : CrystallineConflictTeamName.Umbra,
                Job = PlayerJobHelper.GetJobFromName(_plugin.DataManager.GetExcelSheet<ClassJob>()?.GetRow(player.ClassJobId).NameEnglish.ToString() ?? ""),
                PlayerRank = new PlayerRank() {
                    Tier = (ArenaTier)player.ColosseumMatchRankId
                },
                Kills = player.Kills,
                Deaths = player.Deaths,
                Assists = player.Assists,
                DamageDealt = player.DamageDealt,
                DamageTaken = player.DamageTaken,
                HPRestored = player.HPRestored,
                TimeOnCrystal = TimeSpan.FromSeconds(player.TimeOnCrystal),
            };
            unsafe {
                playerStats.Player = (PlayerAlias)$"{MemoryService.ReadString(player.PlayerName, 32)} {_plugin.DataManager.GetExcelSheet<World>()?.GetRow(player.WorldId).Name}";
            }

            //add to team
            var playerTeam = playerStats.Team == CrystallineConflictTeamName.Astra ? teamAstra : teamUmbra;
            var newPlayer = new CrystallineConflictPlayer() {
                Alias = playerStats.Player,
                Job = playerStats.Job,
                ClassJobId = player.ClassJobId,
                Rank = playerStats.PlayerRank,
                //AccountId = player.AccountId,
                //ContentId = player.ContentId,
            };
            //set player riser from intro
            if(_currentMatch.IntroPlayerInfo?.ContainsKey(newPlayer.Alias) ?? false) {
                newPlayer.Rank.Riser = _currentMatch.IntroPlayerInfo[newPlayer.Alias].Rank?.Riser;
            }
            playerTeam.Players.Add(newPlayer);

            //add to team stats
            var playerTeamPost = playerStats.Team == CrystallineConflictTeamName.Astra ? teamAstraPost : teamUmbraPost;
            playerTeamPost.PlayerStats.Add(playerStats);
            playerTeamPost.TeamStats.Kills += playerStats.Kills;
            playerTeamPost.TeamStats.Deaths += playerStats.Deaths;
            playerTeamPost.TeamStats.Assists += playerStats.Assists;
            playerTeamPost.TeamStats.DamageDealt += playerStats.DamageDealt;
            playerTeamPost.TeamStats.DamageTaken += playerStats.DamageTaken;
            playerTeamPost.TeamStats.HPRestored += playerStats.HPRestored;
            playerTeamPost.TeamStats.TimeOnCrystal += playerStats.TimeOnCrystal;
        }

        //add players who left match. omit ones with incomplete name or blacklisted name as a failsafe
        foreach(var introPlayer in _currentMatch.IntroPlayerInfo?
            .Where(x => !x.Value.Alias.FullName.Contains('.') 
            && !Regex.IsMatch(x.Value.Alias.Name, @"\d+") 
            && !x.Value.Alias.Equals("")
            && !x.Value.Alias.HomeWorld.Equals("Unknown", StringComparison.OrdinalIgnoreCase)) ?? []) {
            bool isFound = false;
            foreach(var team in _currentMatch.Teams) {
                foreach(var player in team.Value.Players) {
                    if(player.Alias.Equals(introPlayer.Value.Alias)) {
                        isFound = true;
                        break;
                    }
                }
                if(isFound) {
                    break;
                }
            }
            if(!isFound) {
                try {
                    _plugin.Log.Information($"Adding missing player {introPlayer.Value.Alias} to team list...");
                    _currentMatch.Teams[(CrystallineConflictTeamName)introPlayer.Value.Team].Players.Add(introPlayer.Value);
                } catch(Exception e) {
                    if(e is NullReferenceException || e is KeyNotFoundException) {
                        _plugin.Log.Error($"Unable to add to a team: {introPlayer.Key}");
                    } else {
                        throw;
                    }
                }
            }
        }

        //set result
        if(resultsPacket.Result != 1 && resultsPacket.Result != 2) {
            postMatch.MatchWinner = CrystallineConflictTeamName.Unknown;
        }
        if(_currentMatch.IsSpectated) {
            switch(resultsPacket.Result) {
                case 1:
                    postMatch.MatchWinner = CrystallineConflictTeamName.Astra;
                    break;
                case 2:
                    postMatch.MatchWinner = CrystallineConflictTeamName.Umbra;
                    break;
                default:
                    _plugin.Log.Warning($"Unable to determine winner...draw? {resultsPacket.Result}");
                    postMatch.MatchWinner = CrystallineConflictTeamName.Unknown;
                    break;
            }
        } else {
            switch(resultsPacket.Result) {
                case 1:
                    postMatch.MatchWinner = _currentMatch.LocalPlayerTeam!.TeamName;
                    break;
                case 2:
                    postMatch.MatchWinner = _currentMatch.Teams.First(x => x.Value.TeamName != _currentMatch.LocalPlayerTeam!.TeamName).Value.TeamName;
                    break;
                default:
                    _plugin.Log.Warning($"Unable to determine winner...draw? {resultsPacket.Result}");
                    postMatch.MatchWinner = CrystallineConflictTeamName.Unknown;
                    break;
            }
        }
        _currentMatch.MatchWinner = postMatch.MatchWinner;
        _currentMatch.PostMatch = postMatch;

        _currentMatch.IsCompleted = true;
        _currentMatch.TimelineId = _currentMatchTimeline?.Id;
        return true;
    }

    private static void RecordArenaCast(ReplayRecorder recorder, IBattleNpc npc, ReplayMarkerKind kind, float time) {
        if(!npc.IsCasting || npc.TotalCastTime <= 0) return;
        float start = time - npc.CurrentCastTime;
        recorder.SeeCast(npc.GameObjectId, kind, npc.CastActionId, start, start + npc.TotalCastTime, npc.Position.X, npc.Position.Z);
    }

    //in percent
    private static unsafe Dictionary<string, byte> ReadLimitGauges(Dictionary<string, IPlayerCharacter> players) {
        Dictionary<string, byte> gauges = [];
        var director = (CrystallineConflictContentDirector*)EventFramework.Instance()->GetInstanceContentDirector();
        if(director == null || director->Players == null) return gauges;
        for(int i = 0; i < 10; i++) {
            var player = &director->Players[i];
            if(player->EntityId == 0) continue;
            foreach(var (alias, character) in players) {
                if(character.EntityId != player->EntityId) continue;
                gauges[alias] = player->LimitGauge;
                break;
            }
        }
        return gauges;
    }

    private void RecordReplay(DateTime now) {
        var recorder = _replayRecorder;
        if(recorder == null || (_currentMatch?.IsCompleted ?? true)) {
            return;
        }
        if((now - _lastReplaySample).TotalSeconds < ReplayRecorder.Interval) {
            return;
        }
        _lastReplaySample = now;
        float time = (float)(now - recorder.Start).TotalSeconds;
        Dictionary<string, IPlayerCharacter> players = [];
        string? localAlias = null;
        foreach(var obj in _plugin.ObjectTable) {
            if(obj is IPlayerCharacter pc) {
                var world = _plugin.DataManager.GetExcelSheet<World>().GetRow(pc.HomeWorld.RowId).Name.ToString();
                string alias = new PlayerAlias(pc.Name.ToString(), world);
                players[alias] = pc;
                if(pc.EntityId == _plugin.ObjectTable.LocalPlayer?.EntityId) localAlias = alias;
                recorder.AddPlayer(alias, pc.MaxHp, new(time, pc.Position.X, pc.Position.Z, pc.Rotation, pc.CurrentHp, pc.CurrentMp, pc.ShieldPercentage));
                recorder.SeeStatuses(alias, time, pc.StatusList.Select(x => x.StatusId));
                recorder.SeeElixir(alias, time, pc.IsCasting && pc.CastActionId == (uint)KeyAction.Elixir ? time - pc.CurrentCastTime : null);
            } else if(obj is IBattleNpc npc && npc.NameId == TacticalCrystalNameId) {
                recorder.AddCrystal(new(time, npc.Position.X, npc.Position.Z));
            } else if(obj is IBattleNpc arenaNpc && ArenaEventData.MarkerNpcs.TryGetValue(arenaNpc.NameId, out var npcKind)) {
                recorder.SeeMarker(arenaNpc.GameObjectId, npcKind, time, arenaNpc.Position.X, arenaNpc.Position.Z);
                RecordArenaCast(recorder, arenaNpc, ReplayMarkerKind.Cast, time);
            } else if(obj is IBattleNpc geyser && geyser.NameId == ArenaEventData.GeyserNameId) {
                if(geyser.CastActionId == ArenaEventData.SandpearlShroud) RecordArenaCast(recorder, geyser, ReplayMarkerKind.GeyserCircle, time);
            } else if(obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj && ArenaEventData.MarkerObjects.TryGetValue(obj.BaseId, out var objectKind)) {
                recorder.SeeMarker(obj.GameObjectId, objectKind, time, obj.Position.X, obj.Position.Z);
            }
        }
        recorder.EndSample(time);
        try {
            recorder.SampleLimitGauges(_plugin.GameGui, time, players, localAlias, ReadLimitGauges(players));
        } catch(Exception e) {
            Plugin.Log2.Error(e, "Error in reading limit gauges");
        }
    }

    private ShieldAnalytics? GetShieldAnalytics(uint entityId) {
        var shields = _currentMatchTimeline?.PlayerShieldAnalytics;
        if(shields == null || !_playerAliases.TryGetValue(entityId, out var alias)) {
            return null;
        }
        if(!shields.TryGetValue(alias, out var analytics)) {
            analytics = new() { Blocked = 0 };
            shields[alias] = analytics;
        }
        return analytics;
    }

    private ShieldStatusAnalytics? GetShieldStatus(uint entityId, uint statusId) {
        var analytics = GetShieldAnalytics(entityId);
        if(analytics == null || statusId == 0) {
            return null;
        }
        if(!analytics.Statuses.TryGetValue(statusId, out var status)) {
            status = new();
            analytics.Statuses[statusId] = status;
        }
        return status;
    }

    private KeyActionEvent? AddKeyAction(DateTime now, uint actionId, string actor, List<string> targets, uint controlStatus, bool displaced, uint vulnerability) {
        var events = _currentMatchTimeline?.KeyActions;
        if(events == null || _scoreboardPayloadReceived) {
            return null;
        }
        KeyActionKind kind;
        if(KeyActionData.Amplifications.TryGetValue(actionId, out var amplification)) {
            kind = KeyActionKind.Amplification;
            controlStatus = amplification;
            if(actionId == KeyActionData.StarPrismAllies) actionId = KeyActionData.StarPrism;
        } else if(KeyActionData.Defensives.Contains(actionId)) {
            kind = KeyActionKind.Defensive;
            controlStatus = 0;
        } else if(KeyActionData.GuardActions.Contains(actionId)) {
            kind = KeyActionKind.Guard;
            controlStatus = 0;
            targets = [];
        } else if(targets.Count == 0) {
            return null;
        } else if(displaced || KeyActionData.HardControl.Contains(controlStatus)) {
            kind = KeyActionKind.CrowdControl;
        } else if(controlStatus != 0) {
            kind = KeyActionKind.Hinder;
        } else {
            kind = KeyActionKind.Vulnerability;
            controlStatus = vulnerability;
        }

        //one action can arrive in several packets, one per group of targets
        KeyActionEvent? keyEvent = null;
        for(int i = events.Count - 1; i >= 0; i--) {
            if((now - events[i].Timestamp).TotalSeconds > KeyActionData.MergeSeconds) break;
            if(events[i].ActionId == actionId && events[i].Actor == actor) {
                keyEvent = events[i];
                break;
            }
        }
        if(keyEvent == null) {
            keyEvent = new(now) { ActionId = actionId, Actor = actor, Kind = kind, StatusId = controlStatus };
            events.Add(keyEvent);
        } else {
            bool wasVulnerability = keyEvent.Kind == KeyActionKind.Vulnerability;
            if(kind < keyEvent.Kind) keyEvent.Kind = kind;
            if(kind == KeyActionKind.Vulnerability) {
                //only use the debuff's status if there's nothing else
                if(wasVulnerability && keyEvent.StatusId == 0) keyEvent.StatusId = controlStatus;
            } else if(KeyActionData.HardControl.Contains(controlStatus) || keyEvent.StatusId == 0 || (wasVulnerability && controlStatus != 0)) {
                keyEvent.StatusId = controlStatus;
            }
        }
        foreach(var target in targets) {
            if(!keyEvent.Targets.Contains(target)) keyEvent.Targets.Add(target);
        }
        return keyEvent;
    }

    //credits the last Shield Smite or Chain Stratagem that landed
    private void AddGuardCrack(DateTime now, uint targetEntityId) {
        var events = _currentMatchTimeline?.KeyActions;
        if(events == null || _scoreboardPayloadReceived || !_playerAliases.TryGetValue(targetEntityId, out var target)) {
            return;
        }
        var hits = _guardCrackHits.Where(x => x.Target == targetEntityId && (now - x.Time).TotalSeconds <= KeyActionData.GuardCrackSeconds).ToList();
        if(hits.Count == 0) {
            return;
        }
        //prefer one that landed, others may still be in flight
        var hit = hits.LastOrDefault(x => x.Landed, hits[^1]);
        events.Add(new(now) {
            ActionId = hit.ActionId,
            Actor = hit.Actor,
            Kind = KeyActionKind.GuardCrack,
            StatusId = MitigationData.GuardHalved,
            Targets = [target],
        });
    }

    //merges with the previous event of the same kind if it's within mergeSeconds
    private void AddArenaEvent(DateTime now, ArenaEventKind kind, double mergeSeconds, IEnumerable<string>? players = null, uint value = 0) {
        var events = _currentMatchTimeline?.ArenaEvents;
        if(events == null || _scoreboardPayloadReceived || (_currentMatch?.IsCompleted ?? true)) {
            return;
        }
        if(mergeSeconds <= 0 || !_lastArenaEvent.TryGetValue(kind, out var arenaEvent) || (now - arenaEvent.Timestamp).TotalSeconds > mergeSeconds) {
            arenaEvent = new(now) { Kind = kind };
            events.Add(arenaEvent);
            _lastArenaEvent[kind] = arenaEvent;
        }
        foreach(var player in players ?? []) {
            if(!arenaEvent.Players.Contains(player)) arenaEvent.Players.Add(player);
        }
        arenaEvent.Value = Math.Max(arenaEvent.Value, value);
    }

    //actions used by arena NPCs
    private unsafe void RecordArenaAction(DateTime now, uint actionId, uint targets, ActionEffectHandler.TargetEffects* effectArray, GameObjectId* effectTrail) {
        if(!ArenaEventData.Actions.Contains(actionId) || _currentMatchTimeline?.ArenaEvents == null) {
            return;
        }
        List<string> all = [], damaged = [], statused = [];
        uint damage = 0;
        for(var i = 0; i < targets; i++) {
            if(_plugin.ObjectTable.SearchByEntityId((uint)(effectTrail[i] & uint.MaxValue)) is not IPlayerCharacter pc) continue;
            if(!_playerAliases.TryGetValue(pc.EntityId, out var alias)) {
                var world = _plugin.DataManager.GetExcelSheet<World>().GetRow(pc.HomeWorld.RowId).Name.ToString();
                alias = new PlayerAlias(pc.Name.ToString(), world);
            }
            all.Add(alias);
            for(var j = 0; j < 8; j++) {
                ref var actionEffect = ref effectArray[i].Effects[j];
                switch((ActionEffectType)actionEffect.Type) {
                    case ActionEffectType.Damage:
                    case ActionEffectType.BlockedDamage:
                    case ActionEffectType.ParriedDamage:
                        uint amount = actionEffect.Value;
                        if((actionEffect.Param4 & 0x40) == 0x40) {
                            amount += (uint)actionEffect.Param3 << 16;
                        }
                        if(amount > 0) {
                            if(!damaged.Contains(alias)) damaged.Add(alias);
                            damage = Math.Max(damage, amount);
                        }
                        break;
                    case ActionEffectType.ApplyStatusEffectTarget:
                        if(!statused.Contains(alias)) statused.Add(alias);
                        break;
                }
            }
        }
        switch(actionId) {
            case ArenaEventData.TurbulenceFeather:
                AddArenaEvent(now, ArenaEventKind.Turbulence, ArenaEventData.ActionSeconds, all);
                break;
            case ArenaEventData.TurbulenceLaunch:
                AddArenaEvent(now, ArenaEventKind.Turbulence, ArenaEventData.ActionSeconds);
                break;
            case ArenaEventData.WellPaid:
                AddArenaEvent(now, ArenaEventKind.PneumaticParade, ArenaEventData.ParadeSeconds);
                break;
            case ArenaEventData.TatamiTwist:
                //one packet per player thrown
                if(all.Count > 0) AddArenaEvent(now, ArenaEventKind.TatamiTwist, 0.5, all);
                break;
            case ArenaEventData.Tsujigiri:
                if(damaged.Count > 0) AddArenaEvent(now, ArenaEventKind.Tsujigiri, ArenaEventData.ActionSeconds, damaged);
                break;
            case ArenaEventData.Onmyojutsu:
                if(statused.Count > 0) AddArenaEvent(now, ArenaEventKind.Onmyojutsu, ArenaEventData.ActionSeconds, statused);
                break;
            case ArenaEventData.HundredThousandNeedles:
                AddArenaEvent(now, ArenaEventKind.Sabotender, ArenaEventData.ActionSeconds, damaged, damage);
                break;
            case ArenaEventData.TherapeuticNeedles:
                AddArenaEvent(now, ArenaEventKind.Acutender, ArenaEventData.ActionSeconds, statused);
                break;
            case ArenaEventData.Landslip:
                AddArenaEvent(now, ArenaEventKind.Antlion, ArenaEventData.AntlionSeconds);
                break;
            case ArenaEventData.Devour:
                AddArenaEvent(now, ArenaEventKind.Antlion, ArenaEventData.AntlionSeconds, damaged);
                break;
        }
    }

    //bombs and feathers spawning
    private void ScanArenaNpcs(DateTime now) {
        if(_currentMatchTimeline?.ArenaEvents == null || (now - _lastArenaScan).TotalSeconds < 0.2) {
            return;
        }
        _lastArenaScan = now;
        foreach(var obj in _plugin.ObjectTable) {
            if(obj is not IBattleNpc npc) continue;
            if(npc.NameId == ArenaEventData.BombCoreNameId) {
                AddArenaEvent(now, ArenaEventKind.Eruption, ArenaEventData.WaveSeconds);
            } else if(npc.NameId == ArenaEventData.FeatherNameId) {
                AddArenaEvent(now, ArenaEventKind.Feathers, ArenaEventData.WaveSeconds);
            }
        }
    }

    private uint ResolvePlayerSource(uint source) {
        if(_playerAliases.ContainsKey(source)) return source;
        //credit pets and turrets to their owner
        uint owner = _plugin.ObjectTable.SearchByEntityId(source)?.OwnerId ?? 0;
        return _playerAliases.ContainsKey(owner) ? owner : 0;
    }

    private void ReadMitigationStatuses(IBattleChara chara, List<MitigationData.StatusOn> statuses) {
        statuses.Clear();
        foreach(var status in chara.StatusList) {
            if(MitigationData.Statuses.ContainsKey(status.StatusId)) {
                statuses.Add(new(status.StatusId, ResolvePlayerSource(status.SourceId), status.Param));
            }
        }
    }

    private void CreditMitigation(List<MitigationData.Share> shares) {
        var mitigation = _currentMatchTimeline?.PlayerMitigationAnalytics;
        if(mitigation == null) return;
        foreach(var share in shares) {
            if(!_playerAliases.TryGetValue(share.Source, out var alias)) continue;
            if(!mitigation.TryGetValue(alias, out var analytics)) {
                analytics = new();
                mitigation[alias] = analytics;
            }
            analytics.Mitigated += share.Amount;
            analytics.Statuses[share.StatusId] = analytics.Statuses.GetValueOrDefault(share.StatusId) + share.Amount;
        }
    }

    private void AddMitigation(IGameObject attacker, bool attackerIsPet, IBattleChara target, uint damage) {
        if(_currentMatchTimeline?.PlayerMitigationAnalytics == null || _scoreboardPayloadReceived) {
            return;
        }
        ReadMitigationStatuses(target, _targetMitigation);
        List<MitigationData.StatusOn>? onAttacker = null;
        //pets don't have their owner's debuffs
        if(!attackerIsPet && attacker is IBattleChara attackerChara) {
            ReadMitigationStatuses(attackerChara, _attackerMitigation);
            onAttacker = _attackerMitigation;
        }
        if(_targetMitigation.Count == 0 && (onAttacker?.Count ?? 0) == 0) {
            return;
        }
        MitigationData.Split(damage, ResolvePlayerSource(attacker.EntityId), target.EntityId, _targetMitigation, onAttacker, _mitigationShares);
        CreditMitigation(_mitigationShares);
    }

    private readonly List<MitigationData.StatusOn> _targetAmplification = [];
    private readonly List<MitigationData.StatusOn> _attackerAmplification = [];
    private readonly List<MitigationData.Share> _amplificationShares = [];

    private void ReadAmplificationStatuses(IBattleChara chara, List<MitigationData.StatusOn> statuses) {
        statuses.Clear();
        foreach(var status in chara.StatusList) {
            if(AmplificationData.Statuses.ContainsKey(status.StatusId)) {
                statuses.Add(new(status.StatusId, ResolvePlayerSource(status.SourceId), status.Param));
            }
        }
    }

    //extra damage from other players' buffs and debuffs
    private void AddAmplification(IGameObject attacker, bool attackerIsPet, IBattleChara target, uint damage) {
        var amplification = _currentMatchTimeline?.PlayerAmplificationAnalytics;
        if(amplification == null || _scoreboardPayloadReceived) {
            return;
        }
        ReadAmplificationStatuses(target, _targetAmplification);
        List<MitigationData.StatusOn>? onAttacker = null;
        //pets don't have their owner's buffs
        if(!attackerIsPet && attacker is IBattleChara attackerChara) {
            ReadAmplificationStatuses(attackerChara, _attackerAmplification);
            onAttacker = _attackerAmplification;
        }
        if(_targetAmplification.Count == 0 && (onAttacker?.Count ?? 0) == 0) {
            return;
        }
        AmplificationData.Split(damage, ResolvePlayerSource(attacker.EntityId), _targetAmplification, onAttacker, _amplificationShares);
        foreach(var share in _amplificationShares) {
            if(!_playerAliases.TryGetValue(share.Source, out var alias)) continue;
            if(!amplification.TryGetValue(alias, out var analytics)) {
                analytics = new();
                amplification[alias] = analytics;
            }
            analytics.Amplified += share.Amount;
            analytics.Statuses[share.StatusId] = analytics.Statuses.GetValueOrDefault(share.StatusId) + share.Amount;
        }
    }

    private static bool HasStatus(IGameObject? obj, uint statusId) {
        if(obj is not IBattleChara chara) return false;
        foreach(var status in chara.StatusList) {
            if(status.StatusId == statusId) return true;
        }
        return false;
    }

    private List<string> OthersWithStatus(uint statusId, uint sourceEntityId) {
        List<string> players = [];
        foreach(var (entityId, alias) in _playerAliases) {
            if(entityId != sourceEntityId && _plugin.ObjectTable.SearchByEntityId(entityId) is IBattleChara chara
                && chara.StatusList.Any(x => x.StatusId == statusId && x.SourceId == sourceEntityId)) {
                players.Add(alias);
            }
        }
        return players;
    }

    //heals haven't been applied to the character yet at this point
    private static double MissingHP(IGameObject? obj) {
        if(obj is not ICharacter chara || chara.CurrentHp == 0) return 0;
        return Math.Max(0, (double)chara.MaxHp - chara.CurrentHp);
    }

    private void AddHealing(uint sourceEntityId, uint sourceKey, double amount, double missing) {
        var healing = _currentMatchTimeline?.PlayerHealingAnalytics;
        //not on the scoreboard before the gates open
        if(healing == null || !_gatesOpen || _scoreboardPayloadReceived || amount <= 0) {
            return;
        }
        if(!_playerAliases.TryGetValue(ResolvePlayerSource(sourceEntityId), out var alias)) {
            return;
        }
        if(!healing.TryGetValue(alias, out var analytics)) {
            analytics = new();
            healing[alias] = analytics;
        }
        analytics.Healed += amount;
        analytics.Sources[sourceKey] = analytics.Sources.GetValueOrDefault(sourceKey) + amount;
        analytics.EffectiveSources ??= [];
        analytics.ReducedStatuses ??= [];
        analytics.EffectiveSources[sourceKey] = analytics.EffectiveSources.GetValueOrDefault(sourceKey) + Math.Min(amount, missing);
    }

    private List<(uint Source, uint StatusId)> ReadHealingDown(IGameObject? obj) {
        _healingDown.Clear();
        if(obj is IBattleChara chara) {
            foreach(var status in chara.StatusList) {
                if(HealingData.HealingDown.Contains(status.StatusId)) {
                    _healingDown.Add((status.SourceId, status.StatusId));
                }
            }
        }
        return _healingDown;
    }

    //HoTs snapshot healing reductions when applied
    private List<(uint Source, uint StatusId)> TickReductions(IGameObject target, uint statusId, uint sourceEntityId) {
        if(_tickReductions.TryGetValue((target.EntityId, statusId, sourceEntityId), out var applied)) {
            return applied.Reductions;
        }
        //applied before we started tracking
        return ReadHealingDown(target);
    }

    private void UpdateTickReductions(IPlayerCharacter pc) {
        _ticksSeen.Clear();
        List<(uint Source, uint StatusId)>? current = null;
        foreach(var status in pc.StatusList) {
            if(!HealingData.Ticks.ContainsKey(status.StatusId) && !HealingData.OwnTicks.Contains(status.StatusId)) continue;
            var key = (pc.EntityId, status.StatusId, status.SourceId);
            _ticksSeen.Add(key);
            bool known = _tickReductions.TryGetValue(key, out var applied);
            //new or refreshed
            if(!known || status.RemainingTime > applied.Remaining + 1f) {
                current ??= [.. ReadHealingDown(pc)];
                applied.Reductions = current;
            }
            applied.Remaining = status.RemainingTime;
            _tickReductions[key] = applied;
        }
        foreach(var key in _tickReductions.Keys.Where(x => x.Item1 == pc.EntityId && !_ticksSeen.Contains(x)).ToList()) {
            _tickReductions.Remove(key);
        }
    }

    //credits lost healing to whoever applied the reduction
    private void AddHealingReduced(double amount, List<(uint Source, uint StatusId)> reductions) {
        var healing = _currentMatchTimeline?.PlayerHealingAnalytics;
        if(healing == null || !_gatesOpen || _scoreboardPayloadReceived || amount <= 0 || reductions.Count == 0) {
            return;
        }
        double share = HealingData.Reduced(amount, reductions.Count) / reductions.Count;
        foreach(var reduction in reductions) {
            if(!_playerAliases.TryGetValue(ResolvePlayerSource(reduction.Source), out var alias)) {
                continue;
            }
            if(!healing.TryGetValue(alias, out var analytics)) {
                analytics = new();
                healing[alias] = analytics;
            }
            analytics.ReducedStatuses ??= [];
            analytics.ReducedStatuses[reduction.StatusId] = analytics.ReducedStatuses.GetValueOrDefault(reduction.StatusId) + share;
        }
    }

    //the combined HoT tick has no source, so split it between the active statuses
    private void AddTickHealing(IGameObject? target, double amount, double missing) {
        if(_currentMatchTimeline?.PlayerHealingAnalytics == null || target is not IBattleChara chara) {
            return;
        }
        double weight = 0;
        foreach(var status in chara.StatusList) {
            weight += HealingData.Ticks.GetValueOrDefault(status.StatusId);
        }
        if(weight <= 0) {
            return;
        }
        foreach(var status in chara.StatusList) {
            if(HealingData.Ticks.TryGetValue(status.StatusId, out double usual)) {
                AddHealing(status.SourceId, status.StatusId + HealingData.StatusOffset, amount * usual / weight, missing * usual / weight);
                AddHealingReduced(amount * usual / weight, TickReductions(chara, status.StatusId, status.SourceId));
            }
        }
    }

    //nullified hits have no damage, so use the typical amount
    private void AddNullifiedMitigation(IBattleChara target, uint actionId) {
        if(_currentMatchTimeline?.PlayerMitigationAnalytics == null || _scoreboardPayloadReceived) {
            return;
        }
        double typical;
        if(TypicalDamageData.Actions.TryGetValue(actionId, out uint known)) {
            typical = known;
        } else if(_seenDamage.TryGetValue(actionId, out var seen) && seen.Hits > 0) {
            typical = seen.Damage / seen.Hits;
        } else {
            return;
        }
        foreach(var status in target.StatusList) {
            if(!MitigationData.Nullifying.Contains(status.StatusId)) continue;
            _mitigationShares.Clear();
            _mitigationShares.Add(new(ResolvePlayerSource(status.SourceId), status.StatusId, typical));
            CreditMitigation(_mitigationShares);
            return;
        }
    }

    //absorbed damage was mitigated too, but never shows up as a hit
    private void AddAbsorbedMitigation(uint targetEntityId, double absorbed) {
        if(_currentMatchTimeline?.PlayerMitigationAnalytics == null || absorbed <= 0) {
            return;
        }
        if(_plugin.ObjectTable.SearchByEntityId(targetEntityId) is not IBattleChara target) {
            return;
        }
        ReadMitigationStatuses(target, _targetMitigation);
        if(_targetMitigation.Count == 0) {
            return;
        }
        MitigationData.Split(absorbed, 0, targetEntityId, _targetMitigation, null, _mitigationShares);
        CreditMitigation(_mitigationShares);
    }

    private void UpdateShields(DateTime now) {
        if(_currentMatchTimeline?.PlayerShieldAnalytics == null) {
            return;
        }
        double delta = Math.Clamp((now - _lastShieldUpdate).TotalSeconds, 0, 1);
        _lastShieldUpdate = now;
        bool completed = _currentMatch?.IsCompleted ?? true;

        List<IPlayerCharacter> players = [];
        foreach(var obj in _plugin.ObjectTable) {
            if(obj is not IPlayerCharacter pc) continue;
            players.Add(pc);
            if(!_playerAliases.ContainsKey(pc.EntityId)) {
                var world = _plugin.DataManager.GetExcelSheet<World>().GetRow(pc.HomeWorld.RowId).Name.ToString();
                _playerAliases[pc.EntityId] = new PlayerAlias(pc.Name.ToString(), world);
            }
        }

        List<ShieldTracker.StatusState> statuses = [];
        //shields are filtered later
        foreach(var pc in players) {
            statuses.Clear();
            bool guardHalved = false;
            ushort hardcore = 0;
            bool heatWave = false;
            foreach(var status in pc.StatusList) {
                if(status.StatusId == 0) continue;
                if(status.StatusId == ArenaEventData.Hardcore) hardcore = Math.Max((ushort)1, status.Param);
                if(status.StatusId == ArenaEventData.HeatWave) heatWave = true;
                if(status.StatusId == MitigationData.GuardHalved) guardHalved = true;
                //more than 8 of 10s left, so not left over from the previous one
                if(status.StatusId == KeyActionData.SaberDanceStatus && status.SourceId != pc.EntityId && Math.Abs(status.RemainingTime) > 8
                    && _saberDances.TryGetValue(status.SourceId, out var dance) && (now - dance.Time).TotalSeconds < KeyActionData.SaberDanceSeconds
                    && _playerAliases.TryGetValue(pc.EntityId, out var partner) && !dance.Event.Targets.Contains(partner)) {
                    dance.Event.Targets.Add(partner);
                }
                //credit pets and turrets to their owner
                uint source = status.SourceId;
                if(!_playerAliases.ContainsKey(source)) {
                    uint owner = _plugin.ObjectTable.SearchByEntityId(source)?.OwnerId ?? 0;
                    source = _playerAliases.ContainsKey(owner) ? owner : 0;
                }
                statuses.Add(new(status.StatusId, source, status.RemainingTime, status.Param));
            }
            if(!guardHalved) {
                _guardHalved.Remove(pc.EntityId);
            } else if(_guardHalved.Add(pc.EntityId)) {
                AddGuardCrack(now, pc.EntityId);
            }
            //one stack of Hardcore per bomb core
            if(hardcore > _hardcoreStacks.GetValueOrDefault(pc.EntityId) && _playerAliases.TryGetValue(pc.EntityId, out var hardcoreAlias)) {
                AddArenaEvent(now, ArenaEventKind.BombCore, 0, [hardcoreAlias], hardcore);
            }
            _hardcoreStacks[pc.EntityId] = hardcore;
            if(!heatWave) {
                _heatWave.Remove(pc.EntityId);
            } else if(_heatWave.Add(pc.EntityId)) {
                AddArenaEvent(now, ArenaEventKind.HeatWave, ArenaEventData.HeatWaveSeconds);
            }
            UpdateTickReductions(pc);
            //shields cast before the gates open count too
            _shieldHits.Update(pc.EntityId, pc.CurrentHp, now);
            _shieldTracker.Update(pc.EntityId, pc.MaxHp, pc.CurrentHp, pc.ShieldPercentage, statuses, delta, !completed);
        }
    }

    private unsafe void OnFrameworkUpdate(IFramework framework) {
        if(!IsMatchInProgress()) {
            return;
        }
        var director = (CrystallineConflictContentDirector*)EventFramework.Instance()->GetInstanceContentDirector();
        if(director == null) {
            return;
        }
        //-1 until the match starts
        if(director->CrystalUnbindTimeRemaining != -1f) {
            _gatesOpen = true;
        }
        if(_currentMatch?.IsCompleted ?? true && (_plugin.Condition[ConditionFlag.BetweenAreas] || _plugin.Condition[ConditionFlag.BetweenAreas51])) {
            return;
        }

        var now = DateTime.UtcNow;

#if DEBUG
        if(now - _lastPrint > TimeSpan.FromSeconds(30)) {
            _lastPrint = now;
            //var x = new IntPtr((nint*)director + 0x408);
            //var y = new IntPtr(*(nint*)x);
            //Plugin.Log2.Debug($"creating cc content director dump director: 0x{new IntPtr(director):X2} 0x{x:X2} 0x{y:X2}");
            //_plugin.Functions.CreateByteDump((nint)director, 0x10000, "CCICD");
            //var x = (nint*)((nint)director + 0x408);
            //var y = (nint*)*x;
            //var z = *y;
            ////var a = *(nint*)*(nint*)((nint)director + 0x408);
            //_plugin.Functions.CreateByteDump(y, 0x10000, "CCICD_PLAYERS");
            //_plugin.Functions.CreateByteDump(y, 0x10000, "CCICD_PLAYERS");
        }
        //return;
#endif

        //rematch detection
        //this won't work for matches where the crystal literally never moves
        if(_currentMatch!.IsCompleted && director->AstraProgress == 0 && director->UmbraProgress == 0) {
            Plugin.Log2.Information("Crystalline Conflict rematch detected.");
            _currentMatch = null;
            StartMatch();
            return;
        }

        //get player intro info
        //wait for data to be initialized, with small failsafe period
        if(_currentMatch.IntroPlayerInfo == null && director->Players[0].ClassJobId != 0 && (now - _currentMatch.DutyStartTime) > TimeSpan.FromSeconds(8)) {
            Plugin.Log2.Information("Setting intro info...");
            _currentMatch.IntroPlayerInfo = new();
            for(int i = 0; i < 10; i++) {
                var player = director->Players[i];
                if(player.EntityId == 0) continue;
                var name = MemoryService.ReadString(player.Name, 64) ?? "";
                var world = _plugin.DataManager.GetExcelSheet<World>()?.GetRow(player.WorldId).Name.ToString() ?? "";
                var alias = new PlayerAlias(name, world);
                var team = (CrystallineConflictTeamName)(player.Team + 1);
                var job = PlayerJobHelper.GetJobFromName(_plugin.DataManager.GetExcelSheet<ClassJob>()?.GetRow(player.ClassJobId).NameEnglish.ToString() ?? "");
                var rank = new PlayerRank((ArenaTier)player.ColosseumMatchRankId, player.Riser);

                _currentMatch.IntroPlayerInfo.TryAdd(alias, new() {
                    Alias = alias,
                    Job = job,
                    ClassJobId = player.ClassJobId,
                    Team = team,
                    Rank = rank,
                });
            }
        }

        if(_currentMatchTimeline != null) {

            //replay
            try {
                RecordReplay(now);
            } catch(Exception e) {
                Plugin.Log2.Error(e, $"Error in recording replay");
            }

            //shields
            try {
                UpdateShields(now);
            } catch(Exception e) {
                Plugin.Log2.Error(e, $"Error in tracking shields");
            }

            //last MP while alive
            try {
                foreach(var obj in _plugin.ObjectTable) {
                    if(obj is IPlayerCharacter pc && pc.CurrentHp > 0) {
                        _lastAliveMP[pc.EntityId] = pc.CurrentMp;
                    }
                }
            } catch(Exception e) {
                Plugin.Log2.Error(e, $"Error in tracking player MP");
            }

            //arena NPCs spawning
            try {
                ScanArenaNpcs(now);
            } catch(Exception e) {
                Plugin.Log2.Error(e, $"Error in scanning arena NPCs");
            }

            //crystal position
            try {
                if(_currentMatchTimeline.CrystalPosition != null) {
                    var lastEvent = _currentMatchTimeline.CrystalPosition?.LastOrDefault();
                    int currentPosition = director->CrystalPosition;
                    if(lastEvent == null ||
                        (lastEvent.Points != currentPosition && now - lastEvent.Timestamp >= TimeSpan.FromSeconds(1))) {
                        _currentMatchTimeline.CrystalPosition?.Add(new(now, currentPosition));
                    }
                }
            } catch(Exception e) {
                Plugin.Log2.Error(e, $"Error in set crystal position");
            }

            //team progress
            try {
                foreach(var team in _currentMatchTimeline.TeamProgress ?? []) {
                    var lastEvent = team.Value.LastOrDefault();
                    var x = now - lastEvent?.Timestamp;
                    //rate limit to once a second
                    if(now - lastEvent?.Timestamp < TimeSpan.FromSeconds(1)) {
                        continue;
                    }
                    int? currentValue = null;
                    switch(team.Key) {
                        case CrystallineConflictTeamName.Astra:
                            currentValue = director->AstraProgress;
                            break;
                        case CrystallineConflictTeamName.Umbra:
                            currentValue = director->UmbraProgress;
                            break;
                        default:
                            break;
                    }
                    if(currentValue != null && (lastEvent == null || lastEvent.Points != currentValue)) {
                        team.Value.Add(new(now, (int)currentValue));
                    }
                }
            } catch(Exception e) {
                Plugin.Log2.Error(e, $"Error in set team progression");
            }

            //team mid progress
            try {
                foreach(var team in _currentMatchTimeline.TeamMidProgress ?? []) {
                    var lastEvent = team.Value.LastOrDefault();
                    var x = now - lastEvent?.Timestamp;
                    int? currentValue = null;
                    switch(team.Key) {
                        case CrystallineConflictTeamName.Astra:
                            currentValue = director->AstraMidpointProgress;
                            break;
                        case CrystallineConflictTeamName.Umbra:
                            currentValue = director->UmbraMidpointProgress;
                            break;
                        default:
                            break;
                    }
                    if(currentValue != null && (lastEvent == null || lastEvent.Points != currentValue)) {
                        team.Value.Add(new(now, (int)currentValue));
                    }
                }
            } catch(Exception e) {
                Plugin.Log2.Error(e, $"Error in set team mid progression");
            }

            //check for map event
            try {
                if(director->EventTimer != -1f && director->EventTimer <= 0f && _lastEventTimer > 0f) {
                    Plugin.Log2.Debug("Map event detected!");
                    _currentMatchTimeline.MapEvents?.Add(new(now, CrystallineConflictMatchEvent.SpecialEvent));
                }
                _lastEventTimer = director->EventTimer;
            } catch(Exception e) {
                Plugin.Log2.Error(e, $"Error in set map event");
            }
        }
    }
}
