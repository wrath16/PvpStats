using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Lumina.Excel.Sheets;
using PvpStats.Helpers;
using PvpStats.Types.Match;
using PvpStats.Types.Match.Timeline;
using PvpStats.Types.Player;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PvpStats.Windows.Detail;

/// <summary>
/// The "Replay" tab of the match details: the match played back top-down on
/// the game's map, from the positions recorded during it.
/// </summary>
internal class CrystallineConflictReplayView {
    private const float MapTextureSize = 2048f;
    private static readonly string[] SpeedLabels = ["0.5x", "1x", "2x", "4x", "8x"];
    private static readonly float[] Speeds = [0.5f, 1f, 2f, 4f, 8f];

    private sealed class Track {
        public PlayerAlias Alias = PlayerAlias.Unknown;
        public Job? Job;
        public bool Friendly;
        public bool Local;
        public uint MaxHp;
        public List<ReplayCodec.PlayerSample> Samples = [];
    }

    private readonly Plugin _plugin;
    private readonly CrystallineConflictMatch _match;
    private readonly List<Track> _tracks = [];
    private readonly List<ReplayCodec.CrystalSample> _crystal;
    private readonly List<(float Time, string Text)> _knockouts = [];
    private readonly float _matchStart;
    private readonly float _begin;
    private readonly float _end;

    //world rectangle shown
    private Vector2 _viewMin;
    private Vector2 _viewMax;
    private readonly string? _mapPath;
    private readonly float _mapScale = 1f;
    private readonly Vector2 _mapOffset;

    private float _time;
    private bool _playing;
    private int _speed = 1;
    private bool _showNames = true;

    public CrystallineConflictReplayView(Plugin plugin, CrystallineConflictMatch match, CrystallineConflictMatchTimeline timeline) {
        _plugin = plugin;
        _match = match;
        var replay = timeline.Replay!;
        var localTeam = match.LocalPlayerTeam?.TeamName ?? CrystallineConflictTeamName.Astra;

        foreach(var (alias, data) in replay.Players) {
            var player = match.Players?.FirstOrDefault(x => x.Alias.Equals(alias));
            //anyone who is not in the match was only passing by before it began
            if(player == null) continue;
            var samples = ReplayCodec.ReadPlayer(data);
            if(samples.Count == 0) continue;
            _tracks.Add(new() {
                Alias = player.Alias,
                Job = player.Job,
                Friendly = player.Team == localTeam,
                Local = match.LocalPlayer is not null && match.LocalPlayer.Equals(player.Alias),
                MaxHp = replay.MaxHp.TryGetValue(alias, out uint maxHp) ? maxHp : 0,
                Samples = samples,
            });
        }
        _tracks = [.. _tracks.OrderByDescending(x => x.Friendly).ThenBy(x => x.Job)];
        _crystal = ReplayCodec.ReadCrystal(replay.Crystal);

        float last = _tracks.Count > 0 ? _tracks.Max(x => x.Samples[^1].Time) : 0;
        _matchStart = match.MatchStartTime is { } start ? (float)(start - replay.Start).TotalSeconds : 0;
        _begin = Math.Clamp(_matchStart - 3f, 0, last);
        _end = match.MatchEndTime is { } end ? Math.Clamp((float)(end - replay.Start).TotalSeconds + 3f, _begin, last) : last;
        _time = _begin;

        foreach(var kill in timeline.Kills ?? []) {
            float time = (float)(kill.Timestamp - replay.Start).TotalSeconds;
            string by = kill.CreditedKiller is not null ? $" by {kill.CreditedKiller.Name}" : "";
            _knockouts.Add((time, $"{kill.Victim?.Name} knocked out{by}"));
        }
        _knockouts = [.. _knockouts.OrderBy(x => x.Time)];

        //show the area people actually used
        Vector2 min = new(float.MaxValue), max = new(float.MinValue);
        foreach(var sample in _tracks.SelectMany(x => x.Samples).Where(x => x.Time >= _matchStart - 3f)) {
            min = Vector2.Min(min, new(sample.X, sample.Z));
            max = Vector2.Max(max, new(sample.X, sample.Z));
        }
        if(min.X > max.X) {
            min = new(-100);
            max = new(100);
        }
        _viewMin = min - new Vector2(14);
        _viewMax = max + new Vector2(14);

        var map = _plugin.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(match.TerritoryId)?.Map.ValueNullable;
        if(map != null) {
            string id = map.Value.Id.ToString();
            if(id.Contains('/')) {
                _mapPath = $"ui/map/{id}/{id.Replace("/", "")}_m.tex";
                _mapScale = map.Value.SizeFactor / 100f;
                _mapOffset = new(map.Value.OffsetX, map.Value.OffsetY);
            }
        }
    }

