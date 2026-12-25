using PvpStats.Helpers;
using PvpStats.Types.Match;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PvpStats.Managers;
internal class ValidationManager {
    private Plugin _plugin;

    //latest game version for which static game data (shield statuses, damage potencies etc.) can be trusted
    public static string ValidatedGameVersion = "2026.11.25.0000.0000";

    //null for currently valid period
    public static List<(string PluginVersion, string? BreakingGameVersion)> ValidationPeriods = new() {
        {("2.7.2.0", null) },
    };

    public ValidationManager(Plugin plugin) {
        _plugin = plugin;
    }

    internal async Task BulkUpdateCCMatchTypes() {
        var matches = _plugin.CCCache.Matches.Where(x => x.MatchType == CrystallineConflictMatchType.Unknown);
        if(!matches.Any()) {
            return;
        }
        Plugin.Log2.Information("Attempting to update unknown match types...");
        foreach(var match in matches) {
            match.MatchType = MatchHelper.GetMatchType(match.DutyId);
        }
        await _plugin.CCCache.UpdateMatches(matches);
    }

    internal async Task BulkCCUpdateValidatePlayerCount() {
        var matches = _plugin.CCCache.Matches
            .Where(x => x.PostMatch != null && x.Teams.Count == 2 && (x.Teams.ElementAt(0).Value.Players.Count > 5 || x.Teams.ElementAt(1).Value.Players.Count > 5)).ToList();
        if(matches.Count == 0) {
            return;
        }
        Plugin.Log2.Information("Removing erroneously added players...");
        foreach(var match in matches) {
            foreach(var team in match.Teams) {
                if(team.Value.Players.Count > 5) {
                    List<CrystallineConflictPlayer> toRemove = new();
                    //remove ones that are not included in post match...
                    foreach(var player in team.Value.Players) {
                        bool isValid = false;
                        foreach(var postMatchPlayer in match.PostMatch!.Teams[team.Key].PlayerStats) {
                            if(postMatchPlayer.Player.Equals(player.Alias)) {
                                isValid = true;
                                break;
                            }
                        }
                        if(!isValid) {
                            toRemove.Add(player);
                        }
                    }
                    toRemove.ForEach(x => team.Value.Players.Remove(x));
                }
            }
        }
        //await _plugin.Storage.UpdateCCMatches(matches);
        await _plugin.CCCache.UpdateMatches(matches);
    }

    //Clear Flags.UnvalidatedGameVersion if game version 
    internal async Task BulkCCCheckValidatedGameVersion() {
        var gameVersion = "";
        unsafe {
            if(FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance() != null) {
                gameVersion = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->GameVersionString;
            }
        }
        //check only when game data has been re-validated
        if(gameVersion != ValidatedGameVersion) {
            return;
        }

        var matches = _plugin.CCCache.Matches.Where(x => x.PluginVersion != null && x.GameVersion != null && x.Flags.HasFlag(CCValidationFlag.UnvalidatedGameVersion)).ToList();
        if(matches.Count == 0) {
            return;
        }

        Plugin.Log2.Information("Checking validation flag on Crystalline Conflict Matches...");

        foreach(var match in matches) {
            var pluginVersion = new Version(match.PluginVersion!);

            (string PluginVersion, string? BreakingGameVersion)? validationPeriod = ValidationPeriods.LastOrDefault(x => {
                var periodPluginVersion = new Version(x.PluginVersion);
                return periodPluginVersion <= pluginVersion;
            });

            if(validationPeriod != null) {
                var periodEnd = GameVersionToDateTime(validationPeriod.Value.BreakingGameVersion);
                var matchGameVersion = GameVersionToDateTime(match.GameVersion);

                //plugin version has valid game data for the given game version
                if(periodEnd == null || matchGameVersion < periodEnd) {
                    match.Flags &= ~CCValidationFlag.UnvalidatedGameVersion;
                }
            }
        }

        await _plugin.CCCache.UpdateMatches(matches);
    }

    internal async Task SetCrystallineConflictMatchFlags() {
        var matches = _plugin.CCCache.Matches.Where(x => x.IsCompleted).ToList();
        if(matches.Count == 0) {
            return;
        }

        Plugin.Log2.Information("Setting Crystalline Conflict match flags...");

        foreach(var match in matches) {
            //match.Flags = CCValidationFlag.None;

            //plugin and game version added v2.1.11.0, 2024-10-16

            Version? pluginVersion = null;
            if(match.PluginVersion != null) {
                pluginVersion = new Version(match.PluginVersion);
            }

            DateTime gameVersionDate = GameVersionToDateTime(match.GameVersion) ?? DateTime.MinValue;

            //Match flag 0: Invalid director
            //start: game version 2025-05-17
            //fixed: v2.5.3.0
            if(pluginVersion < new Version(2, 5, 3, 0) && gameVersionDate >= new DateTime(2025, 05, 17)) {
                match.Flags |= CCValidationFlag.InvalidDirector;
            }
        }
        await _plugin.CCCache.UpdateMatches(matches);
    }

