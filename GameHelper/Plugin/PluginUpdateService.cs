// <copyright file="PluginUpdateService.cs" company="None">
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
    using Coroutine;
    using CoroutineEvents;
    using Settings;
    using Utils;

    /// <summary>A GitHub repository a plugin is installed / updated from (persisted in core settings).</summary>
    public sealed class PluginSource
    {
        /// <summary>Gets or sets the normalized repository URL (https://github.com/owner/repo).</summary>
        public string Url { get; set; } = string.Empty;

        /// <summary>Gets or sets an optional display name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets an optional description.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>Gets or sets the plugin author from the catalog (empty if unknown).</summary>
        public string Author { get; set; } = string.Empty;

        /// <summary>Gets or sets the installed plugin's directory name (empty until installed or linked).</summary>
        public string PluginName { get; set; } = string.Empty;

        /// <summary>Gets or sets the release tag that was installed from this source (empty if unknown).</summary>
        public string InstalledTag { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets a value indicating whether the entry comes from the plugin catalog: its name and
        ///     description follow the catalog, and it is dropped when the catalog drops it while not installed.
        /// </summary>
        public bool FromCatalog { get; set; }
    }

    /// <summary>Progress of a source's check / update.</summary>
    internal enum PluginUpdatePhase
    {
        Unknown,
        Checking,
        UpToDate,
        UpdateAvailable,
        Updating,
        Done,
        Error,
    }

    /// <summary>Volatile per-source state shown in the plugin table (not persisted).</summary>
    internal sealed class PluginUpdateRow
    {
        private readonly object gate = new();
        private PluginUpdatePhase phase;
        private string message = string.Empty;

        public PluginUpdatePhase Phase
        {
            get
            {
                lock (this.gate)
                {
                    return this.phase;
                }
            }
        }

        public string Message
        {
            get
            {
                lock (this.gate)
                {
                    return this.message;
                }
            }
        }

        public ReleaseInfo? Release { get; set; }

        /// <summary>Gets or sets the plugin.json of the latest release (null if the repository has none).</summary>
        public PluginManifest? ReleaseManifest { get; set; }

        public bool IsBusy => this.Phase is PluginUpdatePhase.Checking or PluginUpdatePhase.Updating;

        public void Set(PluginUpdatePhase newPhase, string newMessage)
        {
            lock (this.gate)
            {
                this.phase = newPhase;
                this.message = newMessage;
            }
        }
    }

    /// <summary>
    ///     Checks GitHub releases of the plugin sources and installs / updates plugins from them through
    ///     <see cref="PluginInstaller" />. Network access happens only on an explicit Check / Update, or once a
    ///     day on start when <see cref="State.AutoCheckPluginUpdates" /> is on.
    /// </summary>
    internal static class PluginUpdateService
    {
        private static readonly TimeSpan AutoCheckInterval = TimeSpan.FromDays(1);
        private static readonly Dictionary<string, PluginUpdateRow> Rows = new(StringComparer.OrdinalIgnoreCase);
        private static readonly CancellationTokenSource Cts = new();
        private static volatile bool saveRequested;

        // A downloaded catalog waiting to be merged on the render thread (Sources is drawn there).
        private static volatile IReadOnlyList<PluginCatalogEntry>? downloadedCatalog;

        /// <summary>Gets the configured sources.</summary>
        internal static List<PluginSource> Sources => Core.GHSettings.PluginSources;

        /// <summary>Gets the number of sources with a newer release found by the last check.</summary>
        internal static int UpdatesAvailable
        {
            get
            {
                lock (Rows)
                {
                    return Rows.Values.Count(r => r.Phase == PluginUpdatePhase.UpdateAvailable);
                }
            }
        }

        /// <summary>Called once after the plugins are loaded.</summary>
        internal static void Initialize()
        {
            CoroutineHandler.Start(SaveWhenRequestedCoroutine());
            try
            {
                ApplyCatalog(PluginCatalog.LoadLocal());
            }
            catch (Exception ex)
            {
                Log.Warning($"Reading the plugin catalog failed: {ex.Message}", "PluginUpdates");
            }

            try
            {
                LinkSourcesFromManifests();
            }
            catch (Exception ex)
            {
                Log.Warning($"Reading plugin manifests failed: {ex.Message}", "PluginUpdates");
            }

            // The time is recorded only when a check gets an answer (see StartCheck), so a start without
            // network or with GitHub down does not postpone the next automatic check by a day.
            var settings = Core.GHSettings;
            if (settings.AutoCheckPluginUpdates &&
                DateTime.UtcNow - settings.LastPluginUpdateCheckUtc >= AutoCheckInterval)
            {
                CheckAll();
            }
        }

        /// <summary>Gets (creating if needed) the volatile state of a source.</summary>
        internal static PluginUpdateRow GetRow(PluginSource source)
        {
            lock (Rows)
            {
                if (!Rows.TryGetValue(source.Url, out var row))
                {
                    row = new PluginUpdateRow();
                    Rows[source.Url] = row;
                }

                return row;
            }
        }

        /// <summary>Finds the source an installed plugin is linked to.</summary>
        internal static PluginSource? FindSourceForPlugin(string pluginName) =>
            Sources.FirstOrDefault(s => string.Equals(s.PluginName, pluginName, StringComparison.OrdinalIgnoreCase));

        /// <summary>Reads Plugins/&lt;name&gt;/plugin.json.</summary>
        /// <summary>
        ///     Resolves the author to display: catalog/source author, then the installed manifest's, then the
        ///     release manifest's, then the owner segment of the repository URL. Empty when nothing is known.
        /// </summary>
        /// <param name="source">The plugin's source, if any.</param>
        /// <param name="installedAuthor">The installed plugin.json author, if any.</param>
        /// <param name="releaseManifest">The already fetched release manifest, if any.</param>
        /// <returns>The author or an empty string.</returns>
        internal static string ResolveAuthor(PluginSource? source, string? installedAuthor, PluginManifest? releaseManifest)
        {
            foreach (var candidate in new[] { source?.Author, installedAuthor, releaseManifest?.Author })
            {
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    return candidate.Trim();
                }
            }

            return source != null && GitHubReleases.TryParseRepoUrl(source.Url, out var owner, out _, out _)
                ? owner.Trim()
                : string.Empty;
        }

        internal static PluginManifest? GetInstalledManifest(string pluginName) =>
            string.IsNullOrWhiteSpace(pluginName)
                ? null
                : PluginManifest.TryLoad(Path.Join(State.PluginsDirectory.FullName, pluginName));

        /// <summary>Adds a GitHub repository. Returns an error message, or null on success.</summary>
        internal static string? AddSource(string url, string name, string description, out PluginSource? added)
        {
            added = null;
            if (!GitHubReleases.TryParseRepoUrl(url, out _, out _, out var normalized))
            {
                return "url";
            }

            if (Sources.Any(s => string.Equals(s.Url, normalized, StringComparison.OrdinalIgnoreCase)))
            {
                return "duplicate";
            }

            added = new PluginSource { Url = normalized, Name = name.Trim(), Description = description.Trim() };
            Sources.Add(added);
            Core.GHSettings.IgnoredPluginSources.RemoveAll(u => string.Equals(u, normalized, StringComparison.OrdinalIgnoreCase));
            RequestSave();
            StartCheck(added);
            return null;
        }

        /// <summary>Removes a source from the list (the installed plugin stays).</summary>
        internal static void RemoveSource(PluginSource source)
        {
            Sources.Remove(source);
            if (!Core.GHSettings.IgnoredPluginSources.Contains(source.Url, StringComparer.OrdinalIgnoreCase))
            {
                Core.GHSettings.IgnoredPluginSources.Add(source.Url);
            }

            lock (Rows)
            {
                Rows.Remove(source.Url);
            }

            RequestSave();
        }

        /// <summary>Downloads the current plugin catalog and checks every source (new catalog entries too).</summary>
        internal static void CheckAll()
        {
            var url = Core.GHSettings.PluginCatalogUrl;
            if (!string.IsNullOrWhiteSpace(url))
            {
                var token = Cts.Token;
                Task.Run(
                    async () =>
                    {
                        var entries = await PluginCatalog.FetchAsync(url, token).ConfigureAwait(false);
                        if (entries != null)
                        {
                            downloadedCatalog = entries;
                        }
                    },
                    token);
            }

            foreach (var source in Sources.ToArray())
            {
                StartCheck(source);
            }
        }

        /// <summary>Asks GitHub for the source's latest release and its plugin.json.</summary>
        internal static void StartCheck(PluginSource source)
        {
            var row = GetRow(source);
            if (row.IsBusy || PManager.IsPendingRestart(source.PluginName))
            {
                return;
            }

            if (!GitHubReleases.TryParseRepoUrl(source.Url, out var owner, out var repo, out _))
            {
                row.Set(PluginUpdatePhase.Error, "Only github.com repository URLs are accepted.");
                return;
            }

            row.Set(PluginUpdatePhase.Checking, string.Empty);
            var token = Cts.Token;
            Task.Run(
                async () =>
                {
                    try
                    {
                        var release = await GitHubReleases.GetLatestReleaseAsync(owner, repo, token, source.PluginName, source.Name, repo)
                                                          .ConfigureAwait(false);
                        var manifest = await GitHubReleases.TryGetManifestAsync(owner, repo, release.Tag, token).ConfigureAwait(false);
                        row.Release = release;
                        row.ReleaseManifest = manifest;
                        row.Set(IsUpToDate(source, release.Tag) ? PluginUpdatePhase.UpToDate : PluginUpdatePhase.UpdateAvailable, string.Empty);
                        Core.GHSettings.LastPluginUpdateCheckUtc = DateTime.UtcNow;
                        RequestSave();
                    }
                    catch (OperationCanceledException)
                    {
                        row.Set(PluginUpdatePhase.Unknown, string.Empty);
                    }
                    catch (Exception ex)
                    {
                        row.Set(PluginUpdatePhase.Error, ex.Message);
                    }
                },
                token);
        }

        /// <summary>Downloads the latest release archive and installs the plugin from it.</summary>
        internal static void StartUpdate(PluginSource source)
        {
            var row = GetRow(source);
            if (row.IsBusy || PManager.IsPendingRestart(source.PluginName) ||
                !GitHubReleases.TryParseRepoUrl(source.Url, out var owner, out var repo, out _))
            {
                return;
            }

            // Install works in one click: without a checked release, ask GitHub for the latest one first.
            var known = row.Release;
            row.Set(PluginUpdatePhase.Updating, known == null ? "checking..." : "downloading...");
            var token = Cts.Token;
            var work = Path.Join(Path.GetTempPath(), "GameHelperPluginUpdates", Guid.NewGuid().ToString("N"));
            Task.Run(
                async () =>
                {
                    var release = known;
                    try
                    {
                        if (release == null)
                        {
                            release = await GitHubReleases.GetLatestReleaseAsync(owner, repo, token, source.PluginName, source.Name, repo)
                                                          .ConfigureAwait(false);
                            row.Release = release;
                            row.ReleaseManifest = await GitHubReleases.TryGetManifestAsync(owner, repo, release.Tag, token).ConfigureAwait(false);
                            row.Set(PluginUpdatePhase.Updating, "downloading...");
                        }

                        if (release.AssetSize > GitHubReleases.MaxDownloadBytes)
                        {
                            throw new InvalidOperationException(
                                $"The release archive is larger than {GitHubReleases.MaxDownloadBytes / (1024 * 1024)} MB; not downloading it.");
                        }

                        Directory.CreateDirectory(work);
                        var archive = Path.Join(work, Path.GetFileName(release.AssetName));
                        await GitHubReleases.DownloadAsync(release.AssetUrl, archive, token).ConfigureAwait(false);

                        row.Set(PluginUpdatePhase.Updating, "extracting...");
                        var extracted = Path.Join(work, "x");
                        ArchiveExtractor.Extract(archive, extracted);

                        var found = ArchiveExtractor.FindPlugin(extracted, source.PluginName, source.Name, repo);
                        if (found == null)
                        {
                            throw new InvalidOperationException(
                                "No plugin DLL found in the archive (expected <Name>/<Name>.dll or a single DLL).");
                        }

                        var (pluginName, stagedDir) = found.Value;

                        // A release whose plugin has another name than the installed one would be installed
                        // next to it, with both loaded. Renames are not followed automatically.
                        if (!string.IsNullOrEmpty(source.PluginName) &&
                            !string.Equals(pluginName, source.PluginName, StringComparison.OrdinalIgnoreCase) &&
                            PluginInstaller.IsInstalled(source.PluginName))
                        {
                            throw new InvalidOperationException(
                                $"This release contains the plugin \"{pluginName}\", but \"{source.PluginName}\" is installed from this repository. " +
                                $"Renamed plugins are not updated automatically: delete Plugins\\{source.PluginName} and install again.");
                        }

                        row.ReleaseManifest ??= PluginManifest.TryLoad(stagedDir);
                        row.Set(PluginUpdatePhase.Updating, "installing...");
                        var installed = release;
                        PluginInstaller.Install(pluginName, stagedDir, result => OnInstalled(source, installed, work, row, result));
                    }
                    catch (Exception ex)
                    {
                        row.Set(PluginUpdatePhase.Error, ex is OperationCanceledException ? "cancelled" : ex.Message);
                        TryDelete(work);
                    }
                },
                token);
        }

        /// <summary>
        ///     Up to date = the installed plugin.json version is not older than the release tag. Only when the
        ///     plugin has no (parsable) version is the tag recorded at the last install compared instead, so
        ///     files replaced by hand (e.g. rolled back) are still judged by what is actually installed.
        /// </summary>
        private static bool IsUpToDate(PluginSource source, string tag)
        {
            if (string.IsNullOrEmpty(source.PluginName) || !PluginInstaller.IsInstalled(source.PluginName))
            {
                return false;
            }

            var installed = GetInstalledManifest(source.PluginName)?.Version;
            if (PluginCompatibility.TryParseVersion(installed, out var current) &&
                PluginCompatibility.TryParseVersion(tag, out var released))
            {
                return current >= released;
            }

            return !string.IsNullOrEmpty(source.InstalledTag) &&
                   string.Equals(source.InstalledTag, tag, StringComparison.Ordinal);
        }

        private static void OnInstalled(PluginSource source, ReleaseInfo release, string work, PluginUpdateRow row, PluginInstallResult result)
        {
            switch (result.Status)
            {
                case PluginInstallStatus.Installed:
                case PluginInstallStatus.PendingRestart:
                    source.InstalledTag = release.Tag;
                    source.PluginName = result.PluginName;
                    row.Set(
                        PluginUpdatePhase.Done,
                        result.Status == PluginInstallStatus.Installed
                            ? $"{release.Tag}: {result.Message}"
                            : $"{release.Tag}: restart GameHelper to apply.\n{result.Message}");
                    RequestSave();
                    break;
                default:
                    row.Set(PluginUpdatePhase.Error, result.Message);
                    break;
            }

            TryDelete(work);
        }

        // Plugins whose plugin.json names a repository get a source automatically, so hand-installed
        // plugins are checked too -- unless the user removed that repository from the list before.
        private static void LinkSourcesFromManifests()
        {
            if (!State.PluginsDirectory.Exists)
            {
                return;
            }

            foreach (var dir in State.PluginsDirectory.GetDirectories())
            {
                var manifest = PluginManifest.TryLoad(dir.FullName);
                if (manifest == null || !GitHubReleases.TryParseRepoUrl(manifest.Repository, out _, out _, out var url))
                {
                    continue;
                }

                var existing = Sources.FirstOrDefault(s => string.Equals(s.Url, url, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    if (string.IsNullOrEmpty(existing.PluginName))
                    {
                        existing.PluginName = dir.Name;
                        RequestSave();
                    }

                    continue;
                }

                if (Core.GHSettings.IgnoredPluginSources.Contains(url, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                Sources.Add(new PluginSource { Url = url, Name = dir.Name, PluginName = dir.Name, Description = manifest.Description ?? string.Empty });
                RequestSave();
            }
        }

        /// <summary>
        ///     Merges catalog entries into the sources: new ones are added (unless the user removed that
        ///     repository before), catalog-owned ones follow the catalog's name / description, and catalog-owned
        ///     ones that are not installed and no longer listed are dropped.
        /// </summary>
        /// <returns>The sources that were added.</returns>
        private static List<PluginSource> ApplyCatalog(IReadOnlyList<PluginCatalogEntry> entries)
        {
            var added = new List<PluginSource>();
            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ignored = Core.GHSettings.IgnoredPluginSources;
            var changed = false;
            foreach (var entry in entries)
            {
                if (!GitHubReleases.TryParseRepoUrl(entry.Repository, out _, out var repo, out var url))
                {
                    continue;
                }

                listed.Add(url);
                var name = string.IsNullOrWhiteSpace(entry.Name) ? repo : entry.Name.Trim();
                var description = entry.Description?.Trim() ?? string.Empty;
                var author = entry.Author?.Trim() ?? string.Empty;
                var existing = Sources.FirstOrDefault(s => string.Equals(s.Url, url, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                {
                    if (ignored.Contains(url, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    existing = new PluginSource { Url = url, FromCatalog = true };
                    Sources.Add(existing);
                    added.Add(existing);
                    changed = true;
                }

                if (existing.FromCatalog && (existing.Name != name || existing.Description != description || existing.Author != author))
                {
                    existing.Name = name;
                    existing.Description = description;
                    existing.Author = author;
                    changed = true;
                }

                // A copy installed by hand (no plugin.json) is recognised by its directory name.
                var plugin = entry.Plugin?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(existing.PluginName) && plugin.Length > 0 && PluginInstaller.IsInstalled(plugin))
                {
                    existing.PluginName = plugin;
                    changed = true;
                }
            }

            changed |= Sources.RemoveAll(s => s.FromCatalog && !listed.Contains(s.Url) &&
                                              !PluginInstaller.IsInstalled(s.PluginName)) > 0;
            if (changed)
            {
                RequestSave();
            }

            return added;
        }

        private static void RequestSave() => saveRequested = true;

        // Settings are saved on the render thread through the normal save event.
        private static IEnumerator<Wait> SaveWhenRequestedCoroutine()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.OnPostRender);
                if (downloadedCatalog is { } catalog)
                {
                    downloadedCatalog = null;
                    try
                    {
                        foreach (var source in ApplyCatalog(catalog))
                        {
                            StartCheck(source);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warning($"Applying the plugin catalog failed: {ex.Message}", "PluginUpdates");
                    }
                }

                if (saveRequested)
                {
                    saveRequested = false;
                    CoroutineHandler.RaiseEvent(GameHelperEvents.TimeToSaveAllSettings);
                }
            }
        }

        private static void TryDelete(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
            catch (IOException)
            {
                // Temp folder; leftovers are harmless.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
