// <copyright file="PManager.Install.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Coroutine;
    using CoroutineEvents;
    using Settings;

    /// <summary>
    ///     Plugin install / update support: replaces a plugin's files and reloads it without
    ///     restarting GameHelper. Driven from <see cref="PluginInstaller" />.
    /// </summary>
    /// <remarks>
    ///     An install is a directory swap, never an in-place overwrite: the new version is assembled in
    ///     <see cref="InstallWorkDirectory" /> (release files + the user's <c>config/</c>), the old plugin
    ///     directory is moved aside as a backup and the new one moved in. If the new version does not load,
    ///     it is removed and the backup moved back and reloaded. So an update never leaves stale files of
    ///     the previous version, a half-copied mix, or a broken plugin without its previous version.
    /// </remarks>
    internal static partial class PManager
    {
        // Frames to wait for an unloaded plugin's AssemblyLoadContext to be collected (and its
        // DLL file released) before falling back to "apply on next start".
        private const int MaxInstallUnloadFrames = 180;

        // The only part of an installed plugin's directory that survives an update.
        private const string UserConfigFolder = "config";

        private static readonly Queue<InstallJob> PendingInstallJobs = new();

        /// <summary>Directory holding staged plugin files that are swapped in on the next start.</summary>
        internal static DirectoryInfo PendingInstallsDirectory => new("PendingPluginUpdates");

        /// <summary>Scratch directory for assembling new versions and keeping backups during an install.</summary>
        internal static DirectoryInfo InstallWorkDirectory => new("PluginInstallWork");

        internal static void EnqueueInstall(string pluginName, string stagedDirectory, Action<PluginInstallResult>? onCompleted)
        {
            lock (PendingInstallJobs)
            {
                PendingInstallJobs.Enqueue(new InstallJob(pluginName, stagedDirectory, onCompleted));
            }
        }

        internal static bool IsPluginLoaded(string pluginName)
        {
            lock (Plugins)
            {
                return Plugins.Any(p => string.Equals(p.Name, pluginName, StringComparison.OrdinalIgnoreCase));
            }
        }

        internal static string[] GetLoadedPluginNames()
        {
            lock (Plugins)
            {
                return Plugins.Select(p => p.Name).ToArray();
            }
        }

        /// <summary>Copies a staged plugin into PendingPluginUpdates so it is applied on the next start.</summary>
        internal static void StageForNextStart(string pluginName, string stagedDirectory)
        {
            var target = Path.Join(PendingInstallsDirectory.FullName, pluginName);
            DeleteDirectoryIfExists(target);
            CopyDirectory(stagedDirectory, target);
        }

        /// <summary>Swaps every staged plugin from PendingPluginUpdates into Plugins (startup only, nothing is loaded yet).</summary>
        private static void ApplyPendingPluginInstalls()
        {
            try
            {
                var pending = PendingInstallsDirectory;
                if (pending.Exists)
                {
                    foreach (var staged in pending.GetDirectories())
                    {
                        try
                        {
                            var backup = SwapInPluginDirectory(staged.Name, staged.FullName);
                            if (backup != null)
                            {
                                TryDeleteDirectory(backup);
                            }

                            staged.Delete(true);
                            Console.WriteLine($"[PManager] Applied pending update for plugin {staged.Name}.");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"[PManager] Failed to apply pending update for plugin {staged.Name}: {ex.Message}");
                        }
                    }
                }

                if (pending.Exists && pending.GetFileSystemInfos().Length == 0)
                {
                    pending.Delete();
                }

                // Leftovers of an interrupted install; anything that still mattered was staged above.
                DeleteDirectoryIfExists(InstallWorkDirectory.FullName);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PManager] Failed to apply pending plugin updates: {ex}");
            }
        }

        private static IEnumerator<Wait> ProcessPluginInstallsCoroutine()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.OnPostRender);
                InstallJob? job;
                lock (PendingInstallJobs)
                {
                    if (!PendingInstallJobs.TryDequeue(out job))
                    {
                        continue;
                    }
                }

                var name = job.PluginName;
                var pluginDir = PluginDirectoryPath(name);
                if (IsLink(pluginDir))
                {
                    Complete(job, new PluginInstallResult(name, PluginInstallStatus.Failed,
                        $"Plugins\\{name} is a link (junction/symlink) to another folder. Update it at its source instead."));
                    continue;
                }

                // 1) Unload the running version and wait until its DLL is released.
                WeakReference? alcReference;
                bool wasEnabled;
                string? disableError;
                try
                {
                    (alcReference, wasEnabled, disableError) = UnloadForInstall(name);
                }
                catch (Exception ex)
                {
                    Complete(job, new PluginInstallResult(name, PluginInstallStatus.Failed,
                        $"Unloading the old version failed: {ex.Message}"));
                    continue;
                }

                var warning = disableError == null
                    ? string.Empty
                    : $" Warning: the old version threw while shutting down ({disableError}); restart GameHelper if anything misbehaves.";

                var frames = 0;
                while (alcReference is { IsAlive: true } && frames++ < MaxInstallUnloadFrames)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    yield return new Wait(GameHelperEvents.OnPostRender);
                }

                if (alcReference is { IsAlive: true })
                {
                    Complete(job, StageInsteadOfInstall(job, "the old version could not be unloaded (its files are still in use)", warning));
                    continue;
                }

                // 2) Swap the directories. On failure the old files are untouched.
                string? backup;
                try
                {
                    backup = SwapInPluginDirectory(name, job.StagedDirectory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    ReloadPlugin(pluginDir, wasEnabled, out _);
                    Complete(job, StageInsteadOfInstall(job, $"its files could not be replaced now ({ex.Message})", warning));
                    continue;
                }

                // 3) Load the new version.
                var loaded = ReloadPlugin(pluginDir, wasEnabled, out var failedAlc);
                if (loaded != null)
                {
                    if (backup != null)
                    {
                        TryDeleteDirectory(backup);
                    }

                    Complete(job, new PluginInstallResult(loaded.Name, PluginInstallStatus.Installed,
                        (wasEnabled ? "Updated and re-enabled." : "Installed. Enable it in the plugin list.") + warning));
                    continue;
                }

                // 4) It did not load: release its DLL, then put the previous version back.
                failedAlc?.Unload();
                var failedReference = failedAlc == null ? null : new WeakReference(failedAlc);
                failedAlc = null;
                frames = 0;
                while (failedReference is { IsAlive: true } && frames++ < MaxInstallUnloadFrames)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    yield return new Wait(GameHelperEvents.OnPostRender);
                }

                Complete(job, RollBack(name, pluginDir, backup, wasEnabled));
            }
        }

        private static PluginInstallResult StageInsteadOfInstall(InstallJob job, string reason, string warning)
        {
            StageForNextStart(job.PluginName, job.StagedDirectory);
            return new PluginInstallResult(job.PluginName, PluginInstallStatus.PendingRestart,
                $"The update could not be applied now: {reason}. It is staged and will be applied when GameHelper restarts.{warning}");
        }

        private static PluginInstallResult RollBack(string name, string pluginDir, string? backup, bool wasEnabled)
        {
            const string failed = "The new version failed to load (see the GameHelper console).";
            try
            {
                // Move the broken version out in one step (fails as a whole if it is still locked), then delete it.
                var broken = Path.Join(InstallWorkDirectory.FullName, name + ".failed");
                DeleteDirectoryIfExists(broken);
                if (Directory.Exists(pluginDir))
                {
                    Directory.Move(pluginDir, broken);
                }

                TryDeleteDirectory(broken);
                if (backup == null)
                {
                    return new PluginInstallResult(name, PluginInstallStatus.Failed, failed + " Nothing was installed.");
                }

                Directory.Move(backup, pluginDir);
                ReloadPlugin(pluginDir, wasEnabled, out _);
                return new PluginInstallResult(name, PluginInstallStatus.Failed, failed + " The previous version was restored.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The broken version is still locked; restore the previous one on the next start.
                if (backup != null)
                {
                    StageForNextStart(name, backup);
                }

                return new PluginInstallResult(name, PluginInstallStatus.Failed,
                    failed + (backup == null
                        ? " Restart GameHelper and remove its folder."
                        : " The previous version will be restored when GameHelper restarts."));
            }
        }

        private static (WeakReference? AlcReference, bool WasEnabled, string? DisableError) UnloadForInstall(string pluginName)
        {
            PluginContainer? container;
            lock (Plugins)
            {
                container = Plugins.FirstOrDefault(p => string.Equals(p.Name, pluginName, StringComparison.OrdinalIgnoreCase));
            }

            if (container == null)
            {
                return (null, false, null);
            }

            var wasEnabled = container.Metadata.Enable;
            string? disableError = null;
            try
            {
                DisablePlugin(container); // saves settings + OnDisable
            }
            catch (Exception ex)
            {
                disableError = ex.Message;
                Console.WriteLine($"[PManager] {pluginName} threw while disabling for update: {ex}");
            }

            lock (Plugins)
            {
                Plugins.Remove(container);
            }

            // DisablePlugin cleared the flag; persist the user's choice instead, so a plugin that is only
            // reloaded after a restart (staged update, deferred rollback) comes back enabled.
            container.Metadata.Enable = wasEnabled;
            SavePluginMetadata();

            var reference = new WeakReference(container.Alc);
            QueuePluginAssemblyUnload(container);
            return (reference, wasEnabled, disableError);
        }

        /// <summary>
        ///     Assembles the new version (staged files + the current <c>config/</c>) in the work directory and
        ///     swaps it in for the plugin directory. Throws on failure, leaving the plugin directory as it was.
        /// </summary>
        /// <returns>The backup of the previous version, or null if the plugin was not installed.</returns>
        private static string? SwapInPluginDirectory(string pluginName, string stagedDirectory)
        {
            var pluginDir = PluginDirectoryPath(pluginName);
            if (IsLink(pluginDir))
            {
                throw new IOException($"Plugins\\{pluginName} is a link (junction/symlink); not replacing it.");
            }

            var work = InstallWorkDirectory.FullName;
            var newDir = Path.Join(work, pluginName + ".new");
            var backup = Path.Join(work, pluginName + ".old");
            Directory.CreateDirectory(work);
            DeleteDirectoryIfExists(newDir);
            DeleteDirectoryIfExists(backup);

            var hadOld = Directory.Exists(pluginDir);
            try
            {
                CopyDirectory(stagedDirectory, newDir);
                var userConfig = Path.Join(pluginDir, UserConfigFolder);
                if (Directory.Exists(userConfig))
                {
                    CopyDirectory(userConfig, Path.Join(newDir, UserConfigFolder));
                }

                if (hadOld)
                {
                    Directory.Move(pluginDir, backup);
                }

                try
                {
                    Directory.Move(newDir, pluginDir);
                }
                catch
                {
                    if (hadOld)
                    {
                        Directory.Move(backup, pluginDir);
                    }

                    throw;
                }
            }
            catch
            {
                TryDeleteDirectory(newDir);
                throw;
            }

            return hadOld ? backup : null;
        }

        /// <summary>Loads a plugin directory, registers it and restores its enabled state.</summary>
        /// <param name="pluginDir">The plugin directory.</param>
        /// <param name="enable">Whether to enable it after loading.</param>
        /// <param name="failedAlc">When loading fails after its DLL was opened: the load context to unload.</param>
        /// <returns>The loaded plugin, or null on failure.</returns>
        private static PluginWithName? ReloadPlugin(string pluginDir, bool enable, out PluginAssemblyLoadContext? failedAlc)
        {
            failedAlc = null;
            var dir = new DirectoryInfo(pluginDir);
            if (!dir.Exists)
            {
                return null;
            }

            var files = ReadPluginFiles(dir);
            if (files == null)
            {
                return null;
            }

            var relativePluginDir = dir.FullName.Replace(State.PluginsDirectory.FullName, State.PluginsDirectory.Name);
            var loaded = LoadPlugin(files.Value.assembly, files.Value.alc, relativePluginDir);
            if (loaded == null)
            {
                failedAlc = files.Value.alc;
                return null;
            }

            LoadPluginMetadata(new[] { loaded });
#if DEBUG
            if (!PluginNames.Contains(loaded.Name))
            {
                PluginNames.Add(loaded.Name);
            }
#endif
            PluginContainer? container;
            lock (Plugins)
            {
                container = Plugins.LastOrDefault(p => p.Name == loaded.Name);
            }

            if (container != null && enable)
            {
                container.Metadata.Enable = false;
                SetPluginEnabled(container, true);
            }

            return loaded;
        }

        private static void Complete(InstallJob job, PluginInstallResult result)
        {
            Console.WriteLine($"[PManager] Install {job.PluginName}: {result.Status} - {result.Message}");
            try
            {
                job.OnCompleted?.Invoke(result);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PManager] Install callback for {job.PluginName} threw: {ex}");
            }
        }

        private static string PluginDirectoryPath(string pluginName) => Path.Join(State.PluginsDirectory.FullName, pluginName);

        private static bool IsLink(string path) =>
            Directory.Exists(path) && new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint);

        private static void DeleteDirectoryIfExists(string path)
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                DeleteDirectoryIfExists(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Work-directory leftovers are removed on the next start.
            }
        }

        // Copies source into destination, overwriting files that exist in both.
        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.GetFiles(source))
            {
                File.Copy(file, Path.Join(destination, Path.GetFileName(file)), true);
            }

            foreach (var dir in Directory.GetDirectories(source))
            {
                CopyDirectory(dir, Path.Join(destination, Path.GetFileName(dir)));
            }
        }

        private sealed record InstallJob(string PluginName, string StagedDirectory, Action<PluginInstallResult>? OnCompleted);
    }
}
