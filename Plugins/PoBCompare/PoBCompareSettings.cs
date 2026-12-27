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
    }
}