    private string Clock(float time) {
        float seconds = time - _matchStart;
        string sign = seconds < 0 ? "-" : "";
        int whole = (int)MathF.Abs(seconds);
        return $"{sign}{whole / 60}:{whole % 60:00}";
    }

    public void Draw() {
        if(_tracks.Count == 0) {
            ImGui.TextUnformatted("No replay was recorded for this match.");
            return;
        }
        if(_playing) {
            _time += ImGui.GetIO().DeltaTime * Speeds[_speed];
            if(_time >= _end) {
                _time = _end;
                _playing = false;
            }
        }

        if(ImGui.Button(_playing ? "Pause" : "Play", new Vector2(60f * ImGuiHelpers.GlobalScale, 0))) {
            if(!_playing && _time >= _end) _time = _begin;
            _playing = !_playing;
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(70f * ImGuiHelpers.GlobalScale);
        ImGui.Combo("##replaySpeed", ref _speed, SpeedLabels, SpeedLabels.Length);
        ImGui.SameLine();
        ImGui.TextUnformatted($"{Clock(_time)} / {Clock(_end)}");
        ImGui.SameLine();
        ImGui.Checkbox("Names", ref _showNames);
        var lastKnockout = _knockouts.LastOrDefault(x => x.Time <= _time && _time - x.Time < 6f);
        if(lastKnockout.Text != null) {
            ImGui.SameLine();
            ImGui.TextColored(_plugin.Configuration.Colors.CCEnemyTeam, $"{Clock(lastKnockout.Time)} {lastKnockout.Text}");
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.SliderFloat("##replayTime", ref _time, _begin, _end, "");

        var origin = ImGui.GetCursorScreenPos();
        var size = ImGui.GetContentRegionAvail();
        if(size.X < 50 || size.Y < 50) return;
        ImGui.Dummy(size);
        var drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(origin, origin + size, true);
        drawList.AddRectFilled(origin, origin + size, 0xFF14110F);

        //fit the used area in the canvas without stretching it
        var world = _viewMax - _viewMin;
        float zoom = MathF.Min(size.X / world.X, size.Y / world.Y);
        var centre = (_viewMin + _viewMax) / 2f;
        Vector2 ToScreen(float x, float z) => origin + size / 2f + (new Vector2(x, z) - centre) * zoom;

        if(_mapPath != null) {
            //the part of the map texture under the canvas
            Vector2 worldMin = centre - size / 2f / zoom;
            Vector2 worldMax = centre + size / 2f / zoom;
            Vector2 uvMin = ((worldMin + _mapOffset) * _mapScale + new Vector2(MapTextureSize / 2f)) / MapTextureSize;
            Vector2 uvMax = ((worldMax + _mapOffset) * _mapScale + new Vector2(MapTextureSize / 2f)) / MapTextureSize;
            drawList.AddImage(_plugin.WindowManager.GetTextureHandle(_mapPath), origin, origin + size, uvMin, uvMax, 0xFF8C8C8C);
        }

        //crystal
        int crystalIndex = ReplayCodec.IndexAt(_crystal, _time, x => x.Time);
        if(_crystal.Count > 0) {
            var a = _crystal[Math.Max(crystalIndex, 0)];
            Vector2 position = new(a.X, a.Z);
            if(crystalIndex >= 0 && crystalIndex + 1 < _crystal.Count) {
                var b = _crystal[crystalIndex + 1];
                float k = Math.Clamp((_time - a.Time) / Math.Max(0.01f, b.Time - a.Time), 0, 1);
                position = Vector2.Lerp(position, new(b.X, b.Z), b.Time - a.Time > 2f ? 0 : k);
            }
            var centrePoint = ToScreen(position.X, position.Y);
            float r = MathF.Max(8f, zoom * 1.8f);
            drawList.AddCircle(centrePoint, zoom * 5f, 0x80FFE97F, 48, 1.5f);
            drawList.AddQuadFilled(centrePoint + new Vector2(0, -r), centrePoint + new Vector2(r * 0.7f, 0), centrePoint + new Vector2(0, r), centrePoint + new Vector2(-r * 0.7f, 0), 0xFFFFE97F);
            drawList.AddQuad(centrePoint + new Vector2(0, -r), centrePoint + new Vector2(r * 0.7f, 0), centrePoint + new Vector2(0, r), centrePoint + new Vector2(-r * 0.7f, 0), 0xFFFFFFFF, 1.5f);
        }

        float radius = Math.Clamp(zoom * 1.3f, 10f, 18f) * ImGuiHelpers.GlobalScale;
        foreach(var track in _tracks) {
            int index = ReplayCodec.IndexAt(track.Samples, _time, x => x.Time);
            if(index < 0) continue;
            var sample = track.Samples[index];
            var (x, z, rotation) = ReplayRecorder.Interpolate(track.Samples, index, _time);
            var point = ToScreen(x, z);
            bool dead = sample.Hp == 0;
            var teamColor = track.Friendly ? _plugin.Configuration.Colors.CCPlayerTeam : _plugin.Configuration.Colors.CCEnemyTeam;
            if(dead) teamColor = new(0.3f, 0.3f, 0.3f, 0.7f);
            uint color = ImGui.GetColorU32(teamColor);

            if(!dead) {
                //facing: 0 is south, a quarter turn is east
                Vector2 facing = new(MathF.Sin(rotation), MathF.Cos(rotation));
                Vector2 side = new(facing.Y, -facing.X);
                drawList.AddTriangleFilled(point + facing * (radius + 7f), point + facing * radius * 0.6f + side * radius * 0.6f, point + facing * radius * 0.6f - side * radius * 0.6f, color);
            }
            drawList.AddCircleFilled(point, radius, color, 24);
            if(track.Job != null && TextureHelper.JobIcons.TryGetValue((Job)track.Job, out uint icon)) {
                Vector2 half = new(radius * 0.95f);
                drawList.AddImage(_plugin.WindowManager.GetTextureHandle(icon), point - half, point + half, Vector2.Zero, Vector2.One, dead ? 0x80FFFFFF : 0xFFFFFFFF);
            }
            drawList.AddCircle(point, radius, track.Local ? ImGui.GetColorU32(_plugin.Configuration.Colors.CCLocalPlayer) : 0xFF000000, 24, track.Local ? 2.5f : 1.5f);

            if(!dead && track.MaxHp > 0) {
                //HP in the team's colour, shield over it, MP underneath
                float width = radius * 2.6f;
                Vector2 barMin = point + new Vector2(-width / 2f, -radius - 11f);
                drawList.AddRectFilled(barMin - new Vector2(1), barMin + new Vector2(width + 1, 8f), 0xD0000000);
                float hp = Math.Clamp(sample.Hp / (float)track.MaxHp, 0, 1);
                drawList.AddRectFilled(barMin, barMin + new Vector2(width * hp, 4.5f), color);
                if(sample.Shield > 0) {
                    float shield = Math.Clamp(sample.Shield / 100f, 0, 1);
                    drawList.AddRectFilled(barMin, barMin + new Vector2(width * shield, 2f), 0xFF7FE9FF);
                }
                drawList.AddRectFilled(barMin + new Vector2(0, 5f), barMin + new Vector2(width * Math.Clamp(sample.Mp / 10000f, 0, 1), 7f), 0xFFC5D322);
            }
            if(_showNames || track.Local) {
                string name = dead ? $"{track.Alias.Name} (KO)" : track.Alias.Name;
                var textSize = ImGui.CalcTextSize(name);
                Vector2 textPosition = point + new Vector2(-textSize.X / 2f, radius + 2f);
                drawList.AddText(textPosition + new Vector2(1), 0xFF000000, name);
                drawList.AddText(textPosition, track.Local ? ImGui.GetColorU32(_plugin.Configuration.Colors.CCLocalPlayer) : 0xFFFFFFFF, name);
            }
        }
        drawList.PopClipRect();
    }
}
