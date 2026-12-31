using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PvpStats.Helpers;

//reads everyone's limit gauge from the content director (thanks to mrblip)
//falls back to the gauge bars in the team lists, idea from SeitonSense (github.com/Tykku/SeitonSense, MIT)
internal sealed unsafe class LimitGaugeReader {
    private static readonly string[] TeamLists = ["PvPMKSPartyList1", "PvPMKSPartyList3"];
    private const uint FirstRow = 6;
    private const int RowCount = 5;
    //node ids for the name and both gauge layers in PvPMKSPartyList5 and PvPMKSEnemyList5
    private static readonly (uint Name, uint GaugeA, uint GaugeB)[] RowLayouts = [(21, 8, 9), (15, 3, 4)];

    //cached because casts replace the name
    private readonly string?[] _rows = new string?[TeamLists.Length * RowCount];
    private readonly bool[] _bars = new bool[TeamLists.Length * RowCount];

    //local player's gauge in percent
    private static byte? ReadExact() {
        var controller = LimitBreakController.Instance();
        if(controller == null || !controller->IsPvP || controller->BarUnits == 0) return null;
        return (byte)Math.Clamp(MathF.Round(controller->CurrentUnits * 100f / controller->BarUnits), 0, 100);
    }

    public void Update(IGameGui gameGui, LimitGaugeTrack track, float time, IReadOnlyDictionary<string, IPlayerCharacter> players, string? localAlias, IReadOnlyDictionary<string, byte> matchData) {
        byte? exact = localAlias != null ? ReadExact() : null;
        if(exact is { } own) track.AddExact(localAlias!, time, own);
        foreach(var (alias, percent) in matchData) {
            if(alias != localAlias) {
                track.AddData(alias, time, percent);
            } else if(exact is { } real) {
                track.CheckData(percent, real);
            }
        }

        for(int list = 0; list < TeamLists.Length; list++) {
            var addon = (AtkUnitBase*)gameGui.GetAddonByName(TeamLists[list]).Address;
            if(addon == null || !addon->IsVisible) continue;
            for(int i = 0; i < RowCount; i++) {
                var row = addon->GetComponentByNodeId(FirstRow + (uint)i);
                if(row == null) continue;
                if(!FindNodes(row, out var nameNode, out var layerA, out var layerB)) continue;
                _bars[list * RowCount + i] = true;
                ref string? alias = ref _rows[list * RowCount + i];
                string shown = nameNode->GetText().ToString();
                var matches = players.Where(x => LimitGaugeTrack.NameMatches(shown, x.Value.Name.TextValue)).Take(2).ToList();
                if(matches.Count == 1) alias = matches[0].Key;
                if(alias == null) continue;

                if(LimitGaugeTrack.FilledOf(Width(layerA), Width(layerB)) is not { } filled) continue;
                if(alias != localAlias) {
                    track.AddBar(alias, time, filled);
                } else if(exact is { } real) {
                    track.Check(filled, real);
                }
            }
        }
    }

    private static bool FindNodes(AtkComponentBase* row, out AtkTextNode* name, out AtkResNode* layerA, out AtkResNode* layerB) {
        foreach(var layout in RowLayouts) {
            var nameNode = row->GetNodeById(layout.Name);
            layerA = row->GetNodeById(layout.GaugeA);
            layerB = row->GetNodeById(layout.GaugeB);
            if(nameNode != null && nameNode->Type == NodeType.Text
                && layerA != null && layerA->Type == NodeType.NineGrid && layerB != null && layerB->Type == NodeType.NineGrid) {
                name = (AtkTextNode*)nameNode;
                return true;
            }
        }
        name = null;
        layerA = layerB = null;
        return false;
    }

    private static float? Width(AtkResNode* node) => node->IsVisible() ? node->Width * node->ScaleX : null;

    //for the log
    public string Describe(LimitGaugeTrack track) =>
        $"Limit gauges: {_bars.Count(x => x)}/10 bars found, {_rows.Count(x => x != null)}/10 rows matched to players, {track.Describe()}";
}
