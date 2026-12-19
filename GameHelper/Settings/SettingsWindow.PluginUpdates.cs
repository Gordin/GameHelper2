// <copyright file="SettingsWindow.PluginUpdates.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Settings
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Numerics;
    using GameHelper.Ui;
    using ImGuiNET;
    using Plugin;
    using L = GameHelper.Localization.OverlayLocalization;

    internal static partial class SettingsWindow
    {
        private static bool addingRepository;
        private static string repositoryUrl = "";
        private static string repositoryError = "";
        private static (PluginSource Source, PluginRelease Release)? pendingPluginConfirmation;
        private static (PluginSource Source, bool Adding)? pendingSourceChoice;
        private static bool showPluginErrorsNow;

        private static void DrawPluginUpdateToolbar()
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.30f, 0.34f, 0.45f, 1));
            if (ImGui.Button(L.Label("settings.plugin.updates.check_all", "Check for updates", "CheckAllPlugins")))
            {
                PluginUpdateService.CheckAll();
            }

            ImGui.SameLine();
            if (ImGui.Button(L.Label("settings.plugin.updates.add", "Add from GitHub", "AddRepository")))
            {
                addingRepository = !addingRepository;
                repositoryError = "";
            }

            ImGui.SameLine();
            DrawPluginLogButton();

            var folderLabel = L.Label("settings.plugin.open_folder", "Open plugins folder", "OpenPluginsFolder");
            var style = ImGui.GetStyle();
            var rightEdge = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
            if (ImGui.GetItemRectMax().X + style.ItemSpacing.X + ImGui.CalcTextSize(folderLabel, true).X +
                2 * style.FramePadding.X <= rightEdge)
            {
                ImGui.SameLine();
            }

            if (ImGui.Button(folderLabel))
            {
                var folder = State.PluginsDirectory;
                try
                {
                    folder.Create();
                    Process.Start(new ProcessStartInfo(folder.FullName) { UseShellExecute = true, Verb = "open" })?.Dispose();
                }
                catch (Exception ex)
                {
                    PluginLog.Write($"Cannot open {folder.FullName}.", ex);
                    pluginReloadStatus = L.F("settings.plugin.folder_failed", "Could not open {0}", folder.FullName);
                }
            }

            ImGui.PopStyleColor();
            var checkLabel = L.Label("settings.plugin.updates.auto_check", "Check on start (once a day)", "PluginAutoCheck");
            if (ImGui.GetItemRectMax().X + style.ItemSpacing.X + ImGui.CalcTextSize(checkLabel, true).X +
                ImGui.GetFrameHeight() + style.ItemInnerSpacing.X <= rightEdge)
            {
                ImGui.SameLine();
            }

            if (ImGui.Checkbox(checkLabel, ref PluginUpdateService.CheckOnStart))
            {
                PluginUpdateService.Save();
            }

            if (addingRepository)
            {
                ImGui.SetNextItemWidth(Math.Min(420f, ImGui.GetContentRegionAvail().X - 100f));
                ImGui.InputTextWithHint("##GitHubRepository", "https://github.com/owner/repo", ref repositoryUrl, 220);
                ImGui.SameLine();
                if (ImGui.Button(L.Label("settings.plugin.updates.link", "Add", "LinkPlugin")))
                {
                    try
                    {
                        var source = PluginUpdateService.Add(repositoryUrl);
                        if (PluginGit.Current != null)
                        {
                            pendingSourceChoice = (source, true);
                        }
                        else
                        {
                            source.Check();
                            addingRepository = false;
                            repositoryUrl = "";
                        }

                        repositoryError = "";
                    }
                    catch (InvalidOperationException)
                    {
                        repositoryError = L.T("settings.plugin.updates.duplicate", "This repository is already linked.");
                    }
                    catch (InvalidDataException)
                    {
                        repositoryError = L.T("settings.plugin.updates.url", "Enter a GitHub repository URL such as https://github.com/owner/repo.");
                    }
                }

                if (repositoryError.Length > 0)
                {
                    ImGui.TextColored(ImGuiTheme.Danger, repositoryError);
                }
            }

            ImGui.Spacing();
        }

        private static void DrawPluginLogButton()
        {
            if (ImGui.Button(L.Label("settings.plugin.open_log", "Open log", "PluginLog")))
            {
                try
                {
                    if (!File.Exists(PluginLog.FilePath))
                    {
                        PluginLog.Write("Opened plugin log.");
                    }

                    Process.Start(new ProcessStartInfo(PluginLog.FilePath) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    PluginLog.Write("Cannot open log.", ex);
                    pluginReloadStatus = L.F("settings.plugin.log_path", "Log file at {0}", PluginLog.FilePath);
                }
            }
        }

        // Open and draw in the settings window's ID scope, outside the table and per-repository PushID.
        private static void DrawPluginSourceChoice()
        {
            if (pendingSourceChoice is not { } choice || PluginGit.Current is not { } workspace)
            {
                return;
            }

            var (source, adding) = choice;
            var title = adding
                ? L.Title("settings.plugin.git.choose", "How do you want to add this plugin?", "PluginSourceChoice")
                : L.Title("settings.plugin.git.switch_title", "Switch to a Git checkout?", "PluginSourceChoice");
            if (!ImGui.IsPopupOpen(title))
            {
                ImGui.OpenPopup(title);
            }

            var center = ImGui.GetWindowPos() + ImGui.GetWindowSize() * 0.5f;
            ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f));
            ImGui.SetNextWindowSize(new Vector2(Math.Min(38 * ImGui.GetFontSize(), ImGui.GetWindowWidth() - 40), 0));
            var open = true;
            var dll = false;
            var git = false;
            if (ImGui.BeginPopupModal(title, ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings))
            {
                ImGui.PushTextWrapPos(0);
                ImGui.TextUnformatted(source.Repository);
                ImGui.Separator();
                if (adding)
                {
                    ImGui.TextUnformatted(L.T("settings.plugin.git.dll_help", "Use DLL checks the latest GitHub release. You can review it before installing."));
                }

                ImGui.TextUnformatted(L.F("settings.plugin.git.help",
                    "Use Git clones or reuses the repository under {0} and adds its project to GameOverlay.sln. Build the solution and reload plugins to use the new DLL. Future checks use Git.",
                    Path.Join(workspace.Root, "Plugins")));
                ImGui.Spacing();
                ImGui.TextUnformatted(L.T("settings.plugin.git.trust",
                    "Only add projects you trust. Opening or building a project can run code on your computer."));
                if (!workspace.Available)
                {
                    ImGui.TextUnformatted(L.T("settings.plugin.git.missing", "Install Git on PATH and restart GameHelper to use Git."));
                }

                ImGui.PopTextWrapPos();
                ImGui.Spacing();
                if (adding)
                {
                    dll = ImGui.Button(L.Label("settings.plugin.git.dll", "Use DLL", "ChooseDLL"));
                    ImGui.SameLine();
                }

                ImGui.BeginDisabled(!workspace.Available);
                git = ImGui.Button(L.Label("settings.plugin.git.use", "Use Git", "ChooseGit"));
                ImGui.EndDisabled();
                ImGui.SameLine();
                if (dll || git || ImGui.Button(L.Label("settings.plugin.updates.cancel", "Cancel", "CancelSource")) ||
                    ImGui.IsKeyPressed(ImGuiKey.Escape))
                {
                    open = false;
                    ImGui.CloseCurrentPopup();
                }

                ImGui.EndPopup();
            }

            if (!open)
            {
                pendingSourceChoice = null;
                if (git || dll)
                {
                    if (adding)
                    {
                        addingRepository = false;
                        repositoryUrl = "";
                    }

                    if (git)
                    {
                        source.StartGit(GitOperation.Integrate);
                    }
                    else
                    {
                        source.Check();
                    }
                }
                else if (adding)
                {
                    PluginUpdateService.Sources.Remove(source);
                }
            }
        }

        private static void DrawPluginConfirmationPopup()
        {
            if (pendingPluginConfirmation is not { } pending)
            {
                return;
            }

            var (source, release) = pending;
            var updating = source.Installed != null;
            var title = updating
                ? L.Title("settings.plugin.updates.update_title", "Update plugin", "PluginConfirmation")
                : L.Title("settings.plugin.updates.install_title", "Install plugin", "PluginConfirmation");
            if (!ImGui.IsPopupOpen(title))
            {
                ImGui.OpenPopup(title);
            }

            var center = ImGui.GetWindowPos() + ImGui.GetWindowSize() * 0.5f;
            ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f));
            ImGui.SetNextWindowSize(new Vector2(Math.Min(36 * ImGui.GetFontSize(), ImGui.GetWindowWidth() - 40), 0));
            var open = true;
            if (!ImGui.BeginPopupModal(title, ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings))
            {
                pendingPluginConfirmation = null;
                return;
            }

            var manifest = release.Manifest;
            ImGui.TextWrapped(source.Installed is { } installed
                ? L.F("settings.plugin.updates.update_prompt", "Update {0} from {1} to {2} using {3}?",
                    manifest.Name, installed, manifest.Version, source.Repository)
                : L.F("settings.plugin.updates.confirm", "Install {0} {1} from {2}?",
                    manifest.Name, manifest.Version, source.Repository));
            ImGui.Separator();
            ImGui.TextWrapped(L.T("settings.plugin.updates.trust",
                "Plugins run with GameHelper’s permissions. Only install code you trust. Updates replace all files outside config/."));
            ImGui.Spacing();

            ImGui.PushStyleColor(ImGuiCol.Button, ImGuiTheme.AccentMuted);
            var confirm = ImGui.Button(updating
                ? L.Label("settings.plugin.updates.confirm_update", "Confirm update", "ConfirmPlugin")
                : L.Label("settings.plugin.updates.confirm_install", "Confirm installation", "ConfirmPlugin"));
            ImGui.PopStyleColor();
            ImGui.SameLine();
            var cancel = ImGui.Button(L.Label("settings.plugin.updates.cancel", "Cancel", "CancelPlugin")) ||
                ImGui.IsKeyPressed(ImGuiKey.Escape);
            var valid = source.Available && !source.Busy && ReferenceEquals(source.Release, release) &&
                PluginUpdateService.Sources.Contains(source);
            if (confirm || cancel || !valid)
            {
                pendingPluginConfirmation = null;
                ImGui.CloseCurrentPopup();
                if (confirm && !cancel && valid)
                {
                    source.Install();
                }
            }

            ImGui.EndPopup();
        }

        private static void DrawPluginErrorsPopup()
        {
            var sources = PluginUpdateService.Sources;
            if (selectedSettingsPage != PluginManagerPageId || pendingPluginConfirmation != null || pendingSourceChoice != null ||
                !isOverlayRunningLocal || !sources.Any(s => s.Error is { Pending: true }))
            {
                return;
            }

            var title = L.Title("settings.plugin.updates.errors_title", "Plugin update errors", "PluginErrors");
            if (!ImGui.IsPopupOpen(title))
            {
                // Collect concurrent results before notifying, unless the user clicked a failure.
                if ((!showPluginErrorsNow && sources.Any(s => s.Busy)) ||
                    ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId))
                {
                    return;
                }

                showPluginErrorsNow = false;
                ImGui.OpenPopup(title);
            }

            var center = ImGui.GetWindowPos() + ImGui.GetWindowSize() * 0.5f;
            var maxHeight = ImGui.GetWindowHeight() * 0.6f;
            ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f));
            ImGui.SetNextWindowSize(new Vector2(Math.Min(36 * ImGui.GetFontSize(), ImGui.GetWindowWidth() - 40), 0));
            var open = true;
            if (ImGui.BeginPopupModal(title, ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings))
            {
                ImGui.SetNextWindowSizeConstraints(Vector2.Zero, new Vector2(float.MaxValue, maxHeight));
                if (ImGui.BeginChild("Failures", Vector2.Zero, ImGuiChildFlags.AutoResizeY))
                {
                    ImGui.PushTextWrapPos(0);
                    foreach (var source in sources)
                    {
                        if (source.Error is { Pending: true } failure)
                        {
                            DrawPluginFailure(source, failure);
                        }
                    }

                    ImGui.PopTextWrapPos();
                }

                ImGui.EndChild();
                if (ImGui.Button(L.Label("settings.plugin.updates.close", "Close", "ClosePluginErrors")) ||
                    ImGui.IsKeyPressed(ImGuiKey.Escape))
                {
                    open = false;
                    ImGui.CloseCurrentPopup();
                }

                ImGui.SameLine();
                DrawPluginLogButton();
                ImGui.EndPopup();
            }

            if (!open)
            {
                foreach (var source in sources)
                {
                    if (source.Error is { } failure)
                    {
                        failure.Pending = false;
                    }
                }
            }
        }

        private static void DrawPluginFailure(PluginSource source, PluginFailure failure)
        {
            var name = source.Name ?? source.Repository[(source.Repository.LastIndexOf('/') + 1)..];
            var heading = failure.Git switch
            {
                GitOperation.Integrate => L.F("settings.plugin.git.add_failed", "Could not add {0} to the solution", name),
                GitOperation.Fetch => L.F("settings.plugin.git.fetch_failed", "Could not fetch changes for {0}", name),
                GitOperation.Pull => L.F("settings.plugin.git.pull_failed", "Could not pull changes for {0}", name),
                _ when failure.Version == null => L.F("settings.plugin.updates.check_failed", "Could not check {0}", name),
                _ when source.Installed == null => L.F("settings.plugin.updates.install_failed", "Could not install {0} {1}", name, failure.Version),
                _ => L.F("settings.plugin.updates.update_failed", "Could not update {0} to {1}", name, failure.Version),
            };
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.Danger);
            ImGui.TextUnformatted(heading);
            ImGui.PopStyleColor();
            ImGui.TextUnformatted(source.Repository);
            ImGui.TextUnformatted(PluginErrorMessage(failure.Cause));
            ImGui.Spacing();
            ImGui.Separator();
        }

        private static string PluginErrorMessage(Exception error) => error switch
        {
            OperationCanceledException => L.T("settings.plugin.updates.timeout", "The GitHub request timed out. Try again later."),
            HttpRequestException { StatusCode: HttpStatusCode.NotFound } => L.T("settings.plugin.updates.not_found",
                "GitHub could not find the repository, release or required file. Check the URL and make sure the release is public."),
            _ => error.Message,
        };

        private static readonly Vector4 PluginVersionWarning = new(1f, 0.88f, 0.18f, 1f);

        private static void DrawPluginRow(PluginContainer? container, PluginSource? source)
        {
            // A rebuild can replace files before a hot reload. Prefer the actual loaded assembly.
            var assembly = container?.AssemblyInfo ?? source?.InstalledAssembly;
            var target = assembly?.GameHelperVersion;
            var mismatch = target != null && target != PluginManifest.Host;
            var name = container?.Name ?? source!.Name ?? source.Repository[(source.Repository.LastIndexOf('/') + 1)..];
            var description = container != null ? container.Plugin.GetDescription() : source!.Repository["https://github.com/".Length..];
            if (mismatch)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, PluginVersionWarning);
                ImGui.PushStyleColor(ImGuiCol.TextDisabled, PluginVersionWarning);
            }

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(name);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            if (string.IsNullOrWhiteSpace(description))
            {
                ImGui.TextDisabled("-");
            }
            else
            {
                ImGui.TextUnformatted(description);
                if (ImGui.IsItemHovered())
                {
                    PluginTooltip(container != null ? description : source!.Release?.Manifest.Description ?? source.Repository);
                }
            }

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(assembly?.PluginVersion.ToString() ?? "-");
            ImGui.TableNextColumn();
            if (target == null)
            {
                ImGui.TextColored(ImGuiTheme.Danger, L.T("settings.plugin.gh_unknown", "unknown"));
            }
            else
            {
                ImGui.TextColored(mismatch ? PluginVersionWarning : ImGuiTheme.Success,
                    target.Revision == 0 ? target.ToString(3) : target.ToString());
                if (mismatch && ImGui.IsItemHovered())
                {
                    PluginTooltip(L.F("settings.plugin.gh_mismatch",
                        "Built for GameHelper {0}. You are running {1}. This plugin may not work as expected.", target, PluginManifest.Host));
                }
            }

            if (source is { FromSource: true, DeclaredMinimum: { } minimum })
            {
                ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                ImGui.TextColored(minimum == PluginManifest.Host.ToString(3) ? ImGuiTheme.Success : PluginVersionWarning,
                    $"({minimum})");
                if (ImGui.IsItemHovered())
                {
                    PluginTooltip(L.F("settings.plugin.gh_minimum",
                        "The Git checkout's plugin.json declares GameHelper {0} as the minimum version.", minimum));
                }
            }

            ImGui.TableNextColumn();
            DrawUpdateActions(name, source, mismatch);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            if (container == null)
            {
                ImGui.TextDisabled(assembly == null
                    ? L.T("settings.plugin.updates.absent", "Absent")
                    : L.T("settings.plugin.updates.unloaded", "Unloaded"));
                ImGui.TableNextColumn();
                ImGui.TextDisabled("-");
            }
            else
            {
                var enabled = container.Metadata.Enable;
                var statusColor = enabled ? ImGuiTheme.Success : ImGuiTheme.TextMuted;
                ImGui.TextColored(mismatch ? PluginVersionWarning : statusColor, enabled
                    ? L.T("settings.plugin.status.active", "Active")
                    : L.T("settings.plugin.status.off", "Off"));
                ImGui.TableNextColumn();
                if (ImGui.Checkbox($"##enable_{name}", ref enabled))
                {
                    SetPluginEnabled(container, enabled);
                }
            }

            if (mismatch)
            {
                ImGui.PopStyleColor(2);
            }
        }

        private static void DrawUpdateActions(string name, PluginSource? source, bool mismatch)
        {
            if (source == null)
            {
                ImGui.TextDisabled(PluginManifest.IsBundled(name)
                    ? L.T("settings.plugin.updates.bundled", "Bundled with GameHelper")
                    : L.T("settings.plugin.updates.local", "Local"));
                return;
            }

            if (source.Busy)
            {
                ImGui.TextDisabled(source.GitAction switch
                {
                    GitOperation.Integrate => L.T("settings.plugin.git.adding", "Adding project…"),
                    GitOperation.Fetch => L.T("settings.plugin.git.fetching", "Fetching…"),
                    GitOperation.Pull => L.T("settings.plugin.git.pulling", "Pulling…"),
                    _ when source.Installing => L.T("settings.plugin.updates.installing", "Installing…"),
                    _ => L.T("settings.plugin.updates.checking", "Checking…"),
                });
                return;
            }

            ImGui.PushID(source.Repository);
            if (source.Error is { } failure)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, mismatch ? PluginVersionWarning : ImGuiTheme.Danger);
                if (ImGui.SmallButton(failure.Cause is InvalidDataException
                    ? L.Label("settings.plugin.updates.blocked", "Blocked", "PluginError")
                    : L.Label("settings.plugin.updates.failed", "Failed", "PluginError")))
                {
                    failure.Pending = true;
                    showPluginErrorsNow = true;
                }

                ImGui.PopStyleColor();
                if (ImGui.IsItemHovered())
                {
                    PluginTooltip(source.Repository + "\n" + PluginErrorMessage(failure.Cause));
                }

                ImGui.SameLine();
            }
            else if (source.FromSource)
            {
                if (PluginGit.Current is not { Available: true })
                {
                    ImGui.TextDisabled(L.T("settings.plugin.git.unavailable", "Git unavailable"));
                }
                else if (source.Behind is > 0)
                {
                    ImGui.TextColored(mismatch ? PluginVersionWarning : new Vector4(1f, 0.78f, 0.3f, 1f),
                        L.F("settings.plugin.git.behind", "Git: {0} behind", source.Behind.Value));
                }
                else if (source.NeedsBuild)
                {
                    ImGui.TextUnformatted(L.T("settings.plugin.git.build", "Build and reload"));
                }
                else
                {
                    ImGui.TextDisabled(source.Behind == 0 ? L.T("settings.plugin.git.current", "Git up to date") : "Git");
                }

                ImGui.SameLine();
            }
            else if (source.Release != null)
            {
                if (source.Available)
                {
                    ImGui.TextColored(mismatch ? PluginVersionWarning : new Vector4(1f, 0.78f, 0.3f, 1f),
                        L.F("settings.plugin.updates.new", "new: {0}", source.Release.Manifest.Version));
                }
                else
                {
                    ImGui.TextDisabled(L.T("settings.plugin.updates.current", "Up to date"));
                }

                ImGui.SameLine();
            }

            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.30f, 0.34f, 0.45f, 1));
            ImGui.BeginDisabled(source.FromSource && PluginGit.Current is not { Available: true });
            if (ImGui.SmallButton(L.Label("settings.plugin.updates.check", "Check", "CheckPlugin")))
            {
                source.Check();
            }

            ImGui.EndDisabled();
            if (ImGui.IsItemHovered())
            {
                PluginTooltip(source.Repository);
            }

            if (source.FromSource && source.Available)
            {
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Button, ImGuiTheme.AccentMuted);
                if (ImGui.SmallButton(L.Label("settings.plugin.git.pull", "Pull", "PullPlugin")))
                {
                    source.StartGit(GitOperation.Pull);
                }

                ImGui.PopStyleColor();
            }
            else if (source.Available && source.Release is { } release)
            {
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Button, ImGuiTheme.AccentMuted);
                if (ImGui.SmallButton(source.Installed == null
                    ? L.Label("settings.plugin.updates.install", "Install", "InstallPlugin")
                    : L.Label("settings.plugin.updates.update", "Update", "UpdatePlugin")))
                {
                    pendingPluginConfirmation = (source, release);
                }

                ImGui.PopStyleColor();
            }

            if (!source.FromSource && PluginGit.Current != null)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton(L.Label("settings.plugin.git.use", "Use Git", "SwitchToGit")) && !source.Busy)
                {
                    pendingSourceChoice = (source, false);
                }
            }

            ImGui.SameLine();
            if (ImGui.SmallButton(L.Label("settings.plugin.updates.remove", "Remove link", "UnlinkPlugin")) && !source.Busy)
            {
                PluginUpdateService.Remove(source);
            }

            ImGui.PopStyleColor();
            ImGui.PopID();
        }

        private static void PluginTooltip(string text)
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(450f);
            ImGui.TextUnformatted(text);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }
}
