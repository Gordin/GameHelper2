// <copyright file="SettingsWindow.Updates.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Settings
{
    using System;
    using System.IO;
    using System.Threading.Tasks;
    using Coroutine;
    using CoroutineEvents;
    using GameHelper.Updates;
    using ImGuiNET;
    using L = GameHelper.Localization.OverlayLocalization;

    internal static partial class SettingsWindow
    {
        private const string UpdatePageId = "core:updates";
        private static Task? updateTask;
        private static Task<bool>? restartTask;
        private static OfficialRelease? latest;
        private static string updateStatus = "";
        private static string? downloadDigest;
        private static bool hasBackup;
        private static UpdateNotice displayedNotice;

        private static void InitializeUpdates()
        {
            hasBackup = UpdateInstaller.HasBackup;
            if (!Core.GHSettings.CheckGameHelperUpdates || UpdateWorker.Notice != UpdateNotice.None)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory("configs");
                const string stamp = "configs/gh-update-check";
                using var file = new FileStream(stamp, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                if (file.Length > 0 && File.GetLastWriteTimeUtc(stamp) > DateTime.UtcNow.AddDays(-1))
                {
                    return;
                }

                file.WriteByte(1);
                CheckRelease(Core.GHSettings.DownloadGameHelperUpdates);
            }
            catch (Exception)
            {
                updateStatus = L.T("settings.updates.error", "Update check failed. Check your connection and folder permissions.");
            }
        }

        private static void CheckRelease(bool download)
        {
            latest = null;
            updateStatus = L.T("settings.updates.checking", "Checking GitHub…");
            updateTask = Task.Run(async () =>
            {
                try
                {
                    latest = await OfficialRelease.Fetch();
                    if (latest.Version <= OfficialRelease.Current)
                    {
                        updateStatus = L.T("settings.updates.current", "GameHelper is up to date.");
                    }
                    else if (download)
                    {
                        updateStatus = L.F("settings.updates.downloading", "Downloading {0}…", latest.Name);
                        await latest.Download();
                        downloadDigest = latest.Digest;
                        updateStatus = L.F("settings.updates.verified", "{0} matches the SHA-256 checksum on GitHub. It will be verified again and installed on the next start.", latest.Name);
                    }
                    else
                    {
                        updateStatus = L.F("settings.updates.available", "Version {0} is available.", latest.Version);
                    }
                }
                catch (ReleaseSignatureException)
                {
                    updateStatus = L.T("settings.updates.signature_failed", "Publisher signature missing, invalid or inconsistent with GitHub. Update rejected.");
                }
                catch (InvalidDataException)
                {
                    updateStatus = L.T("settings.updates.unverified", "Release or SHA-256 verification failed. No update was staged.");
                }
                catch (IOException)
                {
                    updateStatus = L.T("settings.updates.write", "Could not stage the download. Check for an existing ZIP in Updates and verify folder permissions.");
                }
                catch (Exception)
                {
                    updateStatus = L.T("settings.updates.error", "Update check failed. Check your connection and folder permissions.");
                }
            });
        }

        private static Task<bool> RestartToInstall()
        {
            return UpdateWorker.Start(restore: false);
        }

        private static void DrawUpdates()
        {
            ImGui.Text(L.F("settings.updates.version", "Installed version {0}", OfficialRelease.Current));
            ImGui.TextDisabled("github.com/Gordin/GameHelper2");
            ImGui.Separator();
            ImGui.Checkbox(L.Label("settings.updates.check_start", "Check for updates on startup (once per day)", "GhCheck"), ref Core.GHSettings.CheckGameHelperUpdates);
            ImGui.BeginDisabled(!Core.GHSettings.CheckGameHelperUpdates);
            ImGui.Checkbox(L.Label("settings.updates.auto", "Automatically download updates for the next start", "GhAuto"), ref Core.GHSettings.DownloadGameHelperUpdates);
            ImGui.EndDisabled();
            ImGui.Spacing();
            ImGui.BeginDisabled(updateTask is { IsCompleted: false } || restartTask != null || downloadDigest != null);
            if (ImGui.Button(L.Label("settings.updates.check", "Check now", "GhCheckNow")))
            {
                CheckRelease(false);
            }

            if (latest?.Version > OfficialRelease.Current)
            {
                ImGui.SameLine();
                if (ImGui.Button(L.Label("settings.updates.download", "Download latest", "GhDownload")))
                {
                    CheckRelease(true);
                }
            }

            ImGui.EndDisabled();
            if (downloadDigest != null)
            {
                ImGui.SameLine();
                ImGui.BeginDisabled(updateTask is { IsCompleted: false } || restartTask != null);
                if (ImGui.Button(L.Label("settings.updates.restart", "Restart now", "GhRestartNow")))
                {
                    restartTask = RestartToInstall();
                }

                ImGui.EndDisabled();
            }

            ImGui.TextWrapped(restartTask != null
                ? L.T("settings.updates.rechecking", "Verifying files before restart…")
                : updateStatus);
            if (latest?.Version > OfficialRelease.Current)
            {
                ImGui.Text(L.F("settings.updates.signed", "Publisher signature verified for version {0}", latest.Version));
            }
            if (downloadDigest != null)
            {
                ImGui.TextWrapped("SHA-256  " + downloadDigest);
            }

            ImGui.TextWrapped(L.F("settings.updates.folder", "Pending updates folder: {0}", OfficialRelease.Pending));
            ImGui.Separator();
            ImGui.Text(L.T("settings.updates.backup", "Previous version"));
            if (!hasBackup)
            {
                ImGui.TextDisabled(L.T("settings.updates.none", "No backup available."));
                return;
            }

            ImGui.BeginDisabled(updateTask is { IsCompleted: false } || restartTask != null || downloadDigest != null);
            if (ImGui.Button(L.Label("settings.updates.restore", "Restore backup and restart", "GhRestore")))
            {
                restartTask = UpdateWorker.Start(true);
            }

            ImGui.SameLine();
            if (ImGui.Button(L.Label("settings.updates.clear", "Clear backup", "GhClear")))
            {
                ImGui.OpenPopup("GhClearConfirm");
            }

            if (ImGui.BeginPopup("GhClearConfirm"))
            {
                if (ImGui.Button(L.Label("settings.updates.confirm", "Permanently delete the backup", "GhDelete")))
                {
                    try
                    {
                        UpdateInstaller.Clear();
                        hasBackup = false;
                    }
                    catch (Exception)
                    {
                        updateStatus = L.T("settings.updates.clear_failed", "Could not delete the backup.");
                    }

                    ImGui.CloseCurrentPopup();
                }

                ImGui.EndPopup();
            }

            ImGui.EndDisabled();
        }

        private static void DrawUpdateNotice()
        {
            if (restartTask is { IsCompleted: true })
            {
                if (restartTask.IsCompletedSuccessfully && restartTask.Result)
                {
                    CoroutineHandler.RaiseEvent(GameHelperEvents.TimeToSaveAllSettings);
                    Core.GHSettings.IsOverlayRunning = false;
                }
                else if (downloadDigest != null && UpdateWorker.Notice is UpdateNotice.Invalid or UpdateNotice.Signature)
                {
                    downloadDigest = null;
                    latest = null;
                    updateStatus = L.T("settings.updates.rejected", "Verification failed. Remove the rejected ZIP from Updates before downloading again.");
                }

                restartTask = null;
            }

            if (UpdateWorker.Notice != UpdateNotice.None)
            {
                displayedNotice = UpdateWorker.Notice;
                UpdateWorker.Notice = UpdateNotice.None;
            }

            if (displayedNotice == UpdateNotice.None)
            {
                return;
            }

            var title = L.Title("settings.updates.notice", "GameHelper update", "GhUpdateNotice");
            if (!ImGui.IsPopupOpen(title))
            {
                ImGui.OpenPopup(title);
            }

            var open = true;
            if (ImGui.BeginPopupModal(title, ref open, ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.PushTextWrapPos(480);
                ImGui.TextUnformatted(displayedNotice switch
                {
                    UpdateNotice.Installed => L.F("settings.updates.success", "GameHelper was updated to {0}.", OfficialRelease.Current),
                    UpdateNotice.Restored => L.F("settings.updates.restored", "Restored GameHelper {0} from backup.", OfficialRelease.Current),
                    UpdateNotice.Signature => L.T("settings.updates.signature_failed", "Publisher signature missing, invalid or inconsistent with GitHub. Update rejected."),
                    UpdateNotice.Invalid => L.T("settings.updates.invalid", "Update rejected. The ZIP may be corrupt, unofficial, or outdated. Leave only one newer official GameHelper2_vX.Y.Z.zip in Updates. No update was applied."),
                    UpdateNotice.Offline => L.T("settings.updates.offline", "GitHub could not verify the pending update. It was left untouched for the next start."),
                    UpdateNotice.BackupInvalid => L.T("settings.updates.bad_backup", "The backup could not be verified. Restore cancelled."),
                    _ => L.T("settings.updates.failed", "The update could not be completed. Check folder permissions, disk space and Error.log."),
                });
                ImGui.PopTextWrapPos();
                if (ImGui.Button(L.Label("settings.updates.ok", "OK", "GhUpdateOk")))
                {
                    open = false;
                    ImGui.CloseCurrentPopup();
                }

                ImGui.EndPopup();
            }

            if (!open)
            {
                displayedNotice = UpdateNotice.None;
            }
        }
    }
}
