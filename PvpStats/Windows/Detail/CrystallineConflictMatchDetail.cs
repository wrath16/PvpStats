using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImPlot;
using Dalamud.Game;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;
using PvpStats.Helpers;
using PvpStats.Types.Action;
using PvpStats.Types.Display;
using PvpStats.Types.Display.Action;
using PvpStats.Types.Event;
using PvpStats.Types.Event.CrystallineConflict;
using PvpStats.Types.Match;
using PvpStats.Types.Match.Timeline;
using PvpStats.Types.Player;
using PvpStats.Windows.Filter;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;

namespace PvpStats.Windows.Detail;

internal class CrystallineConflictMatchDetail : MatchDetail<CrystallineConflictMatch> {

    private enum SnapshotStyle : int {
        Cast = 0,
        Impact = 1
    }

    private enum ScoreboardColumn : uint {
        Name = 0,
        HomeWorld,
        Job,
        Kills,
        Deaths,
        Assists,
        DamageDealt,
        DamageTaken,
        HPRestored,
        HPRestoredEffective,
        ShieldGiven,
        ShieldEffective,
        DamageMitigated,
        HealingReduced,
        TimeOnCrystal,
        DamageDealtPerKA,
        DamageDealtPerLife,
        DamageTakenPerLife,
        HPRestoredPerLife,
        KDA
    }

    private static string[] SnapshotStyleOptions = ["On Cast", "On Impact"];

    //private Plugin _plugin;
    private CCTeamQuickFilter _teamQuickFilter;
    //private CrystallineConflictMatch _dataModel;
    private Dictionary<CrystallineConflictTeamName, CCScoreboardTally>? _teamScoreboard;
    private Dictionary<PlayerAlias, CCScoreboardDouble>? _playerContributions = [];
    private Dictionary<PlayerAlias, CCScoreboardTally>? _scoreboard;
    private Dictionary<PlayerAlias, CCScoreboardTally>? _unfilteredScoreboard;
    private CrystallineConflictTeamName? _localPlayerTeam;
    private List<CrystallineConflictPlayer> _players;

    private Vector2 _defaultScoreboardSize;
    private Vector2? _savedScoreboardSize;
    private Vector2 _defaultGraphSize;
    private Vector2? _savedGraphSize;
    private Vector2 _defaultTimelineSize;
    private Vector2? _savedTimelineSize;
    private Vector2 _defaultCastsSize;
    private Vector2? _savedCastsSize;
    private bool _firstDraw = true;
    private ulong _scoreboardTicks = 0;
    //2 and 1 while the window is being fitted again after the scoreboard's columns changed
    private int _scoreboardRefit = 0;
    private readonly bool _easterEgg = false;
    private readonly CrystallineConflictMatchTimeline? _timeline;
    private CrystallineConflictReplayView? _replayView;
    //a time was clicked in the timeline: go to the replay's tab
    private bool _openReplay;
    private Vector2? _savedReplaySize;
    private static readonly Vector2 _defaultReplaySize = new(900, 800);
    private Dictionary<string, MitigationAnalytics>? _mitigation;
    private readonly Dictionary<CrystallineConflictTeamName, double> _teamMitigation = [];
    private readonly Dictionary<CrystallineConflictTeamName, double> _teamMitigationGuard = [];
    private bool _triggerScoreboardSort;
    private bool MitigationCountsGuard => Plugin.Configuration.MitigationCountsGuardCC ?? true;
    private Dictionary<string, AmplificationAnalytics>? _amplification;
    //adds the extra damage a player's amplifications gave other players to their Damage Dealt
    private bool DamageCountsAmplification => Plugin.Configuration.DamageCountsAmplificationCC ?? false;
    //adds what enemy shields absorbed of a player's hits to their Damage Dealt, and to their team's
    private bool DamageCountsShields => Plugin.Configuration.DamageCountsShieldsCC ?? false;
    //matches recorded before this was tracked do not have it
    private bool _hasShieldDamage;
    private Dictionary<string, HealingAnalytics>? _healing;
    private readonly Dictionary<CrystallineConflictTeamName, double> _teamRecuperate = [];
    //every job has Recuperate and Standard-issue Elixir, so they can be left out of HP Restored
    private bool HealingCountsRecuperate => Plugin.Configuration.HealingCountsRecuperateCC ?? true;
    //matches recorded before overheal was tracked have no effective healing
    private bool _hasEffectiveHealing;
    private bool _hasHealingReduced;
    //the match has data for the columns the game does not give: shielding, effective healing, damage mitigated and so on
    private bool _hasAdvancedData;
    private bool AdvancedScoreboard => Plugin.Configuration.ShowAdvancedScoreboardCC ?? false;
    //arena events: eruption, bomb cores picked up, turbulence, pneumatic parade, heat wave, sandpit creatures
    private bool _arenaEventFilter = true;
    private readonly Dictionary<KeyActionKind, bool> _keyActionFilters = new() {
        { KeyActionKind.Defensive, true },
        { KeyActionKind.CrowdControl, false },
        { KeyActionKind.Hinder, false },
        { KeyActionKind.Guard, false },
        { KeyActionKind.GuardCrack, true },
        { KeyActionKind.Vulnerability, false },
        { KeyActionKind.Amplification, true },
        { KeyActionKind.MedicineKit, true },
    };
    private readonly Dictionary<uint, string> _statusNames = [];
    private List<MatchEvent> _consolidatedEvents = [];
    private List<MatchEvent> _consolidatedEventsFiltered = [];
    private Dictionary<Type, bool> _eventFilters = [];
    private bool _killFilter = true;
    private bool _deathFilter = true;
    private bool _lbCastFilter = true;
    private bool _lbImpactFilter = true;
    private PlayerQuickSearchFilter _playerFilter = new();
    private SnapshotStyle _snapshotStyle = SnapshotStyle.Impact;
    private bool _knockoutIcons = true;
    private bool _limitBreakIcons = true;
    private List<(float Crystal, float Astra, float Umbra)> _consolidatedEventTeamPoints = new();
    private readonly Dictionary<uint, string> _bNPCNames = [];
    private readonly Dictionary<uint, string> _actionNames = [];
    private readonly Dictionary<uint, uint> _actionIcons = [];
    //private readonly Dictionary<uint, string> _statusNames = [];
    //private readonly Dictionary<uint, uint> _statusIcons = [];
    private readonly double[] _xAxisTicks = [];
    private readonly string[] _xAxisLabels = [];
    private Dictionary<CrystallineConflictTeamName, (float[] Xs, float[] Ys)> _teamPoints = new() {
        {CrystallineConflictTeamName.Astra, new() },
        {CrystallineConflictTeamName.Umbra, new() },
    };
    private Dictionary<CrystallineConflictTeamName, (float[] Xs, float[] Ys)> _teamMidPoints = new() {
        {CrystallineConflictTeamName.Astra, new() },
        {CrystallineConflictTeamName.Umbra, new() },
    };
    private (float[] Xs, float[] Ys) _crystalPosition = new();

    private PlayerAlias? _actionSelectionPlayer;
    private uint? _actionSelectionNameId;
    private int _actionSelectionIndex;
    private List<string> _actionSelectionList = new();
    private bool _summarizeActions = true;
    private Dictionary<string, Dictionary<uint, FlattenedActionAnalytics>>? _filteredPlayerAnalytics;
    private Dictionary<uint, Dictionary<uint, FlattenedActionAnalytics>>? _filteredNameIdAnalytics;
    private Dictionary<string, Dictionary<uint, FlattenedActionAnalytics>>? _actionSetPlayerAnalytics;
    private Dictionary<string, Dictionary<uint, TargetedActionAnalytics>>? _targetedPlayerActionAnalytics;
    private Dictionary<uint, Dictionary<uint, TargetedActionAnalytics>>? _targetedNameIdActionAnalytics;

    //barriers given and absorbed, per player and summed per team
    private Dictionary<string, ShieldAnalytics>? _shields;
    private readonly Dictionary<CrystallineConflictTeamName, ShieldAnalytics> _teamShields = [];

    bool _triggerSort = false;

    internal CrystallineConflictMatchDetail(Plugin plugin, CrystallineConflictMatch match) : base(plugin, plugin.CCCache, match) {
        ForceMainWindow = true;
        PositionCondition = ImGuiCond.Appearing;
        CollapsedCondition = ImGuiCond.Appearing;
        Position = new Vector2(0, 0);
        Collapsed = false;
        SizeConstraints = new WindowSizeConstraints {
            MinimumSize = new Vector2(650, 620),
            MaximumSize = new Vector2(5000, 5000)
        };
        Flags |= ImGuiWindowFlags.NoSavedSettings;

        switch(match.MatchType) {
            default:
                _defaultScoreboardSize = new Vector2(935, 680);
                _defaultGraphSize = new Vector2(975, 900);
                _defaultTimelineSize = new Vector2(700, 680);
                _defaultCastsSize = new Vector2(975, 900);
                break;
            case CrystallineConflictMatchType.Ranked:
                _defaultScoreboardSize = new Vector2(935, 700);
                _defaultGraphSize = new Vector2(975, 920);
                _defaultTimelineSize = new Vector2(700, 700);
                _defaultCastsSize = new Vector2(975, 920);
                break;
        }

        //if(!plugin.Configuration.ResizeableMatchWindow) {
        //    Flags |= ImGuiWindowFlags.AlwaysAutoResize;
        //}
        //_plugin = plugin;
        //_dataModel = match;
        _teamQuickFilter = new(plugin, ApplyTeamFilter);

        //sort team players
        foreach(var team in Match.Teams) {
            team.Value.Players = [.. team.Value.Players.OrderBy(p => p.Job)];
        }

        _localPlayerTeam = Match.LocalPlayerTeam?.TeamName;
        _players = Match.Players;

        //setup post match data
        if(Match.PostMatch is not null) {
            _unfilteredScoreboard = match.GetPlayerScoreboards();
            _scoreboard = _unfilteredScoreboard;
            _teamScoreboard = match.GetTeamScoreboards();
            _playerContributions = match.GetPlayerContributions();
        }
        ScoreboardSort((uint)ScoreboardColumn.Name, ImGuiSortDirection.Ascending);

        _timeline = Plugin.CCCache.GetTimeline(Match);

        //doesn't work with spectated matches for now
        if(Match.IsSpectated || Match.Flags.HasFlag(CCValidationFlag.InvalidDirector)) {
            _timeline = null;
        }
        LoadAdvancedScoreboard();
        if(_timeline != null) {
            _eventFilters = new() {
                {typeof(GenericMatchEvent), true },
                {typeof(KnockoutEvent), true },
                {typeof(CombinedActionEvent), true },
            };

            //setup timeline
            _consolidatedEvents = [.. _timeline.Kills ?? [], .. _timeline.MapEvents ?? []];
            if(Match.MatchDuration > TimeSpan.FromMinutes(5) && Match.MatchStartTime != null) {
                _consolidatedEvents.Add(new GenericMatchEvent((DateTime)Match.MatchStartTime + TimeSpan.FromMinutes(5), CrystallineConflictMatchEvent.OvertimeCommenced));
            }
            if(Match.MatchEndTime != null) {
                _consolidatedEvents.Add(new GenericMatchEvent((DateTime)Match.MatchEndTime, CrystallineConflictMatchEvent.MatchEnded));
            }
            _consolidatedEvents.Add(new GenericMatchEvent((DateTime)Match.MatchStartTime + TimeSpan.FromSeconds(20), CrystallineConflictMatchEvent.CrystalUnchained));
            foreach(var team in _timeline.TeamMidProgress ?? []) {
                var breachMid = team.Value.FirstOrDefault(x => x.Points >= 100);
                if(breachMid != null) {
                    _consolidatedEvents.Add(new ProgressEvent(breachMid.Timestamp, breachMid.Points) {
                        Team = team.Key,
                        Type = 1
                    });
                }
            }
            //limit break events
            List<CombinedActionEvent> limitBreakCasts = new();
            foreach(var mEvent in _timeline.LimitBreakCasts ?? []) {
                if(mEvent.ActionId == (uint)LimitBreak.SkyShatter2
                    || mEvent.ActionId == (uint)LimitBreak.TerminalTrigger2
                    || mEvent.ActionId == (uint)LimitBreak.Mesotes2) {
                    continue;
                }
                var action = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(ClientLanguage.English).GetRow(mEvent.ActionId);
                if(!_actionNames.ContainsKey(action.RowId)) {
                    _actionNames.Add(action.RowId, action.Name.ToString());
                    _actionIcons.Add(action.RowId, action.Icon);
                }
                var effectEvent = _timeline.LimitBreakEffects?.FirstOrDefault(x => x.ActionId == mEvent.ActionId
                && x.Actor.Equals(mEvent.Actor)
                && x.Timestamp >= mEvent.Timestamp
                && (x.Timestamp - mEvent.Timestamp) <= TimeSpan.FromSeconds(8));

                if(effectEvent != null) {
                    //make new object so we don't overwrite data
                    effectEvent = new(effectEvent.Timestamp, mEvent.ActionId) {
                        PlayerTargets = [.. effectEvent.PlayerTargets],
                        NameIdTargets = [.. effectEvent.NameIdTargets],
                        Snapshots = effectEvent.Snapshots,
                    };

                    //special cases: sky shatter
                    if(mEvent.ActionId == (uint)LimitBreak.SkyShatter) {
                        var skyShatter2 = _timeline.LimitBreakEffects?.FirstOrDefault(x => x.ActionId == (uint)LimitBreak.SkyShatter2
                        && x.Actor.Equals(mEvent.Actor)
                        && x.Timestamp >= mEvent.Timestamp
                        && (x.Timestamp - mEvent.Timestamp) <= TimeSpan.FromSeconds(8));
                        if(skyShatter2 != null) {
                            effectEvent.PlayerTargets = [.. effectEvent.PlayerTargets, .. skyShatter2.PlayerTargets];
                            effectEvent.NameIdTargets = [.. effectEvent.NameIdTargets, .. skyShatter2.NameIdTargets];
                            foreach(var snapshot in skyShatter2.Snapshots ?? []) {
                                effectEvent.Snapshots?.TryAdd(snapshot.Key, snapshot.Value);
                            }
                        }
                    }

                    //special cases: terminal trigger
                    if(mEvent.ActionId == (uint)LimitBreak.TerminalTrigger) {
                        var terminalTrigger2 = _timeline.LimitBreakEffects?.FirstOrDefault(x => x.ActionId == (uint)LimitBreak.SkyShatter2
                        && x.Actor.Equals(mEvent.Actor)
                        && x.Timestamp >= mEvent.Timestamp
                        && (x.Timestamp - mEvent.Timestamp) <= TimeSpan.FromSeconds(8));
                        if(terminalTrigger2 != null) {
                            effectEvent.PlayerTargets = [.. effectEvent.PlayerTargets, .. terminalTrigger2.PlayerTargets];
                            effectEvent.NameIdTargets = [.. effectEvent.NameIdTargets, .. terminalTrigger2.NameIdTargets];
                            foreach(var snapshot in terminalTrigger2.Snapshots ?? []) {
                                effectEvent.Snapshots?.TryAdd(snapshot.Key, snapshot.Value);
                            }
                        }
                    }
                }

                limitBreakCasts.Add(new(mEvent, effectEvent, _snapshotStyle == SnapshotStyle.Impact));
            }
            _consolidatedEvents = [.. _consolidatedEvents, .. limitBreakCasts];
            //arena events
            foreach(var arenaEvent in _timeline.ArenaEvents ?? []) {
                if(Match.MatchStartTime != null && arenaEvent.Timestamp < Match.MatchStartTime) continue;
                _consolidatedEvents.Add(arenaEvent);
            }
            //defensive cooldowns and crowd control
            foreach(var keyAction in _timeline.KeyActions ?? []) {
                if(string.IsNullOrEmpty(keyAction.Actor)) continue;
                //anything pressed while waiting at the gates
                if(Match.MatchStartTime != null && keyAction.Timestamp < Match.MatchStartTime) continue;
                var action = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(ClientLanguage.English).GetRowOrDefault(keyAction.ActionId);
                if(action == null) continue;
                //older matches have it as a defensive
                if(keyAction.ActionId == KeyActionData.Expedient) {
                    keyAction.Kind = KeyActionKind.Amplification;
                    keyAction.StatusId = KeyActionData.Amplifications[KeyActionData.Expedient];
                }
                //older matches saved the enemies it hit
                if(keyAction.ActionId == KeyActionData.FanDance) {
                    var team = Match.Players.FirstOrDefault(x => x.Alias.Equals((PlayerAlias)keyAction.Actor))?.Team;
                    keyAction.Targets.RemoveAll(x => Match.Players.FirstOrDefault(y => y.Alias.Equals((PlayerAlias)x))?.Team != team);
                }
                _actionNames.TryAdd(action.Value.RowId, action.Value.Name.ToString());
                _actionIcons.TryAdd(action.Value.RowId, action.Value.Icon);
                if(keyAction.StatusId != 0 && !_statusNames.ContainsKey(keyAction.StatusId)) {
                    var status = Plugin.DataManager.GetExcelSheet<Status>(ClientLanguage.English).GetRowOrDefault(keyAction.StatusId);
                    _statusNames[keyAction.StatusId] = status?.Name.ToString() ?? "";
                    if(status != null) {
                        _actionIcons.TryAdd(keyAction.StatusId + CrystallineConflictMatchTimeline.StatusIdOffset, status.Value.Icon);
                    }
                }
                _consolidatedEvents.Add(keyAction);
            }
            _consolidatedEvents.Sort();
            ApplyTimelineFilters();

            //setup team point events
            if(_timeline.CrystalPosition != null && _timeline.TeamProgress != null) {
                SetupTimelineTeamPoints();
            }

            //setup graphs
            List<double> axisTicks = new();
            List<string> axisLabels = new();
            for(int i = 0; i <= 15; i++) {
                axisTicks.Add(i * 60);
                axisLabels.Add(ImGuiHelper.GetTimeSpanString(new TimeSpan(0, i, 0)));
            }
            _xAxisTicks = axisTicks.ToArray();
            _xAxisLabels = axisLabels.ToArray();

            //point graphs
            SetupProgressGraph(CrystallineConflictTeamName.Astra);
            SetupProgressGraph(CrystallineConflictTeamName.Umbra);
            SetupMidProgressGraph(CrystallineConflictTeamName.Astra);
            SetupMidProgressGraph(CrystallineConflictTeamName.Umbra);
            SetupCrystalPositionGraph();

            //setup battlenpc names
            var killNPCs = _timeline.Kills?.Where(x => x.KillerNameId != null).Select(x => x.KillerNameId ?? 0);
            var killLBs = _timeline.LimitBreakCasts?.Where(x => x.NameIdActor != null).Select(x => x.NameIdActor ?? 0);
            var actionNameIds = _timeline.NameIdTargetedActionAnalytics?.Keys.ToArray();
            List<uint> nameIds = [.. killNPCs ?? [], .. killLBs ?? [], .. actionNameIds ?? []];

            foreach(var nameId in nameIds) {
                if(_bNPCNames.TryAdd(nameId, "")) {
                    var row = Plugin.DataManager.GetExcelSheet<BNpcName>(ClientLanguage.English).GetRow(nameId);
                    string fullName = row.Singular.ToString();
                    if(row.Article == 0) {
                        if(row.StartsWithVowel == 0) {
                            fullName = "A " + fullName;
                        } else {
                            fullName = "An " + fullName;
                        }
                    }
                    _bNPCNames[nameId] = fullName;
                }
            }

            //setup actions
            _actionSelectionList.Add("ALL");
            foreach(var player in _players) {
                _actionSelectionList.Add(player.Alias);
            }
            foreach(var kvp in _timeline.NameIdTargetedActionAnalytics ?? []) {
                _actionSelectionList.Add(_bNPCNames[kvp.Key]);
            }
            _filteredPlayerAnalytics = _timeline.SummarizePlayerAnalytics(Match);
            ////subtract reflect damage
            //foreach(var player in _timeline.PlayerTargetedActionAnalytics ?? []) {
            //    foreach(var action in player.Value) {
            //        foreach(var target in action.Value.PlayerAnalytics) { 
            //            if(target.Key == player.Key) {
            //                _filteredPlayerAnalytics[player.Key][action.Key].Damage -= target.Value.Damage;
            //            }
            //        }
            //    }
            //}
            _filteredNameIdAnalytics = _timeline.SummarizeNameIdAnalytics(Match);
            //should put this method somewhere else
            _actionSetPlayerAnalytics = CrystallineConflictMatchTimeline.CreateActionSets(_filteredPlayerAnalytics ?? []);
            //action set targeted action analytics
            _targetedPlayerActionAnalytics = _timeline.CreatePlayerTargetedActionSets();
            _targetedNameIdActionAnalytics = _timeline.CreateNameIdTargetedActionSets();
            //foreach(var player in _players) {
            //    if(_timeline.PlayerTargetedActionAnalytics?.TryGetValue(player.Alias, out var targetedActionAnalytics) ?? false) {
            //        //var newTargetedActionAnalytics = targetedActionAnalytics + new TargetedActionAnalytics();
            //        foreach(var kvp in targetedActionAnalytics) {
            //            //extremely hacky way to create a copy of targetedActionAnalytics
            //            var newTargetedActionAnalytics = kvp.Value + new TargetedActionAnalytics();
            //        }
            //    }
            //}


            //add action icons and names to cache
            void addActionToCache(uint actionKey) {
                try {
                    var action = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(ClientLanguage.English).GetRow(actionKey);
                    _actionNames.TryAdd(action.RowId, action.Name.ToString());
                    _actionIcons.TryAdd(action.RowId, action.Icon);
                } catch {
                    //suppress
                }
            }
            foreach(var kvp in _filteredPlayerAnalytics ?? []) {
                foreach(var actionCasts in kvp.Value) {
                    addActionToCache(actionCasts.Key);
                }
            }
            foreach(var kvp in _filteredNameIdAnalytics ?? []) {
                foreach(var actionCasts in kvp.Value) {
                    addActionToCache(actionCasts.Key);
                }
            }
            foreach(var value in Enum.GetValues(typeof(KeyAction))) {
                addActionToCache((uint)value);
            }

            foreach(var actionSet in ActionSet.Sets) {
                foreach(var action in actionSet.Actions) {
                    addActionToCache(action.Key);
                }
            }

            //add status icons and names
            void addStatusToCache(uint statusId) {
                try {
                    var status = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(ClientLanguage.English).GetRow(statusId);
                    _actionNames.TryAdd(status.RowId + CrystallineConflictMatchTimeline.StatusIdOffset, status.Name.ToString());
                    _actionIcons.TryAdd(status.RowId + CrystallineConflictMatchTimeline.StatusIdOffset, status.Icon);
                } catch {
                    //suppress
                }
            }
            foreach(var kvp in _timeline.PlayerTargetedStatusAnalytics ?? []) {
                foreach(var kvp2 in kvp.Value) {
                    addStatusToCache(kvp2.Key);
                }
            }
            foreach(var kvp in _timeline.NameIdTargetedStatusAnalytics ?? []) {
                foreach(var kvp2 in kvp.Value) {
                    addStatusToCache(kvp2.Key);
                }
            }
        }

        CSV = BuildCSV();

        var ms = DateTime.Now.Millisecond;
        _easterEgg = ms % 100 == 0;
    }

