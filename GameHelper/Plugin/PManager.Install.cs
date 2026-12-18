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
    using Utils;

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
    ///     <para>
    ///         If the old version is still in memory after the swap, the new one is only loaded at the next
    ///         start; its backup is kept as <c>PendingPluginUpdates/&lt;name&gt;.previous</c>, and if the new
    ///         version does not load at that start the previous one is put back and loaded once
    ///         (<see cref="RestorePreviousVersionsIfNotLoaded" />).
    ///     </para>
    ///     <para>
    ///         Staging into <c>PendingPluginUpdates/&lt;name&gt;</c> copies to <c>&lt;name&gt;.tmp</c> first and
    ///         renames it, so a half copy is never applied. While an install runs, the plugin's name is in
    ///         <see cref="InstallingPlugins" /> and the normal loaders skip it, and at most one container
    ///         per plugin name is ever registered.
    ///     </para>
    /// </remarks>
    internal static partial class PManager
    {
        // Frames to wait for an unloaded plugin's AssemblyLoadContext to be collected. Plugin DLLs are loaded
        // from memory, so nothing is locked: a context that is still alive afterwards only means the old
        // version stays in memory, and the new one loads at the next start.
        private const int MaxInstallUnloadFrames = 30;

        // The only part of an installed plugin's directory that survives an update.
        private const string UserConfigFolder = "config";

        // Suffixes of PendingPluginUpdates entries that are not staged plugins.
        private const string StagingSuffix = ".tmp";
        private const string PreviousSuffix = ".previous";

        private static readonly Queue<InstallJob> PendingInstallJobs = new();

        /// <summary>
        ///     Plugin directory names with an install in progress (unloaded, files about to be swapped):
        ///     the normal loaders skip them. Render thread only.
        /// </summary>
        private static readonly HashSet<string> InstallingPlugins = new(StringComparer.OrdinalIgnoreCase);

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

        /// <summary>
        ///     Copies a staged plugin into PendingPluginUpdates so it is applied on the next start. The copy goes
        ///     to a <c>.tmp</c> sibling first and is renamed into place, so a failed copy never replaces the target.
        /// </summary>
        internal static void StageForNextStart(string pluginName, string stagedDirectory)
        {
            var target = Path.Join(PendingInstallsDirectory.FullName, pluginName);
            var temporary = target + StagingSuffix;
            try
            {
                DeleteDirectoryIfExists(temporary);
                CopyDirectory(stagedDirectory, temporary);
                DeleteDirectoryIfExists(target);
                Directory.Move(temporary, target);
            }
            catch
            {
                TryDeleteDirectory(temporary);
                throw;
            }
        }

        /// <summary>Returns true if the loaders must not load this plugin directory now.</summary>
        private static bool IsInstalling(string pluginDirectoryName)
        {
            if (!InstallingPlugins.Contains(pluginDirectoryName))
            {
                return false;
            }

            Log.Info($"Not loading {pluginDirectoryName}: it is being installed.", "PManager");
            return true;
        }

        // Removes a staged update left by an earlier attempt; the version just swapped in supersedes it.
        private static void DiscardStagedUpdate(string pluginName)
        {
            var staged = Path.Join(PendingInstallsDirectory.FullName, pluginName);
            try
            {
                DeleteDirectoryIfExists(staged);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Could not remove the stale staged update of {pluginName}; it is applied at the next start.", ex, "PManager");
            }
        }

        // Keeps the previous version until the new one has loaded once (see RestorePreviousVersionsIfNotLoaded).
        private static void KeepPreviousVersion(string pluginName, string backup)
        {
            try
            {
                var previous = Path.Join(PendingInstallsDirectory.FullName, pluginName + PreviousSuffix);
                Directory.CreateDirectory(PendingInstallsDirectory.FullName);
                DeleteDirectoryIfExists(previous);
                Directory.Move(backup, previous);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Could not keep the previous version of {pluginName}; it is not restored if the new one fails to load.", ex, "PManager");
                TryDeleteDirectory(backup);
            }
        }

        /// <summary>
        ///     Startup, after the plugins are loaded: a plugin with a kept previous version (<c>&lt;name&gt;.previous</c>)
        ///     that did not load gets that version back and loaded once. The kept version is removed in either case.
        /// </summary>
        private static void RestorePreviousVersionsIfNotLoaded()
        {
            try
            {
                var pending = PendingInstallsDirectory;
                if (!pending.Exists)
                {
                    return;
                }

                foreach (var previous in pending.GetDirectories("*" + PreviousSuffix))
                {
                    var name = previous.Name[..^PreviousSuffix.Length];
                    try
                    {
                        var pluginDir = PluginDirectoryPath(name);
                        if (string.IsNullOrEmpty(name) || IsPluginLoaded(name) || IsLink(pluginDir))
                        {
                            previous.Delete(true);
                            continue;
                        }

                        var work = InstallWorkDirectory.FullName;
                        var broken = Path.Join(work, name + ".failed");
                        Directory.CreateDirectory(work);
                        DeleteDirectoryIfExists(broken);
                        if (Directory.Exists(pluginDir))
                        {
                            Directory.Move(pluginDir, broken);
                        }

                        Directory.Move(previous.FullName, pluginDir);
                        TryDeleteDirectory(broken);
                        Log.Warning($"The new version of {name} did not load; the previous version was restored.", "PManager");

                        var loaded = LoadPlugin(new DirectoryInfo(pluginDir));
                        if (loaded != null)
                        {
                            LoadPluginMetadata(new[] { loaded });
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"Restoring the previous version of {name} failed.", ex, "PManager");
                        TryDeleteDirectory(previous.FullName);
                    }
                }

                if (pending.Exists && pending.GetFileSystemInfos().Length == 0)
                {
                    pending.Delete();
                }
            }
            catch (Exception ex)
            {
                Log.Error("Failed to restore previous plugin versions.", ex, "PManager");
            }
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
                        if (staged.Name.EndsWith(StagingSuffix, StringComparison.OrdinalIgnoreCase))
                        {
                            // An interrupted staging copy: never applied.
                            TryDeleteDirectory(staged.FullName);
                            continue;
                        }

                        if (staged.Name.EndsWith(PreviousSuffix, StringComparison.OrdinalIgnoreCase))
                        {
                            // Handled after loading by RestorePreviousVersionsIfNotLoaded.
                            continue;
                        }

                        try
                        {
                            var backup = SwapInPluginDirectory(staged.Name, staged.FullName);
                            if (backup != null)
                            {
                                TryDeleteDirectory(backup);
                            }

                            staged.Delete(true);
                            Log.Info($"Applied pending update for plugin {staged.Name}.", "PManager");
                        }
                        catch (Exception ex)
                        {
                            Log.Error($"Failed to apply pending update for plugin {staged.Name}.", ex, "PManager");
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
                Log.Error("Failed to apply pending plugin updates.", ex, "PManager");
            }
        }

        // Every non-yield step runs in a helper that catches its own exceptions (C# forbids yield inside
        // try/catch), so nothing escapes this coroutine and kills the install queue.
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

                // The files of this plugin are already replaced while its old version is still in memory;
                // installing again now would load a second copy next to it.
                if (PendingRestartPlugins.Contains(job.PluginName))
                {
                    Complete(job, new PluginInstallResult(job.PluginName, PluginInstallStatus.Failed,
                        "Restart GameHelper first: the previous update of this plugin is still waiting."));
                    continue;
                }

                // 1) Unload the running version.
                var unloaded = BeginInstall(job);
                if (unloaded == null)
                {
                    continue;
                }

                // 2) Give the old AssemblyLoadContext a few frames to be collected.
                var frames = 0;
                while (unloaded.AlcReference is { IsAlive: true } && frames++ < MaxInstallUnloadFrames)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    yield return new Wait(GameHelperEvents.OnPostRender);
                }

                // 3) Swap the files and load the new version (or leave that to the next start).
                Complete(job, FinishInstall(job, unloaded));
            }
        }

        private static UnloadedPlugin? BeginInstall(InstallJob job)
        {
            var name = job.PluginName;
            try
            {
                var pluginDir = PluginDirectoryPath(name);
                if (IsLink(pluginDir))
                {
                    Complete(job, new PluginInstallResult(name, PluginInstallStatus.Failed,
                        $"Plugins\\{name} is a link (junction/symlink) to another folder. Update it at its source instead."));
                    return null;
                }

                // Removed again in FinishInstall (or below on failure).
                InstallingPlugins.Add(name);
                var (alcReference, wasEnabled, disableError) = UnloadForInstall(name);
                var warning = disableError == null
                    ? string.Empty
                    : $" Warning: the old version threw while shutting down ({disableError}); restart GameHelper if anything misbehaves.";
                return new UnloadedPlugin(name, pluginDir, alcReference, wasEnabled, warning);
            }
            catch (Exception ex)
            {
                InstallingPlugins.Remove(name);
                Log.Error($"Unloading {name} for the update failed.", ex, "PManager");
                Complete(job, new PluginInstallResult(name, PluginInstallStatus.Failed,
                    $"Unloading the old version failed: {ex.Message}"));
                return null;
            }
        }

        /// <summary>Swaps the files, then loads the new version unless the old one is still in memory. Never throws.</summary>
        private static PluginInstallResult FinishInstall(InstallJob job, UnloadedPlugin old)
        {
            var name = old.Name;
            var oldStillAlive = old.AlcReference is { IsAlive: true };
            string? backup = null;
            var swapped = false;
            var oldReloaded = false;
            try
            {
                string? swapError = null;
                try
                {
                    backup = SwapInPluginDirectory(name, job.StagedDirectory);
                    swapped = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    swapError = ex.Message;
                }

                if (swapError != null)
                {
                    if (oldStillAlive)
                    {
                        // The old version is still in memory: do not load it again, wait for the restart.
                        StageForNextStart(name, job.StagedDirectory);
                        PendingRestartPlugins.Add(name);
                        return new PluginInstallResult(name, PluginInstallStatus.PendingRestart,
                            $"The update could not be applied now: its files could not be replaced ({swapError}). It is staged and will be applied when GameHelper restarts.{old.Warning}");
                    }

                    // Set first: if anything below throws, recovery must not load the old version a second time.
                    oldReloaded = true;
                    ReloadPlugin(old.PluginDir, old.WasEnabled, out _, out _);
                    return StageInsteadOfInstall(job, $"its files could not be replaced now ({swapError})", old.Warning);
                }

                if (oldStillAlive)
                {
                    // Files are swapped; the new version is not loaded next to the old one. The previous version
                    // is kept until the new one has loaded at the next start.
                    if (backup != null)
                    {
                        KeepPreviousVersion(name, backup);
                    }

                    DiscardStagedUpdate(name);
                    PendingRestartPlugins.Add(name);
                    return new PluginInstallResult(name, PluginInstallStatus.PendingRestart,
                        "Files are updated. The previous version could not be released from memory, so the new version loads when GameHelper restarts." + old.Warning);
                }

                var loaded = ReloadPlugin(old.PluginDir, old.WasEnabled, out var failedAlc, out var enableError);
                if (loaded != null)
                {
                    if (backup != null)
                    {
                        TryDeleteDirectory(backup);
                    }

                    DiscardStagedUpdate(name);
                    var text = enableError != null
                        ? $"Installed, but it failed to start: {enableError}. See the log."
                        : old.WasEnabled ? "Updated and re-enabled." : "Installed. Enable it in the plugin list.";
                    return new PluginInstallResult(loaded.Name, PluginInstallStatus.Installed, text + old.Warning);
                }

                // It did not load: its files are not locked, so put the previous version back right away.
                failedAlc?.Unload();
                return RollBack(name, old.PluginDir, backup, old.WasEnabled);
            }
            catch (Exception ex)
            {
                Log.Error($"Installing {name} failed unexpectedly.", ex, "PManager");
                return RecoverFromUnexpected(name, old, backup, swapped, oldStillAlive, oldReloaded, ex);
            }
            finally
            {
                InstallingPlugins.Remove(name);
            }
        }

        private static PluginInstallResult RecoverFromUnexpected(
            string name, UnloadedPlugin old, string? backup, bool swapped, bool oldStillAlive, bool oldReloaded, Exception cause)
        {
            var failed = new PluginInstallResult(name, PluginInstallStatus.Failed, $"Installing failed: {cause.Message}");
            try
            {
                if (!swapped)
                {
                    // The old files are untouched. Never register a second container of the same plugin.
                    if (!oldStillAlive && !oldReloaded && !IsPluginLoaded(name))
                    {
                        ReloadPlugin(old.PluginDir, old.WasEnabled, out _, out _);
                    }

                    return failed;
                }

                if (oldStillAlive)
                {
                    PendingRestartPlugins.Add(name);
                    return new PluginInstallResult(name, PluginInstallStatus.PendingRestart,
                        "Files are updated. The previous version could not be released from memory, so the new version loads when GameHelper restarts." + old.Warning);
                }

                RemoveRegisteredContainer(name, old.WasEnabled);
                return RollBack(name, old.PluginDir, backup, old.WasEnabled);
            }
            catch (Exception ex)
            {
                Log.Error($"Recovering {name} after a failed install failed too.", ex, "PManager");
                if (backup != null && Directory.Exists(backup))
                {
                    try
                    {
                        // Never leave the backup only in the work directory (deleted at start-up).
                        StageForNextStart(name, backup);
                        PendingRestartPlugins.Add(name);
                    }
                    catch (Exception stageException)
                    {
                        Log.Error($"Staging the backup of {name} failed.", stageException, "PManager");
                    }
                }

                return failed;
            }
        }

        // Unloads and forgets the container of a plugin that was registered by a failed install.
        private static void RemoveRegisteredContainer(string name, bool wasEnabled)
        {
            PluginContainer? container;
            lock (Plugins)
            {
                container = Plugins.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                if (container != null)
                {
                    Plugins.Remove(container);
                }
            }

            if (container == null)
            {
                return;
            }

            try
            {
                DisablePlugin(container);
            }
            catch (Exception ex)
            {
                Log.Error($"{name} threw while being removed after a failed install.", ex, "PManager");
            }

            container.Metadata.Enable = wasEnabled;
            SavePluginMetadata();
            QueuePluginAssemblyUnload(container);
        }

        private static PluginInstallResult StageInsteadOfInstall(InstallJob job, string reason, string warning)
        {
            StageForNextStart(job.PluginName, job.StagedDirectory);
            return new PluginInstallResult(job.PluginName, PluginInstallStatus.PendingRestart,
                $"The update could not be applied now: {reason}. It is staged and will be applied when GameHelper restarts.{warning}");
        }

        private static PluginInstallResult RollBack(string name, string pluginDir, string? backup, bool wasEnabled)
        {
            const string failed = "The new version failed to load (see the log (Settings \u2192 Plugins \u2192 Open log)).";
            try
            {
                // Move the broken version out in one step (fails as a whole if something holds it), then delete it.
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
                try
                {
                    ReloadPlugin(pluginDir, wasEnabled, out _, out _);
                }
                catch (Exception ex)
                {
                    Log.Error($"Reloading the restored previous version of {name} failed.", ex, "PManager");
                }

                return new PluginInstallResult(name, PluginInstallStatus.Failed, failed + " The previous version was restored.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Something still holds the broken version; restore the previous one on the next start.
                if (backup != null)
                {
                    StageForNextStart(name, backup);
                    PendingRestartPlugins.Add(name);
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
            bool storedEnable;
            lock (Plugins)
            {
                container = Plugins.FirstOrDefault(p => string.Equals(p.Name, pluginName, StringComparison.OrdinalIgnoreCase));
                storedEnable = PluginMetadataByName.TryGetValue(pluginName, out var stored) && stored.Enable;
            }

            if (container == null)
            {
                // Not loaded (e.g. disabled by a start-up failure): keep what the user had chosen.
                return (null, storedEnable, null);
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
                Log.Error($"{pluginName} threw while disabling for update.", ex, "PManager");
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
        /// <param name="failedAlc">When loading fails after its DLL was read: the load context to unload.</param>
        /// <param name="enableError">Set when enabling the loaded plugin failed (it stays loaded, disabled).</param>
        /// <returns>The loaded plugin, or null on failure.</returns>
        private static PluginWithName? ReloadPlugin(
            string pluginDir, bool enable, out PluginAssemblyLoadContext? failedAlc, out string? enableError)
        {
            failedAlc = null;
            enableError = null;
            var dir = new DirectoryInfo(pluginDir);
            if (!dir.Exists || SkipPendingRestart(dir.Name))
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

            if (container != null)
            {
                // The saved flag may say enabled; the normal transition runs conflict cleanup and OnEnable once.
                container.Metadata.Enable = false;
                if (enable)
                {
                    try
                    {
                        SetPluginEnabled(container, true);
                    }
                    catch (Exception ex)
                    {
                        enableError = ex.Message;
                        container.Metadata.Enable = false;
                        Log.Error($"{loaded.Name} failed to start after the install; left loaded but disabled.", ex, "PManager");
                    }
                }
            }

            return loaded;
        }

        private static void Complete(InstallJob job, PluginInstallResult result)
        {
            Log.Info($"Install {job.PluginName}: {result.Status} - {result.Message}", "PManager");
            try
            {
                job.OnCompleted?.Invoke(result);
            }
            catch (Exception ex)
            {
                Log.Error($"Install callback for {job.PluginName} threw.", ex, "PManager");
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

        private sealed record UnloadedPlugin(string Name, string PluginDir, WeakReference? AlcReference, bool WasEnabled, string Warning);

        private sealed record InstallJob(string PluginName, string StagedDirectory, Action<PluginInstallResult>? OnCompleted);
    }
}
