// <copyright file="PoBCompareSettings.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using GameHelper.Plugin;

    /// <summary>Source build and hover preferences for PoB comparisons.</summary>
    public sealed class PoBCompareSettings : IPSettings
    {
        /// <summary>Last detected or manually selected PoB2 folder. An empty path enables discovery.</summary>
        public string PobPath = string.Empty;

        /// <summary>Saved build XML. An empty path selects the newest save.</summary>
        public string BuildPath = string.Empty;

        public bool LiveSync = true;
        public bool ComparePassives = true;
        public bool ExportLiveBuild;
        public int HoverDelayMs = 150;
        public int FontSize = 16;

        /// <summary>Rank unallocated passives while the character tree is open.</summary>
        public bool ShowPower = true;
        public string PowerStat = "FullDPS";
        public int PowerPoints = 8;
        public int PowerMarkers = 10;
        public bool PowerSmallNodes;

        /// <summary>Points a Timeless Jewel search may spend on new passives. 0 keeps the current tree.</summary>
        public int SeedPoints = 8;

        /// <summary>0 lists every notable on its own, 1 the best plan for each number of points, 2 the best plans overall.</summary>
        public int SeedView;
        public bool SeedPerPoint;

        /// <summary>League and numbers per search for the trade site. Three numbers work without a login there.</summary>
        public string TradeLeague = TradeLink.DefaultLeague;
        public int TradeNumbers = 3;
    }
}