    internal async Task SetFrontlineMatchFlags() {
        var matches = _plugin.FLCache.Matches.Where(x => x.IsCompleted).ToList();
        if(matches.Count == 0) {
            return;
        }

        Plugin.Log2.Information("Setting Frontline match flags...");

        foreach(var match in matches) {
            //match.Flags = FLValidationFlag.None;

            //plugin and game version added v2.1.11.0, 2024-10-16

            Version? pluginVersion = null;
            if(match.PluginVersion != null) {
                pluginVersion = new Version(match.PluginVersion);
            }

            DateTime gameVersionDate = GameVersionToDateTime(match.GameVersion) ?? DateTime.MinValue;

            //Match flag 0: Invalid director
            //start: game version 2025-05-17
            //fixed: v2.5.3.0
            if(pluginVersion < new Version(2, 5, 3, 0) && gameVersionDate >= new DateTime(2025, 05, 17)) {
                match.Flags |= FLValidationFlag.InvalidDirector;
            }
        }
        await _plugin.FLCache.UpdateMatches(matches);
    }

    internal async Task SetRivalWingsMatchFlags() {
        var matches = _plugin.RWCache.Matches.Where(x => x.IsCompleted).ToList();
        if(matches.Count == 0) {
            return;
        }

        Plugin.Log2.Information("Setting Rival Wings match flags...");

        foreach(var match in matches) {
            //match.Flags = RWValidationFlag.None;

            //plugin and game version added v2.1.11.0, 2024-10-16

            Version? pluginVersion = null;
            if(match.PluginVersion != null) {
                pluginVersion = new Version(match.PluginVersion);
            }

            DateTime gameVersionDate = GameVersionToDateTime(match.GameVersion) ?? DateTime.MinValue;

            //Match flag 0: Possibly invalid ceruleum due to overflow
            //start: beginning
            //fixed: v2.1.2.0, 2024-07-28
            //game and plugin version unavailable at this time
            if(match.DutyStartTime < new DateTime(2024, 07, 28)) {
                match.Flags |= RWValidationFlag.InvalidCeruleum;
            }

            //Match flag 1: mercs double counted
            //start: beginning
            //fixed: v2.3.0.0, 2025-02-08
            if(pluginVersion < new Version(2, 3, 0, 0)) {
                match.Flags |= RWValidationFlag.DoubleMerc;
            }

            //Match flag 2: invalid soaring stacks
            //start: game version 2025-03-27
            //fixed: v2.3.4.1, 2025-04-05
            if(pluginVersion < new Version(2, 3, 4, 1) && gameVersionDate >= new DateTime(2025, 03, 27)) {
                match.Flags |= RWValidationFlag.InvalidSoaring;
            }

            //Match flag 3: Invalid director
            //start: game version 2025-05-17
            //fixed: v2.5.3.0
            if(pluginVersion < new Version(2, 5, 3, 0) && gameVersionDate >= new DateTime(2025, 05, 17)) {
                match.Flags |= RWValidationFlag.InvalidDirector;
            }
        }
        await _plugin.RWCache.UpdateMatches(matches);
    }

    internal async Task ClearFrontlinePreProcessedData() {
        var matches = _plugin.FLCache.Matches.Where(x => x.IsCompleted && x.TimelineId != null).ToList();
        if(matches.Count == 0) {
            return;
        }

        Plugin.Log2.Information("Resetting FL pre-processed data...");
        foreach(var match in matches) {
            match.BattleHighSpike = null;
            match.BattleHighSpikeTime = null;
            match.BattleHighVTime = null;
            match.MomentaryPointAdvantage = null;
            match.MomentaryPointDeficit = null;
        }
        await _plugin.FLCache.UpdateMatches(matches);
    }

    internal async Task ClearRivalWingsPreProcessedData() {
        var matches = _plugin.RWCache.Matches.Where(x => x.IsCompleted && x.TimelineId != null).ToList();
        if(matches.Count == 0) {
            return;
        }

        Plugin.Log2.Information("Resetting RW pre-processed data...");
        foreach(var match in matches) {
            match.FlyingHighTime = null;
        }
        await _plugin.RWCache.UpdateMatches(matches);
    }

    public static DateTime? GameVersionToDateTime(string? gameVersion) {
        DateTime gameVersionDate = DateTime.MinValue;
        if(gameVersion != null) {
            var splitString = gameVersion.Split(".");
            if(splitString.Length >= 3) {
                var year = int.Parse(splitString[0]);
                var month = int.Parse(splitString[1]);
                var day = int.Parse(splitString[2]);
                //not sure how this will work if they release multiple versions on the same day
                var hour = Math.Max(int.Parse(splitString[3]), 23);
                var min = Math.Max(int.Parse(splitString[4]), 59);
                gameVersionDate = new DateTime(year, month, day, hour, min, 0, DateTimeKind.Utc);
                return gameVersionDate;
            }
        }
        return null;
    }
}
