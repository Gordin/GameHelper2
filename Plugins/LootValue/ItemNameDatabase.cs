using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LootValue
{
    /// <summary>
    /// Translates item names to English, which is what the price sources use.
    /// The metadata path of an item is the same in every client language, so it is the primary key.
    /// Data: https://github.com/repoe-fork/poe2 (exported game files).
    /// </summary>
    internal static class ItemNameDatabase
    {
        private const string BaseUrl = "https://raw.githubusercontent.com/repoe-fork/poe2/master/data/";

        // Add more folder names here (German, French, ...) to support other client languages.
        private static readonly string[] Languages = { "Russian" };

        private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(24);

        private sealed class Snapshot
        {
            public Dictionary<string, string> ByPath { get; set; } = new();
            public Dictionary<string, string> ByLocalizedName { get; set; } = new();
        }

        // Replaced as a whole and never modified after that, so readers need no lock.
        private static volatile Snapshot current = new();
        private static bool isLoading;

        public static int Count => current.ByPath.Count;

        public static void Initialize(string pluginDirectory)
        {
            if (isLoading) return;
            isLoading = true;
            var cachePath = Path.Combine(pluginDirectory, "item_names.json");
            Task.Run(() => LoadAsync(cachePath));
        }

        /// <summary>English base name for a metadata path, or <paramref name="fallback"/> if unknown.</summary>
        public static string EnglishByPath(string? itemPath, string fallback)
        {
            return !string.IsNullOrEmpty(itemPath) && current.ByPath.TryGetValue(itemPath, out var name)
                ? name
                : fallback;
        }

        /// <summary>English name for on-screen text, or the text itself if unknown.</summary>
        public static string EnglishByName(string localizedName)
        {
            return current.ByLocalizedName.TryGetValue(NormalizeName(localizedName), out var name)
                ? name
                : localizedName;
        }

        private static string NormalizeName(string name) =>
            name.Trim().ToLowerInvariant().Replace('\u00A0', ' ').Replace('ё', 'е');

        private static async Task LoadAsync(string cachePath)
        {
            try
            {
                var hasCache = false;
                if (File.Exists(cachePath))
                {
                    try
                    {
                        var cached = JsonConvert.DeserializeObject<Snapshot>(File.ReadAllText(cachePath));
                        if (cached != null && cached.ByPath.Count > 0)
                        {
                            cached.ByPath = new Dictionary<string, string>(cached.ByPath, StringComparer.OrdinalIgnoreCase);
                            current = cached;
                            hasCache = true;
                        }
                    }
                    catch (Exception error)
                    {
                        Console.WriteLine($"[LootValue] Item name cache is unreadable: {error.Message}");
                    }
                }

                if (hasCache && DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath) < CacheLifetime) return;

                var fresh = await DownloadAsync().ConfigureAwait(false);
                current = fresh;
                File.WriteAllText(cachePath, JsonConvert.SerializeObject(fresh));
            }
            catch (Exception error)
            {
                // A stale cache, if one was loaded, stays in use.
                Console.WriteLine($"[LootValue] Failed to load item names: {error.Message}");
            }
            finally
            {
                isLoading = false;
            }
        }

        private static async Task<Snapshot> DownloadAsync()
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            http.DefaultRequestHeaders.Add("User-Agent", "LootValue-GameHelper-Plugin");

            var snapshot = new Snapshot
            {
                ByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            };

            var english = JObject.Parse(await http.GetStringAsync(BaseUrl + "base_items.json").ConfigureAwait(false));
            foreach (var item in english.Properties())
            {
                var name = item.Value["name"]?.ToString();
                if (!string.IsNullOrWhiteSpace(name)) snapshot.ByPath[item.Name] = name;
            }

            // Names shared by two different items cannot be translated safely by text alone.
            var ambiguous = new HashSet<string>();
            foreach (var language in Languages)
            {
                var url = BaseUrl + language + "/base_items.json";
                var localized = JObject.Parse(await http.GetStringAsync(url).ConfigureAwait(false));
                foreach (var item in localized.Properties())
                {
                    var name = item.Value["name"]?.ToString();
                    if (string.IsNullOrWhiteSpace(name) || !snapshot.ByPath.TryGetValue(item.Name, out var englishName))
                        continue;

                    var key = NormalizeName(name);
                    if (snapshot.ByLocalizedName.TryGetValue(key, out var existing) && existing != englishName)
                        ambiguous.Add(key);
                    else
                        snapshot.ByLocalizedName[key] = englishName;
                }
            }

            foreach (var key in ambiguous) snapshot.ByLocalizedName.Remove(key);
            return snapshot;
        }
    }
}
