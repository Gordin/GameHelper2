// <copyright file="PluginCatalog.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Newtonsoft.Json;
    using Utils;

    /// <summary>One plugin listed in plugin-catalog.json.</summary>
    public sealed class PluginCatalogEntry
    {
        /// <summary>Gets or sets the GitHub repository URL the plugin is released from.</summary>
        [JsonProperty("repository")]
        public string Repository { get; set; } = string.Empty;

        /// <summary>Gets or sets the plugin's directory / DLL name (lets a hand-installed copy be recognised).</summary>
        [JsonProperty("plugin")]
        public string Plugin { get; set; } = string.Empty;

        /// <summary>Gets or sets the display name.</summary>
        [JsonProperty("name")]
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets a one-line description.</summary>
        [JsonProperty("description")]
        public string Description { get; set; } = string.Empty;

        /// <summary>Gets or sets the plugin author (a single name, optional).</summary>
        [JsonProperty("author")]
        public string? Author { get; set; }
    }

    /// <summary>
    ///     The list of plugins offered for one-click install. One file, <c>GameHelper/plugin-catalog.json</c> in the
    ///     repository: a copy ships next to GameHelper.exe (works offline), and "Check for updates" downloads the
    ///     current one from <see cref="Settings.State.PluginCatalogUrl" /> into <c>configs/</c>, so plugins added to
    ///     the catalog appear without a new GameHelper release.
    /// </summary>
    public static class PluginCatalog
    {
        /// <summary>Catalog file name.</summary>
        public const string FileName = "plugin-catalog.json";

        /// <summary>Default location of the current catalog.</summary>
        public const string DefaultUrl = "https://raw.githubusercontent.com/yokkenUA/GameHelper2/main/GameHelper/plugin-catalog.json";

        private const long MaxCatalogBytes = 1024 * 1024;

        private static readonly FileInfo BundledFile = new(FileName);
        private static readonly FileInfo DownloadedFile = new(Path.Join("configs", FileName));

        /// <summary>
        ///     Reads the last downloaded catalog, or the shipped one when nothing was downloaded yet (or it is unreadable).
        /// </summary>
        /// <returns>The catalog entries (empty when there is none).</returns>
        public static IReadOnlyList<PluginCatalogEntry> LoadLocal()
        {
            foreach (var file in new[] { DownloadedFile, BundledFile })
            {
                try
                {
                    file.Refresh();
                    if (file.Exists && Parse(File.ReadAllText(file.FullName)) is { } entries)
                    {
                        return entries;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warning($"Reading {file.FullName} failed: {ex.Message}", "PluginCatalog");
                }
            }

            return Array.Empty<PluginCatalogEntry>();
        }

        /// <summary>Downloads the current catalog and stores it in configs/. Returns null on any failure.</summary>
        /// <param name="url">Catalog URL (raw JSON).</param>
        /// <param name="ct">Cancellation.</param>
        /// <returns>The downloaded entries, or null.</returns>
        public static async Task<IReadOnlyList<PluginCatalogEntry>?> FetchAsync(string url, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(url) ||
                !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                return null;
            }

            try
            {
                var json = await GitHubReleases.GetTextAsync(uri.ToString(), MaxCatalogBytes, ct).ConfigureAwait(false);
                if (json == null || Parse(json) is not { } entries)
                {
                    return null;
                }

                Directory.CreateDirectory(DownloadedFile.DirectoryName!);
                await File.WriteAllTextAsync(DownloadedFile.FullName, json, ct).ConfigureAwait(false);
                return entries;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Warning($"Downloading {url} failed: {ex.Message}", "PluginCatalog");
                return null;
            }
        }

        /// <summary>Parses catalog JSON; entries without a GitHub repository URL are dropped.</summary>
        /// <param name="json">The JSON text.</param>
        /// <returns>The entries, or null when the text is not a catalog.</returns>
        public static IReadOnlyList<PluginCatalogEntry>? Parse(string json)
        {
            try
            {
                var file = JsonConvert.DeserializeObject<CatalogFile>(json);
                return file?.Plugins?
                    .Where(e => e != null && GitHubReleases.TryParseRepoUrl(e.Repository, out _, out _, out _))
                    .ToList();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private sealed class CatalogFile
        {
            [JsonProperty("plugins")]
            public List<PluginCatalogEntry>? Plugins { get; set; }
        }
    }
}
