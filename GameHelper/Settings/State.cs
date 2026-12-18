// <copyright file="State.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Settings
{
    using System.Collections.Generic;
    using System.IO;
    using ClickableTransparentOverlay;
    using ClickableTransparentOverlay.Win32;
    using GameHelper.Localization;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteEnums.Entity;
    using Newtonsoft.Json;

    /// <summary>
    ///     Game Helper Core Settings.
    /// </summary>
    public class State
    {
        /// <summary>
        ///     Core Setting File Information.
        /// </summary>
        [JsonIgnore]
        public static readonly FileInfo CoreSettingFile = new("configs/core_settings.json");

        /// <summary>
        ///     Plugins metadata File information.
        /// </summary>
        [JsonIgnore]
        public static readonly FileInfo PluginsMetadataFile = new("configs/plugins.json");

        /// <summary>
        ///     Folder containing all the plugins.
        /// </summary>
        [JsonIgnore]
        public static readonly DirectoryInfo PluginsDirectory = new("Plugins");

        /// <summary>
        ///     Gets a value indicating whether user wants to disable entity processing
        ///     when in town/hideout.
        /// </summary>
        public bool DisableEntityProcessingInTownOrHideout = false;

        /// <summary>
        ///     Gets a value indicating the max degree of parallelism while reading entity list
        ///     in every frame. This is added because some users wanted to limit the cpu usage
        ///     GH uses irrespective of the FPS loss.
        /// </summary>
        public int EntityReaderMaxDegreeOfParallelism = 4;

        /// <summary>
        ///     Gets the value indicating whether to disable all kind of counters and misc features
        ///     to improve the GH performance when running fully juiced + 6 man party maps.
        ///     (even 1 FPS improvement counts at this stage since ppl have 50k entities
        ///     in the network bubble)
        /// </summary>
        public bool DisableAllCounters = true;

        /// <summary>
        ///     Gets or sets a value indicating whether to hide
        ///     the performance stats window when game is in background.
        /// </summary>
        public bool HidePerfStatsWhenBg = true;

        /// <summary>
        ///     Gets or sets a value indicating wherther to show
        ///     full performance stats window or minimum one.
        /// </summary>
        public bool MinimumPerfStats = true;

        /// <summary>
        ///     Gets a value indicating whether user wants to hide the overlay on start or not.
        /// </summary>
        public bool HideSettingWindowOnStart = false;

        /// <summary>
        ///     Gets the language used by the main overlay UI.
        /// </summary>
        public OverlayLanguage UiLanguage = OverlayLanguage.English;

        /// <summary>
        ///     Gets or sets a value indicating whether the overlay is running or not.
        /// </summary>
        [JsonIgnore]
        public bool IsOverlayRunning = true;

        /// <summary>
        ///     Gets a value indicating how much time to wait between key presses.
        /// </summary>
        public int KeyPressTimeout = 80;

        /// <summary>
        ///     Gets the font pathname to load in ImGui.
        /// </summary>
        public string FontPathName = @"C:\Windows\Fonts\msyh.ttc";

        /// <summary>
        ///     Gets the font size to load in ImGui.
        /// </summary>
        public int FontSize = 18;

        /// <summary>
        ///     Gets the language that the font supports.
        /// </summary>
        public FontGlyphRangeType FontLanguage = FontGlyphRangeType.ChineseSimplifiedCommon;


        /// <summary>
        ///     Gets the custom glyph range to load from the font texture. This is useful in case
        ///     <see cref="FontGlyphRangeType"/> isn't enough. Set it to empty string to disable this
        ///     feature.
        /// </summary>
        public string FontCustomGlyphRange = string.Empty;

        /// <summary>
        ///     Gets a value indicating whether to load the bundled Universal Font instead of the
        ///     configured <see cref="FontPathName"/>. When enabled, a merged font (DejaVuSans +
        ///     the configured font + GNU Unifont over the whole BMP) is loaded so text in any
        ///     language renders across the whole overlay. Off by default (the full-BMP atlas is
        ///     large to build); <see cref="FontPathName"/>/<see cref="FontSize"/>/<see cref="FontLanguage"/>
        ///     still apply (the configured font is merged in as the priority for its language).
        /// </summary>
        public bool UniversalFont = false;

        /// <summary>
        ///     Gets or sets hotKey to show/hide the main menu.
        /// </summary>
        public VK MainMenuHotKey = VK.F12;

        /// <summary>
        ///     Gets or sets a value indicating whether
        ///     to show DataVisualization window or not.
        /// </summary>
        public bool ShowDataVisualization = false;

        /// <summary>
        ///     Gets or sets a value indicating whether
        ///     to show KrangledPassiveDetector window or not.
        /// </summary>
        public bool ShowKrangledPassiveDetector = false;

        /// <summary>
        ///     Gets or sets a value indicating whether
        ///     to show Game Ui Explorer or not.
        /// </summary>
        public bool ShowGameUiExplorer = false;

        /// <summary>
        ///     Gets or sets a value indicating whether
        ///     to show Element Finder or not.
        /// </summary>
        public bool ShowElementFinder = false;

        /// <summary>
        ///     Gets or sets a value indicating whether to show
        ///     the performance stats or not.
        /// </summary>
        public bool ShowPerfStats = false;
        
        /// <summary>
        ///     Gets or sets a value indicating whether to show PerformanceProfiler window or not.
        /// </summary>
        public bool ShowPerfProfiler = false;

        /// <summary>
        ///     Gets or sets a value indicating whether to show the Memory Read Diagnostics
        ///     window or not. While enabled, failed memory reads are recorded (incl. the ones
        ///     normally silenced) so torn reads can be distinguished from offset breakage.
        /// </summary>
        public bool ShowMemoryDiagnostics = false;

        /// <summary>
        ///     Gets or sets a value indicating whether to show the OffsetHelper window or not.
        ///     The OffsetHelper verifies (live, without Ghidra) whether the game's struct field
        ///     offsets and static-address signature patterns still hold after a patch.
        /// </summary>
        public bool ShowOffsetHelper = false;

        /// <summary>
        ///     Gets or sets a value indicating what big nearby means to the user.
        /// </summary>
        public (int Meaning, bool IsVisible, bool FollowMouse) OuterCircle = (Meaning: 70, IsVisible: false, FollowMouse: false);

        /// <summary>
        ///     Gets or sets a value indicating what small nearby means to the user.
        /// </summary>
        public (int Meaning, bool IsVisible, bool FollowMouse) InnerCircle = (Meaning: 30, IsVisible: false, FollowMouse: false);

        /// <summary>
        ///     Gets a value indicating whether user wants to load the
        ///     preload-loaded-files in hideout or not.
        /// </summary>
        public bool SkipPreloadedFilesInHideout = true;

        /// <summary>
        ///     Gets a value indicating whether user wants to close the Game Helper when
        ///     the game exit or not.
        /// </summary>
        public bool CloseWhenGameExit = true;

        /// <summary>
        ///     Gets a value indiciating if vsync is enabled or not.
        /// </summary>
        public bool Vsync = false;

        /// <summary>
        ///     Gets a value indicating what fps limit the user want.
        /// </summary>
        public int FPSLimit = 60;

        /// <summary>
        ///     Gets a value indicating if user wants to fix taskbar issue or not.
        /// </summary>
        public bool FixTaskbarNotShowing = true;

        /// <summary>
        ///     Gets a value indicating if the game input is keyboard/mouse OR PS4 controller.
        /// </summary>
        public bool EnableControllerMode = false;

        /// <summary>
        ///     Gets the party leader name.
        /// </summary>
        public string LeaderName = string.Empty;

        /// <summary>
        ///     Gets or sets hotKey to disable/enable all rendering.
        /// </summary>
        public VK DisableAllRenderingKey = VK.F9;

        /// <summary>
        ///     Gets or sets the GitHub repositories plugins are installed / updated from.
        ///     Replace (not merge) on load so the defaults never duplicate entries.
        /// </summary>
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<GameHelper.Plugin.PluginSource> PluginSources = new();

        /// <summary>
        ///     Gets or sets repositories the user removed from the list; plugins whose plugin.json
        ///     names one of them are not re-added automatically.
        /// </summary>
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<string> IgnoredPluginSources = new();

        /// <summary>
        ///     Gets or sets a value indicating whether plugin updates are checked on start (at most once a day).
        /// </summary>
        public bool AutoCheckPluginUpdates = true;

        /// <summary>
        ///     Gets or sets when plugin updates were last checked automatically (UTC).
        /// </summary>
        public System.DateTime LastPluginUpdateCheckUtc = System.DateTime.MinValue;

        /// <summary>
        ///     Gets or sets where "Check for updates" downloads the current plugin catalog (raw JSON);
        ///     empty = use only the catalog shipped with GameHelper.
        /// </summary>
        public string PluginCatalogUrl = GameHelper.Plugin.PluginCatalog.DefaultUrl;

        /// <summary>
        ///     Gets or sets hotKey to trigger Element Finder search under cursor.
        /// </summary>
        public VK ElementFinderHotKey = VK.F10;

        /// <summary>
        ///     Gets or sets the important NPC Paths.
        /// </summary>
        public List<string> SpecialNPCPaths = new();

        /// <summary>
        ///     Gets or sets the custom categories (and its defination) for monsters
        /// </summary>
        public List<(EntityFilterType filtertype, string filter, Rarity rarity, GameStats stat, int group)> PoiMonstersCategories2 = new();

        /// <summary>
        ///     Gets or sets the custom categories (and its defination) for MiscellaneousObjects in the game.
        /// </summary>
        public List<(string path, int group)> SpecialMiscObjPaths = new()
        {
            ("Metadata/MiscellaneousObjects/Expedition/ExpeditionMarker", 100),
            ("Metadata/MiscellaneousObjects/Expedition/ExpeditionRelic", 101),
            ("Metadata/Terrain/Gallows/Leagues/Expedition/Objects/Expedition", 100),
            ("Metadata/MiscellaneousObjects/Checkpoints/Checkpoint_Endgame_Boss", 102),
            ("Metadata/MiscellaneousObjects/Expedition2/Expedition2Encounter", 103),
            ("Metadata/Terrain/Leagues/Ritual/RitualRuneObject", 104),
            ("Metadata/MiscellaneousObjects/Abyss", 105),
            ("Metadata/MiscellaneousObjects/Brequel/BrequelInitiator", 106),
            ("Metadata/Terrain/Leagues/Sanctum/Objects/SanctumMote", 107),
        };

        /// <summary>
        ///     Gets or sets a list of monsters path to ignore.
        ///     The condition used is StartsWith so just provide enough to make the path unique.
        /// </summary>
        public List<string> MonstersPathsToIgnore = new()
        {
            "Metadata/Monsters/LeagueIncursionNew/Garrison/VaalTrainingDummy",
            "Metadata/Monsters/PerennialKingStage2/PerennialKingCorpseFriend",
            "Metadata/Monsters/MarakethSamdDjinn/SandDjinn",
            "Metadata/Monsters/MarakethWaterDjinn/WaterDjinn",
            "Metadata/Monsters/MarakethTimeDjinn/FireDjinn",
            "Metadata/Monsters/Monsters/LivingLightningPlayerSummoned",
            "Metadata/Monsters/Pirates/CampExplosion",
            "Metadata/Monsters/CageSkeleton/CageSkeleton",
            "Metadata/Pet",
            "Metadata/Monsters/JellfishNettler/JellyfishNettlerFlying",
            "Metadata/Monsters/MarakethSanctumTrial/Hazards/GroundSpike",
            "Metadata/Monsters/MarakethSanctumTrial/Hazards/ProjectilePortal",
        };

        /// <summary>
        ///     Gets or sets a value indiciating if user wants to process useless entities as well
        /// </summary>
        public bool ProcessAllRenderableEntities = false;

        /// <summary>
        ///     Gets a value indicating if user is running Taiwan client or not.
        /// </summary>
        public bool IsTaiwanClient = false;

        // ── Entity Staleness Fixes (toggleable) ──

        /// <summary>
        ///     When enabled, NPC entities are included in the cleanup logic
        ///     so stale/despawned NPCs are removed from the entity dictionary.
        /// </summary>
        public bool EnableNpcEntityCleanup = true;

        /// <summary>
        ///     When enabled, entities that stay invalid for many consecutive frames
        ///     are removed from the entity dictionary regardless of type.
        /// </summary>
        public bool EnableStaleEntityCleanup = true;

        /// <summary>
        ///     How many consecutive invalid frames before an entity is removed.
        /// </summary>
        public int StaleEntityFrameThreshold = 120;
    }
}