    public override void PreDraw() {
        base.PreDraw();
    }

    public override void Draw() {
        base.Draw();
        if(Plugin.Configuration.ShowBackgroundImage) {
            var cursorPosBefore = ImGui.GetCursorPos();
            //ImGui.SetCursorPosX(ImGui.GetWindowSize().X / 2 - (250f + 3f) * ImGuiHelpers.GlobalScale);
            //ImGui.SetCursorPosY((ImGui.GetCursorPos().Y + 50f * ImGuiHelpers.GlobalScale));
            //ImGui.Image(Plugin.WindowManager.CCBannerImage.ImGuiHandle, new Vector2(500, 230) * ImGuiHelpers.GlobalScale, Vector2.Zero, Vector2.One, new Vector4(1, 1, 1, 0.1f));
            ImGui.SetCursorPosX(ImGui.GetWindowSize().X / 2 - (243 / 2 + 3f) * ImGuiHelpers.GlobalScale);
            ImGui.SetCursorPosY((ImGui.GetCursorPos().Y + 40f * ImGuiHelpers.GlobalScale));
            ImGui.Image(Plugin.TextureProvider.GetFromFile(Path.Combine(Plugin.PluginInterface.AssemblyLocation.Directory?.FullName!, "cc_logo_full.png")).GetWrapOrEmpty().Handle,
                new Vector2(243, 275) * ImGuiHelpers.GlobalScale, Vector2.Zero, Vector2.One, new Vector4(1, 1, 1, 0.1f));

            ImGui.SetCursorPos(cursorPosBefore);
        }

        using(var table = ImRaii.Table("header", 3, ImGuiTableFlags.PadOuterX)) {
            if(table) {
                ImGui.TableSetupColumn("c1", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("c2", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("c3", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                //ImGui.Indent();
                if(Match.Arena != null) {
                    ImGui.Text($"{MatchHelper.GetArenaName((CrystallineConflictMap)Match.Arena)}");
                }
                ImGui.TableNextColumn();
                DrawFunctions();
                ImGui.TableNextColumn();
                var dutyStartTime = Match.DutyStartTime.ToLocalTime().ToString();
                ImGuiHelper.RightAlignCursor(dutyStartTime);
                ImGui.Text($"{dutyStartTime}");

                ImGui.TableNextRow(ImGuiTableRowFlags.None, 5f * ImGuiHelpers.GlobalScale);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text($"{Match.MatchType}");
                ImGui.TableNextColumn();
                bool noWinner = Match.MatchWinner is null;
                bool isWin = Match.MatchWinner == Match.LocalPlayerTeam?.TeamName;
                var color = ImGuiColors.DalamudWhite;
                color = noWinner ? ImGuiColors.DalamudGrey : color;
                string resultText = "";
                if(Match.IsSpectated && Match.MatchWinner is not null) {
                    color = Match.MatchWinner == CrystallineConflictTeamName.Astra ? Plugin.Configuration.Colors.CCPlayerTeam : Plugin.Configuration.Colors.CCEnemyTeam;
                    resultText = MatchHelper.GetTeamName((CrystallineConflictTeamName)Match.MatchWinner) + " WINS";
                } else {
                    color = isWin ? Plugin.Configuration.Colors.Win : Plugin.Configuration.Colors.Loss;
                    color = noWinner ? Plugin.Configuration.Colors.Other : color;
                    resultText = isWin ? "WIN" : "LOSS";
                    resultText = noWinner ? "UNKNOWN" : resultText;
                }
                ImGuiHelpers.CenterCursorForText(resultText);
                ImGui.TextColored(color, resultText);
                ImGui.TableNextColumn();
                string durationText = "";
                if(Match.MatchStartTime != null && Match.MatchEndTime != null) {
                    var duration = Match.MatchEndTime - Match.MatchStartTime;
                    durationText = $"{duration.Value.Minutes}{duration.Value.ToString(@"\:ss")}";
                    ImGuiHelper.RightAlignCursor(durationText);
                    ImGui.Text(durationText);
                }
            }
        }

        if(Match.Teams.Count == 2) {
            var firstTeam = Match.Teams.ElementAt(0).Value;
            var secondTeam = Match.Teams.ElementAt(1).Value;
            if(Plugin.Configuration.LeftPlayerTeam && !Match.IsSpectated) {
                firstTeam = Match.Teams.Where(x => x.Key == Match.LocalPlayerTeam!.TeamName).FirstOrDefault().Value;
                secondTeam = Match.Teams.Where(x => x.Key != Match.LocalPlayerTeam!.TeamName).FirstOrDefault().Value;
            }

            using(var table = ImRaii.Table("teams", 2, ImGuiTableFlags.PadOuterX)) {
                if(table) {
                    ImGui.TableSetupColumn("team1", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("team2", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    var firstTeamName = MatchHelper.GetTeamName(firstTeam.TeamName);
                    ImGuiHelper.CenterAlignCursor(firstTeamName);
                    ImGui.Text($"{firstTeamName}");
                    ImGui.TableNextColumn();
                    var secondTeamName = MatchHelper.GetTeamName(secondTeam.TeamName);
                    ImGuiHelper.CenterAlignCursor(secondTeamName);
                    ImGui.Text($"{secondTeamName}");
                    ImGui.TableNextColumn();
                    string firstTeamProgress = string.Format("{0:P1}", firstTeam.Progress / 100f);
                    ImGuiHelper.CenterAlignCursor(firstTeamProgress);
                    ImGui.TextUnformatted(firstTeamProgress);
                    ImGui.TableNextColumn();
                    var secondTeamProgress = string.Format("{0:P1}", secondTeam.Progress / 100f);
                    ImGuiHelper.CenterAlignCursor(secondTeamProgress);
                    ImGui.TextUnformatted($"{secondTeamProgress}");
                }
            }

            using(var table = ImRaii.Table($"players##{Match.Id}", 6, ImGuiTableFlags.PadOuterX | ImGuiTableFlags.NoClip)) {

                if(table) {
                    ////ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);

                    ImGui.TableSetupColumn("rankteam1", ImGuiTableColumnFlags.WidthFixed, ImGuiHelpers.GlobalScale * 75f);
                    ImGui.TableSetupColumn("playerteam1", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("jobteam1", ImGuiTableColumnFlags.WidthFixed, ImGuiHelpers.GlobalScale * 24f);
                    ImGui.TableSetupColumn("jobteam2", ImGuiTableColumnFlags.WidthFixed, ImGuiHelpers.GlobalScale * 24f);
                    ImGui.TableSetupColumn("playerteam2", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("rankteam2", ImGuiTableColumnFlags.WidthFixed, ImGuiHelpers.GlobalScale * 75f);
                    ImGui.TableNextRow();

                    int maxSize = int.Max(firstTeam.Players.Count, secondTeam.Players.Count);

                    for(int i = 0; i < maxSize; i++) {
                        if(i < firstTeam.Players.Count) {
                            var player0 = firstTeam.Players[i];
                            ImGui.TableNextColumn();
                            using(var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero)) {
                                string rank0 = player0.Rank != null && player0.Rank!.Tier != ArenaTier.None ? player0.Rank!.ToString() : "";
                                ImGuiHelper.RightAlignCursor(rank0);
                                ImGui.AlignTextToFramePadding();
                                ImGui.Text(rank0);
                            }
                            ImGui.TableNextColumn();
                            var playerColor0 = GetTeamColor(firstTeam.TeamName);
                            playerColor0 = Match.LocalPlayer is not null && Match.LocalPlayer.Equals(player0) ? Plugin.Configuration.Colors.CCLocalPlayer : playerColor0;
                            if(Match.IsSpectated) {
                                playerColor0 = firstTeam.TeamName == CrystallineConflictTeamName.Astra ? ImGuiColors.TankBlue : ImGuiColors.DPSRed;
                            }
                            string playerName0 = player0.Alias.Name;
                            ImGuiHelper.RightAlignCursor(playerName0);
                            ImGui.AlignTextToFramePadding();
                            //easter egg
                            if(_easterEgg && player0.Alias.Equals("Sarah Montcroix Siren")) {
                                var cursorBefore = ImGui.GetCursorPos();
                                using(var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(0f, 0f))) {
                                    ImGui.TextColored(Vector4.Zero, player0.Alias.Name);
                                    ImGuiHelper.WrappedTooltip(player0.Alias.HomeWorld);
                                }
                                ImGui.SetCursorPos(cursorBefore);
                                ImGui.AlignTextToFramePadding();
                                ImGuiHelper.DrawRainbowTextByChar(playerName0);
                            } else {
                                ImGui.TextColored(playerColor0, playerName0);
                                ImGuiHelper.WrappedTooltip(player0.Alias.HomeWorld);
                            }

                            ImGui.TableNextColumn();
                            using(var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero)) {
                                if(player0.Job != null && TextureHelper.JobIcons.TryGetValue((Job)player0.Job, out var icon)) {
                                    ImGui.Image(Plugin.WindowManager.GetTextureHandle(icon), new Vector2(24 * ImGuiHelpers.GlobalScale));
                                }
                            }
                        } else {
                            ImGui.TableNextColumn();
                            ImGui.TableNextColumn();
                            ImGui.TableNextColumn();
                        }

                        if(i < secondTeam.Players.Count) {
                            var player1 = secondTeam.Players[i];
                            ImGui.TableNextColumn();
                            using(var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero)) {
                                if(player1.Job != null && TextureHelper.JobIcons.TryGetValue((Job)player1.Job, out var icon)) {
                                    //ImGui.Image(Plugin.WindowManager.JobIcons[(Job)player1.Job]?.ImGuiHandle ?? Plugin.WindowManager.Icon0.ImGuiHandle, new Vector2(24 * ImGuiHelpers.GlobalScale, 24 * ImGuiHelpers.GlobalScale));
                                    ImGui.Image(Plugin.WindowManager.GetTextureHandle(icon), new Vector2(24 * ImGuiHelpers.GlobalScale));
                                }
                            }

                            ImGui.TableNextColumn();
                            var playerColor1 = GetTeamColor(secondTeam.TeamName);
                            playerColor1 = Match.LocalPlayer is not null && Match.LocalPlayer.Equals(player1) ? Plugin.Configuration.Colors.CCLocalPlayer : playerColor1;
                            if(Match.IsSpectated) {
                                playerColor1 = secondTeam.TeamName == CrystallineConflictTeamName.Astra ? ImGuiColors.TankBlue : ImGuiColors.DPSRed;
                            }
                            string playerName1 = secondTeam.Players[i].Alias.Name;
                            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetStyle().ItemSpacing.X * 2);
                            //easter egg
                            if(_easterEgg && player1.Alias.Equals("Sarah Montcroix Siren")) {
                                var cursorBefore = ImGui.GetCursorPos();
                                using(var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(0f, 0f))) {
                                    ImGui.TextColored(Vector4.Zero, player1.Alias.Name);
                                    ImGuiHelper.WrappedTooltip(player1.Alias.HomeWorld);
                                }
                                ImGui.SetCursorPos(cursorBefore);
                                ImGui.AlignTextToFramePadding();
                                ImGuiHelper.DrawRainbowTextByChar(playerName1);
                            } else {
                                ImGui.TextColored(playerColor1, playerName1);
                                ImGuiHelper.WrappedTooltip(secondTeam.Players[i].Alias.HomeWorld);
                            }

                            ImGui.TableNextColumn();
                            using(var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero)) {
                                string rank1 = player1.Rank != null && player1.Rank?.Tier != ArenaTier.None ? player1.Rank!.ToString() : "";
                                ImGui.AlignTextToFramePadding();
                                ImGui.Text(rank1);
                            }

                        } else {
                            ImGui.TableNextColumn();
                            ImGui.TableNextColumn();
                            ImGui.TableNextColumn();
                        }
                    }
                }
            }
        }
        ImGui.NewLine();
        if(Match.PostMatch is null) {
            ImGui.Text("Post game statistics unavailable.");
        } else {
            if((Match.MatchType == CrystallineConflictMatchType.Ranked || Match.MatchType == CrystallineConflictMatchType.Unknown)
                && Match.PostMatch.RankBefore is not null && Match.PostMatch.RankAfter is not null) {
                ImGui.Text($"{Match.PostMatch.RankBefore.ToString()} → {Match.PostMatch.RankAfter.ToString()}");
            }
            ImGui.NewLine();

            if(_timeline != null) {
                using(var tabBar = ImRaii.TabBar("TabBar")) {
                    if(Match.PostMatch != null) {
                        using var tab = ImRaii.TabItem("Scoreboard");
                        if(tab) {
                            if(CurrentTab != "Scoreboard") {
                                if(_scoreboardTicks < 20) {
                                    Flags |= ImGuiWindowFlags.AlwaysAutoResize;
                                } else {
                                    Flags &= ~ImGuiWindowFlags.AlwaysAutoResize;
                                    SetWindowSize(_savedScoreboardSize ?? _defaultScoreboardSize);
                                }
                                CurrentTab = "Scoreboard";
                            } else if(_scoreboardRefit == 2) {
                                //the columns changed. one narrow frame first: while the window fits itself it only ever grows
                                Flags &= ~ImGuiWindowFlags.AlwaysAutoResize;
                                SetWindowSize(new Vector2(SizeConstraints!.Value.MinimumSize.X, ImGui.GetWindowSize().Y / ImGuiHelpers.GlobalScale));
                                _scoreboardRefit = 1;
                            } else if(_scoreboardRefit == 1) {
                                //then let it fit itself again, as when it was opened
                                _scoreboardRefit = 0;
                                _scoreboardTicks = 0;
                                _savedScoreboardSize = null;
                                Flags |= ImGuiWindowFlags.AlwaysAutoResize;
                            } else if(_scoreboardTicks >= 20) {
                                _savedScoreboardSize ??= ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
                                Flags &= ~ImGuiWindowFlags.AlwaysAutoResize;
                            }
                            _scoreboardTicks++;
                            DrawScoreboard();
                        } else {
                            Flags &= ~ImGuiWindowFlags.AlwaysAutoResize;
                        }
                    }
                    if(_timeline.Kills != null) {
                        using(var tab = ImRaii.TabItem("Timeline")) {
                            if(tab) {
                                if(CurrentTab != "Timeline") {
                                    //SetWindowSize(new Vector2(SizeConstraints!.Value.MinimumSize.X, 600));
                                    SetWindowSize(_savedTimelineSize ?? _defaultTimelineSize);
                                    CurrentTab = "Timeline";
                                }
                                _savedTimelineSize = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
                                DrawTimeline();
                            }
                        }
                    }
                    if(_timeline.Kills != null) {
                        using(var tab = ImRaii.TabItem("Graphs")) {
                            if(tab) {
                                if(CurrentTab != "Graphs") {
                                    SetWindowSize(_savedGraphSize ?? _defaultGraphSize);
                                    CurrentTab = "Graphs";
                                }
                                _savedGraphSize = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
                                DrawGraphs();
                            }
                        }
                    }
                    if(_timeline.Replay != null) {
                        using(var tab = ImRaii.TabItem("Replay", _openReplay ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None)) {
                            _openReplay = false;
                            if(tab) {
                                if(CurrentTab != "Replay") {
                                    SetWindowSize(_savedReplaySize ?? _defaultReplaySize);
                                    CurrentTab = "Replay";
                                }
                                _savedReplaySize = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
                                _replayView ??= new(Plugin, Match, _timeline);
                                _replayView.Draw();
                            }
                        }
                    }
                    if(_timeline.PlayerTargetedActionAnalytics != null) {
                        using(var tab = ImRaii.TabItem("Actions")) {
                            if(tab) {
                                if(CurrentTab != "Actions") {
                                    SetWindowSize(_savedCastsSize ?? _defaultCastsSize);
                                    CurrentTab = "Actions";
                                }
                                _savedCastsSize = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
                                DrawCasts();
                            }
                        }
                    }
                }
            } else {
                DrawScoreboard();
            }
        }
        _firstDraw = false;
    }

