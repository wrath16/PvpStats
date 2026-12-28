using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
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
        //empty when it was not recorded
        public List<LimitGaugeTrack.Sample> LimitGauge = [];
        //while shrunk by the onmyoji's gaze
        public List<(float From, float To)> Minis = [];
        //while casting Standard-issue Elixir
        public List<(float From, float To)> Elixirs = [];
    }

    //only for an arena MedicineKitData has no spots for: pickups closer together than this are the same kit
    private const float KitRadius = 3f;

    private sealed class Kit {
        public Vector2 Position;
        public List<(float Time, string Name, bool Friendly)> Pickups = [];
    }

    private readonly Plugin _plugin;
    private readonly CrystallineConflictMatch _match;
    private readonly CrystallineConflictMatchTimeline _timeline;
    private readonly DateTime _start;
    private readonly List<Track> _tracks = [];
    private readonly List<ReplayCodec.CrystalSample> _crystal;
    private readonly List<(float Time, string Text, bool Friendly)> _knockouts = [];
    private readonly List<Kit> _kits = [];
    private readonly List<ReplayMarker> _markers = [];
    private readonly List<ReplayMarker> _circles = [];
    //when each heat wave begins, from the timeline's arena events
    private readonly List<float> _heatWaves = [];
    //when each set of feathers appears: the launch comes after, then the tornadoes
    private readonly List<float> _winds = [];
    //a feather someone caught -> who
    private readonly Dictionary<ReplayMarker, Track> _catches = [];
    //each time a sandpit creature is up
    private readonly List<(ReplayMarkerKind Kind, Vector2 Position, float From, float To)> _creatures = [];
    private readonly bool _hasKits;
    //the Standard-issue Elixir's icon, which kits are drawn with too
    private readonly uint _kitIcon;
    private readonly uint _heatWaveIcon;
    private readonly uint _windIcon;
    private readonly uint _miniIcon;
    private readonly CrystallineConflictTeamName _leftTeam;
    private readonly CrystallineConflictTeamName _rightTeam;
    private readonly float _matchStart;
    private readonly float _begin;
    private readonly float _end;

    //the whole area anyone set foot in, spawn rooms included
    private readonly Vector2 _arenaMin;
    private readonly Vector2 _arenaMax;
    private readonly string? _mapPath;
    private readonly float _mapScale = 1f;
    private readonly Vector2 _mapOffset;

    //view: world position at the centre of the canvas, and zoom over "fit"
    private Vector2 _centre;
    private float _zoom = 1f;
    private bool _dragged;

    private float _time;
    private bool _playing;
    private int _speed = 1;
    private bool _showNames = true;
    private bool _showKits = true;
    private bool _showArena = true;
    private bool _follow;
    private Track? _selected;

    //the game's own gauge art: x0, y0, x1, y1 in a 1024x512 texture
    private const string GaugeTexture = "ui/uld/PvPMKSGauge_hr1.tex";
    private static readonly Vector4 GaugeFrame = new(2, 6, 424, 52);
    private static readonly Vector4 GaugePlate = new(429, 3, 835, 56);
    private const uint Blue = 0xFFE88F3F;
    private const uint Red = 0xFF3C45E0;
    private const float MatchSeconds = 300f;

    public CrystallineConflictReplayView(Plugin plugin, CrystallineConflictMatch match, CrystallineConflictMatchTimeline timeline) {
        _plugin = plugin;
        _match = match;
        _timeline = timeline;
        var replay = timeline.Replay!;
        _start = replay.Start;
        //your team on the left in blue, as the game shows it
        _leftTeam = match.LocalPlayerTeam?.TeamName ?? CrystallineConflictTeamName.Astra;
        _rightTeam = _leftTeam == CrystallineConflictTeamName.Astra ? CrystallineConflictTeamName.Umbra : CrystallineConflictTeamName.Astra;

        foreach(var (alias, data) in replay.Players) {
            var player = match.Players?.FirstOrDefault(x => x.Alias.Equals(alias));
            //anyone who is not in the match was only passing by before it began
            if(player == null) continue;
            var samples = ReplayCodec.ReadPlayer(data);
            if(samples.Count == 0) continue;
            _tracks.Add(new() {
                Alias = player.Alias,
                Job = player.Job,
                Friendly = player.Team == _leftTeam,
                Local = match.LocalPlayer is not null && match.LocalPlayer.Equals(player.Alias),
                MaxHp = replay.MaxHp.TryGetValue(alias, out uint maxHp) ? maxHp : 0,
                Samples = samples,
                LimitGauge = LimitGaugeTrack.Read(replay.LimitGauge?.GetValueOrDefault(alias)),
                Elixirs = [.. (replay.Elixirs ?? []).Where(x => x.Player == alias).Select(x => (x.Start, x.End))],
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
            bool friendly = _tracks.FirstOrDefault(x => x.Alias.Equals(kill.Victim))?.Friendly ?? false;
            _knockouts.Add((time, $"{kill.Victim?.Name} knocked out{by}", friendly));
        }
        _knockouts = [.. _knockouts.OrderBy(x => x.Time)];

        foreach(var marker in (replay.Markers ?? []).OrderBy(x => x.Start)) {
            //the creatures are drawn from their casts instead
            if(ArenaEventData.IsSandpitCreature(marker.Kind)) continue;
            if(marker.Kind == ReplayMarkerKind.Cast) {
                //the bombs' own casts are left out: their fuse counts them down
                if(!ArenaEventData.Casts.TryGetValue(marker.Id, out var cast)) continue;
                if(ArenaEventData.IsSandpitCreature(cast.Caster)) {
                    Vector2 position = new(marker.X, marker.Z);
                    float from = marker.Start - ArenaEventData.CreatureBeforeSeconds, to = marker.End;
                    //the antlion casts twice at once
                    int same = _creatures.FindIndex(x => x.Kind == cast.Caster && Vector2.Distance(x.Position, position) < 2f && from <= x.To && to >= x.From);
                    if(same >= 0) {
                        _creatures[same] = (cast.Caster, position, Math.Min(_creatures[same].From, from), Math.Max(_creatures[same].To, to));
                    } else {
                        _creatures.Add((cast.Caster, position, from, to));
                    }
                }
            }
            _markers.Add(marker);
        }
        _circles.AddRange(_markers.Where(x => x.Kind == ReplayMarkerKind.LimitCircle && LimitCircleData.Circles.ContainsKey(x.Id)).OrderByDescending(x => LimitCircleData.Circles[x.Id].Radius));
        foreach(var arenaEvent in timeline.ArenaEvents ?? []) {
            if(arenaEvent.Kind == ArenaEventKind.HeatWave) _heatWaves.Add((float)(arenaEvent.Timestamp - replay.Start).TotalSeconds);
            if(arenaEvent.Kind == ArenaEventKind.Onmyojutsu) {
                float from = (float)(arenaEvent.Timestamp - replay.Start).TotalSeconds;
                foreach(var track in _tracks.Where(x => arenaEvent.Players.Contains(x.Alias.FullName))) {
                    //a knockout ends it
                    int knockout = track.Samples.FindIndex(x => x.Time > from && x.Hp == 0);
                    float to = from + ArenaEventData.MiniSeconds;
                    track.Minis.Add((from, knockout < 0 ? to : Math.Min(to, track.Samples[knockout].Time)));
                }
            }
        }
        if(_heatWaves.Count == 0) {
            //the first healing circles come as it begins
            foreach(var circle in _markers.Where(x => x.Kind == ReplayMarkerKind.GeyserCircle)) {
                if(_heatWaves.Count == 0 || circle.Start > _heatWaves[^1] + ArenaEventData.HeatWaveLength + 5f) _heatWaves.Add(circle.Start);
            }
        }
        foreach(var feather in _markers.Where(x => x.Kind == ReplayMarkerKind.Feather)) {
            if(_winds.Count == 0 || feather.Start > _winds[^1] + 30f) _winds.Add(feather.Start);
            FindCatch(feather);
        }
        _windIcon = _plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>().GetRowOrDefault(ArenaEventData.BlackfeatherBoost)?.Icon ?? 0;
        _miniIcon = _plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>().GetRowOrDefault(ArenaEventData.Mini)?.Icon ?? 0;
        _heatWaveIcon = _plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>().GetRowOrDefault(ArenaEventData.HeatWave)?.Icon ?? 0;
        _hasKits = replay.Pickups != null;
        _kitIcon = _plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault((uint)Types.Action.KeyAction.Elixir)?.Icon ?? 0;
        var pickups = (replay.Pickups ?? []).OrderBy(x => x.Time).ToList();
        var arena = MatchHelper.GetArena(match.TerritoryId);
        //custom matches can be played without kits
        bool kitsOff = match.MatchType == CrystallineConflictMatchType.Custom && pickups.Count == 0;
        if(_hasKits && !kitsOff && arena != null && MedicineKitData.Spots.TryGetValue(arena.Value, out var spots)) {
            //every kit sits on a known spot, and each pickup belongs to the nearest one
            _kits.AddRange(spots.Select(x => new Kit { Position = x }));
            var assigned = MedicineKitData.Assign(spots, [.. pickups.Select(x => (x.Time, new Vector2(x.X, x.Z)))]);
            for(int i = 0; i < pickups.Count; i++) {
                if(assigned[i] >= 0) {
                    AddPickup(_kits[assigned[i]], pickups[i]);
                } else {
                    _plugin.Log.Debug($"medicine kit pickup away from every known kit: {arena} {pickups[i].X:0.0}, {pickups[i].Z:0.0}");
                }
            }
        } else {
            GroupPickups(pickups);
        }

        Vector2 min = new(float.MaxValue), max = new(float.MinValue);
        foreach(var sample in _tracks.SelectMany(x => x.Samples)) {
            min = Vector2.Min(min, new(sample.X, sample.Z));
            max = Vector2.Max(max, new(sample.X, sample.Z));
        }
        if(min.X > max.X) {
            min = new(-100);
            max = new(100);
        }
        _arenaMin = min - new Vector2(22);
        _arenaMax = max + new Vector2(22);
        _centre = (_arenaMin + _arenaMax) / 2f;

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

    /// <summary>
    /// Who caught a feather: of those the launch gave the boost to, the one who was on it. Someone else
    /// can stand just as close and miss out. Older recordings do not have where it was.
    /// </summary>
    private void FindCatch(ReplayMarker feather) {
        if(feather.Path == null || feather.End - feather.Start > ArenaEventData.FeatherCaughtSeconds) return;
        float launch = feather.Start + ArenaEventData.FeatherSeconds;
        var position = MarkerPositionAt(feather, launch);
        var players = _timeline.ArenaEvents?.Where(x => x.Kind == ArenaEventKind.Turbulence)
            .FirstOrDefault(x => Math.Abs((x.Timestamp - _start).TotalSeconds - launch) < 5)?.Players ?? [];
        float Far(Track track) {
            int i = ReplayCodec.IndexAt(track.Samples, launch, x => x.Time);
            if(i < 0 || track.Samples[i].Hp == 0) return float.MaxValue;
            var (x, z, _) = ReplayRecorder.Interpolate(track.Samples, i, launch);
            return Vector2.Distance(position, new(x, z));
        }
        if(_tracks.Where(x => players.Contains(x.Alias.FullName)).MinBy(Far) is { } nearest && Far(nearest) <= 5f) _catches[feather] = nearest;
    }

    private void AddPickup(Kit kit, ReplayPickup pickup) {
        var track = _tracks.FirstOrDefault(x => x.Alias.Equals(pickup.Player));
        kit.Pickups.Add((pickup.Time, track?.Alias.Name ?? ((PlayerAlias)pickup.Player).Name, track?.Friendly ?? false));
    }

    /// <summary>
    /// For an arena with no known spots: a kit is put where its first pickup
    /// was, and one that is still coming back cannot be the one picked up.
    /// </summary>
    private void GroupPickups(List<ReplayPickup> pickups) {
        foreach(var pickup in pickups) {
            Vector2 position = new(pickup.X, pickup.Z);
            var kit = _kits.Where(x => Vector2.Distance(x.Position, position) <= KitRadius && pickup.Time - x.Pickups[^1].Time >= MedicineKitData.RespawnSeconds - 1f)
                .OrderBy(x => Vector2.Distance(x.Position, position)).FirstOrDefault();
            if(kit == null) {
                kit = new() { Position = position };
                _kits.Add(kit);
            }
            AddPickup(kit, pickup);
        }
    }

    private string Clock(float time) {
        float seconds = time - _matchStart;
        string sign = seconds < 0 ? "-" : "";
        int whole = (int)MathF.Abs(seconds);
        return $"{sign}{whole / 60}:{whole % 60:00}";
    }

    /// <summary>Value of a stepped progress series at the current time.</summary>
    private float ProgressAt<T>(List<T>? events, float divisor) where T : Types.Event.CrystallineConflict.ProgressEvent {
        if(events == null || events.Count == 0) return 0;
        var now = _start.AddSeconds(_time);
        int low = 0, high = events.Count - 1, found = -1;
        while(low <= high) {
            int mid = (low + high) / 2;
            if(events[mid].Timestamp <= now) {
                found = mid;
                low = mid + 1;
            } else {
                high = mid - 1;
            }
        }
        return found < 0 ? 0 : events[found].Points / divisor;
    }

    private (Vector2 Position, float Rotation, ReplayCodec.PlayerSample Sample)? StateOf(Track track) {
        int index = ReplayCodec.IndexAt(track.Samples, _time, x => x.Time);
        if(index < 0) return null;
        var (x, z, rotation) = ReplayRecorder.Interpolate(track.Samples, index, _time);
        return (new(x, z), rotation, track.Samples[index]);
    }

    //0 to 1, or null when it was not recorded
    private float? LimitGaugeOf(Track track) {
        int index = ReplayCodec.IndexAt(track.LimitGauge, _time, x => x.Time);
        return index < 0 ? null : track.LimitGauge[index].Percent / 100f;
    }

    //brighter once the limit break is ready
    private static uint LimitGaugeColor(float gauge) => gauge >= 1f ? 0xFF4FE3FF : 0xFF1E8CDC;

    /// <summary>Go to a moment of the match.</summary>
    public void Seek(DateTime at) => _time = Math.Clamp((float)(at - _start).TotalSeconds, _begin, _end);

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

        DrawControls();
        DrawTimeline();

        float rosterWidth = 210f * ImGuiHelpers.GlobalScale;
        var available = ImGui.GetContentRegionAvail();
        if(available.X - rosterWidth < 120 || available.Y < 120) return;
        Vector2 canvasSize = new(available.X - rosterWidth - ImGui.GetStyle().ItemSpacing.X, available.Y);
        DrawCanvas(canvasSize);
        ImGui.SameLine();
        DrawRoster(new(rosterWidth, available.Y));
    }

    private void DrawControls() {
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
        ImGui.SameLine();
        if(_markers.Count > 0 || _heatWaves.Count > 0) {
            ImGui.Checkbox("Events", ref _showArena);
            ImGuiHelper.WrappedTooltip("The arena's events: bombs and the orbs they leave, feathers, tornadoes and green orbs, the clockwork yojimbo and onmyoji and Kageyama's gold, geysers and sandpit creatures, and the circles of Mesotes, Advent of Chocobastion, Seraph and Bishop Autoturret. A number is the seconds until it goes off.");
            ImGui.SameLine();
        }
        if(_hasKits) {
            ImGui.Checkbox("Kits", ref _showKits);
            ImGuiHelper.WrappedTooltip($"Medicine kits. One shows while it is on the ground, and counts down {MedicineKitData.RespawnSeconds:0}s after someone takes it.");
            ImGui.SameLine();
        }
        ImGui.Checkbox("Follow", ref _follow);
        ImGuiHelper.WrappedTooltip("Keep the selected player in the middle. Click a player on the map or in the list to select them.");
        ImGui.SameLine();
        if(ImGui.Button("Reset view")) {
            _centre = (_arenaMin + _arenaMax) / 2f;
            _zoom = 1f;
            _follow = false;
        }
        ImGuiHelper.WrappedTooltip("Scroll to zoom, drag to move the map.");
        var lastKnockout = _knockouts.LastOrDefault(x => x.Time <= _time && _time - x.Time < 6f);
        if(lastKnockout.Text != null) {
            ImGui.SameLine();
            ImGui.TextColored(lastKnockout.Friendly ? _plugin.Configuration.Colors.CCPlayerTeam : _plugin.Configuration.Colors.CCEnemyTeam, $"{Clock(lastKnockout.Time)} {lastKnockout.Text}");
        }
    }

    /// <summary>A scrub bar with a tick for every knockout.</summary>
    private void DrawTimeline() {
        float height = 18f * ImGuiHelpers.GlobalScale;
        var origin = ImGui.GetCursorScreenPos();
        Vector2 size = new(ImGui.GetContentRegionAvail().X, height);
        ImGui.InvisibleButton("##replayTimeline", size);
        float span = MathF.Max(0.1f, _end - _begin);
        if(ImGui.IsItemActive()) {
            _time = Math.Clamp(_begin + (ImGui.GetIO().MousePos.X - origin.X) / size.X * span, _begin, _end);
        }
        float X(float time) => origin.X + Math.Clamp((time - _begin) / span, 0, 1) * size.X;
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(origin, origin + size, 0xFF3A3A3A);
        //before the gates open and after the match ends
        drawList.AddRectFilled(origin, new(X(_matchStart), origin.Y + height), 0x90000000);
        if(_match.MatchEndTime is { } end) {
            drawList.AddRectFilled(new(X((float)(end - _start).TotalSeconds), origin.Y), origin + size, 0x90000000);
        }
        drawList.AddRectFilled(origin, new(X(_time), origin.Y + height), 0x30FFFFFF);
        foreach(var knockout in _knockouts) {
            var color = ImGui.GetColorU32(knockout.Friendly ? _plugin.Configuration.Colors.CCPlayerTeam : _plugin.Configuration.Colors.CCEnemyTeam);
            float x = X(knockout.Time);
            drawList.AddRectFilled(new(x - 1f, origin.Y + 3f), new(x + 1f, origin.Y + height - 3f), color);
        }
        drawList.AddRectFilled(new(X(_time) - 1f, origin.Y - 1f), new(X(_time) + 1f, origin.Y + height + 1f), 0xFFFFFFFF);
        if(ImGui.IsItemHovered()) {
            float hovered = _begin + (ImGui.GetIO().MousePos.X - origin.X) / size.X * span;
            var near = _knockouts.Where(x => MathF.Abs(X(x.Time) - ImGui.GetIO().MousePos.X) < 4f).Select(x => $"{Clock(x.Time)} {x.Text}").ToList();
            ImGui.SetTooltip(near.Count > 0 ? string.Join("\n", near) : Clock(hovered));
        }
    }

    private void DrawCanvas(Vector2 size) {
        var origin = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##replayCanvas", size);
        bool hovered = ImGui.IsItemHovered();
        bool active = ImGui.IsItemActive();
        var io = ImGui.GetIO();

        //fit the whole arena in the canvas without stretching it, then zoom
        var world = _arenaMax - _arenaMin;
        float fit = MathF.Min(size.X / world.X, size.Y / world.Y);
        float zoom = fit * _zoom;

        if(_follow && _selected != null && StateOf(_selected) is { } followed) {
            _centre = Vector2.Lerp(_centre, followed.Position, 0.2f);
        }
        if(hovered && io.MouseWheel != 0) {
            //keep whatever is under the cursor where it is
            Vector2 cursorWorld = _centre + (io.MousePos - origin - size / 2f) / zoom;
            _zoom = Math.Clamp(_zoom * MathF.Pow(1.2f, io.MouseWheel), 0.5f, 12f);
            zoom = fit * _zoom;
            _centre = cursorWorld - (io.MousePos - origin - size / 2f) / zoom;
        }
        if(ImGui.IsItemActivated()) _dragged = false;
        if(active && io.MouseDelta != Vector2.Zero) {
            if(io.MouseDragMaxDistanceSqr[0] > 9f) _dragged = true;
            if(_dragged) {
                _centre -= io.MouseDelta / zoom;
                _follow = false;
            }
        }

        Vector2 ToScreen(Vector2 position) => origin + size / 2f + (position - _centre) * zoom;
        var drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(origin, origin + size, true);
        drawList.AddRectFilled(origin, origin + size, 0xFF14110F);

        if(_mapPath != null) {
            //the part of the map texture under the canvas
            Vector2 worldMin = _centre - size / 2f / zoom;
            Vector2 worldMax = _centre + size / 2f / zoom;
            Vector2 uvMin = ((worldMin + _mapOffset) * _mapScale + new Vector2(MapTextureSize / 2f)) / MapTextureSize;
            Vector2 uvMax = ((worldMax + _mapOffset) * _mapScale + new Vector2(MapTextureSize / 2f)) / MapTextureSize;
            drawList.AddImage(_plugin.WindowManager.GetTextureHandle(_mapPath), origin, origin + size, uvMin, uvMax, 0xFF9A9A9A);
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
            var point = ToScreen(position);
            float r = MathF.Max(8f, zoom * 1.8f);
            drawList.AddCircle(point, zoom * 5f, 0x80FFE97F, 48, 1.5f);
            drawList.AddQuadFilled(point + new Vector2(0, -r), point + new Vector2(r * 0.7f, 0), point + new Vector2(0, r), point + new Vector2(-r * 0.7f, 0), 0xFFFFE97F);
            drawList.AddQuad(point + new Vector2(0, -r), point + new Vector2(r * 0.7f, 0), point + new Vector2(0, r), point + new Vector2(-r * 0.7f, 0), 0xFFFFFFFF, 1.5f);
        }

        if(_showArena) DrawArena(drawList, ToScreen, zoom, hovered);
        if(_showKits) DrawKits(drawList, ToScreen, zoom, hovered);

        float radius = Math.Clamp(zoom * 1.3f, 10f, 18f) * ImGuiHelpers.GlobalScale;
        Track? clicked = null;
        float clickedDistance = radius + 6f;
        //selected player last, so they are on top
        foreach(var track in _tracks.OrderBy(x => x == _selected)) {
            if(StateOf(track) is not { } state) continue;
            var point = ToScreen(state.Position);
            var sample = state.Sample;
            bool dead = sample.Hp == 0;
            float distance = Vector2.Distance(point, io.MousePos);
            if(distance < clickedDistance) {
                clicked = track;
                clickedDistance = distance;
            }
            var teamColor = track.Friendly ? _plugin.Configuration.Colors.CCPlayerTeam : _plugin.Configuration.Colors.CCEnemyTeam;
            if(dead) teamColor = new(0.3f, 0.3f, 0.3f, 0.7f);
            uint color = ImGui.GetColorU32(teamColor);
            uint highlight = ImGui.GetColorU32(_plugin.Configuration.Colors.CCLocalPlayer);

            if(!dead) {
                //facing: 0 is south, a quarter turn is east
                Vector2 facing = new(MathF.Sin(state.Rotation), MathF.Cos(state.Rotation));
                Vector2 side = new(facing.Y, -facing.X);
                drawList.AddTriangleFilled(point + facing * (radius + 7f), point + facing * radius * 0.6f + side * radius * 0.6f, point + facing * radius * 0.6f - side * radius * 0.6f, color);
            }
            drawList.AddCircleFilled(point, radius, color, 24);
            if(track.Job != null && TextureHelper.JobIcons.TryGetValue((Job)track.Job, out uint icon)) {
                Vector2 half = new(radius * 0.95f);
                drawList.AddImage(_plugin.WindowManager.GetTextureHandle(icon), point - half, point + half, Vector2.Zero, Vector2.One, dead ? 0x80FFFFFF : 0xFFFFFFFF);
            }
            bool marked = track.Local || track == _selected;
            drawList.AddCircle(point, radius, marked ? highlight : 0xFF000000, 24, marked ? 2.5f : 1.5f);
            if(track == _selected) drawList.AddCircle(point, radius + 4f, highlight, 24, 1.5f);

            if(!dead && track.MaxHp > 0) {
                //HP in the team's colour, shield over it, MP underneath, then the limit gauge
                var gauge = LimitGaugeOf(track);
                float gaugeHeight = gauge != null ? 3f : 0;
                float width = radius * 2.6f;
                Vector2 barMin = point + new Vector2(-width / 2f, -radius - 11f - gaugeHeight);
                drawList.AddRectFilled(barMin - new Vector2(1), barMin + new Vector2(width + 1, 8f + gaugeHeight), 0xD0000000);
                if(gauge is { } filled) {
                    drawList.AddRectFilled(barMin + new Vector2(0, 8f), barMin + new Vector2(width * filled, 10f), LimitGaugeColor(filled));
                }
                float hp = Math.Clamp(sample.Hp / (float)track.MaxHp, 0, 1);
                drawList.AddRectFilled(barMin, barMin + new Vector2(width * hp, 4.5f), color);
                if(sample.Shield > 0) {
                    drawList.AddRectFilled(barMin, barMin + new Vector2(width * Math.Clamp(sample.Shield / 100f, 0, 1), 2f), 0xFF7FE9FF);
                }
                drawList.AddRectFilled(barMin + new Vector2(0, 5f), barMin + new Vector2(width * Math.Clamp(sample.Mp / 10000f, 0, 1), 7f), 0xFFC5D322);
                float iconBottom = barMin.Y - 3f;
                if(_showArena && _miniIcon != 0 && track.Minis.Any(x => _time >= x.From && _time < x.To)) {
                    Vector2 iconSize = new Vector2(18f, 24f) * ImGuiHelpers.GlobalScale;
                    Vector2 iconMin = new(point.X - iconSize.X / 2f, iconBottom - iconSize.Y);
                    drawList.AddImage(_plugin.WindowManager.GetTextureHandle(_miniIcon), iconMin, iconMin + iconSize);
                    iconBottom = iconMin.Y - 2f;
                }
                if(_kitIcon != 0 && track.Elixirs.Any(x => _time >= x.From && _time < x.To)) {
                    Vector2 iconSize = new Vector2(24f) * ImGuiHelpers.GlobalScale;
                    Vector2 iconMin = new(point.X - iconSize.X / 2f, iconBottom - iconSize.Y);
                    drawList.AddImage(_plugin.WindowManager.GetTextureHandle(_kitIcon), iconMin, iconMin + iconSize);
                }
            } else if(dead && LimitGaugeOf(track) is { } kept) {
                //a knockout does not take the limit gauge away, so it stays where it was
                float width = radius * 2.6f;
                Vector2 barMin = point + new Vector2(-width / 2f, -radius - 6f);
                drawList.AddRectFilled(barMin - new Vector2(1), barMin + new Vector2(width + 1, 3f), 0xD0000000);
                drawList.AddRectFilled(barMin, barMin + new Vector2(width * kept, 2f), LimitGaugeColor(kept));
            }
            if(_showNames || marked) {
                string name = dead ? $"{track.Alias.Name} (KO)" : track.Alias.Name;
                var textSize = ImGui.CalcTextSize(name);
                Vector2 textPosition = point + new Vector2(-textSize.X / 2f, radius + 2f);
                drawList.AddText(textPosition + new Vector2(1), 0xFF000000, name);
                drawList.AddText(textPosition, marked ? highlight : 0xFFFFFFFF, name);
            }
        }
        if(hovered && ImGui.IsMouseReleased(ImGuiMouseButton.Left) && !_dragged) {
            _selected = clicked;
        }

        DrawGauge(drawList, origin, size);
        if(_showArena) DrawArenaTimer(drawList, origin, size, hovered);
        drawList.PopClipRect();
    }

    private Vector2 MarkerPosition(ReplayMarker marker) => MarkerPositionAt(marker, _time);

    //where something that moves is at a time, going by its kept path
    private static Vector2 MarkerPositionAt(ReplayMarker marker, float _time) {
        var path = marker.Path;
        if(path == null || path.Count < 3) return new(marker.X, marker.Z);
        int last = path.Count - 3;
        for(int i = 0; i + 3 < path.Count; i += 3) {
            if(_time < path[i + 3]) {
                last = i;
                break;
            }
        }
        Vector2 a = new(path[last + 1], path[last + 2]);
        if(last + 3 >= path.Count) return a;
        Vector2 b = new(path[last + 4], path[last + 5]);
        float span = path[last + 3] - path[last];
        //a long gap is waiting, and a long step is a teleport
        if(span > 3f || Vector2.Distance(a, b) > 30f) return _time >= path[last + 3] ? b : a;
        return Vector2.Lerp(a, b, Math.Clamp((_time - path[last]) / MathF.Max(0.01f, span), 0, 1));
    }

    /// <summary>
    /// Arena events: bombs with their fuse, the orbs they leave, feathers with
    /// the time to the launch, tornadoes, the clockwork automata, gold, and
    /// the sandpit creatures and geysers.
    /// </summary>
    private void DrawArena(ImDrawListPtr drawList, Func<Vector2, Vector2> toScreen, float zoom, bool canvasHovered) {
        float scale = ImGuiHelpers.GlobalScale;
        float small = Math.Clamp(zoom * 0.8f, 5f, 9f) * scale;
        float big = Math.Clamp(zoom * 1.2f, 8f, 13f) * scale;
        var mouse = ImGui.GetIO().MousePos;
        void Label(Vector2 point, string text, uint color = 0xFFFFFFFF) {
            var textSize = ImGui.CalcTextSize(text);
            drawList.AddText(point - textSize / 2f + new Vector2(1), 0xFF000000, text);
            drawList.AddText(point - textSize / 2f, color, text);
        }
        void Dot(Vector2 point, float r, uint fill, string? text, string tip) {
            drawList.AddCircleFilled(point, r, fill, 20);
            drawList.AddCircle(point, r, 0xFF000000, 20, 1.5f);
            if(text != null) Label(point, text);
            if(canvasHovered && Vector2.Distance(mouse, point) <= r + 2f) ImGui.SetTooltip(tip);
        }

        //limit break, Seraph and turret circles, under everything else. bigger ones first, so the smaller are on top
        foreach(var marker in _circles) {
            if(_time < marker.Start || _time >= marker.End) continue;
            var circle = LimitCircleData.Circles[marker.Id];
            bool friendly = marker.Player != null && (_tracks.FirstOrDefault(x => x.Alias.Equals(marker.Player))?.Friendly ?? false);
            uint team = ImGui.GetColorU32(friendly ? _plugin.Configuration.Colors.CCPlayerTeam : _plugin.Configuration.Colors.CCEnemyTeam) & 0x00FFFFFF;
            var point = toScreen(new(marker.X, marker.Z));
            float r = zoom * circle.Radius;
            drawList.AddCircleFilled(point, r, team | 0x48000000, 64);
            drawList.AddCircle(point, r, team | 0xFF000000, 64, 2.5f);
            Label(point - new Vector2(0, r + 9f * scale), $"{circle.Name} {MathF.Ceiling(marker.End - _time):0}s");
            if(canvasHovered && Vector2.Distance(mouse, point) <= r) ImGui.SetTooltip(circle.Tip);
        }

        //heat wave: a geyser in the middle of both sandpits. its healing circles are markers of their own
        foreach(float start in _heatWaves) {
            if(_time < start || _time >= start + ArenaEventData.HeatWaveLength) continue;
            foreach(var (x, z) in ArenaEventData.Sandpits) {
                var point = toScreen(new(x, z));
                float r = MathF.Max(zoom * ArenaEventData.GeyserRadius, small);
                drawList.AddCircleFilled(point, r, 0x803C45E0, 32);
                drawList.AddCircle(point, r, 0xFF3C45E0, 32, 1.5f);
                if(canvasHovered && Vector2.Distance(mouse, point) <= r + 2f) {
                    ImGui.SetTooltip("Geyser: hits for 15,000 and knocks back. The blue circles around it heal.");
                }
            }
        }

        foreach(var (kind, position, from, to) in _creatures) {
            if(_time < from || _time > to) continue;
            var (text, tip) = kind switch {
                ReplayMarkerKind.Antlion => ("An", "Red Sands antlion: pulls in everyone in the large circle, then Devour for 99,999 in the small one."),
                ReplayMarkerKind.Sabotender => ("Sa", "Sabotender: 100,000 Needles, split between everyone in range."),
                _ => ("Ac", "Acutender: a shield split between everyone in range."),
            };
            Dot(toScreen(position), big, 0xFF804080, text, tip);
        }

        foreach(var marker in _markers) {
            if(marker.Kind == ReplayMarkerKind.Flip && _time < marker.Start && _time >= marker.Start - ArenaEventData.TrickFloorPurpleSeconds) {
                //about to flip
                Vector2 middle = toScreen(new(marker.X, marker.Z)), corner = new(zoom * ArenaEventData.TrickFloorHalfSize);
                drawList.AddRectFilled(middle - corner, middle + corner, 0xB0E030A0);
            }
            if(_time < marker.Start || marker.Kind == ReplayMarkerKind.LimitCircle) continue;
            if(marker.Kind == ReplayMarkerKind.Cast) {
                //what it will hit, and a ring that fills until it lands
                if(_time > marker.End) continue;
                var (caster, name, radius) = ArenaEventData.Casts[marker.Id];
                var at = toScreen(new(marker.X, marker.Z));
                if(radius > 0) {
                    uint reach = caster == ReplayMarkerKind.Acutender ? 0x0050D050u : 0x003C45E0u;
                    drawList.AddCircleFilled(at, zoom * radius, reach | 0x28000000, 64);
                    drawList.AddCircle(at, zoom * radius, reach | 0xC0000000, 64, 1.5f);
                }
                float done = Math.Clamp((_time - marker.Start) / MathF.Max(0.01f, marker.End - marker.Start), 0, 1);
                drawList.AddCircle(at, big + 6f, 0x80FFFFFF, 32, 2f);
                drawList.PathArcTo(at, big + 6f, -MathF.PI / 2f, -MathF.PI / 2f + MathF.Tau * done, 32);
                drawList.PathStroke(0xFF3C45E0, ImDrawFlags.None, 3f);
                //the antlion's two casts are in the same place: the second to land goes on the line below
                float line = marker.Id == ArenaEventData.Devour ? ImGui.GetTextLineHeight() : 0;
                Label(at + new Vector2(0, big + 16f + line), $"{name} {MathF.Max(0, marker.End - _time):0.0}s");
                continue;
            }
            if(marker.Kind == ReplayMarkerKind.GeyserCircle) {
                //fills from the middle, then flashes as it heals
                float heal = marker.End + ArenaEventData.GeyserCircleDelay;
                if(_time > heal + 0.5f) continue;
                var at = toScreen(new(marker.X, marker.Z));
                float r = zoom * ArenaEventData.GeyserRadius;
                float done = Math.Clamp((_time - marker.Start) / MathF.Max(0.01f, heal - marker.Start), 0, 1);
                drawList.AddCircleFilled(at, r * done, done < 1f ? 0x60FFC040u : 0xC0FFE0A0u, 24);
                drawList.AddCircle(at, r, 0xFFFFC040, 24, 1.5f);
                if(canvasHovered && Vector2.Distance(mouse, at) <= r) {
                    ImGui.SetTooltip("Healing circle: 15,000 HP and limit gauge for everyone in it when it fills.");
                }
                continue;
            }
            //someone took it, and it only lingers
            if(ArenaEventData.IsTaken(marker.Kind) && _time > marker.End - ArenaEventData.TakenSeconds) continue;
            if(_time > marker.End + 0.3f) continue;
            var point = toScreen(MarkerPosition(marker));
            switch(marker.Kind) {
                case ReplayMarkerKind.Bomb:
                    float fuse = marker.Start + ArenaEventData.BombFuseSeconds - _time;
                    float impact = marker.Start + ArenaEventData.BombImpactSeconds - _time;
                    //the circle is on the ground from the start: the bomb lands in it
                    if(impact > -0.4f) {
                        drawList.AddCircleFilled(point, zoom * ArenaEventData.BombImpactRadius, impact > 0 ? 0x4030A0FFu : 0xA030A0FFu, 32);
                        drawList.AddCircle(point, zoom * ArenaEventData.BombImpactRadius, 0xC030A0FF, 32, 1.5f);
                    }
                    //then it explodes in a line east-west and a line north-south, right across the arena and through walls.
                    //shown faintly from the start, as where it will go, and stronger once the game shows it
                    if(fuse > -0.6f) {
                        uint lineColor = fuse > ArenaEventData.BombTelegraphSeconds ? 0x2030A0FFu : fuse > 0 ? 0x5030A0FFu : 0xB030A0FFu;
                        float half = zoom * ArenaEventData.BombLineHalfWidth, reach = zoom * 400f;
                        drawList.AddRectFilled(point - new Vector2(reach, half), point + new Vector2(reach, half), lineColor);
                        drawList.AddRectFilled(point - new Vector2(half, reach), point + new Vector2(half, reach), lineColor);
                    }
                    if(fuse > 0) {
                        Dot(point, big, 0xFF2020C0, $"{MathF.Ceiling(fuse):0}", "Bomb core: lands in the circle after about 4s for 30,000, then about 5s later explodes for 30,000 in a line east-west and north-south across the whole arena, through walls.");
                    }
                    break;
                case ReplayMarkerKind.TrickFloor: {
                    //a square mat. it flips 5s after someone steps on it
                    Vector2 corner = new(zoom * ArenaEventData.TrickFloorHalfSize);
                    drawList.AddRect(point - corner, point + corner, 0x70C8E0E8, 0, ImDrawFlags.None, 1.5f);
                    if(canvasHovered && MathF.Abs(mouse.X - point.X) <= corner.X && MathF.Abs(mouse.Y - point.Y) <= corner.Y) {
                        ImGui.SetTooltip("Trick floor: about 5s after someone steps on it, it flips. Anyone on it is thrown and takes 30,000. It is purple for the last 3s, and red when it flips.");
                    }
                    break;
                }
                case ReplayMarkerKind.Flip: {
                    //the mat flipping: red, fading out
                    Vector2 corner = new(zoom * ArenaEventData.TrickFloorHalfSize);
                    float fade = Math.Clamp((marker.End - _time) / MathF.Max(0.01f, marker.End - marker.Start), 0, 1);
                    drawList.AddRectFilled(point - corner, point + corner, 0x002020E0u | ((uint)(40 + 180 * fade) << 24));
                    drawList.AddRect(point - corner, point + corner, 0xFFFFFFFF, 0, ImDrawFlags.None, 2f);
                    break;
                }
                case ReplayMarkerKind.BombOrb:
                    Dot(point, small, 0xFF30A0FF, null, "Bomb core orb: Hardcore (+5% damage a stack, 30s) and limit gauge.");
                    break;
                case ReplayMarkerKind.Feather:
                    float launch = marker.Start + ArenaEventData.FeatherSeconds - _time;
                    //older recordings only have where it first was
                    if(marker.Path == null) break;
                    if(launch <= 0 && _catches.TryGetValue(marker, out var caught)) {
                        Label(point - new Vector2(0, big + 8f), caught.Alias.Name, ImGui.GetColorU32(caught.Friendly ? _plugin.Configuration.Colors.CCPlayerTeam : _plugin.Configuration.Colors.CCEnemyTeam));
                    }
                    Dot(point, big, 0xFF303030, launch > 0 ? $"{MathF.Ceiling(launch):0}" : "F", "Black chocobo feather: be on it at the launch for Blackfeather Boost and no fall damage.");
                    break;
                case ReplayMarkerKind.Tornado:
                    Dot(point, big, 0xC0C0C0C0, null, "Turbulence: 15,000 a hit.");
                    break;
                case ReplayMarkerKind.SwiftOrb:
                    Dot(point, small, 0xFF50D050, null, "Green orb: Swift Sprint for 5s.");
                    break;
                case ReplayMarkerKind.Gold:
                    Dot(point, small, 0xFF30D8F0, null, "Pile of gold: limit gauge.");
                    break;
                default:
                    //these wait off the field until their event
                    if(Vector2.Distance(MarkerPosition(marker), new(marker.X, marker.Z)) < 3f) break;
                    var (text, tip) = marker.Kind switch {
                        ReplayMarkerKind.Yojimbo => ("Yo", "Clockwork yojimbo: Tsujigiri, about 100,000."),
                        _ => ("On", "Clockwork onmyoji: its gaze shrinks you for 15s. You are slower, deal about 90% less damage and take about 90% more."),
                    };
                    Dot(point, big, 0xFF804080, text, tip);
                    break;
            }
        }
    }

    /// <summary>
    /// Medicine kits: the elixir icon while one is on the ground, and the seconds
    /// left until it is back after someone takes it.
    /// </summary>
    private void DrawKits(ImDrawListPtr drawList, Func<Vector2, Vector2> toScreen, float zoom, bool canvasHovered) {
        if(_time < _matchStart + MedicineKitData.SpawnSeconds) return;
        float r = Math.Clamp(zoom * 1.1f, 7f, 12f) * ImGuiHelpers.GlobalScale;
        var mouse = ImGui.GetIO().MousePos;
        foreach(var kit in _kits) {
            var point = toScreen(kit.Position);
            int last = kit.Pickups.FindLastIndex(x => x.Time <= _time);
            float left = last >= 0 ? kit.Pickups[last].Time + MedicineKitData.RespawnSeconds - _time : 0;
            bool up = left <= 0;
            if(_kitIcon != 0) {
                //dimmed while the kit is away
                drawList.AddImage(_plugin.WindowManager.GetTextureHandle(_kitIcon), point - new Vector2(r), point + new Vector2(r), Vector2.Zero, Vector2.One, up ? 0xFFFFFFFF : 0x60FFFFFF);
                drawList.AddRect(point - new Vector2(r), point + new Vector2(r), up ? 0xFFFFFFFF : 0xFF808080);
            } else {
                drawList.AddCircleFilled(point, r, up ? 0xFF3FA046 : 0xC0303030, 20);
                drawList.AddCircle(point, r, up ? 0xFFFFFFFF : 0xFF808080, 20, 1.5f);
            }
            if(!up) {
                string seconds = $"{MathF.Ceiling(left):0}";
                var textSize = ImGui.CalcTextSize(seconds);
                drawList.AddText(point - textSize / 2f + new Vector2(1), 0xFF000000, seconds);
                drawList.AddText(point - textSize / 2f, 0xFFFFFFFF, seconds);
                //who took it, for a few seconds
                if(MedicineKitData.RespawnSeconds - left < 5f) {
                    var taken = kit.Pickups[last];
                    var nameSize = ImGui.CalcTextSize(taken.Name);
                    Vector2 namePosition = point + new Vector2(-nameSize.X / 2f, -r - nameSize.Y - 1f);
                    drawList.AddText(namePosition + new Vector2(1), 0xFF000000, taken.Name);
                    drawList.AddText(namePosition, ImGui.GetColorU32(taken.Friendly ? _plugin.Configuration.Colors.CCPlayerTeam : _plugin.Configuration.Colors.CCEnemyTeam), taken.Name);
                }
            }
            if(canvasHovered && Vector2.Distance(mouse, point) <= r + 2f) {
                ImGui.SetTooltip(kit.Pickups.Count == 0 ? "Medicine kit\nNobody took this one." : "Medicine kit\n" + string.Join("\n", kit.Pickups.Select(x => $"{Clock(x.Time)} {x.Name}")));
            }
        }
    }

    /// <summary>
    /// The match gauge, laid out like the game's: team names and progress,
    /// the clock, and a track with each team's best progress and the crystal.
    /// </summary>
    private void DrawGauge(ImDrawListPtr drawList, Vector2 canvasOrigin, Vector2 canvasSize) {
        float scale = ImGuiHelpers.GlobalScale;
        float width = MathF.Min(640f * scale, canvasSize.X - 20f);
        if(width < 260f) return;
        float rowHeight = 22f * scale;
        Vector2 origin = new(canvasOrigin.X + (canvasSize.X - width) / 2f, canvasOrigin.Y + 6f * scale);
        float plateWidth = 150f * scale;
        float bandWidth = (width - plateWidth) / 2f;

        float leftProgress = ProgressAt(_timeline.TeamProgress?.GetValueOrDefault(_leftTeam), 10f);
        float rightProgress = ProgressAt(_timeline.TeamProgress?.GetValueOrDefault(_rightTeam), 10f);
        //positive crystal position is Astra's direction; each team pushes it away from its own side
        float crystal = ProgressAt(_timeline.CrystalPosition, 10f);
        if(_leftTeam != CrystallineConflictTeamName.Astra) crystal = -crystal;
        bool hasProgress = _timeline.TeamProgress != null;

        var gauge = _plugin.WindowManager.GetTextureHandle(GaugeTexture);
        Vector2 Uv(float x, float y) => new(x / 1024f, y / 512f);

        //bands
        drawList.AddRectFilledMultiColor(origin, origin + new Vector2(bandWidth, rowHeight), Blue & 0x00FFFFFF, (Blue & 0x00FFFFFF) | 0xD0000000, (Blue & 0x00FFFFFF) | 0xD0000000, Blue & 0x00FFFFFF);
        Vector2 rightOrigin = origin + new Vector2(bandWidth + plateWidth, 0);
        drawList.AddRectFilledMultiColor(rightOrigin, rightOrigin + new Vector2(bandWidth, rowHeight), (Red & 0x00FFFFFF) | 0xD0000000, Red & 0x00FFFFFF, Red & 0x00FFFFFF, (Red & 0x00FFFFFF) | 0xD0000000);
        //clock plate
        Vector2 plateOrigin = origin + new Vector2(bandWidth, 0);
        drawList.AddRectFilled(plateOrigin, plateOrigin + new Vector2(plateWidth, rowHeight), 0xC0101010);
        drawList.AddImage(gauge, plateOrigin, plateOrigin + new Vector2(plateWidth, rowHeight), Uv(GaugePlate.X, GaugePlate.Y), Uv(GaugePlate.Z, GaugePlate.W), 0xFF606060);

        void Text(string text, float x, uint color, bool rightAligned = false, bool centred = false) {
            var textSize = ImGui.CalcTextSize(text);
            Vector2 position = new(x, origin.Y + (rowHeight - textSize.Y) / 2f);
            if(rightAligned) position.X -= textSize.X;
            if(centred) position.X -= textSize.X / 2f;
            drawList.AddText(position + new Vector2(1), 0xFF000000, text);
            drawList.AddText(position, color, text);
        }
        Text(MatchHelper.GetTeamName(_leftTeam).ToUpperInvariant(), origin.X + 22f * scale, 0xFFFFFFFF);
        if(hasProgress) Text($"{leftProgress:0.0}%", origin.X + bandWidth - 12f * scale, 0xFFFFFFFF, rightAligned: true);
        Text(MatchHelper.GetTeamName(_rightTeam).ToUpperInvariant(), origin.X + width - 22f * scale, 0xFFFFFFFF, rightAligned: true);
        if(hasProgress) Text($"{rightProgress:0.0}%", rightOrigin.X + 12f * scale, 0xFFFFFFFF);

        float elapsed = _time - _matchStart;
        bool overtime = elapsed > MatchSeconds;
        int remaining = (int)MathF.Ceiling(MathF.Max(0, MatchSeconds - MathF.Max(0, elapsed)));
        Text(overtime ? "OVERTIME" : $"{remaining / 60} : {remaining % 60:00}", origin.X + width / 2f, overtime ? 0xFF47B3FF : 0xFFFFFFFF, centred: true);

        if(!hasProgress) return;
        //track: the frame's pointed ends are kept unstretched
        Vector2 trackOrigin = origin + new Vector2(0, rowHeight + 2f * scale);
        float trackHeight = 24f * scale;
        float cap = 30f;
        float capWidth = cap * trackHeight / (GaugeFrame.W - GaugeFrame.Y);
        Vector2 innerMin = trackOrigin + new Vector2(capWidth * 0.8f, trackHeight * 0.24f);
        Vector2 innerMax = trackOrigin + new Vector2(width - capWidth * 0.8f, trackHeight * 0.76f);
        float innerWidth = innerMax.X - innerMin.X;
        float middle = innerMin.X + innerWidth / 2f;
        drawList.AddRectFilled(innerMin, innerMax, 0xFF101010);
        //the enemy's best progress runs toward your side, yours toward theirs
        drawList.AddRectFilled(new(middle - innerWidth / 2f * Math.Clamp(rightProgress / 100f, 0, 1), innerMin.Y), new(middle, innerMax.Y), Red);
        drawList.AddRectFilled(new(middle, innerMin.Y), new(middle + innerWidth / 2f * Math.Clamp(leftProgress / 100f, 0, 1), innerMax.Y), Blue);
        drawList.AddLine(new(middle, innerMin.Y - 2f), new(middle, innerMax.Y + 2f), 0xB0FFFFFF);

        drawList.AddImage(gauge, trackOrigin, trackOrigin + new Vector2(capWidth, trackHeight), Uv(GaugeFrame.X, GaugeFrame.Y), Uv(GaugeFrame.X + cap, GaugeFrame.W));
        drawList.AddImage(gauge, trackOrigin + new Vector2(capWidth, 0), trackOrigin + new Vector2(width - capWidth, trackHeight), Uv(GaugeFrame.X + cap, GaugeFrame.Y), Uv(GaugeFrame.Z - cap, GaugeFrame.W));
        drawList.AddImage(gauge, trackOrigin + new Vector2(width - capWidth, 0), trackOrigin + new Vector2(width, trackHeight), Uv(GaugeFrame.Z - cap, GaugeFrame.Y), Uv(GaugeFrame.Z, GaugeFrame.W));

        void Diamond(float at, uint color, bool filled, float r) {
            Vector2 c = new(innerMin.X + innerWidth * at, (innerMin.Y + innerMax.Y) / 2f);
            Vector2 up = new(0, -r), right = new(r, 0);
            if(filled) {
                drawList.AddQuadFilled(c + up, c + right, c - up, c - right, color);
                drawList.AddQuad(c + up, c + right, c - up, c - right, 0xFFFFFFFF, 1.5f);
            } else {
                drawList.AddQuadFilled(c + up, c + right, c - up, c - right, 0xFF111111);
                drawList.AddQuad(c + up, c + right, c - up, c - right, color, 2f);
            }
        }
        //checkpoints (approximate: halfway to each goal)
        Diamond(0.25f, Blue, false, 6f * scale);
        Diamond(0.75f, Red, false, 6f * scale);
        Diamond(0.5f + Math.Clamp(crystal, -100f, 100f) / 200f, crystal >= 0 ? Blue : Red, true, 8f * scale);
    }

    /// <summary>Under the clock, as the game shows a status: a heat wave or a turbulence, with the seconds left.</summary>
    private void DrawArenaTimer(ImDrawListPtr drawList, Vector2 canvasOrigin, Vector2 canvasSize, bool canvasHovered) {
        uint icon;
        string left, tip;
        int heat = _heatWaves.FindIndex(x => _time >= x && _time < x + ArenaEventData.HeatWaveLength);
        int wind = _winds.FindIndex(x => _time >= x && _time < x + ArenaEventData.FeatherSeconds + ArenaEventData.TornadoSeconds);
        if(heat >= 0) {
            icon = _heatWaveIcon;
            left = $"{MathF.Ceiling(_heatWaves[heat] + ArenaEventData.HeatWaveLength - _time):0}s";
            tip = "Heat Wave: everyone takes 5,000 every 3s.";
        } else if(wind >= 0) {
            icon = _windIcon;
            float launch = _winds[wind] + ArenaEventData.FeatherSeconds - _time;
            left = launch > 0 ? $"Launch {MathF.Ceiling(launch):0}s" : $"Tornadoes {MathF.Ceiling(launch + ArenaEventData.TornadoSeconds):0}s";
            tip = launch > 0 ? "Turbulence: everyone is launched into the air. Be on a feather for Blackfeather Boost and no fall damage." : "Turbulence: the tornadoes hit for 15,000.";
        } else {
            return;
        }
        if(icon == 0) return;
        float scale = ImGuiHelpers.GlobalScale;
        Vector2 iconSize = new Vector2(27f, 36f) * scale;
        //below the clock and the crystal's track
        Vector2 min = new(canvasOrigin.X + (canvasSize.X - iconSize.X) / 2f, canvasOrigin.Y + 60f * scale);
        drawList.AddImage(_plugin.WindowManager.GetTextureHandle(icon), min, min + iconSize);
        var textSize = ImGui.CalcTextSize(left);
        Vector2 position = min + new Vector2((iconSize.X - textSize.X) / 2f, iconSize.Y + 1f);
        drawList.AddText(position + new Vector2(1), 0xFF000000, left);
        drawList.AddText(position, 0xFFFFFFFF, left);
        var mouse = ImGui.GetIO().MousePos;
        if(canvasHovered && mouse.X >= min.X && mouse.X <= min.X + iconSize.X && mouse.Y >= min.Y && mouse.Y <= position.Y + textSize.Y) {
            ImGui.SetTooltip(tip);
        }
    }

    private void DrawRoster(Vector2 size) {
        using var child = ImRaii.Child("##replayRoster", size, false);
        if(!child) return;
        var drawList = ImGui.GetWindowDrawList();
        float rowHeight = 34f * ImGuiHelpers.GlobalScale;
        foreach(var track in _tracks) {
            var state = StateOf(track);
            var sample = state?.Sample ?? default;
            bool dead = state == null || sample.Hp == 0;
            var origin = ImGui.GetCursorScreenPos();
            float width = ImGui.GetContentRegionAvail().X;
            if(ImGui.InvisibleButton($"##roster{track.Alias.FullName}", new(width, rowHeight))) {
                _selected = _selected == track ? null : track;
            }
            var teamColor = track.Friendly ? _plugin.Configuration.Colors.CCPlayerTeam : _plugin.Configuration.Colors.CCEnemyTeam;
            var background = teamColor;
            background.W = dead ? 0.12f : 0.3f;
            drawList.AddRectFilled(origin, origin + new Vector2(width, rowHeight - 2f), ImGui.GetColorU32(background));
            if(track == _selected) {
                drawList.AddRect(origin, origin + new Vector2(width, rowHeight - 2f), ImGui.GetColorU32(_plugin.Configuration.Colors.CCLocalPlayer));
            }
            float iconSize = 22f * ImGuiHelpers.GlobalScale;
            if(track.Job != null && TextureHelper.JobIcons.TryGetValue((Job)track.Job, out uint icon)) {
                drawList.AddImage(_plugin.WindowManager.GetTextureHandle(icon), origin + new Vector2(3f, 4f), origin + new Vector2(3f + iconSize, 4f + iconSize), Vector2.Zero, Vector2.One, dead ? 0x80FFFFFF : 0xFFFFFFFF);
            }
            float left = origin.X + iconSize + 8f;
            float right = origin.X + width - 4f;
            uint textColor = track.Local ? ImGui.GetColorU32(_plugin.Configuration.Colors.CCLocalPlayer) : (dead ? 0xFF909090 : 0xFFFFFFFF);
            drawList.AddText(new(left, origin.Y + 1f), textColor, track.Alias.Name);
            string hpText = dead ? "KO" : $"{sample.Hp / 1000f:0.0}k";
            drawList.AddText(new(right - ImGui.CalcTextSize(hpText).X, origin.Y + 1f), dead ? Red : 0xFFFFFFFF, hpText);
            if(!dead && track.MaxHp > 0) {
                float barTop = origin.Y + rowHeight - 13f * ImGuiHelpers.GlobalScale;
                float barWidth = right - left;
                var gauge = LimitGaugeOf(track);
                drawList.AddRectFilled(new(left, barTop), new(right, barTop + (gauge != null ? 10f : 7f)), 0xB0000000);
                if(gauge is { } filled) {
                    drawList.AddRectFilled(new(left, barTop + 8f), new(left + barWidth * filled, barTop + 10f), LimitGaugeColor(filled));
                }
                drawList.AddRectFilled(new(left, barTop), new(left + barWidth * Math.Clamp(sample.Hp / (float)track.MaxHp, 0, 1), barTop + 4.5f), ImGui.GetColorU32(teamColor));
                if(sample.Shield > 0) {
                    drawList.AddRectFilled(new(left, barTop), new(left + barWidth * Math.Clamp(sample.Shield / 100f, 0, 1), barTop + 1.5f), 0xFF7FE9FF);
                }
                drawList.AddRectFilled(new(left, barTop + 5f), new(left + barWidth * Math.Clamp(sample.Mp / 10000f, 0, 1), barTop + 7f), 0xFFC5D322);
            } else if(dead && LimitGaugeOf(track) is { } kept) {
                float gaugeTop = origin.Y + rowHeight - 13f * ImGuiHelpers.GlobalScale + 8f;
                drawList.AddRectFilled(new(left, gaugeTop), new(right, gaugeTop + 2f), 0xB0000000);
                drawList.AddRectFilled(new(left, gaugeTop), new(left + (right - left) * kept, gaugeTop + 2f), LimitGaugeColor(kept));
            }
        }
    }
}
