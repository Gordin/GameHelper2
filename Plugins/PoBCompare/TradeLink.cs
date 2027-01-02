// <copyright file="TradeLink.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.Linq;
    using System.Text.Json;

    /// <summary>
    ///     Opens the official trade site with a search for Timeless Jewels by their number. Only the
    ///     browser asks the site, and only after a click. Nothing is bought or sent from here.
    /// </summary>
    internal static class TradeLink
    {
        public const string DefaultLeague = "Conquerors of Wraeclast";

        // The number belongs to one of several names on the jewel. Every name is a filter of its own,
        // and the site allows about ten filters without a login (tried on 2027-01-02: 10 yes, 15 no).
        private static readonly Dictionary<int, (string Name, int[] Lines)> Jewels = new()
        {
            [6] = ("Heroic Tragedy", [21, 22, 23]),
            [7] = ("Undying Hate", [24, 25, 26, 27, 28]),
        };

        public static bool Knows(int kind) => Jewels.ContainsKey(kind);

        /// <summary>Numbers that fit into one search. The setting counts for three names, more names leave room for fewer.</summary>
        public static int PerSearch(int kind, int setting) =>
            Math.Max(1, (int)Math.Round(Math.Clamp(setting, 1, 40) * 3.0 / Jewels[kind].Lines.Length));

        public static int[][] Searches(int kind, int[] seeds, int setting) => seeds.Chunk(PerSearch(kind, setting)).ToArray();

        public static string Build(string league, int kind, IEnumerable<int> seeds)
        {
            var (name, lines) = Jewels[kind];
            var query = new
            {
                query = new
                {
                    status = new { option = "securable" },
                    name,
                    type = "Timeless Jewel",
                    stats = new[]
                    {
                        new
                        {
                            type = "count",
                            value = new { min = 1 },
                            filters = seeds.SelectMany(s => lines.Select(l =>
                                new { id = $"explicit.stat_3418580811|{l}", value = new { min = s, max = s } })).ToArray(),
                        },
                    },
                },
                sort = new { price = "asc" },
            };
            var place = Uri.EscapeDataString(string.IsNullOrWhiteSpace(league) ? DefaultLeague : league.Trim());
            return $"https://www.pathofexile.com/trade2/search/poe2/{place}?q={Uri.EscapeDataString(JsonSerializer.Serialize(query))}";
        }

        /// <summary>Returns false when Windows has no browser for it.</summary>
        public static bool Open(string url)
        {
            try
            {
                using var started = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                return false;
            }
        }
    }
}
