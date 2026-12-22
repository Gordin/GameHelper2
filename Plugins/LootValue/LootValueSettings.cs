// <copyright file="LootValueSettings.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace LootValue
{
    using System.Numerics;
    using GameHelper.Plugin;

    /// <summary>Corner position for item price labels inside inventory/stash/ritual slots.</summary>
    public enum SlotPricePosition
    {
        BottomLeft = 0,
        BottomRight = 1,
        TopLeft = 2,
        TopRight = 3,
    }

    /// <summary>Placement of price chips relative to ground item labels.</summary>
    public enum GroundPricePosition
    {
        Right = 0,
        Left = 1,
        Top = 2,
        Bottom = 3,
    }

    /// <summary>Hold hotkey behavior (inspired by NinjaPricer).</summary>
    public enum HoldHotkeyMode
    {
        HideWhileHeld = 0,
        ShowWhileHeld = 1,
    }

    /// <summary>
    /// <see cref="LootValue"/> plugin settings.
    /// </summary>
    public sealed class LootValueSettings : IPSettings
    {
        /// <summary>Draw value labels over dropped items on the ground.</summary>
        public bool ShowOverlay = true;

        /// <summary>Draw value labels over items in the open stash panel.</summary>
        public bool ShowStashOverlay = true;

        /// <summary>Draw value labels over items in the open inventory panel.</summary>
        public bool ShowInventoryOverlay = false;

        /// <summary>Draw value labels over items in the open Ritual reward window.</summary>
        public bool ShowRitualOverlay = true;

        /// <summary>Draw owned-stack values in the Currency Exchange item list.</summary>
        public bool ShowCurrencyExchangeOverlay = true;

        /// <summary>Draw value labels over items in Reward Chests (GenericItemContainer, e.g. War Spoils).</summary>
        public bool ShowRewardChestOverlay = true;

        /// <summary>Optional comma-separated UI path from GameUi for Reward Chests (empty = auto-discover).</summary>
        public string RewardChestUiPath = string.Empty;

        /// <summary>Draw value labels directly on the in-game Runeshape Combinations panel.</summary>
        public bool ShowRuneshapeOverlay = true;

        /// <summary>Placement of price chips relative to Runeshape reward rows.</summary>
        public GroundPricePosition RuneshapePricePosition = GroundPricePosition.Right;

        /// <summary>Horizontal pixel offset for Runeshape overlay price chips.</summary>
        public float RuneshapeOffsetX = -8f;

        /// <summary>Vertical pixel offset for Runeshape overlay price chips.</summary>
        public float RuneshapeOffsetY = 0f;

        /// <summary>Show a standalone movable Runeshape combinations window.</summary>
        public bool ShowRuneshapeWindow = false;

        /// <summary>Hide the standalone Runeshape window while hovering over it.</summary>
        public bool RuneshapeWindowHideOnHover = false;

        /// <summary>Background opacity of the standalone Runeshape window (0.1 - 1.0).</summary>
        public float RuneshapeWindowAlpha = 0.85f;

        /// <summary>Show a color accent marker per row in the Runeshape window.</summary>
        public bool RuneshapeShowColorMarker = true;

        /// <summary>Show the best priced reward summary at the top of the Runeshape window.</summary>
        public bool RuneshapeShowBestReward = true;

        /// <summary>Show quantity (e.g. 3x) in the Runeshape window.</summary>
        public bool RuneshapeShowRewardQty = true;

        /// <summary>Show price in the Runeshape window.</summary>
        public bool RuneshapeShowRewardPrice = true;

        /// <summary>Optional comma-separated UI path from GameUi for Runeshape Combinations (empty = auto-discover by title).</summary>
        public string RuneshapeUiPath = string.Empty;

        /// <summary>Comma-separated title keywords used to auto-detect the Runeshape panel.</summary>
        public string RuneshapeTitleKeywords = "Runeshape,Runic Inscriptions,Рунотворческие комбинации,Рунотворчество,Рунные формы,Рунные начертания,Рунные надписи,Руншейп,Комбинации рун";

        /// <summary>Toggle hotkey VK code for the standalone Runeshape window (0 = disabled).</summary>
        public int RuneshapeWindowToggleHotkeyVk = 0;

        /// <summary>Hide all value overlays while the game is not the foreground window.</summary>
        public bool HideWhenGameInBackground = true;

        /// <summary>Hide stash and inventory labels while an item slot is hovered.</summary>
        public bool HideSlotPricesOnHover = true;

        /// <summary>Draw item-slot discovery diagnostics.</summary>
        public bool ShowSlotDebugInfo = false;

        /// <summary>Anchor value chips to the game's loot labels (avoids overlap when items pile up)
        /// instead of drawing free-floating world-space labels over each drop. Default mode.</summary>
        public bool AnchorToLootTags = true;

        /// <summary>Price source: <see cref="PoeNinjaPriceFetcher.SourcePoeNinja"/> or <see cref="PoeNinjaPriceFetcher.SourcePoe2Scout"/>.</summary>
        public int PriceSource = PoeNinjaPriceFetcher.SourcePoe2Scout;

        /// <summary>PoE2 league name for price lookups.</summary>
        internal const string DefaultLeague = "Conquerors of Wraeclast";
        public string League = DefaultLeague;

        /// <summary>Version marker for one-time default-league migrations.</summary>
        public int? LeagueMigrationVersion;

        /// <summary>Automatic price refresh interval in minutes.</summary>
        public int RefreshIntervalMin = 5;

        /// <summary>Display currency: 0 = Divine, 1 = Exalted, 2 = Chaos.</summary>
        public int DisplayCurrency = 1;

        /// <summary>Skip labeling the currently selected base currency itself (e.g. "Divine Orb" when showing in div).</summary>
        public bool HideSelectedCurrencySelfPrice = true;

        /// <summary>Minimum value (in Exalted) for a drop to get a label. Hides chaff.</summary>
        public float MinValueEx = 1f;

        /// <summary>Minimum value (in Divine) when DisplayCurrency == 0. 0 disables the per-currency override.</summary>
        public float MinValueDivine = 0f;

        /// <summary>Minimum value (in Chaos) when DisplayCurrency == 2. 0 disables the per-currency override.</summary>
        public float MinValueChaos = 0f;

        /// <summary>Value (in Exalted) at/above which a label is drawn in the highlight color.</summary>
        public float HighlightMinEx = 10f;

        /// <summary>Use tiered NinjaPricer-style colors (gold &gt;= 1 div, white &gt;= 0.1 div, gray &lt; 0.1 div).</summary>
        public bool UseTieredPriceColors = true;

        /// <summary>Reveal unidentified uniques by name (resolved from their icon art).</summary>
        public bool RevealUnidentifiedUniques = true;

        /// <summary>Show a diagnostics window: the ground-item detection funnel + sample reads + perf timings.</summary>
        public bool DiagnosticsMode = false;

        /// <summary>Font size (pixels) for normal value labels.</summary>
        public float FontSize = 16f;

        /// <summary>Font size (pixels) for highlighted (high-value) labels.</summary>
        public float HighlightFontSize = 22f;

        /// <summary>Render highlighted labels bold (faux-bold via offset double-draw).</summary>
        public bool HighlightBold = true;

        /// <summary>Vertical pixel offset of the label from the item's world anchor.</summary>
        public float OffsetY = -10f;

        /// <summary>Where to draw price chips relative to ground item labels.</summary>
        public GroundPricePosition GroundPricePosition = GroundPricePosition.Right;

        /// <summary>Where to draw price labels inside stash/inventory/ritual slots.</summary>
        public SlotPricePosition SlotPricePosition = SlotPricePosition.BottomLeft;

        /// <summary>Automatically shrink slot font size so long values fit inside the slot rectangle.</summary>
        public bool AdaptiveSlotFontSize = true;

        /// <summary>Font scale for stash and inventory labels.</summary>
        public float SlotFontScale = 1f;

        /// <summary>Horizontal pixel offset for stash and inventory labels.</summary>
        public float SlotOffsetX = 5f;

        /// <summary>Vertical pixel offset for stash and inventory labels.</summary>
        public float SlotOffsetY = -5f;

        /// <summary>Smooth label motion with a velocity-tracking (alpha-beta) filter so labels don't jitter
        /// while moving. Unlike a plain low-pass it has no steady-state lag during constant movement.
        /// Applies to both world-space and loot-label modes.</summary>
        public bool InterpolatePosition = true;

        /// <summary>Filter responsiveness, 1-1000 (= alpha x1000). Lower = smoother / more jitter rejection
        /// (still no motion lag thanks to velocity tracking); 1000 = effectively raw.</summary>
        public int InterpolationRate = 110;

        /// <summary>How often (ms) the item set + prices are re-detected. Positions still redraw every frame;
        /// this only controls how quickly new drops appear and how much CPU the scan uses.</summary>
        public int RescanIntervalMs = 200;

        /// <summary>How often (ms) open stash and inventory panels are rescanned and repriced.</summary>
        public int SlotRescanIntervalMs = 750;

        /// <summary>Virtual-key code for the overlay hold hotkey (0 = disabled). Supports keyboard and mouse buttons.</summary>
        public int HoldHotkeyVk = 0;

        /// <summary>Whether HoldHotkeyVk hides overlays while held or shows them only while held.</summary>
        public HoldHotkeyMode HoldHotkeyMode = HoldHotkeyMode.HideWhileHeld;

        /// <summary>Normal label text color (RGBA 0-1).</summary>
        public Vector4 TextColor = new Vector4(1f, 235f / 255f, 140f / 255f, 1f);

        /// <summary>Highlight label text color (RGBA 0-1) for high-value drops.</summary>
        public Vector4 HighlightColor = new Vector4(0.4f, 1f, 0.4f, 1f);
    }
}