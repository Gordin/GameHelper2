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
    internal static partial class PManager
    {
        // Frames to wait for an unloaded plugin's AssemblyLoadContext to be collected (and its
        // DLL file released) before falling back to "apply on next start".
        private const int MaxInstallUnloadFrames = 180;

        private static readonly Queue<InstallJob> PendingInstallJobs = new();

        /// <summary>Directory holding staged plugin files that are copied in on the next start.</summary>
        internal static DirectoryInfo PendingInstallsDirectory => new("PendingPluginUpdates");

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
            if (Directory.Exists(target))
            {
                Directory.Delete(target, true);
            }

            CopyDirectory(stagedDirectory, target);
        }

        /// <summary>Copies every staged plugin from PendingPluginUpdates into Plugins (startup only).</summary>
        private static void ApplyPendingPluginInstalls()
        {
            try
            {
                var pending = PendingInstallsDirectory;
                if (!pending.Exists)
                {
                    return;
                }

                foreach (var staged in pending.GetDirectories())
                {
                    try
                    {
                        CopyDirectory(staged.FullName, Path.Join(State.PluginsDirectory.FullName, staged.Name));
                        staged.Delete(true);
                        Console.WriteLine($"[PManager] Applied pending update for plugin {staged.Name}.");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[PManager] Failed to apply pending update for plugin {staged.Name}: {ex.Message}");
                    }
                }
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

                PluginInstallResult result;
                WeakReference? alcReference = null;
                var wasEnabled = false;
                try
                {
                    (alcReference, wasEnabled) = UnloadForInstall(job.PluginName);
                }
                catch (Exception ex)
                {
                    Complete(job, new PluginInstallResult(job.PluginName, PluginInstallStatus.Failed,
                        $"Unloading the old version failed: {ex.Message}"));
                    continue;
                }

                // Wait until the old assembly is actually collected, so its DLL is no longer locked.
                var frames = 0;
                while (alcReference is { IsAlive: true } && frames < MaxInstallUnloadFrames)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    frames++;
                    yield return new Wait(GameHelperEvents.OnPostRender);
                }

                try
                {
                    result = ReplaceAndLoad(job, alcReference is { IsAlive: true }, wasEnabled);
                }
                catch (Exception ex)
                {
                    result = new PluginInstallResult(job.PluginName, PluginInstallStatus.Failed, ex.Message);
                }

                Complete(job, result);
            }
        }

        private static (WeakReference? AlcReference, bool WasEnabled) UnloadForInstall(string pluginName)
        {
            PluginContainer? container;
            lock (Plugins)
            {
                container = Plugins.FirstOrDefault(p => string.Equals(p.Name, pluginName, StringComparison.OrdinalIgnoreCase));
            }

            if (container == null)
            {
                return (null, false);
            }

            var wasEnabled = container.Metadata.Enable;
            try
            {
                DisablePlugin(container); // saves settings + OnDisable
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PManager] {pluginName} threw while disabling for update: {ex.Message}");
            }

            SavePluginMetadata();
            lock (Plugins)
            {
                Plugins.Remove(container);
            }

            var reference = new WeakReference(container.Alc);
            QueuePluginAssemblyUnload(container);
            return (reference, wasEnabled);
        }

        private static PluginInstallResult ReplaceAndLoad(InstallJob job, bool oldAssemblyStillAlive, bool wasEnabled)
        {
            var pluginDir = new DirectoryInfo(Path.Join(State.PluginsDirectory.FullName, job.PluginName));
            if (oldAssemblyStillAlive || !TryCopyDirectory(job.StagedDirectory, pluginDir.FullName))
            {
                StageForNextStart(job.PluginName, job.StagedDirectory);
                return new PluginInstallResult(job.PluginName, PluginInstallStatus.PendingRestart,
                    "The old version could not be unloaded (its files are still in use). " +
                    "The update is staged and will be applied when GameHelper restarts.");
            }

            pluginDir.Refresh();
            var loaded = LoadPlugin(pluginDir);
            if (loaded == null)
            {
                return new PluginInstallResult(job.PluginName, PluginInstallStatus.Failed,
                    "Files were installed, but the plugin failed to load. See the GameHelper console.");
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

            if (container != null && wasEnabled)
            {
                container.Metadata.Enable = false;
                SetPluginEnabled(container, true);
            }

            return new PluginInstallResult(loaded.Name, PluginInstallStatus.Installed,
                wasEnabled ? "Updated and re-enabled." : "Installed. Enable it in the plugin list.");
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

        private static bool TryCopyDirectory(string source, string destination)
        {
            try
            {
                CopyDirectory(source, destination);
                return true;
            }
            catch (IOException ex)
            {
                Console.WriteLine($"[PManager] Copy into {destination} failed: {ex.Message}");
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                Console.WriteLine($"[PManager] Copy into {destination} failed: {ex.Message}");
                return false;
            }
        }

        // Overwrites files that exist in the source; never deletes anything in the destination
        // (keeps the plugin's config/ folder and user files).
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
