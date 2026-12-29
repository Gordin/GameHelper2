// <copyright file="Radar.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace Radar
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Numerics;
    using System.Threading;
    using System.Threading.Tasks;
    using Coroutine;
    using GameHelper;
    using GameHelper.CoroutineEvents;
    using GameHelper.Plugin;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteEnums.Entity;
    using GameHelper.RemoteObjects.Components;
    using Entity = GameHelper.RemoteObjects.States.InGameStateObjects.Entity;
    using GameHelper.Utils;
    using GameOffsets.Objects.States.InGameState;
    using ImGuiNET;
    using Newtonsoft.Json;
    using SkiaSharp;

    /// <summary>
    /// <see cref="Radar"/> plugin.
    /// </summary>
    public sealed partial class Radar : PCore<RadarSettings>
    {
        private const string TempleTgtPrefix = "Metadata/Terrain/Leagues/Incursion/Tiles/Features/Waygates/WaygateDevice";
        private const string LoathsomeMirePath =
            "Metadata/MiscellaneousObjects/Delirium/DeliriumShardSeethingChyme";
        private const string DeliriumShardBossPath =
            "Metadata/MiscellaneousObjects/Delirium/DeliriumShardBoss";

        // All campaign rune terrain tiles (e.g. GrimTangle_Runestones, and other
        // terrain variants) live under this folder; matching the prefix combines them all.
        private const string RunestoneTgtPrefix = "Metadata/Terrain/Leagues/Expedition/Tiles/CampaignRunes/";

        private readonly string delveChestStarting = "Metadata/Chests/DelveChests/";
        private readonly Dictionary<uint, string> delveChestCache = new();

        /// <summary>
        /// If we don't do this, user will be asked to
        /// setup the culling window everytime they open the game.
        /// </summary>
        private bool skipOneSettingChange = false;
        private bool isAddNewPOIHeaderOpened = false;
        private ActiveCoroutine? onMove;
        private ActiveCoroutine? onForegroundChange;
        private ActiveCoroutine? onGameClose;
        private ActiveCoroutine? onAreaChange;
        private IntPtr observedAreaInstanceAddress;
        private MapContent mapContent = new();
        private string observedAreaHash = string.Empty;

        private string currentAreaName = string.Empty;
        private const string ForcedBlankTile = "Metadata/Terrain/forced_blank.tdtx:0-y:0";
        private List<Vector2>? squareBossArena;
        private bool UsesSquareBossArena => this.currentAreaName is "MapOverlook" or "MapTrail";
        private EntityPois entityPois = new(null);
        private bool importantTgtsEdited;
        private string tmpTileName = string.Empty;
        private string tmpDisplayName = string.Empty;
        private int tmpTgtSelectionCounter = 0;
        private string tmpTileFilter = string.Empty;
        private bool addTileForAllAreas = false;

        private double miniMapDiagonalLength = 0x00;

        private double largeMapDiagonalLength = 0x00;

        private IntPtr walkableMapTexture = IntPtr.Zero;
        private Vector2 walkableMapDimension = Vector2.Zero;
        private long nextMapTextureAttemptTime;
        private readonly Dictionary<string, Vector2> textHalfSizeCache = new(StringComparer.Ordinal);
        private readonly Dictionary<int, Vector2> poiIndexHalfSizeCache = new();

        // Pathfinding: cache computed paths and throttle recomputation
        private long nextPoiRecomputeTime = 0;
        private long nextPoiFullRecomputeTime = 0;
        private Dictionary<string, List<Vector2>?> poiPathCache = new();
        private Task? pendingPathTask = null;
        private readonly List<(string cacheKey, Vector2 gridPos)> poiSnapshot = new();

        // Entity pathfinding: cache and throttle for entity-icon-based paths
        private long nextEntityRecomputeTime = 0;
        private long nextEntityFullRecomputeTime = 0;
        private Dictionary<uint, List<Vector2>?> entityPathCache = new();
        private Task? pendingEntityPathTask = null;
        private readonly List<(uint entityId, string cacheKey, Vector2 gridPos, Vector4 color)> entityPathSnapshot = new();
        private readonly List<(string cacheKey, Vector2 gridPos, Vector4 color)> tileIconPathSnapshot = new();
        private Dictionary<string, List<Vector2>?> tileIconPathCache = new();

        // Static map objects (Abyss, strongboxes, supplies) remembered per map
        // instance. Fed by the awake-entity pass and a throttled scan of the game's larger-range
        // SleepingEntities map, so they appear well beyond the network bubble and persist once seen.
        private const int TrackedScanIntervalMs = 1000;
        private static bool IsSupplyDoodad(string path) =>
            path is "Metadata/MiscellaneousObjects/Doodad" or "Metadata/MiscellaneousObjects/Conquerors/Doodad_Conquerors";

        private const string SupplyModelPrefix = "Metadata/Terrain/Doodads/Leagues/Conquerors/Supplies/";
        private long nextSupplyScanTime;
        private long nextAbyssScanTime;
        private AbyssScatter abyssScatter = new();
        private readonly record struct TrackedNode(Vector2 GridPos, float Height, string Category, string IconKey)
        {
            public bool IsOpened { get; init; }
            public bool IsClosed { get; init; }
            public bool IsEstimate { get; init; }
        }

        private readonly Dictionary<string, ConcurrentDictionary<string, TrackedNode>> trackedNodesByArea = new();
        private ConcurrentDictionary<string, TrackedNode> trackedNodes = new();
        private long nextTrackedScanTime;
        private Task? pendingTrackedScanTask;

        // Sleeping markers only survive until the next scan, unlike cached static markers.
        private readonly record struct SleepingMarker(EntityNodeKey Key, Vector2 GridPos, float Height, string IconKey, string? Rewards = null);
        private volatile SleepingMarker[] sleepingMarkers = [];

        private string SettingPathname => Path.Join(this.DllDirectory, "config", "settings.txt");

        private string ImportantTgtPathName => Path.Join(this.DllDirectory, "important_tgt_files.txt");

        private string BossArenaTgtPathName => Path.Join(this.DllDirectory, "boss_arena_tgt_files.txt");

        private string StairsTgtPathName => Path.Join(this.DllDirectory, "stairs_tgt_files.txt");

        // Include the individual menu gates so a controller report can distinguish
        // a missing viewport from an unrelated HUD element suppressing Radar.
        private string MapDiagnostics()
        {
            var ui = Core.States.InGameStateObject.GameUi;
            static object Viewport(GameHelper.RemoteObjects.UiElement.MapUiElement map) =>
                new { Found = map.Address != IntPtr.Zero, map.IsVisible, map.Zoom, Width = map.Size.X, Height = map.Size.Y };

            return JsonConvert.SerializeObject(new
            {
                State = Core.States.GameCurrentState.ToString(),
                Core.GHSettings.EnableControllerMode,
                Large = Viewport(ui.LargeMap),
                Mini = Viewport(ui.MiniMap),
                ui.IsAnyLargePanelOpen,
                Left = ui.LeftPanel.IsVisible,
                Right = ui.RightPanel.IsVisible,
                World = ui.WorldMapPanel.IsVisible,
                AtlasSkills = ui.AtlasSkillsPanel.IsVisible,
                Temple = ui.TempleConsole.IsVisible,
                Exchange = ui.CurrencyExchangePanel.IsVisible,
                Gems = ui.GemcuttingPanel.IsVisible,
                SupportGems = ui.SupportGemcuttingPanel.IsVisible,
                Trial = ui.SekhemasTrialMapPanel.IsVisible,
                ui.IsPassiveSkillTreeOpen,
                this.Settings.DrawWhenNotPaused,
                this.Settings.DrawWhenForeground,
                this.Settings.DrawWhenNotInHideoutOrTown,
                this.Settings.DrawWalkableMap,
            }, Formatting.Indented);
        }

        /// <inheritdoc/>
        public override void DrawSettings()
        {
            ImGui.TextWrapped(this.PluginText.T("settings.intro", "If your mini/large map icon are not working/visible. Open this " +
                "setting window, click anywhere on it and then hide this setting window. It will fix the issue."));
            if (ImGui.Button(this.PluginText.Label("settings.copy_map_diagnostics", "Copy map diagnostics", "RadarCopyMapDiagnostics")))
            {
                ImGui.SetClipboardText(this.MapDiagnostics());
            }

            ImGui.DragFloat(this.PluginText.Label("settings.large_map_fix", "Large Map Fix", "RadarLargeMapFix"), ref this.Settings.LargeMapScaleMultiplier, 0.001f, 0.1f, 2.0f);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.large_map_fix.tooltip", "This slider is for fixing large map (icons) offset. " +
                "You have to use it if you feel that LargeMap Icons " +
                "are moving while your player is moving. You only have " +
                "to find a value that works for you per game window resolution. " +
                "Basically, you don't have to change it unless you change your " +
                "game window resolution. Also, please contribute back, let me know " +
                "what resolution you use and what value works best for you. " +
                "This slider has no impact on mini-map icons. For windowed-full-screen " +
                "default value should be good enough. If you want to add precise value " +
                "(e.g. 0.137345) press CTRL + LMB"));
            ImGui.DragFloat(this.PluginText.Label("settings.large_map_x_offset", "Large Map X Offset", "RadarLargeMapXOffset"), ref this.Settings.LargeMapXOffset, 0.1f);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.large_map_x_offset.tooltip", "Adjusts only the large map overlay horizontally. Negative moves it left, positive moves it right."));
            ImGui.DragFloat(this.PluginText.Label("settings.large_map_y_offset", "Large Map Y Offset", "RadarLargeMapYOffset"), ref this.Settings.LargeMapYOffset, 0.1f);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.large_map_y_offset.tooltip", "Adjusts only the large map overlay vertically. Negative moves it up, positive moves it down."));
            ImGui.DragFloat(this.PluginText.Label("settings.mini_map_x_offset", "Mini Map X Offset", "RadarMiniMapXOffset"), ref this.Settings.MiniMapXOffset, 0.1f);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.mini_map_x_offset.tooltip", "Adjusts only the mini-map overlay horizontally. Negative moves it left, positive moves it right."));
            ImGui.DragFloat(this.PluginText.Label("settings.mini_map_zoom", "Mini Map Zoom", "RadarMiniMapZoom"), ref this.Settings.MiniMapZoomMultiplier, 0.001f, 0.01f, 3f, "%.3f");
            ImGuiHelper.ToolTip(this.PluginText.T("settings.mini_map_zoom.tooltip", "Controls how far mini-map icons sit from your character (the mini-map's effective zoom)."));

            ImGui.Checkbox(this.PluginText.Label("settings.auto_detect_coop", "Auto-Detect Local Co-op Mode", "RadarAutoDetectCoop"), ref this.Settings.AutoDetectCoopMode);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.auto_detect_coop.tooltip", "Automatically detects when you are playing local co-op in controller mode and adjusts map centering."));
            if (!this.Settings.AutoDetectCoopMode)
            {
                ImGui.Checkbox(this.PluginText.Label("settings.enable_coop_centering", "Enable Local Co-op Map Hack Centering", "RadarEnableCoopCentering"), ref this.Settings.EnableCoopMode);
                ImGuiHelper.ToolTip(this.PluginText.T("settings.enable_coop_centering.tooltip", "Centers the map/maphack on the midpoint of P1 and P2 when playing co-op."));
            }

            ImGui.Checkbox(this.PluginText.Label("settings.hide_hideout_town", "Hide Radar when in Hideout/Town", "RadarHideHideoutTown"), ref this.Settings.DrawWhenNotInHideoutOrTown);
            ImGui.Checkbox(this.PluginText.Label("settings.hide_background", "Hide Radar when game is in the background", "RadarHideBackground"), ref this.Settings.DrawWhenForeground);
            ImGui.Checkbox(this.PluginText.Label("settings.hide_paused", "Hide Radar when game is paused", "RadarHidePaused"), ref this.Settings.DrawWhenNotPaused);
            if (ImGui.Checkbox(this.PluginText.Label("settings.modify_culling_window", "Modify Large Map Culling Window", "RadarModifyCullingWindow"), ref this.Settings.ModifyCullWindow))
            {
                if (this.Settings.ModifyCullWindow)
                {
                    this.Settings.MakeCullWindowFullScreen = false;
                }
            }

            ImGui.TreePush("radar_culling_window");
            if (ImGui.Checkbox(this.PluginText.Label("settings.culling_fullscreen", "Make Culling Window Cover Whole Game", "RadarCullingFullscreen"), ref this.Settings.MakeCullWindowFullScreen))
            {
                this.Settings.ModifyCullWindow = !this.Settings.MakeCullWindowFullScreen;
                this.Settings.CullWindowPos = Vector2.Zero;
                this.Settings.CullWindowSize.X = Core.Process.WindowArea.Width;
                this.Settings.CullWindowSize.Y = Core.Process.WindowArea.Height;
            }

            if (ImGui.TreeNode(this.PluginText.Title("section.culling_advanced", "Culling window advance options", "RadarCullingAdvanced")))
            {
                ImGui.Checkbox(this.PluginText.Label("settings.draw_maphack_in_culling", "Draw maphack in culling window", "RadarDrawMaphackInCulling"), ref this.Settings.DrawMapInCull);
                ImGui.Checkbox(this.PluginText.Label("settings.draw_pois_in_culling", "Draw POIs in culling window", "RadarDrawPoisInCulling"), ref this.Settings.DrawPOIInCull);
                ImGui.TreePop();
            }

            ImGui.TreePop();
            ImGui.Separator();
            ImGui.NewLine();
            if (ImGui.Checkbox(this.PluginText.Label("settings.draw_area_map", "Draw Area/Zone Map (maphack)", "RadarDrawAreaMap"), ref this.Settings.DrawWalkableMap) &&
                !this.Settings.DrawWalkableMap)
            {
                this.RemoveMapTexture();
            }

            if (ImGui.ColorEdit4(this.PluginText.Label("settings.drawn_map_color", "Drawn Map Color", "RadarDrawnMapColor"), ref this.Settings.WalkableMapColor) &&
                this.walkableMapTexture != IntPtr.Zero)
            {
                this.RemoveMapTexture();
            }

            ImGui.Separator();
            ImGui.NewLine();
            ImGui.Checkbox(this.PluginText.Label("settings.show_terrain_poi", "Show terrain points of interest (A.K.A Terrain POI)", "RadarShowTerrainPoi"), ref this.Settings.ShowImportantPOI);
            ImGui.ColorEdit4(this.PluginText.Label("settings.terrain_poi_color", "Terrain POI text color", "RadarTerrainPoiColor"), ref this.Settings.POIColor);
            ImGui.Checkbox(this.PluginText.Label("settings.poi_background", "Add black background to Terrain POI text", "RadarPoiBackground"), ref this.Settings.EnablePOIBackground);
            ImGui.Checkbox(this.PluginText.Label("settings.show_straight_line", "Show Straight-Line Arrow to POIs", "RadarShowStraightLine"), ref this.Settings.ShowStraightLine);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.show_straight_line.tooltip", "Draws a straight line+arrow to each POI. Green = clear, Red = blocked."));
            ImGui.Checkbox(this.PluginText.Label("settings.show_smooth_path", "Show A* Smooth Path to POIs", "RadarShowSmoothPath"), ref this.Settings.ShowSmoothPath);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.show_smooth_path.tooltip", "Computes and draws the actual shortest walkable path (cyan)."));
            ImGui.DragFloat(this.PluginText.Label("settings.poi_path_thickness", "POI Path Thickness", "RadarPoiPathThickness"), ref this.Settings.DirectionLineThickness, 0.1f, 0.1f, 10.0f, "%.1f");
            ImGui.DragInt(this.PluginText.Label("settings.path_recompute_segments", "Path Recompute Segments", "RadarPathRecomputeSegments"), ref this.Settings.PathRecomputeSegments, 0.1f, 0, 20);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.path_recompute_segments.tooltip", "0 = full recompute every cycle. Set to 3-5 to only recompute the first few segments of a cached path, reusing the tail. Higher values = faster but paths may be slightly stale when the player moves."));
            ImGui.DragInt(this.PluginText.Label("settings.path_recompute_interval", "Path Recompute Interval (ms)", "RadarPathRecomputeInterval"), ref this.Settings.PathRecomputeIntervalMs, 1f, 5, 1000);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.path_recompute_interval.tooltip", "How often paths are recomputed. Lower = more responsive, higher = less CPU usage."));
            ImGui.DragInt(this.PluginText.Label("settings.full_recompute_interval", "Full Recompute Interval (ms)", "RadarFullRecomputeInterval"), ref this.Settings.PathFullRecomputeIntervalMs, 100f, 1000, 10000);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.full_recompute_interval.tooltip", "How often a full path recompute is forced, ignoring the segment-skip optimization. Ensures paths never get stuck stale."));
            this.isAddNewPOIHeaderOpened = ImGui.CollapsingHeader(this.PluginText.Title("section.add_modify_terrain_poi", "Add or Modify Terrain POI", "RadarAddModifyTerrainPoi"));
            if (this.isAddNewPOIHeaderOpened)
            {
                this.AddNewPOIWidget();
                this.ShowPOIWidget();
            }

            ImGui.Separator();
            ImGui.NewLine();
            ImGui.Checkbox(this.PluginText.Label("settings.map_content", "Show map content", "RadarMapContent"), ref this.Settings.ShowMapContent);
            if (this.Settings.ShowMapContent)
            {
                ImGui.DragFloat2(this.PluginText.Label("settings.content_offset", "Map content offset", "RadarContentOffset"), ref this.Settings.MapContentOffset, 1f);
                ImGui.SliderFloat(this.PluginText.Label("settings.content_size", "Map content icon size", "RadarContentSize"), ref this.Settings.MapContentSize, 20, 72);
            }

            ImGui.Checkbox(this.PluginText.Label("settings.hide_network_bubble", "Hide Entities outside the network bubble", "RadarHideNetworkBubble"), ref this.Settings.HideOutsideNetworkBubble);
            ImGui.Checkbox(this.PluginText.Label("settings.show_player_names", "Show Player Names", "RadarShowPlayerNames"), ref this.Settings.ShowPlayersNames);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.show_player_names.tooltip", "This button will not work while Player is in the Scourge."));
            ImGui.Checkbox(this.PluginText.Label("settings.path_window", "Show POI paths window", "RadarPathWindow"), ref this.Settings.ShowPathWindow);
            ImGui.Checkbox(this.PluginText.Label("settings.show_icon_paths", "Show Paths to Icons", "RadarShowIconPaths"), ref this.Settings.ShowEntityPaths);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.show_icon_paths.tooltip", "Global on/off for entity-icon pathing. Does not affect individual icon path settings."));
            ImGui.DragFloat(this.PluginText.Label("settings.icon_path_thickness", "Icon Path Thickness", "RadarIconPathThickness"), ref this.Settings.IconPathThickness, 0.1f, 0.1f, 10.0f, "%.1f");
            ImGui.Checkbox(this.PluginText.Label("settings.hide_reached_paths", "Hide reached paths for current map", "RadarHideReachedPaths"), ref this.Settings.HideReachedPaths);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.hide_reached_paths.tooltip", "When you get close to a path target (entity, terrain POI or tile), its path stops being drawn for the rest of the current map. Resets automatically on area change."));
            ImGui.Checkbox(this.PluginText.Label("settings.hide_runestone_socket", "Hide Runestone socket count when near", "RadarHideRunestoneSocket"), ref this.Settings.HideRunestoneSocketsWhenNear);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.hide_runestone_socket.tooltip", "When you get close to a Runestone Encounter, its socket-count label disappears for the rest of the map. Uses the Reached Distance below. Independent of 'Hide reached paths'."));
            ImGui.DragFloat(this.PluginText.Label("settings.runestone_socket_x_offset", "Runestone Socket X Offset", "RadarRunestoneSocketXOffset"), ref this.Settings.RunestoneSocketOffsetX, 0.5f);
            ImGui.DragFloat(this.PluginText.Label("settings.runestone_socket_y_offset", "Runestone Socket Y Offset", "RadarRunestoneSocketYOffset"), ref this.Settings.RunestoneSocketOffsetY, 0.5f);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.runestone_socket_offset.tooltip", "Screen-pixel offset for the Runestone socket-count number."));
            ImGui.DragFloat(this.PluginText.Label("settings.reached_distance", "Reached Distance", "RadarReachedDistance"), ref this.Settings.ReachedPathDistance, 1f, 1f, 500f, "%.0f");
            ImGuiHelper.ToolTip(this.PluginText.T("settings.reached_distance.tooltip", "Grid distance at which a path target, Abyss node, or runestone counts as reached."));

            if (ImGui.Button(this.PluginText.Label("button.reset_reached_paths", "Reset Reached Paths", "RadarResetReachedPaths")))
            {
                this.areaPaths.Reached.Clear();
                this.areaPaths.Overrides.Clear();
                this.SavePathHistory();
                this.RequestPathRefresh();
            }

            ImGuiHelper.ToolTip(this.PluginText.T("button.reset_reached_paths.tooltip", "Show all paths, Abyss nodes, and runestone socket counts for the current map again."));
            if (ImGui.CollapsingHeader(this.PluginText.Title("section.icons_setting", "Icons Setting", "RadarIconsSetting")))
            {
                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.base_game", "BaseGame Icons"),
                    this.Settings.BaseIcons,
                    this.PluginText.T("icons.base_game.help", "Blockages icon can be set from Delve Icons category i.e. 'Blockage OR DelveWall'"),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.azmeri_spirits", "Azmeri Spirits"),
                    this.Settings.AzmeriSpiritIcons,
                    string.Empty,
                    this.PluginText);

                this.Settings.DrawPOIMonsterSettingToImGui(this.DllDirectory, this.PluginText);
                this.Settings.OtherImportantObjectsSettingToImGui(this.DllDirectory, this.PluginText);
                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.breach", "Breach Icons"),
                    this.Settings.BreachIcons,
                    this.PluginText.T("icons.breach.help", "Breach bosses are same as BaseGame Icons -> Unique Monsters."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.delirium", "Delirium Icons"),
                    this.Settings.DeliriumIcons,
                    string.Empty,
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.expedition", "Expedition Icons"),
                    this.Settings.ExpeditionIcons,
                    string.Empty,
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.temple", "Temple Icons"),
                    this.Settings.TempleIcons,
                    this.PluginText.T("icons.temple.help", "Icons for Incursion Waygate devices (Vaal Ruins)."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.expedition_marker", "Expedition Marker Icons"),
                    this.Settings.ExpeditionMarkerIcons,
                    this.PluginText.T("icons.expedition_marker.help", "Icons for expedition markers, keyed by MinimapIcon name. Set size to 0 to disable."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.expedition_model_marker", "Expedition Model Marker Icons"),
                    this.Settings.ExpeditionModelIcons,
                    this.PluginText.T("icons.expedition_model_marker.help", "Icons for expedition markers detected by their .ao model (works before detonation). " +
                    "Set size to 0 to disable."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.expedition_remnant", "Expedition Remnant Icons"),
                    this.Settings.ExpeditionRemnantIcons,
                    this.PluginText.T("icons.expedition_remnant.help", "Icons for expedition remnants with specific mods. Set size to 0 to disable."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.runestone", "Runestone Icons"),
                    this.Settings.RunestoneIcons,
                    this.PluginText.T("icons.runestone.help", "Icons for runestone encounters."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.essence", "Essence Icons"),
                    this.Settings.EssenceIcons,
                    this.PluginText.T("icons.essence.help", "Show crystals and paths until the encounter is activated."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.ritual", "Ritual Icons"),
                    this.Settings.RitualIcons,
                    this.PluginText.T("icons.ritual.help", "Icon for Ritual rune objects."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.abyss", "Abyss Icons"),
                    this.Settings.AbyssIcons,
                    this.PluginText.T("icons.abyss.help", "Dim pit icons are estimates. Radar hides closed pits and shows a path only to the nearest remaining pit."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.strongboxes", "Strongboxes"),
                    this.Settings.StrongboxIcons,
                    this.PluginText.T("icons.strongboxes.help", "Icons for specific Strongbox chests, matched by entity path."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.supplies", "Supplies"),
                    this.Settings.SuppliesIcons,
                    this.PluginText.T("icons.supplies.help", "Show supplies chests and their paths until opened."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.sekhemas", "Sekhemas"),
                    this.Settings.SekhemasIcons,
                    this.PluginText.T("icons.sekhemas.help", "Icons for Sanctum (Trial of the Sekhemas) objects."),
                    this.PluginText);

                this.Settings.DrawIconsSettingToImGui(
                    this.PluginText.T("icons.boss", "Boss Icons"),
                    this.Settings.BossIcons,
                    this.PluginText.T("icons.boss.help", "Icons for map boss arenas."),
                    this.PluginText);
            }
        }

        /// <inheritdoc/>
        public override void DrawUI()
        {
            this.UpdatePathHistory();
            var largeMap = Core.States.InGameStateObject.GameUi.LargeMap;
            var miniMap = Core.States.InGameStateObject.GameUi.MiniMap;
            var areaDetails = Core.States.InGameStateObject.CurrentWorldInstance.AreaDetails;
            if (this.Settings.ModifyCullWindow)
            {
                ImGui.SetNextWindowPos(largeMap.Center, ImGuiCond.Appearing);
                ImGui.SetNextWindowSize(new Vector2(400f), ImGuiCond.Appearing);
                ImGui.Begin(this.PluginText.Title("window.large_map_culling", "Large Map Culling Window", "RadarLargeMapCullingWindow"));
                ImGui.TextWrapped(this.PluginText.T("window.large_map_culling.help", "This is a culling window for the large map icons. " +
                                  "Any large map icons outside of this window will be hidden automatically. " +
                                  "Feel free to change the position/size of this window. " +
                                  "Once you are happy with the dimensions, double click this window. " +
                                  "You can bring this window back from the settings menu."));
                this.Settings.CullWindowPos = ImGui.GetWindowPos();
                this.Settings.CullWindowSize = ImGui.GetWindowSize();
                if (ImGui.IsWindowHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                {
                    this.Settings.ModifyCullWindow = false;
                }

                ImGui.End();
            }
            
            if (this.Settings.DrawWhenNotPaused && Core.States.GameCurrentState != GameStateTypes.InGameState)
            {
                return;
            }

            if (Core.States.GameCurrentState is not (GameStateTypes.InGameState or GameStateTypes.EscapeState))
            {
                return;
            }

            this.RefreshAreaIfIdentityChanged();

            var currentAreaInstance = Core.States.InGameStateObject.CurrentAreaInstance;
            if (!currentAreaInstance.Player.TryGetComponent<Render>(out var playerRender))
            {
                return;
            }

            // Check the spawn position even if the UI or map is still hidden during entry.
            var playerGrid = playerRender.GridPosition;
            var trackingPos = new Vector2(playerGrid.X, playerGrid.Y);
            this.ResolveAlcoveEntrances(currentAreaInstance.TgtTilesLocations);
            this.CollectPoiPaths(currentAreaInstance.TgtTilesLocations, trackingPos);

            if (this.Settings.DrawWhenForeground && !Core.Process.Foreground)
            {
                return;
            }

            if (this.Settings.DrawWhenNotInHideoutOrTown &&
                (areaDetails.IsHideout || areaDetails.IsTown))
            {
                return;
            }

            if (Core.States.InGameStateObject.GameUi.IsAnyLargePanelOpen)
            {
                return;
            }

            if (this.Settings.MakeCullWindowFullScreen)
            {
                this.Settings.CullWindowPos = Vector2.Zero;
                this.Settings.CullWindowSize.X = Core.Process.WindowArea.Size.Width;
                this.Settings.CullWindowSize.Y = Core.Process.WindowArea.Size.Height;
            }

            var trackingHeight = playerRender.TerrainHeight;

            var content = this.Settings.ShowMapContent && !areaDetails.IsHideout && !areaDetails.IsTown
                ? this.mapContent : null;
            this.mapContent.Breaches.Clear();
            this.mapContent.Essences.Clear();
            // The Breach path also needs the preload signal when the summary is hidden.
            this.mapContent.ReadArea(currentAreaInstance, RunestoneTgtPrefix, areaDetails.Id);

            // Remember static entities before path collection, even when neither map is visible.
            var findPois = this.Settings.ShowImportantPOI && this.entityPois.HasMissing;
            var suppliesEnabled = this.Settings.SuppliesIcons.TryGetValue(RadarSettings.SuppliesChestKey, out var suppliesIcon) && suppliesIcon.Draw;
            Entity? playerOther = null;
            foreach (var entry in currentAreaInstance.AwakeEntities)
            {
                var entity = entry.Value;
                if (findPois)
                {
                    this.entityPois.Observe(entity, currentAreaInstance.GridHeightData);
                }

                if (entity.IsValid && (content != null || MapContent.IsBreachTarget(entity.Path) || entity.Path == MapContent.EssencePath))
                {
                    this.mapContent.Observe(entity);
                }

                if (entity.EntitySubtype == EntitySubtypes.PlayerOther)
                {
                    playerOther ??= entity;
                }
                else if (entity.IsValid && entity.Path.Contains("AbyssFinalNodeBase", StringComparison.Ordinal) &&
                         entity.TryGetComponent<Render>(out var pitRender))
                {
                    ObservePit(this.trackedNodes, entity, pitRender);
                }
                else if (entity.EntitySubtype == EntitySubtypes.SuppliesChest &&
                         entity.TryGetComponent<Render>(out var suppliesRender))
                {
                    ObserveSupplyChest(this.trackedNodes, entity, suppliesRender);
                }
            }

            if (this.IsLocalCoopActive(playerRender, playerOther != null))
            {
                if (playerOther != null && playerOther.TryGetComponent<Render>(out var pOtherRender))
                {
                    trackingPos = (trackingPos + new Vector2(pOtherRender.GridPosition.X, pOtherRender.GridPosition.Y)) / 2f;
                    trackingHeight = (trackingHeight + pOtherRender.TerrainHeight) / 2f;
                }
            }

            foreach (var marker in this.sleepingMarkers)
            {
                if (marker.IconKey == "Essence")
                {
                    if (!this.Settings.HideOutsideNetworkBubble &&
                        (!currentAreaInstance.AwakeEntities.TryGetValue(marker.Key, out var awake) || !awake.IsValid))
                    {
                        this.mapContent.ObserveEssence(marker.Key.id, marker.GridPos, marker.Height, marker.Rewards);
                    }
                }
                else if (MapContent.IsBreachTarget(marker.IconKey))
                {
                    if (!this.Settings.HideOutsideNetworkBubble)
                    {
                        this.mapContent.ObserveBreach(marker.GridPos, marker.Height, marker.IconKey == MapContent.BreachStabiliserPath);
                    }
                }
                else
                {
                    content?.ObserveSpirit(marker.IconKey, marker.Key.id);
                }
            }

            if (this.mapContent.BreachPreview is { } preview)
            {
                var heights = currentAreaInstance.GridHeightData;
                var height = (uint)preview.Y < heights.Length && (uint)preview.X < heights[(int)preview.Y].Length
                    ? heights[(int)preview.Y][(int)preview.X] : 0f;
                this.mapContent.Breaches[preview] = height;
            }

            this.CollectEntityPaths();
            this.RebuildEntityPaths();
            this.RebuildTrackedNodes(suppliesEnabled);
            if (content != null && !Core.States.InGameStateObject.GameUi.WorldMapPanel.IsVisible)
            {
                content.Draw(this.Settings, this.PluginText);
            }

            var drawLargeMap = largeMap.IsVisible && !Core.States.InGameStateObject.GameUi.WorldMapPanel.IsVisible;
            if (drawLargeMap || miniMap.IsVisible)
            {
                this.EnsureMapTexture();
            }

            if (drawLargeMap)
            {
                this.UpdateLargeMapDetails();

                var largeMapRealCenter = largeMap.Center + largeMap.Shift + largeMap.DefaultShift;
                // Calibrated biases baked in so LargeMapXOffset/LargeMapYOffset default to 0.
                const float LargeMapXBias = 0.6f;
                const float LargeMapYBias = 0.3f;
                largeMapRealCenter.X += LargeMapXBias + this.Settings.LargeMapXOffset;
                largeMapRealCenter.Y += LargeMapYBias + this.Settings.LargeMapYOffset;
                // Scale factor calibrated so LargeMapScaleMultiplier = 1.0 produces correct placement.
                const float LargeMapScaleBaseline = 0.187812f;
                var largeMapModifiedZoom = this.Settings.LargeMapScaleMultiplier * largeMap.Zoom * LargeMapScaleBaseline;
                Helper.DiagonalLength = this.largeMapDiagonalLength;
                Helper.Scale = largeMapModifiedZoom;
                ImGui.SetNextWindowPos(this.Settings.CullWindowPos);
                ImGui.SetNextWindowSize(this.Settings.CullWindowSize);
                ImGui.SetNextWindowBgAlpha(0f);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
                ImGui.Begin(this.PluginText.Title("window.large_map_culling", "Large Map Culling Window", "RadarLargeMapCullingWindow"), ImGuiHelper.TransparentWindowFlags);
                ImGui.PopStyleVar();
                this.DrawLargeMap(largeMapRealCenter, trackingPos, trackingHeight);
                this.DrawTgtFiles(largeMapRealCenter, trackingPos, trackingHeight);
                this.DrawDirectionLines(largeMapRealCenter, trackingPos, trackingHeight);
                this.DrawTgtIcons(largeMapRealCenter, trackingPos, trackingHeight, largeMapModifiedZoom * 5f);
                this.DrawMapIcons(largeMapRealCenter, trackingPos, trackingHeight, largeMapModifiedZoom * 5f);
                this.DrawEntityPaths(largeMapRealCenter, trackingPos, trackingHeight);
                ImGui.End();
            }

            if (miniMap.IsVisible)
            {
                this.UpdateMiniMapDetails();

                Helper.DiagonalLength = this.miniMapDiagonalLength;
                // Calibrated baseline baked in so MiniMapZoomMultiplier = 1.0 produces correct placement.
                const float MiniMapZoomBaseline = 0.748f;
                Helper.Scale = miniMap.Zoom * this.Settings.MiniMapZoomMultiplier * MiniMapZoomBaseline;
                var miniMapCenter = miniMap.Position +
                    (miniMap.Size / 2) +
                    miniMap.DefaultShift +
                    miniMap.Shift;
                // Calibrated X bias baked in so MiniMapXOffset defaults to 0.
                const float MiniMapXBias = -5f;
                miniMapCenter.X += MiniMapXBias + this.Settings.MiniMapXOffset;
                ImGui.SetNextWindowPos(miniMap.Position);
                ImGui.SetNextWindowSize(miniMap.Size);
                ImGui.SetNextWindowBgAlpha(0f);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
                ImGui.Begin("###minimapRadar", ImGuiHelper.TransparentWindowFlags);
                ImGui.PopStyleVar();
                this.DrawLargeMap(miniMapCenter, trackingPos, trackingHeight, true);
                this.DrawTgtFiles(miniMapCenter, trackingPos, trackingHeight, true);
                this.DrawDirectionLines(miniMapCenter, trackingPos, trackingHeight, true);
                this.DrawTgtIcons(miniMapCenter, trackingPos, trackingHeight, miniMap.Zoom);
                this.DrawMapIcons(miniMapCenter, trackingPos, trackingHeight, miniMap.Zoom);
                this.DrawEntityPaths(miniMapCenter, trackingPos, trackingHeight, true);
                ImGui.End();
            }

            if (this.Settings.ShowPathWindow && (drawLargeMap || miniMap.IsVisible))
            {
                this.DrawPathWindow();
            }
        }

        /// <inheritdoc/>
        public override void OnDisable()
        {
            this.onMove?.Cancel();
            this.onForegroundChange?.Cancel();
            this.onGameClose?.Cancel();
            this.onAreaChange?.Cancel();
            this.onMove = null;
            this.onForegroundChange = null;
            this.onGameClose = null;
            this.onAreaChange = null;
            this.CleanUpRadarPluginCaches();
        }

        /// <inheritdoc/>
        public override void OnEnable(bool isGameOpened)
        {
            if (!isGameOpened)
            {
                this.skipOneSettingChange = true;
            }

            if (File.Exists(this.SettingPathname))
            {
                var content = File.ReadAllText(this.SettingPathname);
                this.Settings = JsonConvert.DeserializeObject<RadarSettings>(content) ?? new RadarSettings();
            }

            this.importantTgtsEdited = false;
            if (File.Exists(this.ImportantTgtPathName))
            {
                var tgtfiles = File.ReadAllText(this.ImportantTgtPathName);
                this.Settings.ImportantTgts = JsonConvert.DeserializeObject
                    <Dictionary<string, Dictionary<string, string>>>(tgtfiles)
                    ?? new Dictionary<string, Dictionary<string, string>>();
            }

            if (File.Exists(this.BossArenaTgtPathName))
            {
                var bossfiles = File.ReadAllText(this.BossArenaTgtPathName);
                this.Settings.BossArenaTgts = JsonConvert.DeserializeObject
                    <Dictionary<string, string>>(bossfiles) ?? new Dictionary<string, string>();
            }

            if (File.Exists(this.StairsTgtPathName))
            {
                var stairsfiles = File.ReadAllText(this.StairsTgtPathName);
                this.Settings.StairsTgts = JsonConvert.DeserializeObject
                    <Dictionary<string, string>>(stairsfiles) ?? new Dictionary<string, string>();
            }

            this.Settings.AddDefaultIcons(this.DllDirectory);
            this.IndexPathIcons();
            this.LoadPathHistory();

            this.onMove = CoroutineHandler.Start(this.OnMove());
            this.onForegroundChange = CoroutineHandler.Start(this.OnForegroundChange());
            this.onGameClose = CoroutineHandler.Start(this.OnClose());
            this.onAreaChange = CoroutineHandler.Start(this.ClearCachesAndUpdateAreaInfo());
            if (isGameOpened)
            {
                this.SwitchReachedPathsToCurrentArea();
            }
        }

        /// <inheritdoc/>
        public override void SaveSettings()
        {
            this.SavePathHistory();
            Directory.CreateDirectory(Path.GetDirectoryName(this.SettingPathname) ?? string.Empty);
            var settingsData = JsonConvert.SerializeObject(this.Settings, Formatting.Indented);
            File.WriteAllText(this.SettingPathname, settingsData);

            // A build can update the POI file while Radar is running. Only write
            // it back when the user has edited the list in Radar.
            if (this.importantTgtsEdited)
            {
                var tgtfiles = JsonConvert.SerializeObject(
                    this.Settings.ImportantTgts, Formatting.Indented);
                File.WriteAllText(this.ImportantTgtPathName, tgtfiles);
                this.importantTgtsEdited = false;
            }

            if (this.Settings.StairsTgts.Count > 0)
            {
                var stairsfiles = JsonConvert.SerializeObject(
                    this.Settings.StairsTgts, Formatting.Indented);
                File.WriteAllText(this.StairsTgtPathName, stairsfiles);
            }
        }

        private void DrawLargeMap(
            Vector2 mapCenter,
            Vector2 trackingPos,
            float trackingHeight,
            bool forceWindowDrawList = false)
        {
            if (!this.Settings.DrawWalkableMap)
            {
                return;
            }

            if (this.walkableMapTexture == IntPtr.Zero)
            {
                return;
            }

            var rectf = new System.Drawing.RectangleF(
                -trackingPos.X,
                -trackingPos.Y,
                this.walkableMapDimension.X,
                this.walkableMapDimension.Y);

            var p1 = Helper.DeltaInWorldToMapDelta(
                new Vector2(rectf.Left, rectf.Top), -trackingHeight);
            var p2 = Helper.DeltaInWorldToMapDelta(
                new Vector2(rectf.Right, rectf.Top), -trackingHeight);
            var p3 = Helper.DeltaInWorldToMapDelta(
                new Vector2(rectf.Right, rectf.Bottom), -trackingHeight);
            var p4 = Helper.DeltaInWorldToMapDelta(
                new Vector2(rectf.Left, rectf.Bottom), -trackingHeight);
            p1 += mapCenter;
            p2 += mapCenter;
            p3 += mapCenter;
            p4 += mapCenter;

            if (forceWindowDrawList || this.Settings.DrawMapInCull)
            {
                ImGui.GetWindowDrawList().AddImageQuad(this.walkableMapTexture, p1, p2, p3, p4);
            }
            else
            {
                ImGui.GetBackgroundDrawList().AddImageQuad(this.walkableMapTexture, p1, p2, p3, p4);
            }
        }

        private void DrawTgtFiles(
            Vector2 mapCenter,
            Vector2 trackingPos,
            float trackingHeight,
            bool forceWindowDrawList = false)
        {
            var col = ImGuiHelper.Color(
                (uint)(this.Settings.POIColor.X * 255),
                (uint)(this.Settings.POIColor.Y * 255),
                (uint)(this.Settings.POIColor.Z * 255),
                (uint)(this.Settings.POIColor.W * 255));

            ImDrawListPtr fgDraw;
            if (forceWindowDrawList || this.Settings.DrawPOIInCull)
            {
                fgDraw = ImGui.GetWindowDrawList();
            }
            else
            {
                fgDraw = ImGui.GetBackgroundDrawList();
            }

            var currentAreaInstance = Core.States.InGameStateObject.CurrentAreaInstance;
            var pPos = trackingPos;
            var clipMin = ImGui.GetWindowPos();
            var clipMax = clipMin + ImGui.GetWindowSize();

            void drawString(string text, Vector2 location, Vector2 stringImGuiSize, bool drawBackground)
            {
                float height = 0;
                if (location.X < currentAreaInstance.GridHeightData[0].Length &&
                    location.Y < currentAreaInstance.GridHeightData.Length)
                {
                    height = currentAreaInstance.GridHeightData[(int)location.Y][(int)location.X];
                }

                var fpos = Helper.DeltaInWorldToMapDelta(
                    location - pPos, -trackingHeight + height);
                var textMin = mapCenter + fpos - stringImGuiSize;
                var textMax = mapCenter + fpos + stringImGuiSize;
                if (textMax.X < clipMin.X || textMin.X > clipMax.X || textMax.Y < clipMin.Y || textMin.Y > clipMax.Y)
                {
                    return;
                }

                if (drawBackground)
                {
                    fgDraw.AddRectFilled(
                        textMin,
                        textMax,
                        ImGuiHelper.Color(0, 0, 0, 200));
                }

                fgDraw.AddText(
                    ImGui.GetFont(),
                    ImGui.GetFontSize(),
                    textMin,
                    col,
                    text);
            }

            if (this.isAddNewPOIHeaderOpened)
            {
                var counter = 0;
                foreach (var tgtKV in currentAreaInstance.TgtTilesLocations)
                {
                    if (!(this.Settings.POIFrequencyFilter > 0 &&
                        tgtKV.Value.Count > this.Settings.POIFrequencyFilter))
                    {
                        if (!this.poiIndexHalfSizeCache.TryGetValue(counter, out var tgtKImGuiSize))
                        {
                            tgtKImGuiSize = ImGui.CalcTextSize(counter.ToString()) / 2;
                            this.poiIndexHalfSizeCache[counter] = tgtKImGuiSize;
                        }

                        for (var i = 0; i < tgtKV.Value.Count; i++)
                        {
                            drawString(counter.ToString(), tgtKV.Value[i], tgtKImGuiSize, false);
                        }
                    }

                    counter++;
                }
            }
            else if (this.Settings.ShowImportantPOI)
            {
                if (this.Settings.ImportantTgts.TryGetValue(this.currentAreaName, out var importantTgtsOfCurrentArea))
                {
                    foreach (var tile in importantTgtsOfCurrentArea)
                    {
                        if (currentAreaInstance.TgtTilesLocations.TryGetValue(tile.Key, out var locations) ||
                            this.entityPois.Locations.TryGetValue(tile.Key, out locations))
                        {
                            var strSize = this.GetTextHalfSize(tile.Value);
                            for (var i = 0; i < locations.Count; i++)
                            {
                                drawString(tile.Value, locations[i], strSize, this.Settings.EnablePOIBackground);
                            }
                        }
                    }
                }

                if (this.Settings.ImportantTgts.TryGetValue("common", out var importantTgtsOfAllAreas))
                {
                    foreach (var tile in importantTgtsOfAllAreas)
                    {
                        if (currentAreaInstance.TgtTilesLocations.TryGetValue(tile.Key, out var locations))
                        {
                            var strSize = this.GetTextHalfSize(tile.Value);
                            for (var i = 0; i < locations.Count; i++)
                            {
                                drawString(tile.Value, locations[i], strSize, this.Settings.EnablePOIBackground);
                            }
                        }
                    }
                }
            }
        }

        private void ResolveAlcoveEntrances(Dictionary<string, List<Vector2>> tiles)
        {
            const string key = AlcoveEntrance;
            if (this.currentAreaName != "G3_11" || this.entityPois.Locations.ContainsKey(key) ||
                !tiles.TryGetValue("Metadata/Terrain/forced_blank_allow_doodads.tdtx:0-y:0", out var blanks))
            {
                return;
            }

            // The interior_landmark overlay has a three-tile strip at the door.
            // Use one point per strip, in stable order for saved path toggles.
            var step = TileStructure.TileToGridConversion;
            var across = new Vector2(step, 0);
            var down = new Vector2(0, step);
            var centers = blanks.Where(p =>
                    (blanks.Contains(p - down) && blanks.Contains(p + down)) ||
                    (blanks.Contains(p - across) && blanks.Contains(p + across)))
                .OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
            this.entityPois.Locations.TryAdd(key, centers);
        }

        private void CollectPoiPaths(Dictionary<string, List<Vector2>> tiles, Vector2 playerPos)
        {
            this.pathRows.Clear();
            this.poiSnapshot.Clear();
            if (!this.Settings.ShowImportantPOI || (!this.Settings.ShowStraightLine && !this.Settings.ShowSmoothPath))
            {
                return;
            }

            void CollectFrom(Dictionary<string, string> tileDict, string prefix)
            {
                foreach (var tile in tileDict)
                {
                    var locations = tiles.GetValueOrDefault(tile.Key);
                    var terrain = locations != null;
                    if (locations != null || this.entityPois.Locations.TryGetValue(tile.Key, out locations))
                    {
                        for (var i = 0; i < locations.Count; i++)
                        {
                            var poiKey = $"{prefix}|{tile.Key}|{i}";
                            // Terrain locations are the minimum grid corner of a tile. Entity
                            // markers already have an exact position.
                            var target = locations[i];
                            var nearest = terrain
                                ? Vector2.Clamp(playerPos, target, target + new Vector2(TileStructure.TileToGridConversion))
                                : target;
                            this.MarkReachedIfClose(VisitKey(poiKey), playerPos, nearest);
                            this.poiSnapshot.Add((poiKey, target));
                            this.AddPathRow(poiKey, tile.Value, target, PathKind.Poi);
                        }
                    }
                }
            }

            if (this.Settings.ImportantTgts.TryGetValue(this.currentAreaName, out var importantTgtsOfCurrentArea))
            {
                CollectFrom(importantTgtsOfCurrentArea, "area");
            }

            if (this.Settings.ImportantTgts.TryGetValue("common", out var importantTgtsOfAllAreas))
            {
                CollectFrom(importantTgtsOfAllAreas, "common");
            }
        }

        private void DrawDirectionLines(
            Vector2 mapCenter,
            Vector2 trackingPos,
            float trackingHeight,
            bool forceWindowDrawList = false)
        {
            var showStraight = this.Settings.ShowStraightLine;
            var showSmooth = this.Settings.ShowSmoothPath;
            if ((!showStraight && !showSmooth) || !this.Settings.ShowImportantPOI)
            {
                return;
            }

            var currentAreaInstance = Core.States.InGameStateObject.CurrentAreaInstance;
            if (!currentAreaInstance.Player.TryGetComponent<Render>(out var playerRender))
            {
                return;
            }

            var walkableData = currentAreaInstance.GridWalkableData;
            var bytesPerRow = currentAreaInstance.TerrainMetadata.BytesPerRow;
            if (walkableData == null || walkableData.Length == 0 || bytesPerRow <= 0)
            {
                return;
            }

            var actualPlayerPos = new Vector2(playerRender.GridPosition.X, playerRender.GridPosition.Y);
            var pPos = actualPlayerPos;
            var gridHeightData = currentAreaInstance.GridHeightData;

            // Build door-override map: open doors force their cells to walkable
            var doorOverrides = LineWalker.BuildDoorOverrideMap(currentAreaInstance);

            ImDrawListPtr fgDraw;
            if (forceWindowDrawList || this.Settings.DrawPOIInCull)
            {
                fgDraw = ImGui.GetWindowDrawList();
            }
            else
            {
                fgDraw = ImGui.GetBackgroundDrawList();
            }

            var clearColor = ImGuiHelper.Color(0, 255, 0, 220);
            var blockedColor = ImGuiHelper.Color(255, 60, 60, 220);
            var thickness = this.Settings.DirectionLineThickness;
            const float ArrowSize = 9f;

            // Predefined palette of distinct colors for POI paths, cycled per POI
            var poiPalette = new[]
            {
                ImGuiHelper.Color(0, 220, 255, 220),   // cyan
                ImGuiHelper.Color(255, 200, 0, 220),    // gold
                ImGuiHelper.Color(255, 105, 180, 220),  // hot pink
                ImGuiHelper.Color(0, 255, 127, 220),    // spring green
                ImGuiHelper.Color(255, 99, 71, 220),    // tomato
                ImGuiHelper.Color(123, 104, 238, 220),  // medium slate blue
                ImGuiHelper.Color(255, 165, 0, 220),    // orange
                ImGuiHelper.Color(50, 205, 50, 220),    // lime green
            };
            var poiColorIndex = 0;

            if (this.poiSnapshot.Count == 0)
            {
                return;
            }

            // --- Throttled background pathfinding ---
            var now = Environment.TickCount64;
            var forceFull = now >= this.nextPoiFullRecomputeTime;
            var shouldRecompute = now >= this.nextPoiRecomputeTime;
            if (forceFull)
            {
                this.nextPoiFullRecomputeTime = now + this.Settings.PathFullRecomputeIntervalMs;
                shouldRecompute = true;
            }
            if (shouldRecompute)
            {
                this.nextPoiRecomputeTime = now + this.Settings.PathRecomputeIntervalMs;

                // Only launch if no previous task is still running
                if (this.pendingPathTask == null || this.pendingPathTask.IsCompleted)
                {
                    // Skip reached POIs â€” see the note in RebuildEntityPaths. Safe because the
                    // previous task has completed and this is a private list for the new task.
                    var snap = this.poiSnapshot.Where(p => !this.IsPathHidden(p.cacheKey)).ToList();
                    var wd = walkableData;
                    var bpr = bytesPerRow;
                    var pp = pPos;
                    var doors = doorOverrides;
                    var segs = forceFull ? 0 : this.Settings.PathRecomputeSegments;
                    var oldCache = this.poiPathCache;
                    this.pendingPathTask = Task.Run(() =>
                    {
                        var newCache = new Dictionary<string, List<Vector2>?>();
                        foreach (var (key, pos) in snap)
                        {
                            oldCache.TryGetValue(key, out var prev);
                            newCache[key] = ComputePath(wd, bpr, pp, pos, doors, prev, segs);
                        }

                        // Discard results if an area change replaced the cache during this task.
                        Interlocked.CompareExchange(ref this.poiPathCache, newCache, oldCache);
                    });
                }
            }

            // --- Draw each POI from cache ---
            foreach (var (cacheKey, gridPos) in this.poiSnapshot)
            {
                var paletteColor = poiPalette[poiColorIndex % poiPalette.Length];
                poiColorIndex++;

                // Reached POIs aren't recomputed (so the smooth path drops out of the cache),
                // but the straight-line arrow below is computed inline and isn't cache-gated,
                // so this explicit skip is still required to hide reached POIs.
                if (this.IsPathHidden(cacheKey))
                {
                    continue;
                }

                // Get terrain height at the POI location
                float poiHeight = 0;
                if (gridPos.X < gridHeightData[0].Length &&
                    gridPos.Y < gridHeightData.Length)
                {
                    poiHeight = gridHeightData[(int)gridPos.Y][(int)gridPos.X];
                }

                var poiFpos = Helper.DeltaInWorldToMapDelta(
                    gridPos - trackingPos, -trackingHeight + poiHeight);
                var poiScreen = mapCenter + poiFpos;
                var playerScreen = mapCenter + Helper.DeltaInWorldToMapDelta(
                    actualPlayerPos - trackingPos, -trackingHeight + playerRender.TerrainHeight);

                // --- Straight-line arrow ---
                if (showStraight)
                {
                    var lineResult = LineWalker.CheckLine(walkableData, bytesPerRow, pPos, gridPos, doorOverrides);
                    var color = lineResult.IsClear ? clearColor : blockedColor;

                    fgDraw.AddLine(playerScreen, poiScreen, color, thickness);

                    var dir = poiScreen - playerScreen;
                    var len = dir.Length();
                    if (len > 0.5f)
                    {
                        dir /= len;
                        var perp = new Vector2(-dir.Y, dir.X);
                        var tip = poiScreen;
                        var baseCenter = tip - (dir * ArrowSize);
                        var leftWing = baseCenter + (perp * (ArrowSize * 0.45f));
                        var rightWing = baseCenter - (perp * (ArrowSize * 0.45f));
                        fgDraw.AddTriangleFilled(leftWing, rightWing, tip, color);
                    }
                }

                // --- A* smooth path from cache ---
                if (showSmooth &&
                    this.poiPathCache.TryGetValue(cacheKey, out var cachedPath) &&
                    cachedPath != null && cachedPath.Count > 1)
                {
                    var prevScreen = playerScreen;
                    for (var pi = 1; pi < cachedPath.Count; pi++)
                    {
                        var pt = cachedPath[pi];
                        float ptHeight = 0;
                        var ix = (int)pt.X;
                        var iy = (int)pt.Y;
                        if (ix >= 0 && ix < gridHeightData[0].Length &&
                            iy >= 0 && iy < gridHeightData.Length)
                        {
                            ptHeight = gridHeightData[iy][ix];
                        }

                        var ptFpos = Helper.DeltaInWorldToMapDelta(pt - trackingPos, -trackingHeight + ptHeight);
                        var ptScreen = mapCenter + ptFpos;
                        fgDraw.AddLine(prevScreen, ptScreen, paletteColor, thickness + 1f);
                        prevScreen = ptScreen;
                    }
                }
            }
        }

        // Vaal City (85FABAF8) and Creek (804152FC) have an isolated 6x6 forced
        // blank square for the boss. Smaller patches use the same tile elsewhere.
        internal static Vector2? FindSquareBossArena(List<Vector2> blanks)
        {
            const int side = 6;
            var step = TileStructure.TileToGridConversion;
            var cells = blanks.ToHashSet();
            Vector2? center = null;
            foreach (var origin in cells)
            {
                if (cells.Contains(origin - Vector2.UnitX * step) || cells.Contains(origin - Vector2.UnitY * step))
                {
                    continue;
                }

                bool Has(int x, int y) => cells.Contains(origin + new Vector2(x, y) * step);
                var match = true;
                for (var i = 0; i < side && match; i++)
                {
                    // Require a complete square with no adjoining blank rows or extensions.
                    match = !Has(-1, i) && !Has(side, i) && !Has(i, -1) && !Has(i, side);
                    for (var j = 0; j < side && match; j++)
                    {
                        match = Has(i, j);
                    }
                }

                if (match)
                {
                    if (center.HasValue)
                    {
                        return null; // Ambiguous layout.
                    }

                    center = origin + new Vector2(side * step / 2f);
                }
            }

            return center;
        }

        private List<Vector2>? BossLocations(string tile, List<Vector2> locations) =>
            tile == ForcedBlankTile && this.UsesSquareBossArena
                ? this.squareBossArena
                : this.Settings.BossArenaTgts.ContainsKey(tile) ? locations : null;

        private void DrawTgtIcons(Vector2 mapCenter, Vector2 trackingPos, float trackingHeight, float iconSizeMultiplier)
        {
            var fgDraw = ImGui.GetWindowDrawList();
            var currentAreaInstance = Core.States.InGameStateObject.CurrentAreaInstance;

            foreach (var tgtKV in currentAreaInstance.TgtTilesLocations)
            {
                if (tgtKV.Key.StartsWith(TempleTgtPrefix) && tgtKV.Key.EndsWith(":1-y:1"))
                {
                    if (!this.Settings.TempleIcons.TryGetValue("Vaal Ruins", out var templeIcon))
                    {
                        continue;
                    }

                    this.DrawIconAtTgtLocations(fgDraw, mapCenter, trackingPos, trackingHeight, tgtKV.Value, templeIcon, iconSizeMultiplier, shiftUp: true);
                }
                else if (tgtKV.Key.StartsWith(RunestoneTgtPrefix) && tgtKV.Key.EndsWith(":1-y:1"))
                {
                    if (!this.Settings.RunestoneIcons.TryGetValue("Runestones", out var runestoneIcon))
                    {
                        continue;
                    }

                    this.DrawIconAtTgtLocations(fgDraw, mapCenter, trackingPos, trackingHeight, tgtKV.Value, runestoneIcon, iconSizeMultiplier, shiftUp: true);
                }
                else if (this.BossLocations(tgtKV.Key, tgtKV.Value) is { } bossLocations)
                {
                    if (!this.Settings.BossIcons.TryGetValue("Boss Arena", out var bossIcon))
                    {
                        continue;
                    }

                    this.DrawIconAtTgtLocations(fgDraw, mapCenter, trackingPos, trackingHeight, bossLocations, bossIcon, iconSizeMultiplier);
                }
                else if (this.Settings.StairsTgts.ContainsKey(tgtKV.Key))
                {
                    if (!this.Settings.BaseIcons.TryGetValue("Stairs", out var stairsIcon))
                    {
                        continue;
                    }

                    this.DrawIconAtTgtLocations(fgDraw, mapCenter, trackingPos, trackingHeight, tgtKV.Value, stairsIcon, iconSizeMultiplier);
                }
            }
        }

        private void DrawIconAtTgtLocations(
            ImDrawListPtr fgDraw,
            Vector2 mapCenter,
            Vector2 trackingPos,
            float trackingHeight,
            List<Vector2> locations,
            IconPicker icon,
            float iconSizeMultiplier,
            bool shiftUp = false)
        {
            if (!icon.Draw)
            {
                return;
            }

            var currentAreaInstance = Core.States.InGameStateObject.CurrentAreaInstance;
            for (var i = 0; i < locations.Count; i++)
            {
                var location = locations[i];
                float height = 0;
                if (location.X < currentAreaInstance.GridHeightData[0].Length &&
                    location.Y < currentAreaInstance.GridHeightData.Length)
                {
                    height = currentAreaInstance.GridHeightData[(int)location.Y][(int)location.X];
                }

                var fpos = Helper.DeltaInWorldToMapDelta(
                    location - trackingPos, -trackingHeight + height);
                var iconSizeMultiplierVector = new Vector2(iconSizeMultiplier);
                iconSizeMultiplierVector *= icon.IconScale;
                var offset = shiftUp ? new Vector2(0, iconSizeMultiplierVector.Y) : Vector2.Zero;
                fgDraw.AddImage(
                    icon.TexturePtr,
                    mapCenter + fpos - iconSizeMultiplierVector - offset,
                    mapCenter + fpos + iconSizeMultiplierVector - offset,
                    icon.UV0,
                    icon.UV1);
            }
        }

        private void DrawMapIcons(Vector2 mapCenter, Vector2 trackingPos, float trackingHeight, float iconSizeMultiplier)
        {
            var fgDraw = ImGui.GetWindowDrawList();
            var currentAreaInstance = Core.States.InGameStateObject.CurrentAreaInstance;

            var clipMin = ImGui.GetWindowPos();
            var clipMax = clipMin + ImGui.GetWindowSize();
            var clipPadding = iconSizeMultiplier * 4f;
            var pPos = trackingPos;
            var reachedCheckPos = currentAreaInstance.Player.TryGetComponent<Render>(out var localPlayerRender)
                ? new Vector2(localPlayerRender.GridPosition.X, localPlayerRender.GridPosition.Y)
                : pPos;

            var baseIcons = this.Settings.BaseIcons;
            var azmeriSpiritIcons = this.Settings.AzmeriSpiritIcons;
            var expeditionIcons = this.Settings.ExpeditionIcons;
            var breachIcons = this.Settings.BreachIcons;
            var deliriumIcons = this.Settings.DeliriumIcons;
            var poiMonsterIcons = this.Settings.POIMonsters;
            var otherImportantObjects = this.Settings.OtherImportantObjects;

            var npcIcon = baseIcons["NPC"];
            var specialNpcIcon = baseIcons["Special NPC"];
            var leaderIcon = baseIcons["Leader"];
            var playerIcon = baseIcons["Player"];
            var selfIcon = baseIcons["Self"];
            var allOtherChestIcon = baseIcons["All Other Chest"];
            var rareChestIcon = baseIcons["Rare Chests"];
            var magicChestIcon = baseIcons["Magic Chests"];
            var expeditionChestIcon = expeditionIcons["Generic Expedition Chests"];
            var breachChestIcon = breachIcons["Breach Chest"];
            var strongboxIcon = baseIcons["Strongbox"];
            var shrineIcon = baseIcons["Shrine"];
            var pinnacleBossHiddenIcon = baseIcons["Pinnacle Boss Not Attackable"];
            var friendlyIcon = baseIcons["Friendly"];
            var deliriumBombIcon = deliriumIcons["Delirium Bomb"];
            var deliriumSpawnerIcon = deliriumIcons["Delirium Spawner"];
            var hiddenMonsterIcon = baseIcons["Hidden Monster"];
            var normalMonsterIcon = baseIcons["Normal Monster"];
            var magicMonsterIcon = baseIcons["Magic Monster"];
            var rareMonsterIcon = baseIcons["Rare Monster"];
            var uniqueMonsterIcon = baseIcons["Unique Monster"];

            foreach (var entity in currentAreaInstance.AwakeEntities)
            {
                var entityValue = entity.Value;
                if (entityValue.EntitySubtype == EntitySubtypes.SuppliesChest)
                {
                    // Draw once from the same cache as sleeping supplies.
                    continue;
                }

                var isLoathsomeMire = entityValue.Path.StartsWith(LoathsomeMirePath, StringComparison.Ordinal);
                var isDeliriumShardBoss = entityValue.Path.StartsWith(DeliriumShardBossPath, StringComparison.Ordinal);
                var isAzmeriSpiritCandidate = entityValue.Path.StartsWith(
                    RadarSettings.AzmeriSpiritPathPrefix,
                    StringComparison.Ordinal);
                var hasAzmeriMinimapIcon = false;
                if (isAzmeriSpiritCandidate && entityValue.TryGetComponent<MinimapIcon>(out _))
                {
                    hasAzmeriMinimapIcon = true;
                }

                if (!entityValue.IsValid && (this.Settings.HideOutsideNetworkBubble || isAzmeriSpiritCandidate))
                {
                    continue;
                }

                if (entityValue.EntityState == EntityStates.Useless &&
                    !hasAzmeriMinimapIcon &&
                    !isLoathsomeMire &&
                    !isDeliriumShardBoss)
                {
                    continue;
                }

                if (!entityValue.TryGetComponent<Render>(out var entityRender))
                {
                    continue;
                }

                var ePos = new Vector2(entityRender.GridPosition.X, entityRender.GridPosition.Y);
                var fpos = Helper.DeltaInWorldToMapDelta(ePos - pPos, entityRender.TerrainHeight - trackingHeight);
                var screenPos = mapCenter + fpos;
                if (screenPos.X < clipMin.X - clipPadding || screenPos.X > clipMax.X + clipPadding ||
                    screenPos.Y < clipMin.Y - clipPadding || screenPos.Y > clipMax.Y + clipPadding)
                {
                    continue;
                }

                var iconSizeMultiplierVector = Vector2.One * iconSizeMultiplier;

                void DrawIcon(IconPicker icon)
                {
                    if (!icon.Draw)
                    {
                        return;
                    }

                    var scaled = iconSizeMultiplierVector * icon.IconScale;
                    fgDraw.AddImage(
                        icon.TexturePtr,
                        screenPos - scaled,
                        screenPos + scaled,
                        icon.UV0,
                        icon.UV1);
                }

                if (hasAzmeriMinimapIcon && SpiritIconKey(entityValue.Path) is { } spiritKey &&
                    azmeriSpiritIcons.TryGetValue(spiritKey, out var azmeriSpiritIcon))
                {
                    DrawIcon(azmeriSpiritIcon);
                    continue;
                }

                if (isLoathsomeMire)
                {
                    DrawIcon(deliriumIcons["Loathsome Mire"]);
                    continue;
                }

                if (isDeliriumShardBoss)
                {
                    DrawIcon(deliriumIcons["Delirium Shard Boss"]);
                    continue;
                }

                switch (entityValue.EntityType)
                {
                    case EntityTypes.NPC:
                        DrawIcon(entityValue.EntitySubtype == EntitySubtypes.SpecialNPC ? specialNpcIcon : npcIcon);
                        break;
                    case EntityTypes.Player:
                        if (entityValue.EntitySubtype == EntitySubtypes.PlayerOther)
                        {
                            if (this.Settings.ShowPlayersNames && entityValue.TryGetComponent<Player>(out var playerComp))
                            {
                                var pNameSizeH = this.GetTextHalfSize(playerComp.Name);
                                fgDraw.AddRectFilled(screenPos - pNameSizeH, screenPos + pNameSizeH,
                                    ImGuiHelper.Color(0, 0, 0, 200));
                                fgDraw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), screenPos - pNameSizeH,
                                    ImGuiHelper.Color(255, 128, 128, 255), playerComp.Name);
                            }
                            else
                            {
                                DrawIcon(entityValue.EntityState == EntityStates.PlayerLeader ? leaderIcon : playerIcon);
                            }
                        }
                        else
                        {
                            DrawIcon(selfIcon);
                        }

                        break;
                    case EntityTypes.Chest:
                        var strongboxKey = RadarSettings.StrongboxKeyForPath(entityValue.Path);
                        if (strongboxKey != null)
                        {
                            // Record into the tracked cache (drawn from there so it persists and
                            // merges with the sleeping scan â€” strongboxes are static).
                            this.RecordTrackedNode("strongbox", strongboxKey, ePos, entityRender.TerrainHeight);
                            break;
                        }

                        switch (entityValue.EntitySubtype)
                        {
                            case EntitySubtypes.None:
                                DrawIcon(allOtherChestIcon);
                                break;
                            case EntitySubtypes.ChestWithRareRarity:
                                DrawIcon(rareChestIcon);
                                break;
                            case EntitySubtypes.ChestWithMagicRarity:
                                DrawIcon(magicChestIcon);
                                break;
                            case EntitySubtypes.ExpeditionChest:
                                if (entityValue.Path.Contains("LeagueFaction") &&
                                    this.Settings.ExpeditionMarkerIcons.TryGetValue("Logbook", out var logbookIcon) &&
                                    logbookIcon.Draw)
                                {
                                    DrawIcon(logbookIcon);
                                }
                                else
                                {
                                    DrawIcon(expeditionChestIcon);
                                }

                                break;
                            case EntitySubtypes.BreachChest:
                                DrawIcon(breachChestIcon);
                                break;
                            case EntitySubtypes.Strongbox:
                                DrawIcon(strongboxIcon);
                                break;
                        }

                        break;
                    case EntityTypes.Shrine:
                        if ((entityValue.TryGetComponent<Shrine>(out var shrineComp) && shrineComp.IsUsed) ||
                            (entityValue.TryGetComponent<Targetable>(out var targ) && !targ.IsTargetable))
                        {
                            break;
                        }

                        DrawIcon(shrineIcon);
                        break;
                    case EntityTypes.Monster:
                        if (entityValue.TryGetComponent<Stats>(out var monsterStats) &&
                            monsterStats.StatsChangedByBuffAndActions.TryGetValue(
                                GameStats.is_hidden_monster, out var isHiddenMonster) &&
                            isHiddenMonster == 1)
                        {
                            DrawIcon(hiddenMonsterIcon);
                            break;
                        }

                        switch (entityValue.EntityState)
                        {
                            case EntityStates.None:
                                if (entityValue.EntitySubtype == EntitySubtypes.POIMonster)
                                {
                                    if (!poiMonsterIcons.TryGetValue(entityValue.EntityCustomGroup, out var poiIcon))
                                    {
                                        poiIcon = poiMonsterIcons[-1];
                                    }

                                    DrawIcon(poiIcon);
                                }
                                else if (entityValue.TryGetComponent<ObjectMagicProperties>(out var omp))
                                {
                                    DrawIcon(this.RarityToIconMapping(omp.Rarity, normalMonsterIcon, magicMonsterIcon, rareMonsterIcon, uniqueMonsterIcon));
                                }

                                break;
                            case EntityStates.PinnacleBossHidden:
                                DrawIcon(pinnacleBossHiddenIcon);
                                break;
                            case EntityStates.MonsterFriendly:
                                DrawIcon(friendlyIcon);
                                break;
                            default:
                                break;
                        }

                        break;
                    case EntityTypes.DeliriumBomb:
                        DrawIcon(deliriumBombIcon);
                        break;
                    case EntityTypes.DeliriumSpawner:
                        DrawIcon(deliriumSpawnerIcon);
                        break;
                    case EntityTypes.OtherImportantObjects:
                        if (entityValue.EntityCustomGroup == RadarSettings.ExpeditionMarkerGroup)
                        {
                            // Known reward chest (post-detonation, via MinimapIcon).
                            if (entityValue.TryGetComponent<MinimapIcon>(out var minimapIcon) &&
                                !string.IsNullOrEmpty(minimapIcon.IconName) &&
                                RadarSettings.ExpeditionMarkerIconNameMap.TryGetValue(minimapIcon.IconName, out var displayName))
                            {
                                if (this.Settings.ExpeditionMarkerIcons.TryGetValue(displayName, out var expMarkerIcon) &&
                                    expMarkerIcon.Draw)
                                {
                                    DrawIcon(expMarkerIcon);
                                }
                            }
                            // Known model variant (works pre-detonation, via the .ao model).
                            else if (entityValue.TryGetComponent<Animated>(out var markerModel) &&
                                RadarSettings.ExpeditionModelKeyForPath(markerModel.ModelPath) is { } modelKey)
                            {
                                if (this.Settings.ExpeditionModelIcons.TryGetValue(modelKey, out var modelIcon) &&
                                    modelIcon.Draw)
                                {
                                    DrawIcon(modelIcon);
                                }
                            }
                            // Catch-all: an ExpeditionMarker we haven't mapped yet.
                            else if (this.Settings.ExpeditionModelIcons.TryGetValue(
                                         RadarSettings.UnknownExpeditionMarkerKey, out var unknownIcon) &&
                                     unknownIcon.Draw)
                            {
                                DrawIcon(unknownIcon);
                            }
                        }
                        else if (entityValue.EntityCustomGroup == RadarSettings.ExpeditionRemnantGroup)
                        {
                            if (entityValue.TryGetComponent<ObjectMagicProperties>(out var remnantOmp))
                            {
                                foreach (var modName in remnantOmp.ModNames)
                                {
                                    foreach (var (modSubstring, remnantDisplayName) in RadarSettings.ExpeditionRemnantModMap)
                                    {
                                        if (modName.Contains(modSubstring) &&
                                            this.Settings.ExpeditionRemnantIcons.TryGetValue(remnantDisplayName, out var remnantIcon) &&
                                            remnantIcon.Draw)
                                        {
                                            DrawIcon(remnantIcon);
                                            goto doneRemnant;
                                        }
                                    }
                                }
                                doneRemnant:;
                            }
                        }
                        else if (entityValue.EntityCustomGroup == RadarSettings.RuneEncounterGroup)
                        {
                            var hasMinimapIcon = entityValue.TryGetComponent<MinimapIcon>(out var runeMmIcon);

                            IconPicker? drawnRuneIcon = null;
                            if (hasMinimapIcon &&
                                !string.IsNullOrEmpty(runeMmIcon!.IconName) &&
                                RadarSettings.RunestoneIconNameMap.TryGetValue(runeMmIcon.IconName, out var runeDisplayName) &&
                                this.Settings.RunestoneIcons.TryGetValue(runeDisplayName, out var runeIcon) &&
                                runeIcon.Draw)
                            {
                                DrawIcon(runeIcon);
                                drawnRuneIcon = runeIcon;
                            }
                            else if (this.Settings.RunestoneIcons.TryGetValue("Runestone Encounter", out runeIcon) &&
                                     runeIcon.Draw)
                            {
                                DrawIcon(runeIcon);
                                drawnRuneIcon = runeIcon;
                            }

                            // Show the runestone's socket count (StateMachine state "sockets")
                            // just to the right of the icon.
                            if (drawnRuneIcon != null &&
                                entityValue.TryGetComponent<StateMachine>(out var runeSm))
                            {
                                // Mark the runestone reached so its path hides like other paths.
                                this.MarkReachedIfClose($"entity|{entity.Key.id}", pPos, ePos);

                                // Prefer the authoritative RuneStation count; the "sockets"
                                // state caps at 6 and under-reports higher-hole recipes.
                                long sockets;
                                if (runeSm.TryGetRuneStationSocketCount(out var stationSockets))
                                {
                                    sockets = stationSockets;
                                }
                                else
                                {
                                    sockets = 0;
                                    foreach (var state in runeSm.States)
                                    {
                                        if (state.Name == "sockets")
                                        {
                                            sockets = state.Value;
                                            break;
                                        }
                                    }
                                }

                                if (sockets > 0 && !this.IsRunestoneSocketHidden(entity.Key.id, pPos, ePos))
                                {
                                    var socketText = sockets.ToString();

                                    // Bigger text overall; 5+ sockets get an even larger, red label.
                                    var highSockets = sockets >= 5;
                                    var fontScale = highSockets ? 3f : 1.8f;
                                    var fontSize = ImGui.GetFontSize() * fontScale;
                                    var textColor = highSockets
                                        ? ImGuiHelper.Color(255, 40, 40, 255)
                                        : ImGuiHelper.Color(255, 255, 255, 255);

                                    var textSize = ImGui.CalcTextSize(socketText) * fontScale;
                                    var textHalf = textSize / 2f;
                                    var iconHalfWidth = iconSizeMultiplier * drawnRuneIcon.IconScale;
                                    var textPos = new Vector2(
                                        screenPos.X + iconHalfWidth + 2f + this.Settings.RunestoneSocketOffsetX,
                                        screenPos.Y - textHalf.Y + this.Settings.RunestoneSocketOffsetY);
                                    fgDraw.AddText(ImGui.GetFont(), fontSize, textPos,
                                        textColor, socketText);
                                }
                            }
                        }
                        else if (entityValue.EntityCustomGroup == RadarSettings.RitualGroup)
                        {
                            if (this.Settings.RitualIcons.TryGetValue("Ritual", out var ritualIcon) &&
                                ritualIcon.Draw)
                            {
                                DrawIcon(ritualIcon);
                            }
                        }
                        else if (entityValue.EntityCustomGroup == RadarSettings.AbyssGroup)
                        {
                            // Pits are observed before path selection even while the map is hidden.
                            if (entityValue.Path.Contains("AbyssCrack"))
                            {
                                this.RecordTrackedNode("abyss", "Abyss Crack", ePos, entityRender.TerrainHeight);
                            }
                        }
                        else if (entityValue.EntityCustomGroup == RadarSettings.SekhemasGroup)
                        {
                            if (this.Settings.SekhemasIcons.TryGetValue("Sacred Water", out var sacredWaterIcon) &&
                                sacredWaterIcon.Draw)
                            {
                                DrawIcon(sacredWaterIcon);
                            }
                        }
                        else
                        {
                            if (!otherImportantObjects.TryGetValue(entityValue.EntityCustomGroup, out var mopoiIcon))
                            {
                                mopoiIcon = otherImportantObjects[-1];
                            }

                            DrawIcon(mopoiIcon);
                        }

                        break;
                    case EntityTypes.Renderable:
                        fgDraw.AddCircleFilled(screenPos, 3f, 0xFFFFFFFF);
                        break;
                    default:
                        break;
                }
            }

            if (!this.Settings.HideOutsideNetworkBubble)
            {
                foreach (var marker in this.sleepingMarkers)
                {
                    if (currentAreaInstance.AwakeEntities.TryGetValue(marker.Key, out var awake) && awake.IsValid)
                    {
                        continue;
                    }

                    if (azmeriSpiritIcons.TryGetValue(marker.IconKey, out var icon) && icon.Draw)
                    {
                        DrawMarker(marker.GridPos, marker.Height, icon, 0xFFFFFFFFu);
                    }
                }
            }

            if (this.Settings.EssenceIcons.TryGetValue("Essence", out var essenceIcon) && essenceIcon.Draw)
            {
                foreach (var (id, crystal) in this.mapContent.Essences)
                {
                    DrawMarker(crystal.Position, crystal.Height, essenceIcon, 0xFFFFFFFFu, this.mapContent.RewardsFor(id));
                }
            }

            if (breachIcons.TryGetValue("Breach", out var breachIcon) && breachIcon.Draw)
            {
                foreach (var (position, height) in this.mapContent.Breaches)
                {
                    DrawMarker(position, height, breachIcon, this.mapContent.BreachPreview == position ? 0x99FFFFFFu : 0xFFFFFFFFu);
                }
            }

            // Draw cached tracked nodes persisted per map,
            // fed by the awake pass above and the throttled sleeping-entity scan. Static objects, so
            // cached positions stay valid.
            foreach (var node in this.trackedNodes)
            {
                var (gridPos, height, category, _) = node.Value;
                var icon = this.ResolveTrackedIcon(node.Value);
                if (icon == null || !icon.Draw)
                {
                    continue;
                }

                if ((node.Value.IsEstimate || node.Value.IconKey == "Abyss Crack") &&
                    this.IsAbyssNodeReached(node.Key, reachedCheckPos, gridPos))
                {
                    continue;
                }

                DrawMarker(gridPos, height, icon, node.Value.IsEstimate ? 0x99FFFFFFu : 0xFFFFFFFFu);
            }

            void DrawMarker(Vector2 gridPos, float height, IconPicker icon, uint tint, string? rewards = null)
            {
                var fpos = Helper.DeltaInWorldToMapDelta(gridPos - pPos, height - trackingHeight);
                var sp = mapCenter + fpos;
                if (sp.X < clipMin.X - clipPadding || sp.X > clipMax.X + clipPadding ||
                    sp.Y < clipMin.Y - clipPadding || sp.Y > clipMax.Y + clipPadding)
                {
                    return;
                }

                var scaled = Vector2.One * iconSizeMultiplier * icon.IconScale;
                fgDraw.AddImage(icon.TexturePtr, sp - scaled, sp + scaled, icon.UV0, icon.UV1, tint);
                if (rewards != null && ImGui.IsMouseHoveringRect(sp - scaled, sp + scaled, false))
                {
                    MapContent.ShowTooltip(rewards);
                }
            }
        }

        /// <summary>
        /// Collects entities whose icon has ShowPath enabled.
        /// Mirrors the icon-selection logic from DrawMapIcons but only gathers
        /// entities that need paths, without drawing anything.
        /// </summary>
        private void CollectEntityPaths()
        {
            this.entityPathSnapshot.Clear();
            this.tileIconPathSnapshot.Clear();

            if (!this.Settings.ShowEntityPaths)
            {
                return;
            }

            var currentAreaInstance = Core.States.InGameStateObject.CurrentAreaInstance;
            if (!currentAreaInstance.Player.TryGetComponent<Render>(out var playerRender))
            {
                return;
            }

            var pPos = new Vector2(playerRender.GridPosition.X, playerRender.GridPosition.Y);
            var baseIcons = this.Settings.BaseIcons;

            // Helper: if icon exists and has ShowPath, add to snapshot
            void TryAdd(uint entityId, Vector2 ePos, IconPicker icon, string? name = null)
            {
                if (icon != null && icon.ShowPath && icon.Draw)
                {
                    // Record "reached" here (player position is available), but keep the
                    // target in the snapshot so the background recompute pipeline stays
                    // stable. Reached paths are skipped at draw time instead.
                    var key = $"entity|{entityId}";
                    this.MarkReachedIfClose(key, pPos, ePos);
                    this.entityPathSnapshot.Add((entityId, key, ePos, icon.PathColor));
                    this.AddPathRow(key, name ?? this.pathIconNames[icon], ePos, PathKind.Entity, entityId);
                }
            }

            foreach (var entity in currentAreaInstance.AwakeEntities)
            {
                var ev = entity.Value;
                var isLoathsomeMire = ev.Path.StartsWith(LoathsomeMirePath, StringComparison.Ordinal);
                var isDeliriumShardBoss = ev.Path.StartsWith(DeliriumShardBossPath, StringComparison.Ordinal);
                if (!ev.IsValid && this.Settings.HideOutsideNetworkBubble)
                {
                    continue;
                }

                if (ev.EntityState == EntityStates.Useless && !isLoathsomeMire && !isDeliriumShardBoss)
                {
                    continue;
                }

                if (!ev.TryGetComponent<Render>(out var er))
                {
                    continue;
                }

                var ePos = new Vector2(er.GridPosition.X, er.GridPosition.Y);
                var eId = entity.Key.id;

                if (isLoathsomeMire)
                {
                    TryAdd(eId, ePos, this.Settings.DeliriumIcons["Loathsome Mire"]);
                    continue;
                }

                if (isDeliriumShardBoss)
                {
                    TryAdd(eId, ePos, this.Settings.DeliriumIcons["Delirium Shard Boss"]);
                    continue;
                }

                switch (ev.EntityType)
                {
                    case EntityTypes.NPC:
                        TryAdd(eId, ePos,
                            ev.EntitySubtype == EntitySubtypes.SpecialNPC
                                ? baseIcons["Special NPC"]
                                : baseIcons["NPC"]);
                        break;

                    case EntityTypes.Player:
                        if (ev.EntitySubtype == EntitySubtypes.PlayerOther)
                        {
                            TryAdd(eId, ePos,
                                ev.EntityState == EntityStates.PlayerLeader
                                    ? baseIcons["Leader"]
                                    : baseIcons["Player"]);
                        }

                        break;

                    case EntityTypes.Chest:
                        // Static chests get a single path from the cache, even when asleep.
                        if (ev.EntitySubtype == EntitySubtypes.SuppliesChest || RadarSettings.StrongboxKeyForPath(ev.Path) != null)
                        {
                            break;
                        }

                        IconPicker? chestIcon = ev.EntitySubtype switch
                        {
                            EntitySubtypes.ChestWithRareRarity => baseIcons["Rare Chests"],
                            EntitySubtypes.ChestWithMagicRarity => baseIcons["Magic Chests"],
                            EntitySubtypes.BreachChest => this.Settings.BreachIcons["Breach Chest"],
                            EntitySubtypes.Strongbox => baseIcons["Strongbox"],
                            EntitySubtypes.ExpeditionChest => ev.Path.Contains("LeagueFaction") &&
                                this.Settings.ExpeditionMarkerIcons.TryGetValue("Logbook", out var lb) && lb.Draw
                                    ? lb
                                    : this.Settings.ExpeditionIcons["Generic Expedition Chests"],
                            _ => baseIcons["All Other Chest"],
                        };
                        TryAdd(eId, ePos, chestIcon);
                        break;

                    case EntityTypes.Shrine:
                        if ((ev.TryGetComponent<Shrine>(out var sc) && sc.IsUsed) ||
                            (ev.TryGetComponent<Targetable>(out var t) && !t.IsTargetable))
                        {
                            break;
                        }

                        TryAdd(eId, ePos, baseIcons["Shrine"]);
                        break;

                    case EntityTypes.Monster:
                        if (ev.TryGetComponent<Stats>(out var monsterStats) &&
                            monsterStats.StatsChangedByBuffAndActions.TryGetValue(
                                GameStats.is_hidden_monster, out var isHiddenMonster) &&
                            isHiddenMonster == 1)
                        {
                            TryAdd(eId, ePos, baseIcons["Hidden Monster"]);
                            break;
                        }

                        switch (ev.EntityState)
                        {
                            case EntityStates.None:
                                if (ev.EntitySubtype == EntitySubtypes.POIMonster)
                                {
                                    if (!this.Settings.POIMonsters.TryGetValue(ev.EntityCustomGroup, out var poiIcon))
                                    {
                                        poiIcon = this.Settings.POIMonsters[-1];
                                    }

                                    TryAdd(eId, ePos, poiIcon, Path.GetFileName(ev.Path));
                                }
                                else if (ev.TryGetComponent<ObjectMagicProperties>(out var omp))
                                {
                                    TryAdd(eId, ePos, this.RarityToIconMapping(
                                        omp.Rarity,
                                        baseIcons["Normal Monster"],
                                        baseIcons["Magic Monster"],
                                        baseIcons["Rare Monster"],
                                        baseIcons["Unique Monster"]));
                                }

                                break;

                            case EntityStates.PinnacleBossHidden:
                                TryAdd(eId, ePos, baseIcons["Pinnacle Boss Not Attackable"]);
                                break;

                            case EntityStates.MonsterFriendly:
                                TryAdd(eId, ePos, baseIcons["Friendly"]);
                                break;
                        }

                        break;

                    case EntityTypes.DeliriumBomb:
                        TryAdd(eId, ePos, this.Settings.DeliriumIcons["Delirium Bomb"]);
                        break;

                    case EntityTypes.DeliriumSpawner:
                        TryAdd(eId, ePos, this.Settings.DeliriumIcons["Delirium Spawner"]);
                        break;

                    case EntityTypes.OtherImportantObjects:
                        if (ev.EntityCustomGroup == RadarSettings.AbyssGroup)
                        {
                            break; // Tracked separately below, never add a second generic object path.
                        }
                        if (ev.EntityCustomGroup == RadarSettings.ExpeditionMarkerGroup)
                        {
                            // Known reward chest (post-detonation, via MinimapIcon).
                            if (ev.TryGetComponent<MinimapIcon>(out var mmIcon) &&
                                !string.IsNullOrEmpty(mmIcon.IconName) &&
                                RadarSettings.ExpeditionMarkerIconNameMap.TryGetValue(
                                    mmIcon.IconName, out var displayName))
                            {
                                if (this.Settings.ExpeditionMarkerIcons.TryGetValue(
                                        displayName, out var expIcon) &&
                                    expIcon.Draw)
                                {
                                    TryAdd(eId, ePos, expIcon);
                                }
                            }
                            // Known model variant (works pre-detonation, via the .ao model).
                            else if (ev.TryGetComponent<Animated>(out var markerModel) &&
                                RadarSettings.ExpeditionModelKeyForPath(markerModel.ModelPath) is { } modelKey)
                            {
                                if (this.Settings.ExpeditionModelIcons.TryGetValue(modelKey, out var modelIcon) &&
                                    modelIcon.Draw)
                                {
                                    TryAdd(eId, ePos, modelIcon);
                                }
                            }
                            // Catch-all: an ExpeditionMarker we haven't mapped yet.
                            else if (this.Settings.ExpeditionModelIcons.TryGetValue(
                                         RadarSettings.UnknownExpeditionMarkerKey, out var unknownIcon) &&
                                     unknownIcon.Draw)
                            {
                                TryAdd(eId, ePos, unknownIcon);
                            }
                        }
                        else if (ev.EntityCustomGroup == RadarSettings.ExpeditionRemnantGroup)
                        {
                            if (ev.TryGetComponent<ObjectMagicProperties>(out var remnantOmp))
                            {
                                foreach (var modName in remnantOmp.ModNames)
                                {
                                    foreach (var (modSubstring, remnantDisplayName) in
                                        RadarSettings.ExpeditionRemnantModMap)
                                    {
                                        if (modName.Contains(modSubstring) &&
                                            this.Settings.ExpeditionRemnantIcons.TryGetValue(
                                                remnantDisplayName, out var remnantIcon) &&
                                            remnantIcon.Draw)
                                        {
                                            TryAdd(eId, ePos, remnantIcon);
                                            goto doneRemnantCollect;
                                        }
                                    }
                                }

                                doneRemnantCollect:;
                            }
                        }
                        else if (ev.EntityCustomGroup == RadarSettings.RuneEncounterGroup)
                        {
                            if (ev.TryGetComponent<MinimapIcon>(out var runeMmIcon) &&
                                !string.IsNullOrEmpty(runeMmIcon.IconName) &&
                                RadarSettings.RunestoneIconNameMap.TryGetValue(
                                    runeMmIcon.IconName, out var runeDisplayName) &&
                                this.Settings.RunestoneIcons.TryGetValue(
                                    runeDisplayName, out var runeIcon) &&
                                runeIcon.Draw)
                            {
                                TryAdd(eId, ePos, runeIcon);
                            }
                            else if (this.Settings.RunestoneIcons.TryGetValue(
                                         "Runestone Encounter", out runeIcon) &&
                                     runeIcon.Draw)
                            {
                                TryAdd(eId, ePos, runeIcon);
                            }
                        }
                        else if (ev.EntityCustomGroup == RadarSettings.RitualGroup)
                        {
                            if (this.Settings.RitualIcons.TryGetValue("Ritual", out var ritualIcon) &&
                                ritualIcon.Draw)
                            {
                                TryAdd(eId, ePos, ritualIcon);
                            }
                        }
                        else if (ev.EntityCustomGroup == RadarSettings.SekhemasGroup)
                        {
                            if (this.Settings.SekhemasIcons.TryGetValue("Sacred Water", out var sacredWaterIcon) &&
                                sacredWaterIcon.Draw)
                            {
                                TryAdd(eId, ePos, sacredWaterIcon);
                            }
                        }
                        else
                        {
                            if (!this.Settings.OtherImportantObjects.TryGetValue(
                                    ev.EntityCustomGroup, out var mopoiIcon))
                            {
                                mopoiIcon = this.Settings.OtherImportantObjects[-1];
                            }

                            TryAdd(eId, ePos, mopoiIcon, Path.GetFileName(ev.Path));
                        }

                        break;

                    // Renderable entities have no icon â€” skip
                }
            }

            // --- Terrain-tile icon paths (Temple, Runestone, Boss Arena, Stairs) ---
            var tgtLocations = currentAreaInstance.TgtTilesLocations;
            foreach (var tgtKV in tgtLocations)
            {
                IconPicker? tileIcon = null;
                var locations = tgtKV.Value;

                if (tgtKV.Key.StartsWith(TempleTgtPrefix) && tgtKV.Key.EndsWith(":1-y:1"))
                {
                    this.Settings.TempleIcons.TryGetValue("Vaal Ruins", out tileIcon);
                }
                else if (tgtKV.Key.StartsWith(RunestoneTgtPrefix) && tgtKV.Key.EndsWith(":1-y:1"))
                {
                    this.Settings.RunestoneIcons.TryGetValue("Runestones", out tileIcon);
                }
                else if (this.BossLocations(tgtKV.Key, locations) is { } bossLocations)
                {
                    locations = bossLocations;
                    this.Settings.BossIcons.TryGetValue("Boss Arena", out tileIcon);
                }
                else if (this.Settings.StairsTgts.ContainsKey(tgtKV.Key))
                {
                    this.Settings.BaseIcons.TryGetValue("Stairs", out tileIcon);
                }

                if (tileIcon != null && tileIcon.ShowPath && tileIcon.Draw)
                {
                    for (var i = 0; i < locations.Count; i++)
                    {
                        var tileKey = $"tile|{tgtKV.Key}|{i}";
                        this.MarkReachedIfClose(tileKey, pPos, locations[i]);
                        this.AddPathRow(tileKey, this.pathIconNames[tileIcon], locations[i], PathKind.Tile);
                        this.tileIconPathSnapshot.Add((
                            tileKey,
                            locations[i],
                            tileIcon.PathColor));
                    }
                }
            }

            if (this.Settings.EssenceIcons.TryGetValue("Essence", out var essenceIcon))
            {
                foreach (var (id, crystal) in this.mapContent.Essences)
                {
                    TryAdd(id, crystal.Position, essenceIcon);
                }
            }

            if (this.Settings.BreachIcons.TryGetValue("Breach", out var breachIcon) && breachIcon.Draw && breachIcon.ShowPath)
            {
                foreach (var position in this.mapContent.Breaches.Keys)
                {
                    var ring = this.mapContent.StrongholdApproaches != null && this.mapContent.IsStronghold(position);
                    var prefix = ring ? "stronghold" : "breach";
                    var key = $"{prefix}|{(int)position.X}|{(int)position.Y}";
                    var destination = ring && this.tileIconPathCache.TryGetValue(key, out var route) && route is { Count: > 0 }
                        ? route[^1] : position;
                    this.MarkReachedIfClose(key, pPos, destination);
                    this.tileIconPathSnapshot.Add((key, position, breachIcon.PathColor));
                    this.AddPathRow(key, ring ? this.PluginText.T("content.breach_stronghold", "Breach Stronghold") :
                        this.PluginText.T("content.breach", "Breach"), position, PathKind.Tile);
                }
            }

            // Compare all pit markers by grid distance, independent of the order of the cache.
            (string key, Vector2 pos, Vector4 color)? nearest = null;
            var bestDistance = float.PositiveInfinity;
            foreach (var node in this.trackedNodes)
            {
                var (gridPos, _, category, _) = node.Value;
                var icon = this.ResolveTrackedIcon(node.Value);
                if (icon == null || !icon.ShowPath || !icon.Draw)
                {
                    continue;
                }

                if (node.Value.IconKey == RadarSettings.AbyssPitKey)
                {
                    // A scatter ring can exist without a pit. Retire only the estimate so
                    // a real pit discovered later at the same position remains routable.
                    if (node.Value.IsEstimate && this.IsAbyssNodeReached(node.Key, pPos, gridPos))
                    {
                        continue;
                    }

                    var distance = Vector2.DistanceSquared(pPos, gridPos);
                    if (distance < bestDistance ||
                        (distance == bestDistance && string.CompareOrdinal(node.Key, nearest?.key) < 0))
                    {
                        nearest = (node.Key, gridPos, icon.PathColor);
                        bestDistance = distance;
                    }

                    continue;
                }

                if (category == "abyss")
                {
                    this.IsAbyssNodeReached(node.Key, pPos, gridPos);
                }
                // Supplies stay routable while their icon is visible, even after reaching them.
                else if (category != "supplies")
                {
                    this.MarkReachedIfClose(node.Key, pPos, gridPos);
                }

                this.tileIconPathSnapshot.Add((node.Key, gridPos, icon.PathColor));
                this.AddPathRow(node.Key, node.Value.IconKey, gridPos, PathKind.Tile);
            }

            if (nearest.HasValue)
            {
                this.tileIconPathSnapshot.Add(nearest.Value);
                this.AddPathRow(nearest.Value.key, RadarSettings.AbyssPitKey, nearest.Value.pos, PathKind.Tile);
            }
        }

        /// <summary>
        /// Rebuilds entity paths on a background thread (throttled).
        /// </summary>
        private void RebuildEntityPaths()
        {
            if (!this.Settings.ShowEntityPaths)
            {
                return;
            }

            var now = Environment.TickCount64;
            var forceFull = now >= this.nextEntityFullRecomputeTime;
            if (now < this.nextEntityRecomputeTime && !forceFull)
            {
                return;
            }

            if (forceFull)
            {
                this.nextEntityFullRecomputeTime = now + this.Settings.PathFullRecomputeIntervalMs;
            }

            this.nextEntityRecomputeTime = now + this.Settings.PathRecomputeIntervalMs;

            if (this.entityPathSnapshot.Count == 0 && this.tileIconPathSnapshot.Count == 0)
            {
                return;
            }

            if (this.pendingEntityPathTask != null && !this.pendingEntityPathTask.IsCompleted)
            {
                return;
            }

            var currentAreaInstance = Core.States.InGameStateObject.CurrentAreaInstance;
            if (!currentAreaInstance.Player.TryGetComponent<Render>(out var playerRender))
            {
                return;
            }

            var walkableData = currentAreaInstance.GridWalkableData;
            var bytesPerRow = currentAreaInstance.TerrainMetadata.BytesPerRow;
            if (walkableData == null || walkableData.Length == 0 || bytesPerRow <= 0)
            {
                return;
            }

            var pPos = new Vector2(playerRender.GridPosition.X, playerRender.GridPosition.Y);
            var doorOverrides = LineWalker.BuildDoorOverrideMap(currentAreaInstance);

            // Exclude reached targets from the work the background task does. This is safe:
            // the task gets its own private copy here, and the throttle above guarantees the
            // previous task has already completed (the pipeline is effectively "restarted"
            // each cycle), so we never mutate data a running task is reading. Reached entries
            // drop out of the cache on the next swap, and the draw path skips them regardless.
            var snap = this.entityPathSnapshot
                .Where(e => !this.IsPathHidden(e.cacheKey)).ToArray();
            var tileSnap = this.tileIconPathSnapshot
                .Where(t => !this.IsPathHidden(t.cacheKey)).ToArray();
            var segs = forceFull ? 0 : this.Settings.PathRecomputeSegments;
            var oldEntityCache = this.entityPathCache;
            var oldTileCache = this.tileIconPathCache;
            var approaches = this.mapContent.StrongholdApproaches;
            var wd = walkableData;
            var bpr = bytesPerRow;
            var pp = pPos;
            var doors = doorOverrides;

            this.pendingEntityPathTask = Task.Run(() =>
            {
                var newCache = new Dictionary<uint, List<Vector2>?>();
                foreach (var (id, _, pos, _) in snap)
                {
                    oldEntityCache.TryGetValue(id, out var prev);
                    newCache[id] = ComputePath(wd, bpr, pp, pos, doors, prev, segs);
                }

                var newTileCache = new Dictionary<string, List<Vector2>?>();
                foreach (var (key, pos, _) in tileSnap)
                {
                    oldTileCache.TryGetValue(key, out var prev);
                    if (approaches != null && key.StartsWith("stronghold|", StringComparison.Ordinal))
                    {
                        // Keep the selected wall even on full path refreshes.
                        var route = prev is { Count: > 0 }
                            ? ComputePath(wd, bpr, pp, prev[^1], doors, prev, segs, float.PositiveInfinity)
                            : null;
                        newTileCache[key] = route ?? Pathfinder.FindPath(
                            wd, bpr, (int)Math.Round(pp.X), (int)Math.Round(pp.Y), (int)pos.X, (int)pos.Y,
                            doors, maxDistance: float.PositiveInfinity, approachCells: approaches);
                        continue;
                    }

                    var maxDistance = key.StartsWith("supplies|", StringComparison.Ordinal)
                        ? float.PositiveInfinity
                        : Pathfinder.DefaultMaxDistance;
                    newTileCache[key] = ComputePath(wd, bpr, pp, pos, doors, prev, segs, maxDistance);
                }

                Interlocked.Exchange(ref this.entityPathCache, newCache);
                Interlocked.Exchange(ref this.tileIconPathCache, newTileCache);
            });
        }

        /// <summary>
        /// Draws cached entity paths. Must be called after CollectEntityPaths.
        /// </summary>
        private void DrawEntityPaths(
            Vector2 mapCenter,
            Vector2 trackingPos,
            float trackingHeight,
            bool forceWindowDrawList = false)
        {
            if (!this.Settings.ShowEntityPaths ||
                (this.entityPathSnapshot.Count == 0 && this.tileIconPathSnapshot.Count == 0))
            {
                return;
            }

            var currentAreaInstance = Core.States.InGameStateObject.CurrentAreaInstance;
            var gridHeightData = currentAreaInstance.GridHeightData;

            ImDrawListPtr fgDraw;
            if (forceWindowDrawList || this.Settings.DrawPOIInCull)
            {
                fgDraw = ImGui.GetWindowDrawList();
            }
            else
            {
                fgDraw = ImGui.GetBackgroundDrawList();
            }

            var thickness = this.Settings.IconPathThickness;

            foreach (var (entityId, cacheKey, _, color) in this.entityPathSnapshot)
            {
                if (this.IsPathHidden(cacheKey) ||
                    !this.entityPathCache.TryGetValue(entityId, out var cachedPath) ||
                    cachedPath == null || cachedPath.Count <= 1)
                {
                    continue;
                }

                var pathColor = ImGuiHelper.Color(
                    (uint)(color.X * 255),
                    (uint)(color.Y * 255),
                    (uint)(color.Z * 255),
                    (uint)(color.W * 255));

                var startPt = cachedPath[0];
                float startPtHeight = 0;
                var sx = (int)startPt.X;
                var sy = (int)startPt.Y;
                if (sx >= 0 && sx < gridHeightData[0].Length &&
                    sy >= 0 && sy < gridHeightData.Length)
                {
                    startPtHeight = gridHeightData[sy][sx];
                }
                var prevScreen = mapCenter + Helper.DeltaInWorldToMapDelta(startPt - trackingPos, -trackingHeight + startPtHeight);

                for (var pi = 1; pi < cachedPath.Count; pi++)
                {
                    var pt = cachedPath[pi];
                    float ptHeight = 0;
                    var ix = (int)pt.X;
                    var iy = (int)pt.Y;
                    if (ix >= 0 && ix < gridHeightData[0].Length &&
                        iy >= 0 && iy < gridHeightData.Length)
                    {
                        ptHeight = gridHeightData[iy][ix];
                    }

                    var ptFpos = Helper.DeltaInWorldToMapDelta(pt - trackingPos, -trackingHeight + ptHeight);
                    var ptScreen = mapCenter + ptFpos;
                    fgDraw.AddLine(prevScreen, ptScreen, pathColor, thickness + 1f);
                    prevScreen = ptScreen;
                }
            }

            // --- Terrain-tile icon paths ---
            foreach (var (cacheKey, _, color) in this.tileIconPathSnapshot)
            {
                if (this.IsPathHidden(cacheKey) ||
                    !this.tileIconPathCache.TryGetValue(cacheKey, out var cachedPath) ||
                    cachedPath == null || cachedPath.Count <= 1)
                {
                    continue;
                }

                var pathColor = ImGuiHelper.Color(
                    (uint)(color.X * 255),
                    (uint)(color.Y * 255),
                    (uint)(color.Z * 255),
                    (uint)(color.W * 255));

                var startPt = cachedPath[0];
                float startPtHeight = 0;
                var sx = (int)startPt.X;
                var sy = (int)startPt.Y;
                if (sx >= 0 && sx < gridHeightData[0].Length &&
                    sy >= 0 && sy < gridHeightData.Length)
                {
                    startPtHeight = gridHeightData[sy][sx];
                }
                var prevScreen = mapCenter + Helper.DeltaInWorldToMapDelta(startPt - trackingPos, -trackingHeight + startPtHeight);

                for (var pi = 1; pi < cachedPath.Count; pi++)
                {
                    var pt = cachedPath[pi];
                    float ptHeight = 0;
                    var ix = (int)pt.X;
                    var iy = (int)pt.Y;
                    if (ix >= 0 && ix < gridHeightData[0].Length &&
                        iy >= 0 && iy < gridHeightData.Length)
                    {
                        ptHeight = gridHeightData[iy][ix];
                    }

                    var ptFpos = Helper.DeltaInWorldToMapDelta(pt - trackingPos, -trackingHeight + ptHeight);
                    var ptScreen = mapCenter + ptFpos;
                    fgDraw.AddLine(prevScreen, ptScreen, pathColor, thickness + 1f);
                    prevScreen = ptScreen;
                }
            }
        }

        /// <summary>
        /// Select the path history and tracked nodes for this map instance.
        /// </summary>
        private void SwitchReachedPathsToCurrentArea()
        {
            this.mapContent = new();
            this.sleepingMarkers = [];
            this.nextSupplyScanTime = 0;
            this.nextAbyssScanTime = 0;
            this.abyssScatter = new();
            var areaHash = Core.States.InGameStateObject.CurrentAreaInstance.AreaHash;
            this.SwitchPathHistory(areaHash);
            if (string.IsNullOrEmpty(areaHash))
            {
                this.trackedNodes = new();
                return;
            }

            if (!this.trackedNodesByArea.TryGetValue(areaHash, out var tracked))
            {
                tracked = new();
                this.trackedNodesByArea[areaHash] = tracked;
            }

            this.trackedNodes = tracked;
        }

        /// <summary>
        /// Records a static tracked node into the per-map cache
        /// so it stays drawn for the rest of the map. Keyed by category + icon key + rounded grid
        /// position (stable for static objects). Safe to call from any thread.
        /// </summary>
        private void RecordTrackedNode(string category, string iconKey, Vector2 gridPos, float height)
        {
            var key = $"{category}|{iconKey}|{(int)gridPos.X}|{(int)gridPos.Y}";
            this.trackedNodes[key] = new TrackedNode(gridPos, height, category, iconKey);
        }

        private static void ObservePit(ConcurrentDictionary<string, TrackedNode> target, Entity entity, Render render)
        {
            var grid = render.GridPosition;
            if (!(grid.X > 0 && grid.Y > 0) || !float.IsFinite(grid.X) || !float.IsFinite(grid.Y))
            {
                return;
            }

            var key = $"abyss|{RadarSettings.AbyssPitKey}|{(int)grid.X}|{(int)grid.Y}";
            // AbyssNodeBase.ot: 1 is untouched, 2 is spawning, 3/4 close on failure/success.
            // A late sleeping scan cannot undo a confirmed closure.
            var closed = entity.TryGetComponent<Transitionable>(out var transition) &&
                transition.CurrentState is 3 or 4;
            var node = new TrackedNode(new Vector2(grid.X, grid.Y), render.TerrainHeight, "abyss", RadarSettings.AbyssPitKey)
            {
                IsClosed = closed,
            };
            if (closed)
            {
                target[key] = node;
            }
            else
            {
                target.TryAdd(key, node);
            }
        }

        // The same model appears in several rotated room templates. Use its actual position
        // as an approximate target and never infer an opened state from a decoration.
        private static void RecordSupplyDecoration(ConcurrentDictionary<string, TrackedNode> target, Entity entity, SupplyRooms rooms)
        {
            if (!entity.TryGetComponent<Animated>(out var animated))
            {
                return;
            }

            var dedicated = animated.ModelPath.StartsWith(SupplyModelPrefix, StringComparison.OrdinalIgnoreCase);
            if ((!dedicated && !SupplyRooms.Uses(animated.ModelPath)) || !entity.TryGetComponent<Render>(out var render))
            {
                return;
            }

            var grid = render.GridPosition;
            if (grid.X <= 0 || grid.Y <= 0 || !float.IsFinite(grid.X) || !float.IsFinite(grid.Y))
            {
                return;
            }

            var pos = new Vector2(grid.X, grid.Y);
            if (dedicated)
            {
                RecordSupplyLocation(target, pos, render.TerrainHeight);
            }
            else
            {
                rooms.Add(animated.ModelPath, pos, render.TerrainHeight);
            }
        }

        private static void RecordSupplyLocation(ConcurrentDictionary<string, TrackedNode> target, Vector2 pos, float height)
        {
            var key = $"supplies|{RadarSettings.SuppliesChestKey}|{(int)pos.X}|{(int)pos.Y}";
            if (target.ContainsKey(key))
            {
                return;
            }

            // Serialize with opening observations from the other scan. An opened chest
            // can be observed before its decoration, especially on an area revisit.
            lock (target)
            {
                if (!target.Any(pair => MatchesSupply(pair.Value, pos)))
                {
                    target.TryAdd(key, new TrackedNode(pos, height, "supplies", RadarSettings.SuppliesChestKey));
                }
            }
        }

        // The chest and its decoration occupy different positions in the room.
        private static bool MatchesSupply(TrackedNode node, Vector2 pos) =>
            node.Category == "supplies" && Vector2.DistanceSquared(node.GridPos, pos) <= 24f * 24f;

        private static void ObserveSupplyChest(ConcurrentDictionary<string, TrackedNode> target, Entity entity, Render render)
        {
            var grid = render.GridPosition;
            if (!(grid.X > 0 && grid.Y > 0) || !float.IsFinite(grid.X) || !float.IsFinite(grid.Y) ||
                !entity.TryGetComponent<Chest>(out var chest))
            {
                return;
            }

            var pos = new Vector2(grid.X, grid.Y);
            if (!chest.IsOpened)
            {
                // A server chest identifies the room even if no decoration was matched.
                if (entity.IsValid)
                {
                    RecordSupplyLocation(target, pos, render.TerrainHeight);
                }

                return;
            }

            var key = $"opened|supplies|{(int)pos.X}|{(int)pos.Y}";
            if (target.ContainsKey(key))
            {
                return;
            }

            lock (target)
            {
                target[key] = new TrackedNode(pos, render.TerrainHeight, "supplies", RadarSettings.SuppliesChestKey) { IsOpened = true };
                foreach (var pair in target)
                {
                    if (!pair.Value.IsOpened && MatchesSupply(pair.Value, pos))
                    {
                        target[pair.Key] = pair.Value with { IsOpened = true };
                    }
                }
            }
        }

        /// <summary>
        /// Classifies an entity path into a tracked (category, iconKey), or null if not tracked.
        /// Static + side-effect-free so it is safe to call from the background scan thread.
        /// </summary>
        private static (string category, string iconKey)? ClassifyTrackedPath(string path)
        {
            if (path == Entity.SuppliesChestPath)
            {
                return ("supplies", RadarSettings.SuppliesChestKey);
            }

            if (path.Contains("AbyssCrack"))
            {
                return ("abyss", "Abyss Crack");
            }

            if (path.Contains("AbyssFinalNodeBase"))
            {
                return ("abyss", "Abyss Pit");
            }

            var strongboxKey = RadarSettings.StrongboxKeyForPath(path);
            if (strongboxKey != null)
            {
                return ("strongbox", strongboxKey);
            }

            return null;
        }

        /// <summary>
        /// Resolves the configured icon for a tracked node's category + key.
        /// </summary>
        private IconPicker? ResolveTrackedIcon(TrackedNode node)
        {
            // Keep closed pits in the cache so they still suppress nearby terrain estimates.
            if (node.IsOpened || node.IsClosed)
            {
                return null;
            }

            if (node.IsEstimate &&
                this.trackedNodes.Any(pair => !pair.Value.IsEstimate && pair.Value.IconKey == RadarSettings.AbyssPitKey &&
                    AbyssScatter.IsSamePit(pair.Value.GridPos, node.GridPos)))
            {
                return null;
            }

            var dict = node.Category switch
            {
                "supplies" => this.Settings.SuppliesIcons,
                "strongbox" => this.Settings.StrongboxIcons,
                _ => this.Settings.AbyssIcons,
            };
            return dict.TryGetValue(node.IconKey, out var icon) ? icon : null;
        }

        internal static string? SpiritIconKey(string path)
        {
            // RabbitSacred_ retains the underscore in preloads and before @level on entities.
            // Match the remaining name exactly to exclude PossesedDaemon variants.
            var level = path.IndexOf('@');
            var basePath = (level < 0 ? path.AsSpan() : path.AsSpan(0, level)).TrimEnd('_');
            foreach (var (spiritPath, key) in RadarSettings.AzmeriSpiritPathMap)
            {
                if (basePath.SequenceEqual(spiritPath.AsSpan()))
                {
                    return key;
                }
            }

            return null;
        }

        /// <summary>
        /// Throttled background scan for sleeping spirits, static objects and campaign POIs.
        /// Found nodes are merged into the per-map cache so they're revealed at the larger
        /// sleeping-entity radius and persist once seen.
        /// </summary>
        private void RebuildTrackedNodes(bool suppliesEnabled)
        {
            var pois = this.entityPois;
            var findPois = this.Settings.ShowImportantPOI && pois.HasMissing;
            var findAbyss = this.Settings.AbyssIcons.TryGetValue(RadarSettings.AbyssPitKey, out var encounter) && encounter.Draw;
            var findSpirits = this.Settings.ShowMapContent ||
                (!this.Settings.HideOutsideNetworkBubble && this.Settings.AzmeriSpiritIcons.Values.Any(i => i.Draw));
            var findBreaches = this.Settings.ShowMapContent || (!this.Settings.HideOutsideNetworkBubble &&
                this.Settings.BreachIcons.TryGetValue("Breach", out var breach) && breach.Draw);
            var findEssences = this.Settings.ShowMapContent || (!this.Settings.HideOutsideNetworkBubble &&
                this.Settings.EssenceIcons.TryGetValue("Essence", out var essence) && essence.Draw);
            var anyEnabled =
                findEssences || findBreaches || findSpirits || findPois || findAbyss ||
                (this.Settings.AbyssIcons.TryGetValue("Abyss Crack", out var crackIcon) && crackIcon.Draw) ||
                this.Settings.StrongboxIcons.Values.Any(i => i.Draw) ||
                this.Settings.SuppliesIcons.Values.Any(i => i.Draw);
            if (!anyEnabled)
            {
                return;
            }

            var now = Environment.TickCount64;
            if (now < this.nextTrackedScanTime)
            {
                return;
            }

            this.nextTrackedScanTime = now + TrackedScanIntervalMs;

            if (this.pendingTrackedScanTask != null && !this.pendingTrackedScanTask.IsCompleted)
            {
                return;
            }

            var areaInstance = Core.States.InGameStateObject.CurrentAreaInstance;
            var target = this.trackedNodes;
            var heights = areaInstance.GridHeightData;
            var scatter = findAbyss && now >= this.nextAbyssScanTime && heights.Length > 0 ? this.abyssScatter : null;
            if (scatter != null)
            {
                this.nextAbyssScanTime = now + 5000;
                foreach (var entry in areaInstance.AwakeEntities)
                {
                    if (entry.Value.IsValid && entry.Value.Path == AbyssScatter.EntityPath)
                    {
                        scatter.Observe(entry.Value, heights);
                    }
                }
            }
            var content = this.mapContent;
            var camp = content.ShouldCheckBreachRooms(now) ? new ConcurrentBag<Vector2>() : null;
            // Reading animated models for hundreds of generic decorations is more expensive
            // than classifying by entity path. Retry periodically as the area loads.
            SupplyRooms? rooms = null;
            if (camp != null || (suppliesEnabled && now >= this.nextSupplyScanTime))
            {
                this.nextSupplyScanTime = now + 5000;
                rooms = new SupplyRooms();
                foreach (var entry in areaInstance.AwakeEntities)
                {
                    if (entry.Value.IsValid && IsSupplyDoodad(entry.Value.Path))
                    {
                        RecordSupplyDecoration(target, entry.Value, rooms);
                    }
                }
            }

            var areaHash = areaInstance.AreaHash;
            const string doodad = "Metadata/MiscellaneousObjects/Doodad";

            var walls = content.NeedsStrongholdScan ? new ConcurrentBag<Vector2>() : null;

            void ObserveBreachDecoration(Entity entity)
            {
                if (walls != null && entity.Path == MapContent.BreachBlockerPath &&
                    entity.TryGetComponent<Render>(out var wall))
                {
                    var position = wall.GridPosition;
                    walls.Add(new Vector2(position.X, position.Y));
                    return;
                }

                if (camp != null && entity.Path == doodad &&
                    entity.TryGetComponent<Animated>(out var animated) &&
                    animated.ModelPath.StartsWith("Metadata/Terrain/Doodads/Leagues/Expedition/Encampment/", StringComparison.OrdinalIgnoreCase) &&
                    entity.TryGetComponent<Render>(out var render))
                {
                    var grid = render.GridPosition;
                    camp.Add(new Vector2(grid.X, grid.Y));
                }
            }

            if (camp != null || walls != null)
            {
                foreach (var entry in areaInstance.AwakeEntities)
                {
                    if (entry.Value.IsValid)
                    {
                        ObserveBreachDecoration(entry.Value);
                    }
                }
            }

            this.pendingTrackedScanTask = Task.Run(() =>
            {
                var markers = new ConcurrentBag<SleepingMarker>();
                areaInstance.ScanSleepingEntities(
                    p => (camp != null && p == doodad) ||
                         (findEssences && p == MapContent.EssencePath) ||
                         (findBreaches && MapContent.IsBreachTarget(p)) ||
                         (walls != null && p == MapContent.BreachBlockerPath) ||
                         (findSpirits && p.StartsWith(RadarSettings.AzmeriSpiritPathPrefix, StringComparison.Ordinal)) ||
                         (rooms != null && IsSupplyDoodad(p)) ||
                         (scatter != null && p == AbyssScatter.EntityPath) ||
                         ClassifyTrackedPath(p) != null || (findPois && pois.MayMatch(p)),
                    (key, entity) =>
                    {
                        if (findPois)
                        {
                            pois.Observe(entity, heights);
                        }

                        ObserveBreachDecoration(entity);

                        if (findEssences && entity.Path == MapContent.EssencePath &&
                            entity.TryGetComponent<Targetable>(out var targetable) && targetable.IsTargetable &&
                            entity.TryGetComponent<Render>(out var crystal))
                        {
                            var grid = crystal.GridPosition;
                            entity.TryGetComponent<Monolith>(out var monolith);
                            markers.Add(new SleepingMarker(key, new Vector2(grid.X, grid.Y), crystal.TerrainHeight, "Essence", monolith?.Rewards));
                            return;
                        }

                        if (findBreaches && MapContent.IsBreachTarget(entity.Path) &&
                            entity.TryGetComponent<Render>(out var initiator))
                        {
                            var grid = initiator.GridPosition;
                            markers.Add(new SleepingMarker(key, new Vector2(grid.X, grid.Y), initiator.TerrainHeight, entity.Path));
                            return;
                        }

                        if (findSpirits && entity.Path.StartsWith(RadarSettings.AzmeriSpiritPathPrefix, StringComparison.Ordinal) &&
                            SpiritIconKey(entity.Path) is { } spiritKey && entity.TryGetComponent<MinimapIcon>(out _) &&
                            entity.TryGetComponent<Render>(out var render))
                        {
                            var grid = render.GridPosition;
                            markers.Add(new SleepingMarker(key, new Vector2(grid.X, grid.Y), render.TerrainHeight, spiritKey));
                            return;
                        }

                        if (scatter != null && entity.Path == AbyssScatter.EntityPath)
                        {
                            scatter.Observe(entity, heights);
                            return;
                        }

                        if (rooms != null && IsSupplyDoodad(entity.Path))
                        {
                            RecordSupplyDecoration(target, entity, rooms);
                            return;
                        }

                        var classified = ClassifyTrackedPath(entity.Path);
                        if (classified == null)
                        {
                            return;
                        }

                        if (!entity.TryGetComponent<Render>(out var r))
                        {
                            return;
                        }

                        var (category, iconKey) = classified.Value;
                        if (category == "abyss")
                        {
                            content.ObserveAbyss();
                        }

                        if (iconKey == RadarSettings.AbyssPitKey)
                        {
                            ObservePit(target, entity, r);
                            return;
                        }

                        if (category == "supplies")
                        {
                            ObserveSupplyChest(target, entity, r);
                            return;
                        }

                        var gridPos = new Vector2(r.GridPosition.X, r.GridPosition.Y);
                        var k = $"{category}|{iconKey}|{(int)gridPos.X}|{(int)gridPos.Y}";
                        target[k] = new TrackedNode(gridPos, r.TerrainHeight, category, iconKey);
                    });
                rooms?.Find((pos, height) => RecordSupplyLocation(target, pos, height));
                if (areaHash == areaInstance.AreaHash && ReferenceEquals(target, this.trackedNodes))
                {
                    if (camp != null)
                    {
                        // Opened crates still identify their room even after their icons disappear.
                        content.ExcludeNonBreachRooms(camp, target.Where(pair => pair.Value.Category == "supplies")
                            .Select(pair => pair.Value.GridPos));
                    }

                    if (walls != null)
                    {
                        content.ObserveStrongholdWalls(walls);
                    }

                    this.sleepingMarkers = markers.ToArray();
                }

                if (scatter != null && ReferenceEquals(target, this.trackedNodes) && ReferenceEquals(scatter, this.abyssScatter))
                {
                    var targets = scatter.Targets(areaInstance.GridWalkableData, areaInstance.TerrainMetadata.BytesPerRow);
                    var keys = new HashSet<string>();
                    foreach (var position in targets)
                    {
                        if ((uint)position.Y < heights.Length && (uint)position.X < heights[(int)position.Y].Length)
                        {
                            var height = heights[(int)position.Y][(int)position.X];
                            var key = $"abyss|scatter|{(int)position.X}|{(int)position.Y}";
                            keys.Add(key);
                            content.ObserveAbyss();
                            target[key] = new TrackedNode(position, height, "abyss", RadarSettings.AbyssPitKey) { IsEstimate = true };
                        }
                    }

                    foreach (var pair in target)
                    {
                        if (pair.Value.IsEstimate && !keys.Contains(pair.Key))
                        {
                            target.TryRemove(pair.Key, out _);
                        }
                    }
                }
            });
        }

        /// <summary>
        /// If the feature is enabled and the player is within
        /// <see cref="RadarSettings.ReachedPathDistance"/> of the target, records
        /// <paramref name="key"/> as reached for the current map instance so its path stays
        /// hidden for the rest of the map (even after the player moves away). Called during
        /// path collection, where the player position is available.
        /// </summary>
        private void MarkReachedIfClose(string key, Vector2 playerPos, Vector2 targetPos)
        {
            if (!this.Settings.HideReachedPaths || this.areaPaths.Reached.Contains(key))
            {
                return;
            }

            var threshold = this.Settings.ReachedPathDistance;
            if (Vector2.DistanceSquared(playerPos, targetPos) <= threshold * threshold)
            {
                this.areaPaths.Reached.Add(key);
            }
        }

        /// <summary>
        /// Whether a cached Abyss crack or pit estimate has been reached. Abyss entities can disappear
        /// while their tracked nodes intentionally remain cached, so this uses the node's stable
        /// position key and the per-area reached set to keep both its icon and path retired after
        /// leaving and returning to the same map instance.
        /// </summary>
        private bool IsAbyssNodeReached(string key, Vector2 playerPos, Vector2 nodePos)
        {
            if (this.areaPaths.Reached.Contains(key))
            {
                return true;
            }

            var threshold = this.Settings.ReachedPathDistance;
            if (Vector2.DistanceSquared(playerPos, nodePos) > threshold * threshold)
            {
                return false;
            }

            this.areaPaths.Reached.Add(key);
            return true;
        }

        /// <summary>
        /// Whether a Runestone Encounter's socket-count label should be hidden because the player
        /// has gotten close to it. Gated by <see cref="RadarSettings.HideRunestoneSocketsWhenNear"/>
        /// and uses the single <see cref="RadarSettings.ReachedPathDistance"/>. Remembered per map
        /// (its own key namespace in the reached set), independent of path hiding.
        /// </summary>
        private bool IsRunestoneSocketHidden(uint entityId, Vector2 playerPos, Vector2 runestonePos)
        {
            if (!this.Settings.HideRunestoneSocketsWhenNear)
            {
                return false;
            }

            var key = $"rune-socket|{entityId}";
            if (this.areaPaths.Reached.Contains(key))
            {
                return true;
            }

            var threshold = this.Settings.ReachedPathDistance;
            if (Vector2.DistanceSquared(playerPos, runestonePos) <= threshold * threshold)
            {
                this.areaPaths.Reached.Add(key);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Smart path computation with optional partial recompute.
        /// If segments > 0 and a previous path exists, only recomputes the first
        /// N segments and splices the tail of the old path.
        /// </summary>
        private static List<Vector2>? ComputePath(
            byte[] walkableData,
            int bytesPerRow,
            Vector2 playerPos,
            Vector2 targetPos,
            HashSet<(int, int)>? doorOverrides,
            List<Vector2>? previousPath,
            int segments,
            float maxDistance = Pathfinder.DefaultMaxDistance)
        {
            // Full recompute if segments is 0, no previous path, or path is too short
            if (segments <= 0 || previousPath == null || previousPath.Count <= segments + 1)
            {
                var lineResult = LineWalker.CheckLine(walkableData, bytesPerRow, playerPos, targetPos, doorOverrides);
                if (lineResult.IsClear)
                {
                    return new List<Vector2> { playerPos, targetPos };
                }

                return Pathfinder.FindPath(walkableData, bytesPerRow, playerPos, targetPos, doorOverrides, maxDistance: maxDistance);
            }

            // Partial recompute: path from player to old path point N, then splice
            var splicePoint = previousPath[segments];
            var partialPath = Pathfinder.FindPath(walkableData, bytesPerRow, playerPos, splicePoint, doorOverrides, maxDistance: maxDistance);

            if (partialPath == null || partialPath.Count == 0)
            {
                // Partial path failed â€” fall back to full recompute
                var lineResult = LineWalker.CheckLine(walkableData, bytesPerRow, playerPos, targetPos, doorOverrides);
                if (lineResult.IsClear)
                {
                    return new List<Vector2> { playerPos, targetPos };
                }

                return Pathfinder.FindPath(walkableData, bytesPerRow, playerPos, targetPos, doorOverrides, maxDistance: maxDistance);
            }

            // Splice: partial path + tail of old path (skip the splice point to avoid duplicate)
            var result = new List<Vector2>(partialPath.Count + previousPath.Count - segments);
            result.AddRange(partialPath);
            for (var i = segments + 1; i < previousPath.Count; i++)
            {
                result.Add(previousPath[i]);
            }

            return result;
        }

        private IEnumerator<Wait> ClearCachesAndUpdateAreaInfo()
        {
            while (true)
            {
                yield return new Wait(RemoteEvents.AreaChanged);
                this.RefreshAreaInfo();
            }
        }

        private void RefreshAreaIfIdentityChanged()
        {
            var instance = Core.States.InGameStateObject.CurrentAreaInstance;
            if (instance.Address == IntPtr.Zero ||
                (instance.Address == this.observedAreaInstanceAddress &&
                 instance.AreaHash == this.observedAreaHash))
            {
                return;
            }

            Console.WriteLine(
                $"[Radar] Area identity changed to 0x{instance.Address.ToInt64():X} " +
                $"(hash {instance.AreaHash}); refreshing map caches.");
            this.RefreshAreaInfo();
        }

        private void RefreshAreaInfo()
        {
            this.CleanUpRadarPluginCaches();
            var instance = Core.States.InGameStateObject.CurrentAreaInstance;
            this.observedAreaInstanceAddress = instance.Address;
            this.observedAreaHash = instance.AreaHash;
            this.currentAreaName = Core.States.InGameStateObject.CurrentWorldInstance.AreaDetails.Id;
            if (this.UsesSquareBossArena &&
                instance.TgtTilesLocations.TryGetValue(ForcedBlankTile, out var blanks) &&
                FindSquareBossArena(blanks) is { } center &&
                LineWalker.IsWalkable(instance.GridWalkableData, instance.TerrainMetadata.BytesPerRow, (int)center.X, (int)center.Y))
            {
                this.squareBossArena = [center];
            }
            this.Settings.ImportantTgts.TryGetValue(this.currentAreaName, out var defaults);
            this.entityPois = new(defaults);
            this.SwitchReachedPathsToCurrentArea();
            this.LogBossArenaTgtMatches();
        }

        private void LogBossArenaTgtMatches()
        {
            var currentAreaInstance = Core.States.InGameStateObject.CurrentAreaInstance;
            Console.WriteLine($"BossArena: area={this.currentAreaName}, TgtTilesLocations count={currentAreaInstance.TgtTilesLocations.Count}, BossArenaTgts count={this.Settings.BossArenaTgts.Count}");
            foreach (var bossTgt in this.Settings.BossArenaTgts)
            {
                if (currentAreaInstance.TgtTilesLocations.ContainsKey(bossTgt.Key))
                {
                    Console.WriteLine($"  BossArena MATCH: \"{bossTgt.Key}\"");
                }
            }
        }

        private IEnumerator<Wait> OnMove()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.OnMoved);
                this.UpdateMiniMapDetails();
                this.UpdateLargeMapDetails();
                if (this.Settings.MakeCullWindowFullScreen)
                {
                    this.Settings.CullWindowPos = Vector2.Zero;

                    this.Settings.CullWindowSize.X = Core.Process.WindowArea.Size.Width;
                    this.Settings.CullWindowSize.Y = Core.Process.WindowArea.Size.Height;
                    this.skipOneSettingChange = false;
                }
                else if (this.skipOneSettingChange)
                {
                    this.skipOneSettingChange = false;
                }
                else
                {
                    this.Settings.ModifyCullWindow = true;
                }
            }
        }

        private IEnumerator<Wait> OnClose()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.OnClose);
                this.SwitchPathHistory(string.Empty);
                this.skipOneSettingChange = true;
                this.CleanUpRadarPluginCaches();
            }
        }

        private IEnumerator<Wait> OnForegroundChange()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.OnForegroundChanged);
                this.UpdateMiniMapDetails();
                this.UpdateLargeMapDetails();
            }
        }

        private void UpdateMiniMapDetails()
        {
            // Scale the base-resolution diagonal with the window height so that
            // the world-to-pixel ratio tracks the game's own vertical scaling.
            // Changing only the window width does not affect the map scale.
            var map = Core.States.InGameStateObject.GameUi.MiniMap;
            var baseRes = GameOffsets.Objects.UiElement.UiElementBaseFuncs.BaseResolution;
            var baseDiag = Math.Sqrt((baseRes.X * baseRes.X) + (baseRes.Y * baseRes.Y));
            this.miniMapDiagonalLength = baseDiag * map.Size.Y / baseRes.Y;
        }

        private void UpdateLargeMapDetails()
        {
            var map = Core.States.InGameStateObject.GameUi.LargeMap;
            var baseRes = GameOffsets.Objects.UiElement.UiElementBaseFuncs.BaseResolution;
            var baseDiag = Math.Sqrt((baseRes.X * baseRes.X) + (baseRes.Y * baseRes.Y));
            this.largeMapDiagonalLength = baseDiag * map.Size.Y / baseRes.Y;
        }

        private void RemoveMapTexture()
        {
            this.walkableMapTexture = IntPtr.Zero;
            this.walkableMapDimension = Vector2.Zero;
            this.nextMapTextureAttemptTime = 0;
            Core.Overlay.RemoveImage("walkable_map");
        }

        // AreaChanged can arrive during loading. Build on a drawable frame and retry
        // missing terrain without clearing paths or waiting for another area change.
        private void EnsureMapTexture()
        {
            if (!this.Settings.DrawWalkableMap || this.walkableMapTexture != IntPtr.Zero)
            {
                return;
            }

            var now = Environment.TickCount64;
            if (now < this.nextMapTextureAttemptTime)
            {
                return;
            }

            var firstAttempt = this.nextMapTextureAttemptTime == 0;
            this.nextMapTextureAttemptTime = now + 1000;
            var instance = Core.States.InGameStateObject.CurrentAreaInstance;
            var gridHeightData = instance.GridHeightData;
            var mapWalkableData = instance.GridWalkableData;
            var bytesPerRow = instance.TerrainMetadata.BytesPerRow;
            var worldToGridHeightMultiplier = instance.WorldToGridConvertor * 2f;
            if (bytesPerRow <= 0 || mapWalkableData == null || mapWalkableData.Length == 0 ||
                gridHeightData == null || gridHeightData.Length == 0)
            {
                // Log only once for areas with no terrain (e.g. Sekhemas).
                if (!firstAttempt)
                {
                    return;
                }

                var meta = instance.TerrainMetadata;
                Console.WriteLine(
                    $"[Radar] No terrain data for area {instance.AreaHash}. " +
                    $"TotalTiles=({meta.TotalTiles.X},{meta.TotalTiles.Y}) " +
                    $"BytesPerRow={meta.BytesPerRow} " +
                    $"WalkableLen={mapWalkableData?.Length ?? -1} " +
                    $"HeightLen={gridHeightData?.Length ?? -1} " +
                    $"TileHeightMul={meta.TileHeightMultiplier}");
                return;
            }

            var mapEdgeDetector = new MapEdgeDetector(mapWalkableData, bytesPerRow);
            var imageWidth = bytesPerRow * 2;
            var imageHeight = mapEdgeDetector.TotalRows;

            // Guard against enormous images (e.g. procedurally generated areas)
            if (imageWidth <= 0 || imageHeight <= 0 ||
                (long)imageWidth * imageHeight > 200_000_000)
            {
                return;
            }

            using var image = new SKBitmap(imageWidth, imageHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            image.Erase(SKColors.Transparent);
            var color = ImGui.ColorConvertFloat4ToU32(this.Settings.WalkableMapColor);
            Parallel.For(0, gridHeightData.Length, y =>
            {
                var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(image.GetPixelSpan());
                for (var x = 1; x < gridHeightData[y].Length - 1; x++)
                {
                    if (!mapEdgeDetector.IsBorder(x, y))
                    {
                        continue;
                    }

                    var height = (int)(gridHeightData[y][x] / worldToGridHeightMultiplier);
                    var imageX = x - height;
                    var imageY = y - height;

                    if (mapEdgeDetector.IsInsideMapBoundary(imageX, imageY))
                    {
                        pixels[(imageY * imageWidth) + imageX] = color;
                    }
                }
            });
#if DEBUG
            using (var file = File.Create(Path.Combine(this.DllDirectory,
                       $"current_map_{Core.States.InGameStateObject.CurrentAreaInstance.AreaHash}.jpeg")))
            {
                image.Encode(file, SKEncodedImageFormat.Jpeg, 90);
            }
#endif
            this.walkableMapDimension = new Vector2(imageWidth, imageHeight);
            var longestSide = Math.Max(imageWidth, imageHeight);
            using var resized = longestSide > 8192
                ? image.Resize(
                    new SKSizeI(Math.Max(1, (int)(imageWidth * 8192L / longestSide)),
                                Math.Max(1, (int)(imageHeight * 8192L / longestSide))),
                    new SKSamplingOptions(SKFilterMode.Linear))
                    ?? throw new InvalidOperationException("Failed to resize the walkable map.")
                : null;
            Core.Overlay.AddOrGetImagePointer("walkable_map", resized ?? image, false, out var t);
            this.walkableMapTexture = t;
        }

        private IconPicker RarityToIconMapping(
            Rarity rarity,
            IconPicker normalMonsterIcon,
            IconPicker magicMonsterIcon,
            IconPicker rareMonsterIcon,
            IconPicker uniqueMonsterIcon)
        {
            return rarity switch
            {
                Rarity.Magic => magicMonsterIcon,
                Rarity.Rare => rareMonsterIcon,
                Rarity.Unique => uniqueMonsterIcon,
                _ => normalMonsterIcon,
            };
        }

        private Vector2 GetTextHalfSize(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return Vector2.Zero;
            }

            if (!this.textHalfSizeCache.TryGetValue(text, out var size))
            {
                size = ImGui.CalcTextSize(text) / 2;
                this.textHalfSizeCache[text] = size;
            }

            return size;
        }

        private string DelveChestPathToIcon(string path)
        {
            return path.Replace(this.delveChestStarting, null, StringComparison.Ordinal);
        }

        private void DrawEntityPathEnding(string path, ImDrawListPtr fgDraw, Vector2 pos)
        {
            var lastIndex = path.LastIndexOf('/') + 1;
            if (lastIndex < 0 || lastIndex >= path.Length)
            {
                lastIndex = 0;
            }

            var displayName = path.AsSpan(lastIndex, path.Length - lastIndex);
            var pNameSizeH = ImGui.CalcTextSize(displayName) / 2;
            fgDraw.AddRectFilled(pos - pNameSizeH, pos + pNameSizeH,
                ImGuiHelper.Color(0, 0, 0, 200));
            fgDraw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), pos - pNameSizeH,
                ImGuiHelper.Color(255, 128, 128, 255), displayName);

        }

        private void AddNewPOIWidget()
        {
            var tgttilesInArea = Core.States.InGameStateObject.CurrentAreaInstance.TgtTilesLocations;
            ImGui.InputText(this.PluginText.Label("poi.area_name", "Area Name", "RadarPoiAreaName"), ref this.currentAreaName, 200, ImGuiInputTextFlags.ReadOnly);
            ImGui.NewLine();
            ImGui.InputInt(this.PluginText.Label("poi.max_frequency_filter", "Filter on Max POI frenquency", "RadarPoiMaxFrequencyFilter"), ref this.Settings.POIFrequencyFilter);
            ImGui.InputText(this.PluginText.Label("poi.filter_text", "Filter by text", "RadarPoiFilterText"), ref this.tmpTileFilter, 200);
            if (ImGui.InputInt(this.PluginText.Title("poi.select_by_index", "Select POI via Index", "tgtSelectorCounter"), ref this.tmpTgtSelectionCounter) &&
                this.tmpTgtSelectionCounter < tgttilesInArea.Keys.Count)
            {
                this.tmpTileName = tgttilesInArea.Keys.ElementAt(this.tmpTgtSelectionCounter);
            }

            ImGui.NewLine();
            if (ImGuiHelper.IEnumerableComboBox<string>(this.PluginText.Label("poi.path", "POI Path", "RadarPoiPath"),
                tgttilesInArea.Keys.Where(k => string.IsNullOrEmpty(this.tmpTileFilter) ||
                k.Contains(this.tmpTileFilter, StringComparison.OrdinalIgnoreCase)),
                ref this.tmpTileName))
            {
                Console.WriteLine($"POI Path selected: {this.tmpTileName}");
            }
            ImGui.InputText(this.PluginText.Label("poi.display_name", "POI Display Name", "RadarPoiDisplayName"), ref this.tmpDisplayName, 200);
            ImGui.Checkbox(this.PluginText.Label("poi.add_all_areas", "Add for all Areas", "RadarPoiAddAllAreas"), ref this.addTileForAllAreas);
            ImGui.SameLine();
            if (ImGui.Button(this.PluginText.Label("button.add_poi", "Add POI", "RadarAddPoi")))
            {
                var key = this.addTileForAllAreas ? "common" : this.currentAreaName;
                if (!string.IsNullOrEmpty(key) &&
                    !string.IsNullOrEmpty(this.tmpTileName) &&
                    !string.IsNullOrEmpty(this.tmpDisplayName))
                {
                    if (!this.Settings.ImportantTgts.ContainsKey(key))
                    {
                        this.Settings.ImportantTgts[key] = new();
                    }

                    this.Settings.ImportantTgts[key]
                        [this.tmpTileName] = this.tmpDisplayName;
                    this.importantTgtsEdited = true;

                    this.tmpTileName = string.Empty;
                    this.tmpDisplayName = string.Empty;
                }
            }
        }

        private void ShowPOIWidget()
        {
            if (ImGui.TreeNode(this.PluginText.Title("poi.common_all_areas", "Important Terrain POIs common for all Areas", "RadarPoiCommonAllAreas")))
            {
                if (this.Settings.ImportantTgts.ContainsKey("common"))
                {
                    foreach (var tgt in this.Settings.ImportantTgts["common"])
                    {
                        if (ImGui.SmallButton(this.PluginText.Label("button.delete", "Delete", tgt.Key)))
                        {
                            this.Settings.ImportantTgts["common"].Remove(tgt.Key);
                            this.importantTgtsEdited = true;
                        }

                        ImGui.SameLine();
                        ImGui.Text(this.PluginText.F("poi.entry", "POI Path: {0}, Display: {1}", tgt.Key, tgt.Value));
                        ImGuiHelper.ToolTip(this.PluginText.T("poi.modify.tooltip", "Click me to Modify."));
                        if (ImGui.IsItemClicked())
                        {
                            this.tmpTileName = tgt.Key;
                            this.tmpDisplayName = tgt.Value;
                        }
                    }
                }

                ImGui.TreePop();
            }

            if (ImGui.TreeNode(this.PluginText.Title("poi.in_area", $"Important Terrain POIs in Area: {this.currentAreaName}", "import_time_in_area")))
            {
                if (this.Settings.ImportantTgts.ContainsKey(this.currentAreaName))
                {
                    foreach (var tgt in this.Settings.ImportantTgts[this.currentAreaName])
                    {
                        if (ImGui.SmallButton(this.PluginText.Label("button.delete", "Delete", tgt.Key)))
                        {
                            this.Settings.ImportantTgts[this.currentAreaName].Remove(tgt.Key);
                            this.importantTgtsEdited = true;
                        }

                        ImGui.SameLine();
                        ImGui.Text(this.PluginText.F("poi.entry", "POI Path: {0}, Display: {1}", tgt.Key, tgt.Value));
                        ImGuiHelper.ToolTip(this.PluginText.T("poi.modify.tooltip", "Click me to Modify."));
                        if (ImGui.IsItemClicked())
                        {
                            this.tmpTileName = tgt.Key;
                            this.tmpDisplayName = tgt.Value;
                        }
                    }
                }

                ImGui.TreePop();
            }
        }

        private void CleanUpRadarPluginCaches()
        {
            this.delveChestCache.Clear();
            this.textHalfSizeCache.Clear();
            this.poiIndexHalfSizeCache.Clear();
            this.poiSnapshot.Clear();
            Interlocked.Exchange(ref this.poiPathCache, new());
            this.nextPoiRecomputeTime = 0;
            this.nextPoiFullRecomputeTime = 0;
            this.pendingPathTask = null;
            this.entityPathCache.Clear();
            this.nextEntityRecomputeTime = 0;
            this.nextEntityFullRecomputeTime = 0;
            this.pendingEntityPathTask = null;
            this.entityPathSnapshot.Clear();
            this.tileIconPathCache.Clear();
            this.tileIconPathSnapshot.Clear();
            this.RemoveMapTexture();
            this.currentAreaName = string.Empty;
            this.squareBossArena = null;
            this.entityPois = new(null);
            this.observedAreaInstanceAddress = IntPtr.Zero;
            this.observedAreaHash = string.Empty;
        }

        private bool IsLocalCoopActive(Render playerRender, bool hasOtherPlayer)
        {
            if (!this.Settings.AutoDetectCoopMode)
            {
                return this.Settings.EnableCoopMode;
            }

            if (!Core.GHSettings.EnableControllerMode || !hasOtherPlayer)
            {
                return false;
            }

            var worldData = Core.States.InGameStateObject.CurrentWorldInstance;
            if (worldData == null || worldData.Address == IntPtr.Zero)
            {
                return false;
            }

            var screenPos = worldData.WorldToScreen(playerRender.WorldPosition, playerRender.TerrainHeight);
            if (screenPos == Vector2.Zero)
            {
                return false;
            }

            var screenCenter = new Vector2(
                Core.Process.WindowArea.Width / 2f,
                Core.Process.WindowArea.Height / 2f);
            return Vector2.Distance(screenPos, screenCenter) > 35f;
        }
    }
}