    private void DrawScoreboard() {
        ImGui.NewLine();
        //ImGui.AlignTextToFramePadding();
        ImGuiHelper.HelpMarker("Right-click table header to show and hide columns including extra metrics.", true, true);
        using(var _ = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing * 2.5f * ImGuiHelpers.GlobalScale)) {
            ImGui.SameLine();
        }
        ImGuiComponents.ToggleButton("##showPercentages", ref ShowPercentages);
        ImGui.SameLine();
        //ImGui.AlignTextToFramePadding();
        ImGui.Text("Show team contributions");
        using(var _ = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing * 2.5f * ImGuiHelpers.GlobalScale)) {
            ImGui.SameLine();
        }
        ImGui.Checkbox("###showTeamRows", ref ShowTeamRows);
        ImGui.SameLine();
        ImGui.Text("Show team totals");
        using(var _ = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing * 2.5f * ImGuiHelpers.GlobalScale)) {
            ImGui.SameLine();
        }
        float teamFilterX = ImGui.GetCursorPosX();
        _teamQuickFilter.Draw();

        //to the right of the team filter. that is a table, which takes up the rest of the line,
        //so this is placed by position: anything put after it would push the window wider
        if(_hasAdvancedData) {
            float teamFilterWidth = 2 * (55f * ImGuiHelpers.GlobalScale + 2 * ImGui.GetStyle().CellPadding.X);
            ImGui.SameLine(teamFilterX + teamFilterWidth + ImGui.GetStyle().ItemSpacing.X * 2.5f * ImGuiHelpers.GlobalScale);
            bool advanced = AdvancedScoreboard;
            if(ImGui.Checkbox("Advanced", ref advanced)) {
                Plugin.Configuration.ShowAdvancedScoreboardCC = advanced;
                Plugin.DataQueue.QueueDataOperation(Plugin.Configuration.Save);
                LoadAdvancedScoreboard();
                _triggerScoreboardSort = true;
                _scoreboardRefit = 2;
            }
            ImGuiHelper.HelpMarker("Adds shielding, effective HP restored, damage mitigated and healing reduced, with extra options.");
        }

        if(_mitigation != null || _amplification != null || _hasShieldDamage || _healing != null) {
            ImGui.NewLine();
        }
        if(_mitigation != null) {
            using(var _ = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing * 2.5f * ImGuiHelpers.GlobalScale)) {
                ImGui.SameLine();
            }
            bool countGuard = MitigationCountsGuard;
            if(ImGui.Checkbox("Guard in mitigated", ref countGuard)) {
                Plugin.Configuration.MitigationCountsGuardCC = countGuard;
                _triggerScoreboardSort = true;
                Plugin.DataQueue.QueueDataOperation(Plugin.Configuration.Save);
            }
            ImGuiHelper.HelpMarker("Includes damage prevented by Guard, which every job has.");
        }
        if(_amplification != null) {
            using(var _ = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing * 2.5f * ImGuiHelpers.GlobalScale)) {
                ImGui.SameLine();
            }
            bool countAmplification = DamageCountsAmplification;
            if(ImGui.Checkbox("Amplification in Damage Dealt", ref countAmplification)) {
                Plugin.Configuration.DamageCountsAmplificationCC = countAmplification;
                _triggerScoreboardSort = true;
                Plugin.DataQueue.QueueDataOperation(Plugin.Configuration.Save);
            }
            ImGuiHelper.HelpMarker("Adds the extra damage other players dealt because of this player's buffs and debuffs, like Toxikon, Chain Stratagem, Embolden or Frontline March.\n\nIt isn't removed from the players who dealt it, and team totals stay the same. Direct hits only, no damage over time.\n\nHover Damage Dealt for a breakdown.");
        }
        if(_hasShieldDamage) {
            using(var _ = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing * 2.5f * ImGuiHelpers.GlobalScale)) {
                ImGui.SameLine();
            }
            bool countShields = DamageCountsShields;
            if(ImGui.Checkbox("Include damage to shields", ref countShields)) {
                Plugin.Configuration.DamageCountsShieldsCC = countShields;
                _triggerScoreboardSort = true;
                Plugin.DataQueue.QueueDataOperation(Plugin.Configuration.Save);
            }
            ImGuiHelper.HelpMarker("Adds the damage enemy shields absorbed, which the game leaves out. Team totals include it too.\n\nEstimated from the shield gauge, which the game only gives as a whole percent of max HP.\n\nHover Damage Dealt for a breakdown.");
        }
        if(_healing != null) {
            using(var _ = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing * 2.5f * ImGuiHelpers.GlobalScale)) {
                ImGui.SameLine();
            }
            bool countRecuperate = HealingCountsRecuperate;
            if(ImGui.Checkbox("Recuperate in HP Restored", ref countRecuperate)) {
                Plugin.Configuration.HealingCountsRecuperateCC = countRecuperate;
                _triggerScoreboardSort = true;
                Plugin.DataQueue.QueueDataOperation(Plugin.Configuration.Save);
            }
            ImGuiHelper.HelpMarker("Includes healing from Recuperate and Standard-issue Elixir, which every job has.\n\nHover HP Restored for a breakdown.");
        }

        var tableFlags = ImGuiTableFlags.Sortable | ImGuiTableFlags.Hideable | ImGuiTableFlags.Reorderable | ImGuiTableFlags.ScrollX | ImGuiTableFlags.NoSavedSettings | ImGuiTableFlags.PadOuterX;
        if(Plugin.Configuration.StretchScoreboardColumns ?? false) {
            tableFlags -= ImGuiTableFlags.ScrollX;
        }

        var drawShields = _shields != null && !Match.Flags.HasFlag(CCValidationFlag.UnvalidatedGameVersion);

        //hiding columns old matches have no data for
        var totalColumns = 15 + (_hasEffectiveHealing ? 1 : 0) + (drawShields ? 2 : 0) + (_mitigation != null ? 1 : 0) + (_hasHealingReduced ? 1 : 0);
        //a table keeps which columns are shown by their position, so each set of columns needs its own id
        using var table = ImRaii.Table($"postmatchplayers##{Match.Id}{totalColumns}", totalColumns, tableFlags);
        if(!table) return;
        var widthStyle = Plugin.Configuration.StretchScoreboardColumns ?? false ? ImGuiTableColumnFlags.WidthStretch : ImGuiTableColumnFlags.WidthFixed;
        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch, ImGuiHelpers.GlobalScale * 100f, (uint)ScoreboardColumn.Name);
        ImGui.TableSetupColumn("Home World", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 110f, (uint)ScoreboardColumn.HomeWorld);
        ImGui.TableSetupColumn("Job", widthStyle, ImGuiHelpers.GlobalScale * 50f, (uint)ScoreboardColumn.Job);
        ImGui.TableSetupColumn("Kills", widthStyle, ImGuiHelpers.GlobalScale * 52f, (uint)ScoreboardColumn.Kills);
        ImGui.TableSetupColumn("Deaths", widthStyle, ImGuiHelpers.GlobalScale * 52f, (uint)ScoreboardColumn.Deaths);
        ImGui.TableSetupColumn("Assists", widthStyle, ImGuiHelpers.GlobalScale * 52f, (uint)ScoreboardColumn.Assists);
        ImGui.TableSetupColumn("Damage Dealt", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)ScoreboardColumn.DamageDealt);
        ImGui.TableSetupColumn("Damage Taken", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)ScoreboardColumn.DamageTaken);
        ImGui.TableSetupColumn("HP Restored", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)ScoreboardColumn.HPRestored);
        if(_hasEffectiveHealing) {
            ImGui.TableSetupColumn("Effective HP Restored", widthStyle, ImGuiHelpers.GlobalScale * 85f, (uint)ScoreboardColumn.HPRestoredEffective);
        }
        if (drawShields) {
            ImGui.TableSetupColumn("Total Shielding", widthStyle, ImGuiHelpers.GlobalScale * 70f, (uint)ScoreboardColumn.ShieldGiven);
            ImGui.TableSetupColumn("Effective Shielding", widthStyle, ImGuiHelpers.GlobalScale * 70f, (uint)ScoreboardColumn.ShieldEffective);
        }
        if(_mitigation != null) {
            ImGui.TableSetupColumn("Damage Mitigated", widthStyle, ImGuiHelpers.GlobalScale * 70f, (uint)ScoreboardColumn.DamageMitigated);
        }
        if(_hasHealingReduced) {
            ImGui.TableSetupColumn("Healing Reduced", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)ScoreboardColumn.HealingReduced);
        }
        ImGui.TableSetupColumn("Time on Crystal", widthStyle, ImGuiHelpers.GlobalScale * 60f, (uint)ScoreboardColumn.TimeOnCrystal);
        ImGui.TableSetupColumn("Damage Dealt per Kill/Assist", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 100f, (uint)ScoreboardColumn.DamageDealtPerKA);
        ImGui.TableSetupColumn("Damage Dealt per Life", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 100f, (uint)ScoreboardColumn.DamageDealtPerLife);
        ImGui.TableSetupColumn("Damage Taken per Life", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 100f, (uint)ScoreboardColumn.DamageTakenPerLife);
        ImGui.TableSetupColumn("HP Restored per Life", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 100f, (uint)ScoreboardColumn.HPRestoredPerLife);
        ImGui.TableSetupColumn("KDA Ratio", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 50f, (uint)ScoreboardColumn.KDA);

        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Name", 0);
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Home World", 0);
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Job", 1);
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Kills");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Deaths");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Assists");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Damage\nDealt");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Damage\nTaken");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("HP\nRestored");
        }
        if(_hasEffectiveHealing && ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Effective HP\nRestored");
            ImGuiHelper.WrappedTooltip("HP Restored minus overhealing.\n\nBased on the HP your client had for the target when the heal landed, so it can be off by a few percent.");
        }
        if (drawShields) {
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawTableHeader("Total\nShielding");
                ImGuiHelper.WrappedTooltip("All barriers the player cast on anyone, including unused ones.\n\nEstimated from the shield gauge, which the game only gives as a whole percent of max HP. A single barrier can be off by a few hundred HP.");
            }
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawTableHeader("Effective\nShielding");
                ImGuiHelper.WrappedTooltip("Damage absorbed by barriers the player cast on anyone.");
            }
        }
        if(_mitigation != null && ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Damage\nMitigated");
            ImGuiHelper.WrappedTooltip("Damage prevented by the player's damage reductions, such as Guard, Chiten, Phalanx on the party or Horrid Roar on an enemy.\n\nCalculated per hit from the damage that got through. Hits nullified by Mesotes count as that action's usual damage. Direct hits only, no damage over time.");
        }
        if(_hasHealingReduced && ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Healing\nReduced");
            ImGuiHelper.WrappedTooltip("Enemy healing cut by the player's Sole Survivor (Plunge), Biolytic (Biolysis) and Clawed Muse, 15% each.\n\nCalculated from each heal that landed on an affected player, overhealing included. Standard-issue Elixir and heals that come from damage dealt aren't reduced, so they don't count.");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Time on\nCrystal");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Damage Dealt\nper Kill/Assist");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Damage Dealt\nper Life");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("Damage Taken\nper Life");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("HP Restored\nper Life");
        }
        if(ImGui.TableNextColumn()) {
            ImGuiHelper.DrawTableHeader("KDA\nRatio");
        }

        //column sorting
        ImGuiTableSortSpecsPtr sortSpecs = ImGui.TableGetSortSpecs();
        if(sortSpecs.SpecsDirty || _triggerScoreboardSort) {
            ScoreboardSort(sortSpecs.Specs.ColumnUserID, sortSpecs.Specs.SortDirection);
            sortSpecs.SpecsDirty = false;
            _triggerScoreboardSort = false;
        }

        if(ShowTeamRows && _teamScoreboard != null) {
            using var textColor = ImRaii.PushColor(ImGuiCol.Text, Plugin.Configuration.Colors.TeamRowText);
            foreach(var row in _teamScoreboard.Where(x => _teamQuickFilter.FilterState[x.Key])) {
                ImGui.TableNextColumn();
                Vector4 rowColor = GetTeamColor(row.Key);
                rowColor.W = Plugin.Configuration.TeamRowAlpha;

                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(rowColor));
                ImGui.TextUnformatted(MatchHelper.GetTeamName(row.Key));
                ImGui.TableNextColumn();
                ImGui.TableNextColumn();

                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{row.Value.Kills}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{row.Value.Deaths}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{row.Value.Assists}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{TeamDamageDealt(row.Key, row.Value.DamageDealt):f0}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{row.Value.DamageTaken}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{TeamRestored(row.Key, row.Value.HPRestored):f0}", -11f);
                }
                if(_hasEffectiveHealing && ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{TeamEffectiveHealing(row.Key):f0}", -11f);
                }
                if (drawShields) {
                    _teamShields.TryGetValue(row.Key, out var teamShields);
                    if(ImGui.TableNextColumn()) {
                        ImGuiHelper.DrawNumericCell($"{teamShields?.Given ?? 0:f0}", -11f);
                    }
                    if(ImGui.TableNextColumn()) {
                        ImGuiHelper.DrawNumericCell($"{teamShields?.Effective ?? 0:f0}", -11f);
                    }
                }
                if(_mitigation != null && ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{TeamMitigated(row.Key):f0}", -11f);
                }
                if(_hasHealingReduced && ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{TeamHealingReduced(row.Key):f0}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{ImGuiHelper.GetTimeSpanString(row.Value.TimeOnCrystal)}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{row.Value.DamageDealtPerKA}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{row.Value.DamageDealtPerLife}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{row.Value.DamageTakenPerLife}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{PerLife(row.Value.HPRestoredPerLife, row.Value.HPRestored, TeamRestored(row.Key, row.Value.HPRestored)):f0}", -11f);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawNumericCell($"{string.Format("{0:0.00}", row.Value.KDA)}", -11f);
                }
            }
        }

        foreach(var row in _scoreboard!) {
            //might have performance implications
            var player = Match.Players!.Where(x => x.Alias.Equals(row.Key)).FirstOrDefault();
            ImGui.TableNextColumn();
            Vector4 rowColor = ImGuiColors.DalamudWhite;
            if(player?.Team == Match.LocalPlayerTeam?.TeamName || (Match.IsSpectated && player?.Team == CrystallineConflictTeamName.Astra)) {
                rowColor = Plugin.Configuration.Colors.CCPlayerTeam;
            } else {
                rowColor = Plugin.Configuration.Colors.CCEnemyTeam;
            }
            rowColor.W = Plugin.Configuration.PlayerRowAlpha;

            var textColor = Match.LocalPlayer is not null && Match.LocalPlayer.Equals(row.Key) ? Plugin.Configuration.Colors.CCLocalPlayer : Plugin.Configuration.Colors.PlayerRowText;
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(rowColor));
            ImGui.TextColored(textColor, $"{row.Key.Name}");
            if(ImGui.TableNextColumn()) {
                ImGui.TextColored(textColor, $"{row.Key.HomeWorld}");
            }
            if(ImGui.TableNextColumn()) {
                var jobString = $"{player?.Job}";
                ImGuiHelper.CenterAlignCursor(jobString);
                ImGui.TextColored(textColor, jobString);
            }

            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawNumericCell($"{(ShowPercentages ? string.Format("{0:P1}", _playerContributions?[row.Key].Kills) : row.Value.Kills)}", -11f, textColor);
            }
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawNumericCell($"{(ShowPercentages ? string.Format("{0:P1}", _playerContributions?[row.Key].Deaths) : row.Value.Deaths)}", -11f, textColor);
            }
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawNumericCell($"{(ShowPercentages ? string.Format("{0:P1}", _playerContributions?[row.Key].Assists) : row.Value.Assists)}", -11f, textColor);
            }
            if(ImGui.TableNextColumn()) {
                AmplificationAnalytics? playerAmplification = null;
                _amplification?.TryGetValue(row.Key, out playerAmplification);
                double shieldDamage = ShieldDamage(row.Key);
                if(DamageCountsAmplification && playerAmplification != null || DamageCountsShields && _hasShieldDamage) {
                    double dealt = DamageDealt(row.Key, row.Value.DamageDealt);
                    double teamDealt = player?.Team is { } damageTeam && (_teamScoreboard?.TryGetValue(damageTeam, out var damageTeamRow) ?? false) ? TeamDamageDealt(damageTeam, damageTeamRow.DamageDealt) : 0;
                    double share = teamDealt > 0 ? dealt / teamDealt : 0;
                    ImGuiHelper.DrawNumericCell(ShowPercentages ? $"{share:P1}" : $"{dealt:f0}", -11f, textColor);
                } else {
                    ImGuiHelper.DrawNumericCell($"{(ShowPercentages ? string.Format("{0:P1}", _playerContributions?[row.Key].DamageDealt) : row.Value.DamageDealt)}", -11f, textColor);
                }
                DrawDamageTooltip(playerAmplification, shieldDamage, row.Value.DamageDealt);
            }
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawNumericCell($"{(ShowPercentages ? string.Format("{0:P1}", _playerContributions?[row.Key].DamageTaken) : row.Value.DamageTaken)}", -11f, textColor);
            }
            HealingAnalytics? playerHealing = null;
            _healing?.TryGetValue(row.Key, out playerHealing);
            double restored = Restored(playerHealing, row.Value.HPRestored);
            if(ImGui.TableNextColumn()) {
                if(HealingCountsRecuperate || _healing == null) {
                    ImGuiHelper.DrawNumericCell($"{(ShowPercentages ? string.Format("{0:P1}", _playerContributions?[row.Key].HPRestored) : row.Value.HPRestored)}", -11f, textColor);
                } else {
                    double teamRestored = player?.Team is { } healingTeam && (_teamScoreboard?.TryGetValue(healingTeam, out var healingTeamRow) ?? false)
                        ? TeamRestored(healingTeam, healingTeamRow.HPRestored) : 0;
                    double share = teamRestored > 0 ? restored / teamRestored : 0;
                    ImGuiHelper.DrawNumericCell(ShowPercentages ? $"{share:P1}" : $"{restored:f0}", -11f, textColor);
                }
                DrawHealingTooltip(playerHealing, row.Value.HPRestored);
            }
            if(_hasEffectiveHealing && ImGui.TableNextColumn()) {
                double effective = HealingData.Effective(playerHealing?.EffectiveSources, HealingCountsRecuperate);
                double teamEffective = player?.Team is { } effectiveTeam ? TeamEffectiveHealing(effectiveTeam) : 0;
                double share = teamEffective > 0 ? effective / teamEffective : 0;
                ImGuiHelper.DrawNumericCell(ShowPercentages ? $"{share:P1}" : $"{effective:f0}", -11f, textColor);
                DrawEffectiveHealingTooltip(playerHealing);
            }
            if (drawShields) {
                ShieldAnalytics? playerShields = null;
                _shields?.TryGetValue(row.Key, out playerShields);
                ShieldAnalytics? playerTeamShields = null;
                if(player?.Team is { } playerTeam) _teamShields.TryGetValue(playerTeam, out playerTeamShields);
                if(ImGui.TableNextColumn()) {
                    double given = playerShields?.Given ?? 0;
                    double share = playerTeamShields?.Given > 0 ? given / playerTeamShields.Given : 0;
                    ImGuiHelper.DrawNumericCell(ShowPercentages ? $"{share:P1}" : $"{given:f0}", -11f, textColor);
                    DrawShieldTooltip(playerShields);
                }
                if(ImGui.TableNextColumn()) {
                    double effective = playerShields?.Effective ?? 0;
                    double share = playerTeamShields?.Effective > 0 ? effective / playerTeamShields.Effective : 0;
                    ImGuiHelper.DrawNumericCell(ShowPercentages ? $"{share:P1}" : $"{effective:f0}", -11f, textColor);
                    DrawShieldTooltip(playerShields);
                }
            }
            if(_mitigation != null && ImGui.TableNextColumn()) {
                _mitigation.TryGetValue(row.Key, out var playerMitigation);
                double mitigated = Mitigated(playerMitigation);
                double teamMitigated = player?.Team is { } mitigationTeam ? TeamMitigated(mitigationTeam) : 0;
                double share = teamMitigated > 0 ? mitigated / teamMitigated : 0;
                ImGuiHelper.DrawNumericCell(ShowPercentages ? $"{share:P1}" : $"{mitigated:f0}", -11f, textColor);
                DrawMitigationTooltip(playerMitigation);
            }
            if(_hasHealingReduced && ImGui.TableNextColumn()) {
                double reduced = HealingReduced(playerHealing);
                double teamReduced = player?.Team is { } reducedTeam ? TeamHealingReduced(reducedTeam) : 0;
                double share = teamReduced > 0 ? reduced / teamReduced : 0;
                ImGuiHelper.DrawNumericCell(ShowPercentages ? $"{share:P1}" : $"{reduced:f0}", -11f, textColor);
                DrawHealingReducedTooltip(playerHealing);
            }
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawNumericCell($"{(ShowPercentages ? string.Format("{0:P1}", _playerContributions?[row.Key].TimeOnCrystal) : ImGuiHelper.GetTimeSpanString(row.Value.TimeOnCrystal))}", -11f, textColor);
            }
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawNumericCell($"{string.Format("{0:f0}", row.Value.DamageDealtPerKA)}", -11f, textColor);
            }
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawNumericCell($"{string.Format("{0:f0}", row.Value.DamageDealtPerLife)}", -11f, textColor);
            }
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawNumericCell($"{string.Format("{0:f0}", row.Value.DamageTakenPerLife)}", -11f, textColor);
            }
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawNumericCell($"{string.Format("{0:f0}", PerLife(row.Value.HPRestoredPerLife, row.Value.HPRestored, restored))}", -11f, textColor);
            }
            if(ImGui.TableNextColumn()) {
                ImGuiHelper.DrawNumericCell($"{string.Format("{0:0.00}", row.Value.KDA)}", -11f, textColor);
            }
        }
    }

    private double Restored(HealingAnalytics? healing, long hpRestored) {
        if(healing == null || HealingCountsRecuperate) return hpRestored;
        return Math.Max(0, hpRestored - HealingData.CommonShare(healing.Sources));
    }

    private double TeamRestored(CrystallineConflictTeamName team, long hpRestored) {
        if(_healing == null || HealingCountsRecuperate) return hpRestored;
        return Math.Max(0, hpRestored - _teamRecuperate.GetValueOrDefault(team));
    }

    private double TeamEffectiveHealing(CrystallineConflictTeamName team) {
        if(_healing == null) return 0;
        return (Match.Players ?? []).Where(x => x.Team == team)
            .Sum(x => HealingData.Effective(_healing.GetValueOrDefault(x.Alias)?.EffectiveSources, HealingCountsRecuperate));
    }

    private static double PerLife(double perLife, long hpRestored, double restored) {
        return hpRestored > 0 ? perLife * restored / hpRestored : perLife;
    }

    private void DrawHealingTooltip(HealingAnalytics? healing, long hpRestored) {
        if(healing == null || healing.Sources.Count == 0 || !ImGui.IsItemHovered()) {
            return;
        }
        bool countRecuperate = HealingCountsRecuperate;
        var sources = healing.Sources
            .Where(x => countRecuperate || !HealingData.IsCommon(x.Key))
            .Select(x => (x.Key, x.Value))
            .Where(x => x.Value >= 0.5)
            .OrderByDescending(x => x.Value)
            .ToList();
        //whatever the scoreboard counted that was not seen
        double other = hpRestored - healing.Healed;
        if(sources.Count == 0 && other < 1) return;
        using var tooltip = ImRaii.Tooltip();
        foreach(var source in sources) {
            ImGui.TextUnformatted($"{HealingSourceName(source.Key)}: {source.Value:f0}");
        }
        if(other >= 1) {
            ImGui.TextUnformatted($"Other: {other:f0}");
        }
    }

    private string HealingSourceName(uint key) {
        if(key >= HealingData.StatusOffset) {
            uint statusId = key - HealingData.StatusOffset;
            return Plugin.DataManager.GetExcelSheet<Status>().GetRowOrDefault(statusId)?.Name.ToString() ?? $"Status {statusId}";
        }
        return Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(key)?.Name.ToString() ?? $"Action {key}";
    }

    private void DrawEffectiveHealingTooltip(HealingAnalytics? healing) {
        if(healing?.EffectiveSources == null || !ImGui.IsItemHovered()) {
            return;
        }
        bool countRecuperate = HealingCountsRecuperate;
        var sources = healing.EffectiveSources
            .Where(x => countRecuperate || !HealingData.IsCommon(x.Key))
            .OrderByDescending(x => x.Value)
            .ToList();
        if(sources.Count == 0) return;
        using var tooltip = ImRaii.Tooltip();
        foreach(var source in sources) {
            ImGui.TextUnformatted($"{HealingSourceName(source.Key)}: {source.Value:f0} of {healing.Sources.GetValueOrDefault(source.Key):f0}");
        }
    }

    private double DamageDealt(PlayerAlias player, long damageDealt) {
        double dealt = damageDealt;
        if(DamageCountsAmplification) dealt += Math.Round(_amplification?.GetValueOrDefault(player)?.Amplified ?? 0);
        if(DamageCountsShields) dealt += ShieldDamage(player);
        return dealt;
    }

    private double ShieldDamage(PlayerAlias player) => Math.Round(Math.Max(0, _shields?.GetValueOrDefault(player)?.Blocked ?? 0));

    private double TeamDamageDealt(CrystallineConflictTeamName team, long damageDealt) {
        if(!DamageCountsShields || !_hasShieldDamage) return damageDealt;
        return damageDealt + (Match.Players ?? []).Where(x => x.Team == team).Sum(x => ShieldDamage(x.Alias));
    }

    private void DrawDamageTooltip(AmplificationAnalytics? amplification, double shieldDamage, long damageDealt) {
        bool amplified = amplification != null && amplification.Amplified >= 0.5;
        if(!amplified && shieldDamage <= 0 || !ImGui.IsItemHovered()) {
            return;
        }
        using var tooltip = ImRaii.Tooltip();
        ImGui.TextUnformatted($"Own damage: {damageDealt}");
        if(shieldDamage > 0) ImGui.TextUnformatted($"Absorbed by enemy shields: {shieldDamage:f0}");
        if(!amplified) return;
        ImGui.TextUnformatted($"Added to other players' damage: {amplification!.Amplified:f0}");
        var statusSheet = Plugin.DataManager.GetExcelSheet<Status>();
        foreach(var status in amplification.Statuses.Where(x => x.Value >= 0.5).OrderByDescending(x => x.Value)) {
            var name = statusSheet.GetRowOrDefault(status.Key)?.Name.ToString() ?? $"Status {status.Key}";
            ImGui.TextUnformatted($"   {name}: {status.Value:f0}");
        }
    }

    private static double HealingReduced(HealingAnalytics? healing) => healing?.ReducedStatuses?.Values.Sum() ?? 0;

    private double TeamHealingReduced(CrystallineConflictTeamName team) {
        if(_healing == null) return 0;
        return (Match.Players ?? []).Where(x => x.Team == team).Sum(x => HealingReduced(_healing.GetValueOrDefault(x.Alias)));
    }

    private void DrawHealingReducedTooltip(HealingAnalytics? healing) {
        if(healing?.ReducedStatuses == null || !ImGui.IsItemHovered()) {
            return;
        }
        var statuses = healing.ReducedStatuses.Where(x => x.Value >= 0.5).OrderByDescending(x => x.Value).ToList();
        if(statuses.Count == 0) return;
        using var tooltip = ImRaii.Tooltip();
        var statusSheet = Plugin.DataManager.GetExcelSheet<Status>();
        foreach(var status in statuses) {
            var name = statusSheet.GetRowOrDefault(status.Key)?.Name.ToString() ?? $"Status {status.Key}";
            ImGui.TextUnformatted($"{name}: {status.Value:f0}");
        }
    }

    private double Mitigated(MitigationAnalytics? mitigation) {
        if(mitigation == null) return 0;
        return MitigationCountsGuard ? mitigation.Mitigated : Math.Max(0, mitigation.Mitigated - MitigationData.GuardShare(mitigation.Statuses));
    }

    private double TeamMitigated(CrystallineConflictTeamName team) {
        double total = _teamMitigation.GetValueOrDefault(team);
        return MitigationCountsGuard ? total : Math.Max(0, total - _teamMitigationGuard.GetValueOrDefault(team));
    }

    private void DrawMitigationTooltip(MitigationAnalytics? mitigation) {
        if(mitigation == null || mitigation.Statuses.Count == 0 || !ImGui.IsItemHovered()) {
            return;
        }
        bool countGuard = MitigationCountsGuard;
        var statuses = mitigation.Statuses
            .Where(x => countGuard || (x.Key != MitigationData.Guard && x.Key != MitigationData.GuardHalved))
            .Select(x => (x.Key, x.Value))
            .Where(x => x.Value >= 0.5)
            .OrderByDescending(x => x.Value)
            .ToList();
        if(statuses.Count == 0) return;
        using var tooltip = ImRaii.Tooltip();
        var statusSheet = Plugin.DataManager.GetExcelSheet<Status>();
        foreach(var status in statuses) {
            var name = statusSheet.GetRowOrDefault(status.Key)?.Name.ToString() ?? $"Status {status.Key}";
            ImGui.TextUnformatted($"{name}: {status.Value:f0}");
        }
    }

    private void DrawShieldTooltip(ShieldAnalytics? shields) {
        if(shields == null || shields.Statuses.Count == 0 || !ImGui.IsItemHovered()) {
            return;
        }
        using var tooltip = ImRaii.Tooltip();
        var statusSheet = Plugin.DataManager.GetExcelSheet<Status>();
        foreach(var status in shields.Statuses.OrderByDescending(x => x.Value.Given)) {
            var name = statusSheet.GetRowOrDefault(status.Key)?.Name.ToString() ?? $"Status {status.Key}";
            var line = $"{name}: {status.Value.Effective:f0} absorbed of {status.Value.Given:f0} given";
            if(status.Value.Applications > 0) {
                line += $" ({status.Value.Applications}x, {status.Value.Effective / status.Value.Applications:f0} of {status.Value.Given / status.Value.Applications:f0} each)";
            }
            ImGui.TextUnformatted(line);
        }
        ImGui.TextUnformatted($"Barriers absorbed {shields.Absorbed:f0} damage for this player.");
    }

    private void DrawTimeline() {
        if(ImGui.Button("Filters")) {
            ImGui.OpenPopup($"{Match.Id}--TimelineFilterPopup");
        }
        FilterPopup();
        ImGui.SameLine();
        string quickSearch = _playerFilter.SearchText;
        ImGuiHelper.SetDynamicWidth(150f, 500f, 3f);
        if(ImGui.InputTextWithHint("###playerQuickSearch", "Search for players and actions...", ref quickSearch, 100)) {
            _playerFilter.SearchText = quickSearch;
            RefreshQueue.QueueDataOperation(() => {
                ApplyTimelineFilters();
            });
        }
        ImGuiHelper.HelpMarker("Comma separate multiple phrases.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(120f * ImGuiHelpers.GlobalScale);
        var snapshotStyle = (int)_snapshotStyle;
        if(ImGui.Combo("Action timing", ref snapshotStyle, SnapshotStyleOptions, SnapshotStyleOptions.Length)) {
            _snapshotStyle = (SnapshotStyle)snapshotStyle;
            if(_snapshotStyle == SnapshotStyle.Impact) {
                foreach(var mEvent in _consolidatedEvents.Where(x => x is CombinedActionEvent)) {
                    mEvent.Timestamp = (mEvent as CombinedActionEvent)!.EffectTime ?? mEvent.Timestamp;
                }
            } else {
                foreach(var mEvent in _consolidatedEvents.Where(x => x is CombinedActionEvent)) {
                    mEvent.Timestamp = (mEvent as CombinedActionEvent)!.CastTime ?? mEvent.Timestamp;
                }
            }
            _consolidatedEvents.Sort();
            SetupTimelineTeamPoints();
        }
        ImGuiHelper.HelpMarker("Affects the ordering of action events and which character snapshots are shown on hover.");
        ImGui.SameLine();
        bool showKnockoutResources = Plugin.Configuration.ShowKnockoutResourcesCC ?? true;
        if(ImGui.Checkbox("MP and Guard", ref showKnockoutResources)) {
            Plugin.Configuration.ShowKnockoutResourcesCC = showKnockoutResources;
            Plugin.DataQueue.QueueDataOperation(Plugin.Configuration.Save);
        }
        ImGuiHelper.HelpMarker("Show each player's MP and Guard availability when they were knocked out.");

        using var child = ImRaii.Child("timelineChild", ImGui.GetContentRegionAvail(), true);
        if(Match.DutyStartTime >= Match.MatchStartTime) {
            ImGui.TextColored(ImGuiColors.DalamudRed, "Timeline incomplete due to duty joined in progress.");
        }
        using(var table = ImRaii.Table("timelineTable", 5)) {
            if(table) {
                ImGui.TableSetupColumn("time", ImGuiTableColumnFlags.WidthFixed, 40f * ImGuiHelpers.GlobalScale);
                ImGui.TableSetupColumn("team1", ImGuiTableColumnFlags.WidthFixed, 30f * ImGuiHelpers.GlobalScale);
                ImGui.TableSetupColumn("crystal", ImGuiTableColumnFlags.WidthFixed, 30f * ImGuiHelpers.GlobalScale);
                ImGui.TableSetupColumn("team2", ImGuiTableColumnFlags.WidthFixed, 30f * ImGuiHelpers.GlobalScale);
                ImGui.TableSetupColumn("text", ImGuiTableColumnFlags.WidthStretch);

                for(var i = 0; i < _consolidatedEvents.Count; i++) {
                    var matchEvent = _consolidatedEvents[i];
                    if(!_consolidatedEventsFiltered.Contains(matchEvent)) continue;
                    var astraColor = _localPlayerTeam == CrystallineConflictTeamName.Umbra ? Plugin.Configuration.Colors.CCEnemyTeam : Plugin.Configuration.Colors.CCPlayerTeam;
                    var umbraColor = _localPlayerTeam == CrystallineConflictTeamName.Umbra ? Plugin.Configuration.Colors.CCPlayerTeam : Plugin.Configuration.Colors.CCEnemyTeam;
                    var crystalColor = ImGuiColors.DalamudWhite;
                    if(_consolidatedEventTeamPoints[i].Crystal > 0) {
                        crystalColor = astraColor;
                    } else if(_consolidatedEventTeamPoints[i].Crystal < 0) {
                        crystalColor = umbraColor;
                    }

                    ImGui.TableNextColumn();
                    var timeDiff = Match.MatchStartTime - matchEvent.Timestamp;
                    ImGui.AlignTextToFramePadding();
                    ImGuiHelper.DrawNumericCell($"{ImGuiHelper.GetTimeSpanString(timeDiff ?? TimeSpan.Zero)} : ");
                    if(_timeline?.Replay != null) {
                        if(ImGui.IsItemHovered()) {
                            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                            ImGui.SetTooltip("Show this moment in the replay");
                        }
                        if(ImGui.IsItemClicked()) {
                            _replayView ??= new(Plugin, Match, _timeline);
                            _replayView.Seek(matchEvent.Timestamp);
                            _openReplay = true;
                        }
                    }
                    ImGui.TableNextColumn();
                    ImGuiHelper.DrawNumericCell($"{_consolidatedEventTeamPoints[i].Astra:0.0}", 0f, astraColor);
                    ImGui.TableNextColumn();
                    ImGuiHelper.DrawNumericCell($"{Math.Abs(_consolidatedEventTeamPoints[i].Crystal):0.0}", 0f, crystalColor);
                    ImGui.TableNextColumn();
                    ImGuiHelper.DrawNumericCell($"{_consolidatedEventTeamPoints[i].Umbra:0.0}", 0f, umbraColor);
                    ImGui.TableNextColumn();
                    var eventType = matchEvent.GetType();
                    switch(eventType) {
                        case Type _ when eventType == typeof(GenericMatchEvent):
                            DrawEvent(matchEvent as GenericMatchEvent);
                            break;
                        case Type _ when eventType == typeof(KnockoutEvent):
                            DrawEvent(matchEvent as KnockoutEvent);
                            break;
                        case Type _ when eventType == typeof(ProgressEvent):
                            DrawEvent(matchEvent as ProgressEvent);
                            break;
                        case Type _ when eventType == typeof(CombinedActionEvent):
                            DrawEvent(matchEvent as CombinedActionEvent);
                            break;
                        case Type _ when eventType == typeof(KeyActionEvent):
                            DrawEvent((KeyActionEvent)matchEvent);
                            break;
                        case Type _ when eventType == typeof(ArenaEvent):
                            DrawEvent((ArenaEvent)matchEvent);
                            break;
                        default:
                            break;
                    }
                }
            }
        }
    }

    internal void FilterPopup() {
        using(var popup = ImRaii.Popup($"{Match.Id}--TimelineFilterPopup")) {
            if(popup) {
                using(var table = ImRaii.Table("timelineTable", 3)) {
                    if(table) {
                        ImGui.TableSetupColumn("c1", ImGuiTableColumnFlags.WidthStretch);
                        ImGui.TableSetupColumn("c2", ImGuiTableColumnFlags.WidthStretch);
                        ImGui.TableSetupColumn("c3", ImGuiTableColumnFlags.WidthStretch);

                        ImGui.TableNextColumn();
                        var f1 = _eventFilters[typeof(GenericMatchEvent)];
                        if(ImGui.Checkbox("Map Events", ref f1)) {
                            _eventFilters[typeof(GenericMatchEvent)] = f1;
                            RefreshQueue.QueueDataOperation(() => {
                                ApplyTimelineFilters();
                            });
                        }
                        ImGui.TableNextColumn();
                        var f2 = _eventFilters[typeof(KnockoutEvent)];
                        if(ImGui.Checkbox("Knockouts", ref f2)) {
                            _eventFilters[typeof(KnockoutEvent)] = f2;
                            RefreshQueue.QueueDataOperation(() => {
                                ApplyTimelineFilters();
                            });
                        }
                        ImGui.TableNextColumn();
                        var f3 = _eventFilters[typeof(CombinedActionEvent)];
                        if(ImGui.Checkbox("Limit Breaks", ref f3)) {
                            _eventFilters[typeof(CombinedActionEvent)] = f3;
                            RefreshQueue.QueueDataOperation(() => {
                                ApplyTimelineFilters();
                            });
                        }

                        ImGui.TableNextColumn();
                        ImGui.TableNextColumn();
                        ImGui.TableNextColumn();

                        ImGui.TableNextColumn();
                        var f4 = _killFilter;
                        if(ImGui.Checkbox("Kills", ref f4)) {
                            _killFilter = f4;
                            RefreshQueue.QueueDataOperation(() => {
                                ApplyTimelineFilters();
                            });
                        }
                        ImGui.TableNextColumn();
                        var f5 = _deathFilter;
                        if(ImGui.Checkbox("Deaths", ref f5)) {
                            _deathFilter = f5;
                            RefreshQueue.QueueDataOperation(() => {
                                ApplyTimelineFilters();
                            });
                        }
                        ImGui.TableNextColumn();

                        ImGui.TableNextColumn();
                        var f6 = _lbCastFilter;
                        if(ImGui.Checkbox("Limit Break Uses", ref f6)) {
                            _lbCastFilter = f6;
                            RefreshQueue.QueueDataOperation(() => {
                                ApplyTimelineFilters();
                            });
                        }
                        ImGui.TableNextColumn();
                        var f7 = _lbImpactFilter;
                        if(ImGui.Checkbox("Limit Break Affected", ref f7)) {
                            _lbImpactFilter = f7;
                            RefreshQueue.QueueDataOperation(() => {
                                ApplyTimelineFilters();
                            });
                        }
                        ImGui.TableNextColumn();

                        ImGui.TableNextColumn();
                        ImGui.TableNextColumn();
                        ImGui.TableNextColumn();

                        if(_hasAdvancedData) {
                            DrawKeyActionFilter("Defensives", KeyActionKind.Defensive, "Defensive cooldowns: Guardian, the Warden's Paean, Heart of Corundum, Chiten and so on.");
                            DrawKeyActionFilter("Crowd Control", KeyActionKind.CrowdControl, "Any action that landed a stun, silence, deep freeze, transformation, knockback or draw-in on an enemy.");
                            DrawKeyActionFilter("Bind and Heavy", KeyActionKind.Hinder, "Any action that landed a bind or heavy on an enemy.");
                            DrawKeyActionFilter("Guard and Purify", KeyActionKind.Guard, null);
                            DrawKeyActionFilter("Vulnerabilities", KeyActionKind.Vulnerability, "Any action that landed a debuff raising the damage an enemy takes: Shield Smite, Onslaught, Chain Stratagem, Toxikon, Dokumori and so on.");
                            DrawKeyActionFilter("Amplifications", KeyActionKind.Amplification, "Actions that raise the damage allies deal, and who got it: Expedient, Embolden, Saber Dance, Dance of the Dawn and Star Prism.");
                            DrawKeyActionFilter("Medicine Kits", KeyActionKind.MedicineKit, "A medicine kit picked up off the ground.");
                            DrawKeyActionFilter("Guard Cracks", KeyActionKind.GuardCrack, "Shield Smite or Chain Stratagem used on an enemy in Guard, which halves what the Guard takes off.");
                        }
                        if(_timeline?.ArenaEvents != null) {
                            ImGui.TableNextColumn();
                            if(ImGui.Checkbox("Arena Events", ref _arenaEventFilter)) {
                                RefreshQueue.QueueDataOperation(() => {
                                    ApplyTimelineFilters();
                                });
                            }
                            ImGuiHelper.HelpMarker("The arena's own events: eruptions and bomb cores picked up on the Volcanic Heart, turbulence on Cloud Nine, the pneumatic parade on the Clockwork Castletown, and heat waves and sandpit creatures on the Red Sands.");
                        }
                    }
                }
            }
        }
    }

    private void DrawKeyActionFilter(string label, KeyActionKind kind, string? help) {
        ImGui.TableNextColumn();
        var enabled = _keyActionFilters[kind];
        if(ImGui.Checkbox(label, ref enabled)) {
            _keyActionFilters[kind] = enabled;
            RefreshQueue.QueueDataOperation(() => {
                ApplyTimelineFilters();
            });
        }
        if(help != null) {
            ImGuiHelper.HelpMarker(help);
        }
    }

    /// <summary>
    /// Loads what the scoreboard's extra columns and options need. Nothing is
    /// loaded unless "Advanced" is ticked, so everything that hangs
    /// off these stays hidden.
    /// </summary>
    private void LoadAdvancedScoreboard() {
        _mitigation = null;
        _amplification = null;
        _healing = null;
        _shields = null;
        _hasEffectiveHealing = false;
        _hasHealingReduced = false;
        _teamMitigation.Clear();
        _teamMitigationGuard.Clear();
        _teamRecuperate.Clear();
        _teamShields.Clear();
        _hasShieldDamage = false;
        _hasAdvancedData = _timeline != null && (_timeline.PlayerShieldAnalytics != null || _timeline.PlayerMitigationAnalytics != null || _timeline.PlayerHealingAnalytics != null);
        if(_timeline == null || !AdvancedScoreboard) {
            return;
        }

        //these go by fixed values per status, which a game patch can change
        bool validated = !Match.Flags.HasFlag(CCValidationFlag.UnvalidatedGameVersion);
        _mitigation = validated ? _timeline.PlayerMitigationAnalytics : null;
        _amplification = validated ? _timeline.PlayerAmplificationAnalytics : null;
        if(_mitigation != null) {
            foreach(var player in Match.Players ?? []) {
                if(player.Team is not { } team || !_mitigation.TryGetValue(player.Alias, out var playerMitigation)) continue;
                _teamMitigation[team] = _teamMitigation.GetValueOrDefault(team) + playerMitigation.Mitigated;
                _teamMitigationGuard[team] = _teamMitigationGuard.GetValueOrDefault(team) + MitigationData.GuardShare(playerMitigation.Statuses);
            }
        }
        _healing = _timeline.PlayerHealingAnalytics;
        if(_healing != null) {
            _hasEffectiveHealing = _healing.Values.Any(x => x.EffectiveSources != null);
            _hasHealingReduced = validated && _healing.Values.Any(x => x.ReducedStatuses != null);
            foreach(var player in Match.Players ?? []) {
                if(player.Team is not { } team || !_healing.TryGetValue(player.Alias, out var playerHealing)) continue;
                _teamRecuperate[team] = _teamRecuperate.GetValueOrDefault(team) + HealingData.CommonShare(playerHealing.Sources);
            }
        }
        _shields = _timeline.PlayerShieldAnalytics;
        if(_shields != null) {
            _hasShieldDamage = _shields.Values.Any(x => x.Blocked != null);
            foreach(var player in Match.Players ?? []) {
                if(player.Team is not { } team || !_shields.TryGetValue(player.Alias, out var playerShields)) continue;
                if(!_teamShields.TryGetValue(team, out var teamShields)) {
                    teamShields = new();
                    _teamShields[team] = teamShields;
                }
                teamShields.Given += playerShields.Given;
                teamShields.Effective += playerShields.Effective;
                teamShields.Absorbed += playerShields.Absorbed;
            }
        }
    }

    private void DrawEvent(GenericMatchEvent mEvent) {
        switch(mEvent.Type) {
            case CrystallineConflictMatchEvent.CrystalUnchained:
                ImGui.Text("The crystal has been unchained.");
                break;
            case CrystallineConflictMatchEvent.OvertimeCommenced:
                ImGui.Text("Overtime has started.");
                break;
            case CrystallineConflictMatchEvent.MatchEnded:
                var color = Plugin.Configuration.Colors.CCEnemyTeam;
                if(_localPlayerTeam == null && Match.MatchWinner == CrystallineConflictTeamName.Astra
                    || Match.MatchWinner == _localPlayerTeam) {
                    color = Plugin.Configuration.Colors.CCPlayerTeam;
                }
                if(Match.MatchWinner != null) {
                    using(var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(0f, ImGui.GetStyle().ItemSpacing.Y))) {
                        ImGui.TextColored(color, $"Team {Match.MatchWinner}");
                        ImGui.SameLine();
                        ImGui.Text(" is victorious!");
                    }
                } else {
                    ImGui.Text("The match has ended...");
                }
                break;
            case CrystallineConflictMatchEvent.SpecialEvent:
                switch(Match.Arena) {
                    case CrystallineConflictMap.VolcanicHeart:
                        ImGui.Text("Igneous matter spews forth!");
                        break;
                    case CrystallineConflictMap.CloudNine:
                        ImGui.Text("The winds whip and churn!");
                        break;
                    case CrystallineConflictMap.ClockworkCastleTown:
                        ImGui.Text("The pneumatic parade is underway!");
                        break;
                    case CrystallineConflictMap.RedSands:
                        ImGui.Text("The desert heat intensifies!");
                        break;
                    default:
                        ImGui.Text("A special map event has occurred.");
                        break;
                }

                break;
            default:
                break;
        }
    }

    private void DrawEvent(ProgressEvent mEvent) {
        var color = Plugin.Configuration.Colors.CCEnemyTeam;
        if(_localPlayerTeam == null && mEvent.Team == CrystallineConflictTeamName.Astra
            || mEvent.Team == _localPlayerTeam) {
            color = Plugin.Configuration.Colors.CCPlayerTeam;
        }
        switch(mEvent.Type) {
            case 1:
                using(var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(0f, ImGui.GetStyle().ItemSpacing.Y))) {
                    ImGui.TextColored(color, $"Team {mEvent.Team}");
                    ImGui.SameLine();
                    ImGui.Text(" has breached the checkpoint.");
                }
                break;
            default:
                break;
        }
    }

    private void DrawEvent(KnockoutEvent mEvent) {
        var victimPlayer = _players.FirstOrDefault(x => x.Alias.Equals(mEvent.Victim));
        var killerPlayer = _players.FirstOrDefault(x => x.Alias.Equals(mEvent.CreditedKiller));

        using var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(0f, ImGui.GetStyle().ItemSpacing.Y));

        if(mEvent.KillerNameId != null) {
            ImGui.Text($"{_bNPCNames[(uint)mEvent.KillerNameId]}");
            if(mEvent.CreditedKiller != null) {
                ImGui.SameLine();
                ImGui.Text(" (");
                ImGui.SameLine();
                DrawPlayer(mEvent.CreditedKiller, false, mEvent.CreditedKillerSnapshot);
                ImGui.SameLine();
                ImGui.Text(")");
            }
        } else {
            if(mEvent.CreditedKiller != null) {
                DrawPlayer(mEvent.CreditedKiller, false, mEvent.CreditedKillerSnapshot);
                ImGui.SameLine();
            } else {
                ImGui.Text($"A gentle breeze somehow ");
            }
        }
        ImGui.SameLine();
        ImGui.Text(" knocked out ");
        ImGui.SameLine();
        DrawPlayer(mEvent.Victim, false, mEvent.VictimSnapshot);
        ImGui.SameLine();
        DrawKnockoutResources(mEvent);
    }

    //victim's MP and Guard availability at the time of a knockout
    private void DrawKnockoutResources(KnockoutEvent mEvent) {
        //older matches did not record these
        if(mEvent.VictimLastAliveMP == null || !(Plugin.Configuration.ShowKnockoutResourcesCC ?? true)) {
            return;
        }
        var mp = (uint)mEvent.VictimLastAliveMP;
        ImGui.SameLine();
        ImGui.TextColored(mp >= 2500 ? ImGuiColors.DalamudOrange : ImGuiColors.DalamudGrey3, $"   {mp} MP");
        if(ImGui.IsItemHovered()) {
            ImGuiHelper.WrappedTooltip($"MP when knocked out: {mp} / 10000.");
        }

        var guardRecast = TimeSpan.FromSeconds(30);
        var sinceGuard = mEvent.Timestamp - mEvent.VictimLastGuard;
        bool guardReady = sinceGuard == null || sinceGuard >= guardRecast;
        var guardLeft = guardReady ? 0 : Math.Ceiling((guardRecast - sinceGuard!.Value).TotalSeconds);
        var guardTooltip = guardReady ? "Guard was ready."
            : $"Guard was on cooldown: {guardLeft}s left (used {sinceGuard!.Value.TotalSeconds:0.0}s before the knockout).";
        ImGui.SameLine();
        ImGui.Text(" ");
        ImGui.SameLine();
        using(ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.3f, !guardReady)) {
            if(_actionIcons.TryGetValue((uint)KeyAction.Guard, out var guardIcon)) {
                ImGui.Image(Plugin.WindowManager.GetTextureHandle(guardIcon), new Vector2(20 * ImGuiHelpers.GlobalScale));
            } else {
                ImGui.Text("Guard");
            }
        }
        if(ImGui.IsItemHovered()) {
            ImGuiHelper.WrappedTooltip(guardTooltip);
        }
        if(!guardReady) {
            ImGui.SameLine();
            ImGui.TextDisabled($" {guardLeft}s");
            if(ImGui.IsItemHovered()) {
                ImGuiHelper.WrappedTooltip(guardTooltip);
            }
        }
    }

    private static string ArenaEventLabel(ArenaEventKind kind) => kind switch {
        ArenaEventKind.Eruption => "Eruption",
        ArenaEventKind.BombCore => "Bomb Core",
        ArenaEventKind.Feathers => "Black Chocobo Feathers",
        ArenaEventKind.Turbulence => "Turbulence",
        ArenaEventKind.PneumaticParade => "Pneumatic Parade",
        ArenaEventKind.Tsujigiri => "Clockwork Yojimbo",
        ArenaEventKind.Onmyojutsu => "Clockwork Onmyoji",
        ArenaEventKind.HeatWave => "Heat Wave",
        ArenaEventKind.Antlion => "Red Sands Antlion",
        ArenaEventKind.Sabotender => "Sabotender",
        ArenaEventKind.Acutender => "Acutender",
        ArenaEventKind.TatamiTwist => "Trick Floor",
        _ => "",
    };

    private void DrawEvent(ArenaEvent mEvent) {
        using var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        //the first player, with the rest on hover
        void Players() {
            if(mEvent.Players.Count == 0) return;
            DrawPlayer((PlayerAlias)mEvent.Players[0]);
            if(mEvent.Players.Count > 1) {
                ImGui.SameLine();
                ImGui.TextDisabled($" +{mEvent.Players.Count - 1}");
                if(ImGui.IsItemHovered()) {
                    using var tooltip = ImRaii.Tooltip();
                    for(int i = 1; i < mEvent.Players.Count; i++) {
                        DrawPlayer((PlayerAlias)mEvent.Players[i]);
                    }
                }
            }
        }
        void Line(string before, string after, string nobody) {
            if(mEvent.Players.Count == 0) {
                ImGui.Text(nobody);
                return;
            }
            if(before.Length > 0) {
                ImGui.Text(before);
                ImGui.SameLine();
            }
            Players();
            if(after.Length > 0) {
                ImGui.SameLine();
                ImGui.Text(after);
            }
        }
        switch(mEvent.Kind) {
            case ArenaEventKind.Eruption:
                ImGui.Text("The volcano erupts: bomb cores are falling.");
                break;
            case ArenaEventKind.BombCore:
                Line("", $" picked up a bomb core (Hardcore x{mEvent.Value}).", "A bomb core was picked up.");
                break;
            case ArenaEventKind.Feathers:
                ImGui.Text("Black chocobo feathers appear: turbulence in 20s.");
                break;
            case ArenaEventKind.Turbulence:
                Line("Turbulence: ", " caught a feather.", "Turbulence: nobody caught a feather.");
                break;
            case ArenaEventKind.PneumaticParade:
                ImGui.Text("The pneumatic parade begins.");
                break;
            case ArenaEventKind.Tsujigiri:
                Line("The clockwork yojimbo cut ", ".", "The clockwork yojimbo struck.");
                break;
            case ArenaEventKind.Onmyojutsu:
                Line("The clockwork onmyoji shrank ", ".", "The clockwork onmyoji gazed.");
                break;
            case ArenaEventKind.HeatWave:
                ImGui.Text("A heat wave begins: geysers at the sandpits for 40s.");
                break;
            case ArenaEventKind.Antlion:
                Line("An antlion devoured ", ".", "An antlion rose from the sandpit and caught nobody.");
                break;
            case ArenaEventKind.Sabotender:
                Line("A sabotender's 100,000 Needles hit ", mEvent.Value > 0 ? $" for {mEvent.Value:N0} each." : ".", "A sabotender's 100,000 Needles hit nobody.");
                break;
            case ArenaEventKind.Acutender:
                Line("An acutender shielded ", ".", "An acutender shielded nobody.");
                break;
            case ArenaEventKind.TatamiTwist:
                Line("A trick floor flipped under ", ".", "A trick floor flipped.");
                break;
        }
    }

    private void DrawEvent(KeyActionEvent mEvent) {
        using var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        DrawPlayer((PlayerAlias)mEvent.Actor);
        ImGui.SameLine();
        bool medicineKit = mEvent.Kind == KeyActionKind.MedicineKit;
        ImGui.Text(medicineKit ? " picked up " : " used ");
        ImGui.SameLine();
        if(_actionIcons.TryGetValue(mEvent.ActionId, out var icon)) {
            ImGui.Image(Plugin.WindowManager.GetTextureHandle(icon), new Vector2(24 * ImGuiHelpers.GlobalScale));
            ImGui.SameLine();
        }
        ImGui.Text(medicineKit ? " Medicine Kit" : $" {_actionNames.GetValueOrDefault(mEvent.ActionId, "")}");
        if(mEvent.Targets.Count > 0) {
            ImGui.SameLine();
            ImGui.Text(" on ");
            ImGui.SameLine();
            DrawPlayer((PlayerAlias)mEvent.Targets[0]);
        }
        if(mEvent.Targets.Count > 1) {
            ImGui.SameLine();
            ImGui.TextDisabled($" +{mEvent.Targets.Count - 1}");
            if(ImGui.IsItemHovered()) {
                using var tooltip = ImRaii.Tooltip();
                for(int i = 1; i < mEvent.Targets.Count; i++) {
                    DrawPlayer((PlayerAlias)mEvent.Targets[i]);
                }
            }
        }
        if(mEvent.Kind == KeyActionKind.GuardCrack) {
            ImGui.SameLine();
            ImGui.Text(" ");
            if(_actionIcons.TryGetValue(mEvent.StatusId + CrystallineConflictMatchTimeline.StatusIdOffset, out var crackedIcon)) {
                ImGui.SameLine();
                //status icons are 3:4
                ImGui.Image(Plugin.WindowManager.GetTextureHandle(crackedIcon), new Vector2(18, 24) * ImGuiHelpers.GlobalScale);
            }
            ImGui.SameLine();
            ImGui.TextDisabled(" (Guard cracked)");
        } else if(mEvent.Kind == KeyActionKind.Vulnerability) {
            if(AmplificationData.Statuses.TryGetValue(mEvent.StatusId, out var vulnerability)) {
                ImGui.SameLine();
                ImGui.TextDisabled($" (+{vulnerability.Bonus * 100:0}% damage taken)");
            }
        } else if(mEvent.Kind == KeyActionKind.Amplification) {
            if(AmplificationData.Statuses.TryGetValue(mEvent.StatusId, out var amplification)) {
                ImGui.SameLine();
                ImGui.TextDisabled($" (+{amplification.Bonus * 100:0}% damage dealt)");
            }
        } else if(mEvent.StatusId != 0 && _statusNames.TryGetValue(mEvent.StatusId, out var statusName) && statusName.Length > 0) {
            ImGui.SameLine();
            ImGui.TextDisabled($" ({statusName})");
        }
    }

    private void DrawEvent(CombinedActionEvent mEvent) {
        List<PlayerAlias> affectedPlayers = [];
        bool includeSelf = mEvent.ActionId == (uint)LimitBreak.SouthernCross
            || mEvent.ActionId == (uint)LimitBreak.EverlastingFlight;
        if(mEvent.PlayerCastTarget != null
            && (!mEvent.PlayerCastTarget.Equals(mEvent.Actor) || includeSelf)) {
            affectedPlayers.Add(mEvent.PlayerCastTarget);
        }
        for(int i = 0; i < mEvent.AffectedPlayers?.Count; i++) {
            var affectedPlayer = mEvent.AffectedPlayers[i];
            if((!affectedPlayer.Equals(mEvent.Actor) || includeSelf) &&
                !affectedPlayer.Equals(mEvent.PlayerCastTarget) &&
                !affectedPlayers.Contains(affectedPlayer)) {
                affectedPlayers.Add(affectedPlayer);
            }
        }

        using var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);

        var actorSnapshot = _snapshotStyle == 0 ? mEvent.CastSnapshots?[mEvent.Actor] : mEvent.EffectSnapshots?[mEvent.Actor];
        DrawPlayer(mEvent.Actor, false, actorSnapshot);

        ImGui.SameLine();
        if(mEvent.EffectTime != null) {
            if(_snapshotStyle == SnapshotStyle.Impact) {
                ImGui.Text($" used ");
            } else {
                ImGui.Text($" cast ");
            }
        } else {
            ImGui.Text($" ghosted ");
        }
        ImGui.SameLine();
        ImGui.Image(Plugin.WindowManager.GetTextureHandle(_actionIcons[mEvent.ActionId]), new Vector2(24 * ImGuiHelpers.GlobalScale));
        ImGui.SameLine();
        ImGui.Text($" {_actionNames[mEvent.ActionId]}");
        ImGui.SameLine();
        if(affectedPlayers.Count > 0) {
            ImGui.Text(" on ");
            ImGui.SameLine();
            BattleCharaSnapshot? effectSnapshot = null;
            BattleCharaSnapshot? castSnapshot = null;
            if(mEvent.CastSnapshots?.ContainsKey(affectedPlayers[0]) ?? false) {
                castSnapshot = mEvent.CastSnapshots?[affectedPlayers[0]];
            }
            if(mEvent.EffectSnapshots?.ContainsKey(affectedPlayers[0]) ?? false) {
                effectSnapshot = mEvent.EffectSnapshots?[affectedPlayers[0]];
            }
            var snapshot = _snapshotStyle == 0 ? castSnapshot : effectSnapshot;
            DrawPlayer(affectedPlayers[0], false, snapshot);
        }

        if(affectedPlayers.Count > 1) {
            ImGui.SameLine();
            ImGui.TextDisabled($" +{affectedPlayers.Count - 1}");
            if(ImGui.IsItemHovered()) {
                using var tooltip = ImRaii.Tooltip();
                for(int i = 1; i < affectedPlayers.Count; i++) {
                    BattleCharaSnapshot? effectSnapshot = null;
                    BattleCharaSnapshot? castSnapshot = null;
                    if(mEvent.CastSnapshots?.ContainsKey(affectedPlayers[i]) ?? false) {
                        castSnapshot = mEvent.CastSnapshots?[affectedPlayers[i]];
                    }
                    if(mEvent.EffectSnapshots?.ContainsKey(affectedPlayers[i]) ?? false) {
                        effectSnapshot = mEvent.EffectSnapshots?[affectedPlayers[i]];
                    }
                    var snapshot = _snapshotStyle == 0 ? castSnapshot : effectSnapshot;
                    DrawPlayer(affectedPlayers[i], false, snapshot, false);
                    if(i < affectedPlayers.Count - 1) {
                        ImGui.NewLine();
                        ImGui.Separator();
                    }
                }
            }
        }

        ImGui.SameLine();
        if(mEvent.EffectTime != null) {
            ImGui.Text($" ");
        } else {
            ImGui.Text($"...");
        }
    }

    private void DrawPlayer(PlayerAlias name, bool highlightLocalPlayer = false, BattleCharaSnapshot? snapshot = null, bool tooltipSnapshot = true) {
        var player = _players.FirstOrDefault(x => x.Alias.Equals(name));
        Vector4 color = GetTeamColor(player?.Team);
        if(highlightLocalPlayer && name == Match.LocalPlayer) {
            color = Plugin.Configuration.Colors.CCLocalPlayer;
        }

        using(var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero)) {
            if(player?.Job != null && TextureHelper.JobIcons.TryGetValue((Job)player.Job, out var icon)) {
                ImGui.Image(Plugin.WindowManager.GetTextureHandle(icon), new Vector2(24 * ImGuiHelpers.GlobalScale));
                ImGui.SameLine();
            }
        }
        using(var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(0f, ImGui.GetStyle().ItemSpacing.Y))) {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(color, $" {name.Name}");
        }

        if(snapshot != null) {
            if(tooltipSnapshot && ImGui.IsItemHovered()) {
                using(ImRaii.Tooltip()) {
                    Plugin.WindowManager.DrawPlayerSnapshot(snapshot);
                }
            } else if(!tooltipSnapshot) {
                Plugin.WindowManager.DrawPlayerSnapshot(snapshot);
            }
        }
    }

    private void DrawGraphs() {
        //filters

        ImGui.Checkbox("Knockouts", ref _knockoutIcons);
        ImGui.SameLine();
        ImGui.Checkbox("Limit Breaks", ref _limitBreakIcons);

        using var child = ImRaii.Child("graphChild", ImGui.GetContentRegionAvail(), true);
        if(child) {
            if(_timeline?.CrystalPosition != null) {
                DrawCrystalProgressGraph();
            }
        }
    }

    private void DrawCrystalProgressGraph() {
        using var plot = ImRaii.Plot("Crystal Progress", new Vector2(ImGui.GetContentRegionAvail().X, 500f * ImGuiHelpers.GlobalScale), ImPlotFlags.None);

        if(!plot) {
            return;
        }

        double[] yTicks = [-100, -50, 0, 50, 100];

        float[] fiftyXs = [300, 300];
        float[] fiftyYs = [-100, 100];

        float[] xInitialLimits = [0, 900];
        if(Match.MatchDuration <= TimeSpan.FromMinutes(5)) {
            xInitialLimits[1] = 300;
        }

        ImPlot.SetupAxisScale(ImAxis.X1, ImPlotScale.Linear);
        //ImPlot.SetupAxesLimits(xInitialLimits[0], xInitialLimits[1], -100, 100, ImPlotCond.Once);
        ImPlot.SetupAxisLimitsConstraints(ImAxis.X1, 0, 900);
        ImPlot.SetupAxisLimitsConstraints(ImAxis.Y1, -100, 100);

        ImPlot.SetupAxes("Match Time", "", ImPlotAxisFlags.None, ImPlotAxisFlags.None);
        ImPlot.SetupLegend(ImPlotLocation.NorthWest, ImPlotLegendFlags.Horizontal | ImPlotLegendFlags.Outside);

        ImPlot.SetupAxisTicks(ImAxis.X1, ref _xAxisTicks[0], _xAxisTicks.Length, _xAxisLabels);
        ImPlot.SetupAxisTicks(ImAxis.Y1, ref yTicks[0], yTicks.Length);

        var astraColor = GetTeamColor(CrystallineConflictTeamName.Astra);
        var umbraColor = GetTeamColor(CrystallineConflictTeamName.Umbra);

        using(var style = ImRaii.PushColor(ImPlotCol.Line, ImGuiColors.DalamudOrange)) {
            using var _ = ImRaii.PushStyle(ImPlotStyleVar.LineWeight, 1f * ImGuiHelpers.GlobalScale);
            ImPlot.PlotStairs("Overtime", ref fiftyXs[0],
                ref fiftyYs[0],
                fiftyXs.Length, ImPlotStairsFlags.None);
        }

        using(var style = ImRaii.PushColor(ImPlotCol.Line, ImGuiColors.DalamudWhite)) {
            using var _ = ImRaii.PushStyle(ImPlotStyleVar.LineWeight, 1f * ImGuiHelpers.GlobalScale);
            ImPlot.PlotStairs("Crystal Position", ref _crystalPosition.Xs[0],
                ref _crystalPosition.Ys[0],
                _crystalPosition.Xs.Length, ImPlotStairsFlags.None);
        }

        using(var style = ImRaii.PushColor(ImPlotCol.Line, astraColor)) {
            using var _ = ImRaii.PushStyle(ImPlotStyleVar.LineWeight, 3f * ImGuiHelpers.GlobalScale);
            ImPlot.PlotStairs("Astra Progress", ref _teamPoints[CrystallineConflictTeamName.Astra].Xs[0],
                ref _teamPoints[CrystallineConflictTeamName.Astra].Ys[0],
                _teamPoints[CrystallineConflictTeamName.Astra].Xs.Length, ImPlotStairsFlags.None);
        }

        using(var style = ImRaii.PushColor(ImPlotCol.Line, umbraColor)) {
            using var _ = ImRaii.PushStyle(ImPlotStyleVar.LineWeight, 3f * ImGuiHelpers.GlobalScale);
            ImPlot.PlotStairs("Umbra Progress", ref _teamPoints[CrystallineConflictTeamName.Umbra].Xs[0],
                ref _teamPoints[CrystallineConflictTeamName.Umbra].Ys[0],
                _teamPoints[CrystallineConflictTeamName.Umbra].Xs.Length, ImPlotStairsFlags.None);
        }

        using(var style = ImRaii.PushColor(ImPlotCol.Line, astraColor - new Vector4(0f, 0f, 0f, 0.6f))) {
            using var _ = ImRaii.PushStyle(ImPlotStyleVar.LineWeight, 2f * ImGuiHelpers.GlobalScale);
            ImPlot.PlotStairs("Astra Checkpoint", ref _teamMidPoints[CrystallineConflictTeamName.Astra].Xs[0],
                ref _teamMidPoints[CrystallineConflictTeamName.Astra].Ys[0],
                _teamMidPoints[CrystallineConflictTeamName.Astra].Xs.Length, ImPlotStairsFlags.None);
        }

        using(var style = ImRaii.PushColor(ImPlotCol.Line, umbraColor - new Vector4(0f, 0f, 0f, 0.6f))) {
            using var _ = ImRaii.PushStyle(ImPlotStyleVar.LineWeight, 2f * ImGuiHelpers.GlobalScale);
            ImPlot.PlotStairs("Umbra Checkpoint", ref _teamMidPoints[CrystallineConflictTeamName.Umbra].Xs[0],
                ref _teamMidPoints[CrystallineConflictTeamName.Umbra].Ys[0],
                _teamMidPoints[CrystallineConflictTeamName.Umbra].Xs.Length, ImPlotStairsFlags.None);
        }

        if(_knockoutIcons) {
            DrawKnockoutIcons();
        }
        if(_limitBreakIcons) {
            DrawLimitBreakIcons();
        }
    }

    private void DrawKnockoutIcons() {
        foreach(var mEvent in _timeline?.Kills ?? []) {
            var player = _players.FirstOrDefault(x => x.Alias.Equals(mEvent.Victim));
            var eventTime = (mEvent.Timestamp - (Match.MatchStartTime ?? DateTime.MinValue)).TotalSeconds;
            var size = 25f * ImGuiHelpers.GlobalScale;
            var adj = new Vector2(-1, 1) * size / 2f;

            double posY = 25;
            if(player.Team == _localPlayerTeam || _localPlayerTeam == null && player.Team == CrystallineConflictTeamName.Astra) {
                posY = -25;
            }
            var startPosPixels = ImPlot.PlotToPixels(eventTime, posY) + adj;
            var startPosPlot = ImPlot.PixelsToPlot(startPosPixels);
            var endPosPlot = ImPlot.PixelsToPlot(startPosPixels.X + size, startPosPixels.Y - size);
            var endPosPixels = ImPlot.PlotToPixels(endPosPlot);

            TextureHelper.JobIcons.TryGetValue((Job)player.Job, out var icon);
            ImPlot.PlotImage($"##knockoutEvent-{mEvent.GetHashCode()}", Plugin.WindowManager.GetTextureHandle(icon), startPosPlot, endPosPlot);
            Vector2 mousePos = ImGui.GetMousePos();
            //Plugin.Log2.Debug($"{mEvent.Victim} mouse position: {mousePos} startPosition: {startPosPixels} endPosition: {endPosPixels}");
            if(mousePos.X >= startPosPixels.X && mousePos.X <= endPosPixels.X &&
                mousePos.Y >= endPosPixels.Y && mousePos.Y <= startPosPixels.Y) {
                using(ImRaii.Tooltip()) {
                    DrawEvent(mEvent);
                }
            }
        }
    }

    private void DrawLimitBreakIcons() {
        foreach(var mEvent in _consolidatedEvents.Where(x => x is CombinedActionEvent) ?? []) {
            var actionEvent = mEvent as CombinedActionEvent;
            var player = _players.FirstOrDefault(x => x.Alias.Equals(actionEvent.Actor));
            var eventTime = (mEvent.Timestamp - (Match.MatchStartTime ?? DateTime.MinValue)).TotalSeconds;
            var size = 25f * ImGuiHelpers.GlobalScale;
            var adj = new Vector2(-1, 1) * size / 2f;

            double posY = -75;
            if(player.Team == _localPlayerTeam || _localPlayerTeam == null && player.Team == CrystallineConflictTeamName.Astra) {
                posY = 75;
            }
            var startPosPixels = ImPlot.PlotToPixels(eventTime, posY) + adj;
            var startPosPlot = ImPlot.PixelsToPlot(startPosPixels);
            var endPosPlot = ImPlot.PixelsToPlot(startPosPixels.X + size, startPosPixels.Y - size);
            var endPosPixels = ImPlot.PlotToPixels(endPosPlot);

            ImPlot.PlotImage($"##knockoutEvent-{mEvent.GetHashCode()}", Plugin.WindowManager.GetTextureHandle(_actionIcons[actionEvent.ActionId]), startPosPlot, endPosPlot);
            Vector2 mousePos = ImGui.GetMousePos();
            if(mousePos.X >= startPosPixels.X && mousePos.X <= endPosPixels.X &&
                mousePos.Y >= endPosPixels.Y && mousePos.Y <= startPosPixels.Y) {
                using(ImRaii.Tooltip()) {
                    DrawEvent(actionEvent);
                }
            }
        }
    }

    private void DrawCasts() {
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.25f);
        if(ImGui.Combo("Source", ref _actionSelectionIndex, _actionSelectionList.ToArray(), _actionSelectionList.Count)) {
            if(_actionSelectionIndex == 0) {
                _actionSelectionPlayer = null;
                _actionSelectionNameId = null;
            } else if(_actionSelectionIndex <= _players.Count) {
                _actionSelectionPlayer = (PlayerAlias)_actionSelectionList[_actionSelectionIndex];
                _actionSelectionNameId = null;
                _triggerSort = true;
            } else {
                _actionSelectionPlayer = null;
                //inefficient
                _actionSelectionNameId = _bNPCNames.First(x => x.Value.Equals(_actionSelectionList[_actionSelectionIndex])).Key;
                _triggerSort = true;
            }
        }
        ImGui.SameLine();
        if(ImGui.Checkbox("Combine related actions", ref _summarizeActions)) {

        }

        using var child = ImRaii.Child("castsChild", ImGui.GetContentRegionAvail(), false, ImGuiWindowFlags.NoScrollbar);
        if(child) {
            Dictionary<uint, FlattenedActionAnalytics>? totalAnalytics = null;
            if(_actionSelectionPlayer != null) {
                if(!_filteredPlayerAnalytics?.TryGetValue(_actionSelectionPlayer, out totalAnalytics) ?? true) {
                    ImGui.TextDisabled("No actions by actor.");
                    //return;
                } else {
                    if(_summarizeActions) {
                        DrawActionTable(_actionSetPlayerAnalytics[_actionSelectionPlayer], _targetedPlayerActionAnalytics[_actionSelectionPlayer]);
                    } else {
                        DrawActionTable(totalAnalytics, _targetedPlayerActionAnalytics[_actionSelectionPlayer]);
                    }
                }
            } else if(_actionSelectionNameId != null) {
                if(!_filteredNameIdAnalytics?.TryGetValue((uint)_actionSelectionNameId, out totalAnalytics) ?? true) {
                    ImGui.TextDisabled("No actions by actor.");
                    //return;
                } else {
                    DrawActionTable(totalAnalytics, _targetedNameIdActionAnalytics[_actionSelectionNameId ?? 0]);
                }
            } else {
                DrawKeyCastsTable();
            }
        }
    }

    private void DrawActionTable(Dictionary<uint, FlattenedActionAnalytics> totalAnalytics
        , Dictionary<uint, TargetedActionAnalytics>? targetedAnalytics) {
        //#if DEBUG
        //        long totalDmg = 0;
        //        long totalHeal = 0;
        //        foreach(var action in totalAnalytics ?? []) {
        //            totalDmg += action.Value.Damage;
        //            totalHeal += action.Value.Heal;
        //        }
        //        ImGui.Text($"Damage: {totalDmg} Healing: {totalHeal}");
        //#endif

        //ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.65f);
        //using var child = ImRaii.Child("playerCastsChild", new Vector2(ImGui.GetContentRegionAvail().X * 0.65f, 0), false, ImGuiWindowFlags.NoScrollbar);
        var tableFlags = ImGuiTableFlags.Sortable | ImGuiTableFlags.Hideable | ImGuiTableFlags.Reorderable | ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY
            | ImGuiTableFlags.NoSavedSettings | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.Borders;
        if(Plugin.Configuration.StretchScoreboardColumns ?? false) {
            tableFlags -= ImGuiTableFlags.ScrollX;
        }
        using(var table = ImRaii.Table("playeCastsTable", 14, tableFlags)) {
            if(table) {
                var widthStyle = Plugin.Configuration.StretchScoreboardColumns ?? false ? ImGuiTableColumnFlags.WidthStretch : ImGuiTableColumnFlags.WidthFixed;
                ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.NoHide, ImGuiHelpers.GlobalScale * 100f, 0);
                ImGui.TableSetupColumn("Casts", widthStyle, ImGuiHelpers.GlobalScale * 52f, (uint)"Casts".GetHashCode());
                ImGui.TableSetupColumn("Total Targets", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)"Targets".GetHashCode());
                ImGui.TableSetupColumn("Average Targets", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)"AverageTargets".GetHashCode());
                ImGui.TableSetupColumn("Total Damage", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)"Damage".GetHashCode());
                ImGui.TableSetupColumn("Average Damage", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)"AverageDamage".GetHashCode());
                //ImGui.TableSetupColumn("Total Reflect Damage", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 65f, (uint)"ReflectDamage".GetHashCode());
                //ImGui.TableSetupColumn("Average Reflect Damage", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 65f, (uint)"AverageReflectDamage".GetHashCode());
                ImGui.TableSetupColumn("Total Heal", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)"Heal".GetHashCode());
                ImGui.TableSetupColumn("Average Heal", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)"AverageHeal".GetHashCode());
                ImGui.TableSetupColumn("Total MP Drain", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 65f, (uint)"MPDrain".GetHashCode());
                ImGui.TableSetupColumn("Average MP Drain", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 65f, (uint)"AverageMPDrain".GetHashCode());
                ImGui.TableSetupColumn("Total MP Gain", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 65f, (uint)"MPGain".GetHashCode());
                ImGui.TableSetupColumn("Average MP Gain", widthStyle | ImGuiTableColumnFlags.DefaultHide, ImGuiHelpers.GlobalScale * 65f, (uint)"AverageMPGain".GetHashCode());
                ImGui.TableSetupColumn("Status Hits", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)"StatusHits".GetHashCode());
                ImGui.TableSetupColumn("Status Success Rate", widthStyle, ImGuiHelpers.GlobalScale * 65f, (uint)"StatusEffectiveness".GetHashCode());

                ImGui.TableSetupScrollFreeze(1, 1);

                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Action/Status", 0);
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Casts");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Total\nHits");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Average\nHits");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Total\nDamage");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Average\nDamage");
                }
                //if(ImGui.TableNextColumn()) {
                //    ImGuiHelper.DrawTableHeader("Total\nReflect");
                //}
                //if(ImGui.TableNextColumn()) {
                //    ImGuiHelper.DrawTableHeader("Average\nReflect");
                //}
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Total\nHeal");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Average\nHeal");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Total\nMP Drain");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Average\nMP Drain");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Total\nMP Gain");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Average\nMP Gain");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Status\nHits");
                }
                if(ImGui.TableNextColumn()) {
                    ImGuiHelper.DrawTableHeader("Status\nRate");
                }

                //column sorting
                ImGuiTableSortSpecsPtr sortSpecs = ImGui.TableGetSortSpecs();
                if(sortSpecs.SpecsDirty || _triggerSort) {
                    AnalyticsSort(sortSpecs.Specs.ColumnUserID, sortSpecs.Specs.SortDirection);
                    sortSpecs.SpecsDirty = false;
                    _triggerSort = false;
                }

                foreach(var action in totalAnalytics ?? []) {
                    bool isStatus = ((int)action.Key - CrystallineConflictMatchTimeline.StatusIdOffset) >= 0 && ((int)action.Key - CrystallineConflictMatchTimeline.ActionSetOffset) < 0;
                    var statusId = action.Key - CrystallineConflictMatchTimeline.StatusIdOffset;
                    bool isUnknown = action.Key == CrystallineConflictMatchTimeline.UnknownId;
                    bool isMedkit = action.Key == CrystallineConflictMatchTimeline.MedkitId;
                    bool isActionSet = ((int)action.Key - CrystallineConflictMatchTimeline.ActionSetOffset) >= 0 && ((int)action.Key - CrystallineConflictMatchTimeline.UnknownId) < 0;
                    int setIndex = (int)(action.Key - CrystallineConflictMatchTimeline.ActionSetOffset);

                    targetedAnalytics.TryGetValue(action.Key, out var targeted);

                    using var textColor = new ImRaii.ColorDisposable();
                    if(isActionSet) {
                        textColor.Push(ImGuiCol.Text, ImGuiColors.DalamudYellow);
                    }

                    if(ImGui.TableNextColumn()) {
                        ImGui.AlignTextToFramePadding();
                        if(isUnknown) {
                            ImGui.Text("UNKNOWN");
                            ImGuiHelper.HelpMarker("This is calculated from discrepancies from the scoreboard and will includes DoTs, HoTs, reflected damage (e.g. Chiten), actions that land after the scoreboard calculates, " +
                                "sources of damage/healing that the server does not tell the client about and data missing from incomplete match recordings." +
                                "\n\nRESEARCH NOTES: " +
                                "\n* Sacred Claim heals are attributed to the targeted players on the scoreboard. " +
                                "\n* HoTs and DoTs will only be counted if the source player is alive. " +
                                "\n* Medkits are not counted." +
                                "\n* Sole Survivor is not counted. Also will count twice per proc for HP and MP gain." +
                                "\n* Everlasting Flight heal will not have a source if the SMN dies before it expires.");
                        } else if(isMedkit) {
                            Plugin.WindowManager.DrawMedicineKit(new Vector2(24f * ImGuiHelpers.GlobalScale));
                            ImGui.SameLine();
                            ImGui.Text("Medicine Kits");
                        } else if(isStatus) {
                            var texture = Plugin.TextureProvider.GetFromGameIcon(_actionIcons[action.Key]).GetWrapOrEmpty();
                            var sizeHeight = 24f * ImGuiHelpers.GlobalScale;
                            var sizeWidth = sizeHeight * texture.Width / texture.Height;
                            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (24f * ImGuiHelpers.GlobalScale) - sizeWidth);
                            ImGui.Image(texture.Handle, new Vector2(sizeWidth, sizeHeight), new Vector2(0.1f, 0.0f));
                            ImGuiHelper.WrappedTooltip($"ID: {statusId}");
                            ImGui.SameLine();
                            ImGui.Text(_actionNames[action.Key]);
                            ImGuiHelper.WrappedTooltip($"ID: {statusId}");
                        } else if(isActionSet) {
                            ImGui.Image(Plugin.WindowManager.GetTextureHandle(ActionSet.Sets[setIndex].IconId), new Vector2(24 * ImGuiHelpers.GlobalScale));
                            ImGui.SameLine();
                            ImGui.Text(ActionSet.Sets[setIndex].Name);
                            if(ImGui.IsItemHovered()) {
                                using var tooltip = ImRaii.Tooltip();
                                foreach(var setAction in ActionSet.Sets[setIndex].Actions) {
                                    ImGui.Image(Plugin.WindowManager.GetTextureHandle(_actionIcons[setAction.Key]), new Vector2(24 * ImGuiHelpers.GlobalScale));
                                    ImGui.SameLine();
                                    ImGui.Text(_actionNames[setAction.Key]);
                                }
                            }
                        } else {
                            ImGui.Image(Plugin.WindowManager.GetTextureHandle(_actionIcons[action.Key]), new Vector2(24 * ImGuiHelpers.GlobalScale));
                            ImGuiHelper.WrappedTooltip($"ID: {action.Key}");
                            ImGui.SameLine();
                            ImGui.Text(_actionNames[action.Key]);
                            ImGuiHelper.WrappedTooltip($"ID: {action.Key}");
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.Casts:0}", -11f);
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown && !isMedkit) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.Targets:0}", -11f);
                            bool show(ActionAnalytics x) {
                                return x.Impacts != 0;
                            }
                            string format(ActionAnalytics x) {
                                return x.Impacts.ToString("0");
                            }
                            DrawTargetTableTooltip(targeted, show, format);
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown && !isMedkit) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.AverageTargets:0.0}", -11f);
                            bool show(ActionAnalytics x) {
                                return x.Impacts != 0;
                            }
                            string format(ActionAnalytics x) {
                                return ((float)x.Impacts / action.Value.Casts).ToString($"0.0");
                            }
                            DrawTargetTableTooltip(targeted, show, format);
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isMedkit) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.Damage:0}", -11f);
                            if(!isUnknown) {
                                bool show(ActionAnalytics x) {
                                    return x.Damage != 0;
                                }
                                string format(ActionAnalytics x) {
                                    return x.Damage.ToString($"0");
                                }
                                DrawTargetTableTooltip(targeted, show, format);
                            }
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown && !isMedkit) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.AverageDamage:0}", -11f);
                            bool show(ActionAnalytics x) {
                                return x.Damage != 0;
                            }
                            string format(ActionAnalytics x) {
                                return x.AverageDamage.ToString($"0");
                            }
                            DrawTargetTableTooltip(targeted, show, format);
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        ImGuiHelper.DrawNumericCell($"{action.Value.Heal:0}", -11f);
                        if(!isUnknown && !isMedkit) {
                            bool show(ActionAnalytics x) {
                                return x.Heal != 0;
                            }
                            string format(ActionAnalytics x) {
                                return x.Heal.ToString($"0");
                            }
                            DrawTargetTableTooltip(targeted, show, format);
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.AverageHeal:0}", -11f);
                            if(!isMedkit) {
                                bool show(ActionAnalytics x) {
                                    return x.Heal != 0;
                                }
                                string format(ActionAnalytics x) {
                                    return x.AverageHeal.ToString($"0");
                                }
                                DrawTargetTableTooltip(targeted, show, format);
                            }
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown && !isMedkit) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.MPDrain:0}", -11f);
                            bool show(ActionAnalytics x) {
                                return x.MPDrain != 0;
                            }
                            string format(ActionAnalytics x) {
                                return x.MPDrain.ToString($"0");
                            }
                            DrawTargetTableTooltip(targeted, show, format);
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown && !isMedkit) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.AverageMPDrain:0}", -11f);
                            bool show(ActionAnalytics x) {
                                return x.MPDrain != 0;
                            }
                            string format(ActionAnalytics x) {
                                return x.AverageMPDrain.ToString($"0");
                            }
                            DrawTargetTableTooltip(targeted, show, format);
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown && !isMedkit) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.MPGain:0}", -11f);
                            bool show(ActionAnalytics x) {
                                return x.MPGain != 0;
                            }
                            string format(ActionAnalytics x) {
                                return x.MPGain.ToString($"0");
                            }
                            DrawTargetTableTooltip(targeted, show, format);
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown && !isMedkit) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.AverageMPGain:0}", -11f);
                            bool show(ActionAnalytics x) {
                                return x.MPGain != 0;
                            }
                            string format(ActionAnalytics x) {
                                return x.AverageMPGain.ToString($"0");
                            }
                            DrawTargetTableTooltip(targeted, show, format);
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown && !isMedkit && !isStatus) {
                            ImGuiHelper.DrawNumericCell($"{action.Value.StatusHits:0}", -11f);
                            bool show(ActionAnalytics x) {
                                return x.StatusHits != 0;
                            }
                            string format(ActionAnalytics x) {
                                return x.StatusHits.ToString($"0");
                            }
                            DrawTargetTableTooltip(targeted, show, format);
                        }
                    }
                    if(ImGui.TableNextColumn()) {
                        if(!isUnknown && !isMedkit && !isStatus) {
                            if(!float.IsNaN(action.Value.StatusEffectiveness)) {
                                ImGuiHelper.DrawNumericCell($"{action.Value.StatusEffectiveness:P1}", -11f);
                                DrawTargetTableTooltip(targeted, x => {
                                    return !float.IsNaN(x.StatusEffectiveness);
                                }, x => {
                                    return x.StatusEffectiveness.ToString($"P1");
                                });
                            }
                        }
                    }
                }
            }
        }
    }

    private void DrawTargetTableTooltip(TargetedActionAnalytics targetedAnalytics, Func<ActionAnalytics, bool> include, Func<ActionAnalytics, string> output) {
        if(ImGui.IsItemHovered()) {
            using var tooltip = ImRaii.Tooltip();
            using var table = ImRaii.Table($"##playerCastsTable--{targetedAnalytics.GetHashCode()}--{output.GetHashCode()}", 2, ImGuiTableFlags.None);
            ImGui.TableSetupColumn("player", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("value", ImGuiTableColumnFlags.WidthStretch);
            foreach(var kvp in targetedAnalytics.PlayerAnalytics) {
                if(!include(kvp.Value)) continue;
                ImGui.TableNextColumn();
                DrawPlayer((PlayerAlias)kvp.Key);

                ImGui.TableNextColumn();
                ImGuiHelper.DrawNumericCell(output(kvp.Value));
            }
        }
    }

    private void DrawKeyCastsTable() {
        var keyActions = new[] { (uint)KeyAction.Recuperate, (uint)KeyAction.Guard, (uint)KeyAction.Purify, (uint)KeyAction.Elixir, (uint)KeyAction.Sprint };
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.65f);
        using var child = ImRaii.Child("keyCastsChild", new Vector2(ImGui.GetContentRegionAvail().X * 0.65f, 0), false, ImGuiWindowFlags.NoScrollbar);
        using(var table = ImRaii.Table("castsTable", keyActions.Length + 2, ImGuiTableFlags.Borders)) {
            if(table) {
                ImGui.TableSetupColumn("player", ImGuiTableColumnFlags.WidthStretch);
                foreach(var action in keyActions) {
                    ImGui.TableSetupColumn(action.ToString(), ImGuiTableColumnFlags.WidthFixed, 25f * ImGuiHelpers.GlobalScale);
                }
                ImGui.TableSetupColumn("medkit", ImGuiTableColumnFlags.WidthFixed, 25f * ImGuiHelpers.GlobalScale);

                if(ImGui.TableNextColumn()) {
                    ImGui.Text("");
                }

                foreach(var action in keyActions) {
                    if(ImGui.TableNextColumn()) {
                        ImGui.Image(Plugin.WindowManager.GetTextureHandle(_actionIcons[action]), new Vector2(24 * ImGuiHelpers.GlobalScale));
                        if(ImGui.IsItemHovered()) {
                            ImGuiHelper.WrappedTooltip($"{_actionNames[action]}");
                        }
                    }
                }

                if(ImGui.TableNextColumn()) {
                    var uvs = TextureHelper.GetMedicineKitUVs();
                    Plugin.WindowManager.DrawMedicineKit(new Vector2(24f * ImGuiHelpers.GlobalScale));
                    if(ImGui.IsItemHovered()) {
                        ImGuiHelper.WrappedTooltip($"Medicine Kits");
                    }
                }

                foreach(var team in Match.Teams) {
                    foreach(var player in team.Value.Players) {
                        if(ImGui.TableNextColumn()) {
                            DrawPlayer(player.Alias, true);
                        }

                        if(_filteredPlayerAnalytics?.TryGetValue(player.Alias.ToString(), out var playerCasts) ?? false) {
                            foreach(var action in keyActions) {
                                if(ImGui.TableNextColumn()) {
                                    if(playerCasts.TryGetValue(action, out var castCount)) {
                                        ImGuiHelper.DrawNumericCell($"{castCount.Casts:#}");
                                    } else {
                                        ImGuiHelper.DrawNumericCell($"{0}");
                                    }
                                }
                            }
                        } else {
                            foreach(var action in keyActions) {
                                ImGui.TableNextColumn();
                            }
                        }

                        if(_timeline?.PlayerMedkitAnalytics != null) {
                            if(ImGui.TableNextColumn()) {
                                if(_timeline?.PlayerMedkitAnalytics.TryGetValue(player.Alias.ToString(), out var playerMedKits) ?? false) {
                                    ImGuiHelper.DrawNumericCell($"{playerMedKits.Impacts:#}");
                                } else {
                                    ImGuiHelper.DrawNumericCell($"0");
                                }
                            }
                        } else {
                            ImGui.TableNextColumn();
                        }
                    }
                }
            }
        }
    }

    private void SetupTimelineTeamPoints() {
        _consolidatedEventTeamPoints = new();
        foreach(var mEvent in _consolidatedEvents) {
            float? crystalPos, astraPoints, umbraPoints;
            if(mEvent is GenericMatchEvent
                && (mEvent as GenericMatchEvent)?.Type == CrystallineConflictMatchEvent.MatchEnded) {
                astraPoints = Match.Teams[CrystallineConflictTeamName.Astra].Progress;
                umbraPoints = Match.Teams[CrystallineConflictTeamName.Umbra].Progress;
                crystalPos = _timeline.CrystalPosition.LastOrDefault()?.Points / 10f;
            } else {
                crystalPos = _timeline.CrystalPosition.LastOrDefault(x => x.Timestamp <= mEvent.Timestamp)?.Points / 10f;
                astraPoints = _timeline.TeamProgress[CrystallineConflictTeamName.Astra].LastOrDefault(x => x.Timestamp <= mEvent.Timestamp)?.Points / 10f;
                umbraPoints = _timeline.TeamProgress[CrystallineConflictTeamName.Umbra].LastOrDefault(x => x.Timestamp <= mEvent.Timestamp)?.Points / 10f;
            }
            _consolidatedEventTeamPoints.Add((crystalPos ?? 0, astraPoints ?? 0, umbraPoints ?? 0));
        }
    }

    private void SetupCrystalPositionGraph() {
        if(_timeline?.CrystalPosition == null || _timeline.CrystalPosition.Count <= 0) {
            return;
        }

        int direction = 1;
        if(_localPlayerTeam == CrystallineConflictTeamName.Umbra) {
            direction = -1;
        }

        var pointEvents = _timeline.CrystalPosition
            //.Where(x => x.Points != 0 || (x.Timestamp - Match.MatchStartTime).Value.TotalSeconds > 10)
            .Prepend(new((DateTime)Match.MatchStartTime!, 0))
            .Append(new((DateTime)Match.MatchEndTime!, _timeline.CrystalPosition.Last().Points));
        _crystalPosition = (pointEvents.Select(x => (float)(x.Timestamp - Match.MatchStartTime).Value.TotalSeconds).ToArray(), pointEvents.Select(x => direction * x.Points / 10f).ToArray());
    }

    private void SetupProgressGraph(CrystallineConflictTeamName team) {
        if(_timeline?.TeamProgress == null || _timeline.TeamProgress[team].Count <= 0) {
            return;
        }
        int direction = 1;
        if(_localPlayerTeam == null && team == CrystallineConflictTeamName.Umbra
            || _localPlayerTeam != null && team != _localPlayerTeam) {
            direction = -1;
        }

        var pointEvents = _timeline.TeamProgress[team]
            //.Where(x => x.Points != 0 || (x.Timestamp - Match.MatchStartTime).Value.TotalSeconds > 10)
            .Append(new((DateTime)Match.MatchEndTime!, _timeline.TeamProgress[team].Last().Points));
        _teamPoints[team] = (pointEvents.Select(x => (float)(x.Timestamp - Match.MatchStartTime).Value.TotalSeconds).ToArray(), pointEvents.Select(x => direction * x.Points / 10f).ToArray());
    }

    private void SetupMidProgressGraph(CrystallineConflictTeamName team) {
        if(_timeline?.TeamMidProgress == null || _timeline.TeamMidProgress[team].Count <= 0) {
            return;
        }
        int direction = 1;
        if(_localPlayerTeam == null && team == CrystallineConflictTeamName.Umbra
            || _localPlayerTeam != null && team != _localPlayerTeam) {
            direction = -1;
        }

        var pointEvents = _timeline.TeamMidProgress[team]
            //.Where(x => x.Points != 0 || (x.Timestamp - Match.MatchStartTime).Value.TotalSeconds > 10)
            .Append(new((DateTime)Match.MatchEndTime!, _timeline.TeamMidProgress[team].Last().Points));
        _teamMidPoints[team] = (pointEvents.Select(x => (float)(x.Timestamp - Match.MatchStartTime).Value.TotalSeconds).ToArray(), pointEvents.Select(x => direction * (float)x.Points).ToArray());
    }

    private void ScoreboardSort(uint columnId, ImGuiSortDirection direction) {
        if(_unfilteredScoreboard == null || _scoreboard == null) return;

        //Func<KeyValuePair<CrystallineConflictPostMatchRow, (CCScoreboard, CCScoreboardDouble)>, object> comparator = (r) => 0;
        Func<KeyValuePair<PlayerAlias, CCScoreboardTally>, object> comparator = (r) => 0;
        Func<KeyValuePair<CrystallineConflictTeamName, CCScoreboardTally>, object> teamComparator = (r) => 0;

        // Sorting functions for specific column
        switch((ScoreboardColumn)columnId) {
            case ScoreboardColumn.Name:
                comparator = (r) => Match.Players.First(x => x.Alias.Equals(r.Key)).Alias.Name ?? "";
                teamComparator = (r) => r.Key;
                break;
            case ScoreboardColumn.HomeWorld:
                comparator = (r) => Match.Players.First(x => x.Alias.Equals(r.Key)).Alias.HomeWorld ?? "";
                break;
            case ScoreboardColumn.Job:
                comparator = (r) => Match.Players.First(x => x.Alias.Equals(r.Key)).Job ?? 0;
                break;
            case ScoreboardColumn.HPRestored when _healing != null && !HealingCountsRecuperate:
                comparator = (r) => Restored(_healing.GetValueOrDefault(r.Key), r.Value.HPRestored);
                teamComparator = (r) => TeamRestored(r.Key, r.Value.HPRestored);
                break;
            case ScoreboardColumn.HPRestoredEffective:
                comparator = (r) => HealingData.Effective(_healing?.GetValueOrDefault(r.Key)?.EffectiveSources, HealingCountsRecuperate);
                teamComparator = (r) => TeamEffectiveHealing(r.Key);
                break;
            case ScoreboardColumn.DamageDealt when _amplification != null && DamageCountsAmplification || _hasShieldDamage && DamageCountsShields:
                comparator = (r) => DamageDealt(r.Key, r.Value.DamageDealt);
                teamComparator = (r) => TeamDamageDealt(r.Key, r.Value.DamageDealt);
                break;
            case ScoreboardColumn.HealingReduced:
                comparator = (r) => HealingReduced(_healing?.GetValueOrDefault(r.Key));
                teamComparator = (r) => TeamHealingReduced(r.Key);
                break;
            case ScoreboardColumn.DamageMitigated:
                comparator = (r) => _mitigation?.TryGetValue(r.Key, out var mitigation) == true ? Mitigated(mitigation) : 0d;
                teamComparator = (r) => TeamMitigated(r.Key);
                break;
            case ScoreboardColumn.ShieldGiven:
                comparator = (r) => _shields?.TryGetValue(r.Key, out var shields) == true ? shields.Given : 0d;
                teamComparator = (r) => _teamShields.TryGetValue(r.Key, out var shields) ? shields.Given : 0d;
                break;
            case ScoreboardColumn.ShieldEffective:
                comparator = (r) => _shields?.TryGetValue(r.Key, out var shields) == true ? shields.Effective : 0d;
                teamComparator = (r) => _teamShields.TryGetValue(r.Key, out var shields) ? shields.Effective : 0d;
                break;
            default:
                bool propFound = false;
                if(ShowPercentages && _playerContributions != null) {
                    var props = typeof(CCScoreboardDouble).GetProperties();
                    foreach(var prop in props) {
                        if (Enum.TryParse<ScoreboardColumn>(prop.Name, out var propId) &&
                            (uint)propId == columnId
                        ) {
                            //Plugin.Log.Debug($"sorting by {prop.Name}");
                            comparator = (r) => prop.GetValue(_playerContributions[r.Key]) ?? 0;
                            propFound = true;
                            break;
                        }
                    }
                }
                if(!propFound) {
                    var members = typeof(CCScoreboardTally).GetMembers();
                    //iterate to two levels
                    foreach(var member in members) {
                        if (Enum.TryParse<ScoreboardColumn>(member.Name, out var propId) &&
                            (uint)propId == columnId
                        ) {
                            if(member is PropertyInfo) {
                                comparator = (r) => (member as PropertyInfo)!.GetValue(r.Value) ?? 0;
                                teamComparator = (r) => (member as PropertyInfo)!.GetValue(r.Value) ?? 0;
                            } else if(member is FieldInfo) {
                                comparator = (r) => (member as FieldInfo)!.GetValue(r.Value) ?? 0;
                                teamComparator = (r) => (member as FieldInfo)!.GetValue(r.Value) ?? 0;
                            }
                            break;
                        }
                    }
                }
                break;
        }

        _scoreboard = direction == ImGuiSortDirection.Ascending ? _scoreboard.OrderBy(comparator).ToDictionary()
            : _scoreboard.OrderByDescending(comparator).ToDictionary();
        _unfilteredScoreboard = direction == ImGuiSortDirection.Ascending ? _unfilteredScoreboard.OrderBy(comparator).ToDictionary()
            : _unfilteredScoreboard.OrderByDescending(comparator).ToDictionary();

        if(_teamScoreboard != null && !Plugin.Configuration.AnchorTeamNames) {
            _teamScoreboard = direction == ImGuiSortDirection.Ascending ? _teamScoreboard.OrderBy(teamComparator).ToDictionary()
            : _teamScoreboard.OrderByDescending(teamComparator).ToDictionary();
        }
    }

    private void AnalyticsSort(uint columnId, ImGuiSortDirection direction) {
        //if(_actionSelection == null) {
        //    return;
        //}
        //Dictionary<uint, FlattenedActionAnalytics>? playerAnalytics = null;
        //_filteredPlayerAnalytics?.TryGetValue(_actionSelection, out playerAnalytics);
        //Dictionary<uint, ActionAnalytics>? petAnalytics = null;
        //_timeline?.PetActionAnalytics?.TryGetValue(_actionSelection, out petAnalytics);

        Func<KeyValuePair<uint, FlattenedActionAnalytics>, object> comparator = (r) => 0;

        //0 = Id
        if(columnId == 0) {
            comparator = (r) => r.Key;
        } else {
            var props = typeof(FlattenedActionAnalytics).GetProperties();
            var fields = typeof(FlattenedActionAnalytics).GetFields();
            List<MemberInfo> members = [.. props, .. fields];
            //iterate to two levels
            foreach(var member in members) {
                var propId = member.Name.GetHashCode();
                if((uint)propId == columnId) {
                    if(member is PropertyInfo) {
                        comparator = (r) => (member as PropertyInfo)!.GetValue(r.Value) ?? 0;
                    } else if(member is FieldInfo) {
                        comparator = (r) => (member as FieldInfo)!.GetValue(r.Value) ?? 0;
                    }
                    break;
                }
            }
        }
        Dictionary<uint, FlattenedActionAnalytics>? analytics = null;
        if(_actionSelectionPlayer != null) {
            _filteredPlayerAnalytics?.TryGetValue(_actionSelectionPlayer, out analytics);
            _filteredPlayerAnalytics[_actionSelectionPlayer] = direction == ImGuiSortDirection.Ascending ? analytics.OrderBy(comparator).ToDictionary()
            : analytics.OrderByDescending(comparator).ToDictionary();

            Dictionary<uint, FlattenedActionAnalytics>? actionSetAnalytics = null;
            _actionSetPlayerAnalytics?.TryGetValue(_actionSelectionPlayer, out actionSetAnalytics);
            _actionSetPlayerAnalytics[_actionSelectionPlayer] = direction == ImGuiSortDirection.Ascending ? actionSetAnalytics.OrderBy(comparator).ToDictionary()
            : actionSetAnalytics.OrderByDescending(comparator).ToDictionary();
        }
        if(_actionSelectionNameId != null) {
            _filteredNameIdAnalytics?.TryGetValue((uint)_actionSelectionNameId, out analytics);
            _filteredNameIdAnalytics[(uint)_actionSelectionNameId] = direction == ImGuiSortDirection.Ascending ? analytics.OrderBy(comparator).ToDictionary()
            : analytics.OrderByDescending(comparator).ToDictionary();
        }
    }

    private Task ApplyTeamFilter() {
        if(_scoreboard == null || _unfilteredScoreboard == null) {
            return Task.CompletedTask;
        }
        _scoreboard = _unfilteredScoreboard.Where(x => {
            var player = Match.Players.Where(y => y.Alias.Equals(x.Key)).FirstOrDefault();
            return _teamQuickFilter.FilterState[(CrystallineConflictTeamName)player.Team];
        }).ToDictionary();
        return Task.CompletedTask;
    }

    private void ApplyTimelineFilters() {
        List<MatchEvent> filteredList = new();
        var playerNames = _playerFilter.SearchText.Trim().Split(",").ToList();
        foreach(var mEvent in _consolidatedEvents) {
            var type = mEvent.GetType();
            if(_eventFilters.ContainsKey(type) && !_eventFilters[type]) {
                continue;
            }
            if(mEvent is KnockoutEvent) {
                var mEvent2 = mEvent as KnockoutEvent;
                foreach(var fragment in playerNames) {
                    bool match1 = mEvent2!.Victim.ToString().Contains(fragment, StringComparison.OrdinalIgnoreCase) && _deathFilter;
                    bool match2 = (mEvent2.CreditedKiller?.ToString().Contains(fragment, StringComparison.OrdinalIgnoreCase) ?? false) && _killFilter;
                    if(match1 || match2) {
                        filteredList.Add(mEvent);
                        break;
                    }
                }
            } else if(mEvent is CombinedActionEvent) {
                var mEvent2 = mEvent as CombinedActionEvent;
                foreach(var fragment in playerNames) {
                    bool match1 = mEvent2!.Actor.ToString().Contains(fragment, StringComparison.OrdinalIgnoreCase) && _lbCastFilter;
                    bool match2 = (mEvent2.PlayerCastTarget?.ToString().Contains(fragment, StringComparison.OrdinalIgnoreCase) ?? false) && _lbImpactFilter;
                    bool match3 = (mEvent2.AffectedPlayers?.Any(x => x.FullName.Contains(fragment, StringComparison.OrdinalIgnoreCase)) ?? false) && _lbImpactFilter;
                    bool match4 = _actionNames[mEvent2.ActionId].Contains(fragment, StringComparison.OrdinalIgnoreCase);
                    if(match1 || match2 || match3 || match4) {
                        filteredList.Add(mEvent);
                        break;
                    }
                }
            } else if(mEvent is ArenaEvent arena) {
                if(!_arenaEventFilter) {
                    continue;
                }
                foreach(var fragment in playerNames) {
                    if(arena.Players.Count == 0 && fragment.Length == 0
                        || arena.Players.Any(x => x.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                        || ArenaEventLabel(arena.Kind).Contains(fragment, StringComparison.OrdinalIgnoreCase)) {
                        filteredList.Add(mEvent);
                        break;
                    }
                }
            } else if(mEvent is KeyActionEvent keyAction) {
                if(!_keyActionFilters.GetValueOrDefault(keyAction.Kind, true)) {
                    continue;
                }
                foreach(var fragment in playerNames) {
                    if(keyAction.Actor.Contains(fragment, StringComparison.OrdinalIgnoreCase)
                        || keyAction.Targets.Any(x => x.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                        || (keyAction.Kind == KeyActionKind.MedicineKit ? "Medicine Kit" : _actionNames.GetValueOrDefault(keyAction.ActionId, "")).Contains(fragment, StringComparison.OrdinalIgnoreCase)) {
                        filteredList.Add(mEvent);
                        break;
                    }
                }
            } else if(mEvent is ProgressEvent) {
                //use same filter as generic map event
                if(_eventFilters[typeof(GenericMatchEvent)]) {
                    filteredList.Add(mEvent);
                }
            } else {
                filteredList.Add(mEvent);
            }
        }
        filteredList.Sort();
        _consolidatedEventsFiltered = filteredList;
    }

    private Vector4 GetTeamColor(CrystallineConflictTeamName? team) {
        switch(_localPlayerTeam, team) {
            case (null, CrystallineConflictTeamName.Astra):
            case (CrystallineConflictTeamName.Astra, CrystallineConflictTeamName.Astra):
            case (CrystallineConflictTeamName.Umbra, CrystallineConflictTeamName.Umbra):
                return Plugin.Configuration.Colors.CCPlayerTeam;
            case (null, CrystallineConflictTeamName.Umbra):
            case (CrystallineConflictTeamName.Astra, CrystallineConflictTeamName.Umbra):
            case (CrystallineConflictTeamName.Umbra, CrystallineConflictTeamName.Astra):
                return Plugin.Configuration.Colors.CCEnemyTeam;
            default:
                return ImGuiColors.DalamudGrey;
        }
    }

    protected override string BuildCSV() {
        string csv = "";
        //header
        csv += "Id,Start Time,Arena,Queue,Winner,Duration,Astra Progress,Umbra Progress,\n";
        csv += Match.Id + "," + Match.DutyStartTime + ","
            + (Match.Arena != null ? MatchHelper.GetArenaName((CrystallineConflictMap)Match.Arena!) : "") + ","
            + Match.MatchType + "," + Match.MatchWinner + "," + Match.MatchDuration + ","
            + Match.Teams[CrystallineConflictTeamName.Astra].Progress + "," + Match.Teams[CrystallineConflictTeamName.Umbra].Progress + ","
            + "\n";

        //post match
        if(_scoreboard != null) {
            csv += "\n\n\n";
            csv += "Name,HomeWorld,Job,Team,Kills,Deaths,Assists,Damage Dealt,Damage Taken,HP Restored,";
            if (_shields != null) {
                csv += "Total Shielding,Effective Shielding,";
            }
            csv += "Time on Crystal,\n";
            var players = Match.Players;
            foreach(var row in _scoreboard) {
                var player = players.Where(x => x.Alias.Equals(row.Key)).FirstOrDefault();
                ShieldAnalytics? playerShields = null;
                _shields?.TryGetValue(row.Key, out playerShields);
                csv += row.Key.Name + "," + row.Key.HomeWorld + "," + player?.Job + ",";
                csv += player?.Team + "," + row.Value.Kills + "," + row.Value.Deaths + "," + row.Value.Assists + ",";
                csv += row.Value.DamageDealt + "," + row.Value.DamageTaken + "," + row.Value.HPRestored + ",";
                if(_shields != null) {
                    csv += $"{playerShields?.Given ?? 0:f0},{playerShields?.Effective ?? 0:f0},";
                }
                csv += row.Value.TimeOnCrystal + ",";
                csv += "\n";
            }
        }
        return csv;
    }
}
