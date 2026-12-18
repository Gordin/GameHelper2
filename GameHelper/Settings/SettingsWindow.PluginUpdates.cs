// <copyright file="SettingsWindow.PluginUpdates.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Settings
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Numerics;
    using GameHelper.Ui;
    using ImGuiNET;
    using Plugin;
    using Utils;
    using L = GameHelper.Localization.OverlayLocalization;

    /// <summary>
    ///     Plugin manager page: GitHub sources, update checks, installs and the compatibility column.
    /// </summary>
    internal static partial class SettingsWindow
    {
        private static readonly Vector4 UpdateAvailableColor = new(1f, 0.78f, 0.3f, 1f);

        // The theme's default button colour sits too close to the table row background; these stand out.
        private static readonly Vector4 RowButtonColor = new(0.30f, 0.34f, 0.45f, 1f);
        private static readonly Vector4 RowButtonHoveredColor = new(0.38f, 0.44f, 0.58f, 1f);
        private static readonly TimeSpan ManifestCacheLifetime = TimeSpan.FromSeconds(5);
        private static readonly Dictionary<string, (DateTime ReadAt, PluginManifest? Manifest)> ManifestCache =
            new(StringComparer.OrdinalIgnoreCase);

        private static bool addSourceFormOpen;
        private static string addSourceUrl = string.Empty;
        private static string addSourceName = string.Empty;
        private static string addSourceDescription = string.Empty;
        private static string addSourceError = string.Empty;

        private static string PluginsNavigationLabel()
        {
            var updates = PluginUpdateService.UpdatesAvailable;
            return updates > 0
                ? L.F("settings.tabs.plugins_with_updates", "Plugins ({0} updates)", updates)
                : L.T("settings.tabs.plugins", "Plugins");
        }

        private static void DrawPluginUpdateToolbar()
        {
            if (PluginButton(L.Label("settings.plugin.updates.check_all", "Check for updates", "CheckAllPluginUpdates")))
            {
                PluginUpdateService.CheckAll();
            }

            ImGui.SameLine();
            if (PluginButton(L.Label("settings.plugin.updates.add", "Add from GitHub", "AddPluginSource")))
            {
                addSourceFormOpen = !addSourceFormOpen;
                addSourceError = string.Empty;
            }

            ImGui.SameLine();
            if (PluginButton(L.Label("settings.plugin.open_log", "Open log", "OpenPluginLog")))
            {
                OpenLogFile();
            }

            ImGui.SameLine();
            ImGui.Checkbox(
                L.Label("settings.plugin.updates.auto_check", "Check on start (once a day)", "AutoCheckPluginUpdates"),
                ref Core.GHSettings.AutoCheckPluginUpdates);
            ImGuiHelper.ToolTip(L.T(
                "settings.plugin.updates.auto_check_tooltip",
                "When GameHelper starts, ask GitHub for new releases of the listed plugins, at most once every 24 hours. Everything else only happens when you press a button."));

            if (addSourceFormOpen)
            {
                DrawAddPluginSourceForm();
            }
        }

        // Selects the log file in Explorer (or opens the logs folder when it does not exist yet).
        private static void OpenLogFile()
        {
            try
            {
                var file = Log.FilePath;
                var arguments = File.Exists(file)
                    ? $"/select,\"{file}\""
                    : $"\"{Directory.CreateDirectory(Path.GetDirectoryName(file)!).FullName}\"";
                Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = false });
            }
            catch (Exception ex)
            {
                Log.Warning($"Opening the log location failed: {ex.Message}", "SettingsWindow");
            }
        }

        private static void DrawAddPluginSourceForm()
        {
            ImGui.Indent();
            ImGui.SetNextItemWidth(420f);
            ImGui.InputTextWithHint(
                L.Label("settings.plugin.updates.url", "GitHub URL", "PluginSourceUrl"),
                "https://github.com/owner/repo",
                ref addSourceUrl,
                300);
            ImGui.SetNextItemWidth(420f);
            ImGui.InputText(L.Label("settings.plugin.updates.name", "Name (optional)", "PluginSourceName"), ref addSourceName, 100);
            ImGui.SetNextItemWidth(420f);
            ImGui.InputText(
                L.Label("settings.plugin.updates.description", "Description (optional)", "PluginSourceDescription"),
                ref addSourceDescription,
                300);

            if (PluginButton(L.Label("settings.plugin.updates.add_confirm", "Add", "PluginSourceAdd")))
            {
                var error = PluginUpdateService.AddSource(addSourceUrl, addSourceName, addSourceDescription, out _);
                addSourceError = error switch
                {
                    null => string.Empty,
                    "duplicate" => L.T("settings.plugin.updates.err_duplicate", "This repository is already in the list."),
                    _ => L.T("settings.plugin.updates.err_url", "Only github.com repository URLs are accepted: https://github.com/owner/repo"),
                };
                if (error == null)
                {
                    addSourceUrl = addSourceName = addSourceDescription = string.Empty;
                    addSourceFormOpen = false;
                }
            }

            ImGui.SameLine();
            if (PluginButton(L.Label("settings.plugin.updates.cancel", "Cancel", "PluginSourceCancel")))
            {
                addSourceFormOpen = false;
                addSourceError = string.Empty;
            }

            if (!string.IsNullOrEmpty(addSourceError))
            {
                ImGui.TextColored(ImGuiTheme.Danger, addSourceError);
            }

            ImGui.Unindent();
        }

        /// <summary>
        ///     Sources whose plugin is not installed. A plugin waiting for a restart is installed (its files are
        ///     in place) and is listed on the Installed tab instead.
        /// </summary>
        private static PluginSource[] GetUninstalledPluginSources()
        {
            var loaded = new HashSet<string>(PManager.Plugins.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
            return PluginUpdateService.Sources
                                      .Where(s => string.IsNullOrEmpty(s.PluginName) ||
                                                  (!loaded.Contains(s.PluginName) && !PManager.IsPendingRestart(s.PluginName)))
                                      .ToArray();
        }

        /// <summary>Plugins whose new files are in place but that load only at the next start (not loaded now).</summary>
        private static string[] GetPendingRestartPluginNames()
        {
            if (PManager.PendingRestartPlugins.Count == 0)
            {
                return Array.Empty<string>();
            }

            var loaded = new HashSet<string>(PManager.Plugins.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
            return PManager.PendingRestartPlugins
                           .Where(n => !loaded.Contains(n))
                           .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                           .ToArray();
        }

        /// <summary>An Installed-tab row for a plugin waiting for a restart: no settings, no enable switch.</summary>
        private static void DrawPendingRestartRow(string pluginName)
        {
            var source = PluginUpdateService.FindSourceForPlugin(pluginName);
            ImGui.TableNextRow();
            ImGui.PushID("pending_" + pluginName);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(pluginName);

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            if (string.IsNullOrWhiteSpace(source?.Description))
            {
                ImGui.TextDisabled("-");
            }
            else
            {
                ImGui.TextUnformatted(source!.Description);
            }

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(string.IsNullOrEmpty(source?.InstalledTag) ? "-" : source!.InstalledTag);

            ImGui.TableNextColumn();
            if (source != null)
            {
                DrawPluginSourceCell(source, installed: true);
            }
            else
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(
                    UpdateAvailableColor,
                    L.F("settings.plugin.updates.st_restart_pending", "restart GameHelper to load {0}", pluginName));
            }

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UpdateAvailableColor, L.T("settings.plugin.status.restart", "Restart"));

            ImGui.TableNextColumn();
            ImGui.PopID();
        }

        private static int CountUninstalledPluginSources() => GetUninstalledPluginSources().Length;

        /// <summary>The Catalog tab: sources whose plugin is not loaded, each with an Install button.</summary>
        private static void DrawUninstalledPluginSources()
        {
            var pending = GetUninstalledPluginSources();
            if (pending.Length == 0)
            {
                ImGui.Spacing();
                ImGui.TextDisabled(L.T(
                    "settings.plugin.catalog.empty",
                    "Every plugin from the catalog is installed. \"Check for updates\" refreshes the catalog."));
                return;
            }

            ImGui.Spacing();
            if (!ImGui.BeginTable("pluginSourceTable", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY))
            {
                return;
            }

            ImGui.TableSetupColumn(L.T("settings.plugin.column.plugin", "Plugin"), ImGuiTableColumnFlags.WidthStretch, 1.0f);
            ImGui.TableSetupColumn(L.T("settings.plugin.column.updates", "Updates"), ImGuiTableColumnFlags.WidthStretch, 1.0f);
            foreach (var source in pending)
            {
                ImGui.TableNextRow();
                ImGui.PushID(source.Url);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(string.IsNullOrWhiteSpace(source.Name) ? RepoLabel(source.Url) : source.Name);
                ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.TextMuted);
                var author = PluginUpdateService.ResolveAuthor(source, null, PluginUpdateService.GetRow(source).ReleaseManifest);
                if (author.Length > 0)
                {
                    ImGui.TextUnformatted(L.F("settings.plugin.by_author", "by {0}", author));
                }

                ImGui.TextUnformatted(source.Url);
                if (!string.IsNullOrWhiteSpace(source.Description))
                {
                    ImGui.TextWrapped(source.Description);
                }

                ImGui.PopStyleColor();
                ImGui.TableNextColumn();
                DrawPluginSourceCell(source, installed: false);
                ImGui.PopID();
            }

            ImGui.EndTable();
        }

        /// <summary>Draws the Version and Updates cells of a loaded plugin's row.</summary>
        private static void DrawPluginVersionAndUpdateCells(PluginContainer container)
        {
            var manifest = CachedManifest(container.Name);
            var source = PluginUpdateService.FindSourceForPlugin(container.Name);

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            var version = manifest?.Version;
            if (string.IsNullOrWhiteSpace(version))
            {
                version = string.IsNullOrEmpty(source?.InstalledTag) ? "-" : source!.InstalledTag;
            }

            var compatibility = PluginCompatibility.Check(manifest);
            if (compatibility == PluginCompatibilityState.Incompatible)
            {
                ImGui.TextColored(ImGuiTheme.Danger, version + " (!)");
            }
            else
            {
                ImGui.TextUnformatted(version);
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(CompatibilityTooltip(manifest, compatibility, container));
            }

            ImGui.TableNextColumn();
            if (source == null)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled("-");
                return;
            }

            ImGui.PushID(source.Url);
            DrawPluginSourceCell(source, installed: true);
            ImGui.PopID();
        }

        private static void DrawPluginSourceCell(PluginSource source, bool installed)
        {
            var row = PluginUpdateService.GetRow(source);
            var phase = row.Phase;
            ImGui.AlignTextToFramePadding();

            // The files are already replaced; the new version loads at the next start. Nothing else is offered.
            if (PManager.IsPendingRestart(source.PluginName))
            {
                ImGui.TextColored(
                    UpdateAvailableColor,
                    L.F("settings.plugin.updates.st_restart_pending", "restart GameHelper to load {0}", source.InstalledTag));
                ImGui.SameLine();
                DrawRemoveLinkButton(source, row);
                return;
            }

            switch (phase)
            {
                case PluginUpdatePhase.Unknown:
                    ImGui.TextDisabled(L.T("settings.plugin.updates.st_unknown", "not checked"));
                    break;
                case PluginUpdatePhase.Checking:
                    ImGui.TextUnformatted(L.T("settings.plugin.updates.st_checking", "checking..."));
                    break;
                case PluginUpdatePhase.UpToDate:
                    ImGui.TextColored(ImGuiTheme.Success, L.T("settings.plugin.updates.st_uptodate", "up to date"));
                    break;
                case PluginUpdatePhase.UpdateAvailable:
                    ImGui.TextColored(UpdateAvailableColor, L.F("settings.plugin.updates.st_available", "new: {0}", row.Release?.Tag ?? string.Empty));
                    break;
                case PluginUpdatePhase.Updating:
                    ImGui.TextUnformatted(L.T("settings.plugin.updates.st_updating", "updating...") + " " + row.Message);
                    break;
                case PluginUpdatePhase.Done:
                    // First line is the status; anything after it (e.g. why a restart is needed) goes in the tooltip.
                    var doneMessage = row.Message;
                    var lineEnd = doneMessage.IndexOf('\n');
                    ImGui.TextColored(ImGuiTheme.Success, lineEnd < 0 ? doneMessage : doneMessage[..lineEnd]);
                    if (lineEnd >= 0 && ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip(doneMessage[(lineEnd + 1)..]);
                    }

                    break;
                case PluginUpdatePhase.Error:
                    ImGui.TextColored(ImGuiTheme.Danger, L.T("settings.plugin.updates.st_error", "error"));
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip(row.Message);
                    }

                    break;
            }

            // A newer release that declares itself incompatible with this GameHelper: warn, but allow it.
            var releaseCompatibility = PluginCompatibility.Check(row.ReleaseManifest);
            var releaseIncompatible = phase == PluginUpdatePhase.UpdateAvailable &&
                                      releaseCompatibility == PluginCompatibilityState.Incompatible;
            if (releaseIncompatible)
            {
                ImGui.SameLine();
                ImGui.TextColored(ImGuiTheme.Danger, "(!)");
                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(L.F(
                        "settings.plugin.updates.release_incompatible",
                        "This release declares GameHelper {0}; you run {1}. It may not work.",
                        PluginCompatibility.Describe(row.ReleaseManifest!.GameHelper),
                        PluginCompatibility.GameHelperVersion));
                }
            }

            ImGui.SameLine();
            ImGui.BeginDisabled(row.IsBusy);
            if (PluginButton(L.Label("settings.plugin.updates.check", "Check", "Check")))
            {
                PluginUpdateService.StartCheck(source);
            }

            ImGui.EndDisabled();
            // Not installed: Install is always offered (it looks up the latest release itself).
            // Installed: Update appears once a check found a newer release.
            if (!installed || phase == PluginUpdatePhase.UpdateAvailable)
            {
                ImGui.SameLine();
                var updateLabel = installed
                    ? L.Label("settings.plugin.updates.update", "Update", "Update")
                    : L.Label("settings.plugin.updates.install", "Install", "Update");
                ImGui.BeginDisabled(row.IsBusy);
                if (PluginButton(updateLabel, primary: true))
                {
                    PluginUpdateService.StartUpdate(source);
                    InvalidateManifest(source.PluginName);
                }

                ImGui.EndDisabled();
                if (!installed)
                {
                    var conflicting = PManager.GetConflictingInstalledNames(source.PluginName, row.ReleaseManifest?.Conflicts);
                    if (conflicting.Length > 0)
                    {
                        var names = string.Join(", ", conflicting);
                        ImGui.SameLine();
                        ImGui.TextColored(UpdateAvailableColor, "(!)");
                        if (ImGui.IsItemHovered())
                        {
                            ImGui.SetTooltip(L.F(
                                "settings.plugin.conflict.catalog",
                                "Conflicts with installed: {0} — enabling it will disable {0}.",
                                names));
                        }
                    }
                }
            }
            ImGui.SameLine();
            DrawRemoveLinkButton(source, row);
        }

        private static void DrawRemoveLinkButton(PluginSource source, PluginUpdateRow row)
        {
            ImGui.BeginDisabled(row.IsBusy);
            if (PluginButton(L.Label("settings.plugin.updates.remove", "Remove link", "Remove")))
            {
                PluginUpdateService.RemoveSource(source);
            }

            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.SetTooltip(L.T(
                    "settings.plugin.updates.remove_tooltip",
                    "Removes the repository from the update list. The installed plugin is kept."));
            }
        }

        /// <summary>A framed button in colours that stay visible on the plugin table's rows.</summary>
        private static bool PluginButton(string label, bool primary = false)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, primary ? ImGuiTheme.AccentMuted : RowButtonColor);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, primary ? ImGuiTheme.Accent : RowButtonHoveredColor);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, ImGuiTheme.Accent);
            var pressed = ImGui.Button(label);
            ImGui.PopStyleColor(3);
            return pressed;
        }

        private static string CompatibilityTooltip(PluginManifest? manifest, PluginCompatibilityState state, PluginContainer container)
        {
            var builtAgainst = PluginCompatibility.BuiltAgainst(container.Plugin.GetType().Assembly);
            var built = builtAgainst == null
                ? string.Empty
                : "\n" + L.F("settings.plugin.compat.built_against", "Built against GameHelper {0}.", builtAgainst);
            return state switch
            {
                PluginCompatibilityState.Incompatible => L.F(
                    "settings.plugin.compat.incompatible",
                    "Declares GameHelper {0}; you run {1}. It may not work.",
                    PluginCompatibility.Describe(manifest?.GameHelper),
                    PluginCompatibility.GameHelperVersion) + built,
                PluginCompatibilityState.Compatible => L.F(
                    "settings.plugin.compat.compatible",
                    "Declares GameHelper {0}: compatible.",
                    PluginCompatibility.Describe(manifest?.GameHelper)) + built,
                _ when !string.IsNullOrEmpty(PluginCompatibility.Describe(manifest?.GameHelper)) => L.F(
                    "settings.plugin.compat.malformed",
                    "The GameHelper version range in plugin.json is not valid: {0}.",
                    PluginCompatibility.Describe(manifest?.GameHelper)) + built,
                _ => L.T("settings.plugin.compat.unknown", "No GameHelper version range declared (plugin.json).") + built,
            };
        }

        private static PluginManifest? CachedManifest(string pluginName)
        {
            var now = DateTime.UtcNow;
            if (ManifestCache.TryGetValue(pluginName, out var cached) && now - cached.ReadAt < ManifestCacheLifetime)
            {
                return cached.Manifest;
            }

            var manifest = PluginUpdateService.GetInstalledManifest(pluginName);
            ManifestCache[pluginName] = (now, manifest);
            return manifest;
        }

        private static void InvalidateManifest(string pluginName)
        {
            if (!string.IsNullOrEmpty(pluginName))
            {
                ManifestCache.Remove(pluginName);
            }
        }

        private static string RepoLabel(string url) =>
            GitHubReleases.TryParseRepoUrl(url, out var owner, out var repo, out _) ? $"{owner}/{repo}" : url;
    }
}
