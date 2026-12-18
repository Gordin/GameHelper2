// <copyright file="PManager.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Threading.Tasks;
    using Coroutine;
    using CoroutineEvents;
    using CTOUtils = ClickableTransparentOverlay.Win32.Utils;
    using Settings;
    using Ui;
    using Utils;

    internal record PluginWithName(string Name, IPCore Plugin, PluginAssemblyLoadContext Alc);

    /// <summary>A loaded plugin. <c>ManifestConflicts</c> is the plugin.json "conflicts" list read once at load.</summary>
    internal record PluginContainer(
        string Name,
        IPCore Plugin,
        PluginMetadata Metadata,
        PluginAssemblyLoadContext Alc,
        IReadOnlyList<string>? ManifestConflicts = null,
        string? ManifestAuthor = null);

    /// <summary>
    ///     Finds, loads and unloads the plugins.
    /// </summary>
    internal static partial class PManager
    {
        private const int MaxUnloadGcAttempts = 10;
        private static bool disableRendering = false;
        private static readonly Dictionary<string, PluginMetadata> PluginMetadataByName =
            new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<PendingPluginUnload> PendingPluginUnloads = new();
#if DEBUG
        internal static readonly List<string> PluginNames = new();
#endif
        internal static readonly List<PluginContainer> Plugins = new();

        /// <summary>
        ///     Plugin directory names whose files were replaced while the old version was still in memory:
        ///     the new version loads at the next start, so nothing may load them until then. Render thread only;
        ///     not persisted.
        /// </summary>
        internal static readonly HashSet<string> PendingRestartPlugins = new(StringComparer.OrdinalIgnoreCase);

        private static int renderThreadId;

        /// <summary>Gets a value indicating whether the caller is on the overlay render thread.</summary>
        internal static bool IsRenderThread => renderThreadId != 0 && Environment.CurrentManagedThreadId == renderThreadId;

        /// <summary>Returns true if the plugin's files are updated and it loads only after a restart.</summary>
        internal static bool IsPendingRestart(string pluginName) =>
            !string.IsNullOrEmpty(pluginName) && PendingRestartPlugins.Contains(pluginName);

        /// <summary>
        ///     Initlizes the plugin manager by loading all the plugins and their Metadata.
        /// </summary>
        internal static void InitializePlugins()
        {
            renderThreadId = Environment.CurrentManagedThreadId;
            State.PluginsDirectory.Create(); // doesn't do anything if already exists.
            ApplyPendingPluginInstalls();
            LoadPluginMetadata(LoadPlugins());
            RestorePreviousVersionsIfNotLoaded();
#if DEBUG
            GetAllPluginNames();
#endif
            // F-079: replaced Parallel.ForEach with foreach. Plugin OnEnable is rare
            // (once at startup), should be single-threaded for plugin authors who
            // assume ImGui / coroutine-registration semantics work on the render thread.
            PluginContainer[] snapshot;
            lock (Plugins)
            {
                snapshot = Plugins.ToArray();
            }

            ResolveStartupConflicts(snapshot);

            foreach (var container in snapshot)
            {
                EnablePluginIfRequired(container);
            }
            CoroutineHandler.Start(SavePluginSettingsCoroutine());
            CoroutineHandler.Start(SavePluginMetadataCoroutine());
            CoroutineHandler.Start(CollectUnloadedPluginAssembliesCoroutine());
            CoroutineHandler.Start(ProcessPluginInstallsCoroutine());
            PluginUpdateService.Initialize();
            Core.CoroutinesRegistrar.Add(CoroutineHandler.Start(
                DrawPluginUiRenderCoroutine(), "[PManager] Draw Plugins UI"));
        }

        private static List<PluginWithName> LoadPlugins()
        {
            var directories = GetPluginsDirectories().Where(x => !SkipPendingRestart(x.Name) && !IsInstalling(x.Name)).ToList();
            return directories
                  .AsParallel()
                  .Select(LoadPlugin)
                  .Where(x => x != null)
                  .Select(x => x!)
                  .OrderBy(x => x.Name)
                  .ToList();
        }

        // Returns true (and logs) when the directory is waiting for a restart and must not be loaded.
        private static bool SkipPendingRestart(string pluginDirectoryName)
        {
            if (!IsPendingRestart(pluginDirectoryName))
            {
                return false;
            }

            Log.Info($"Not loading {pluginDirectoryName}: its update is applied when GameHelper restarts.", "PManager");
            return true;
        }

#if DEBUG
        private static void GetAllPluginNames()
        {
            PluginContainer[] snapshot;
            lock (Plugins)
            {
                snapshot = Plugins.ToArray();
            }

            foreach (var plugin in snapshot)
            {
                PluginNames.Add(plugin.Name);
            }
        }

        /// <summary>
        ///     Cleans up the already loaded plugins.
        /// </summary>
        internal static bool UnloadPlugin(string name)
        {
            PluginContainer? target;
            lock (Plugins)
            {
                target = Plugins.FirstOrDefault(p => p.Name == name);
            }

            if (target == null)
            {
                return false;
            }

            if (target.Metadata.Enable)
            {
                DisablePlugin(target);
                SavePluginMetadata();
            }

            lock (Plugins)
            {
                Plugins.Remove(target);
            }

            // F-075: actually unload the assembly via the collectible ALC tracked
            // in the PluginContainer (F-074 made the ALC collectible). Collection is
            // verified on later frames, after render/settings snapshots release it.
            QueuePluginAssemblyUnload(target);
            target = null;

            return true;
        }

        internal static bool LoadPlugin(string name)
        {
            try
            {
                var container = GetPluginsDirectories()
                                .Where(x => x.Name.Contains(name) && !SkipPendingRestart(x.Name) && !IsInstalling(x.Name))
                                .Select(LoadPlugin)
                                .Where(y => y != null)
                                .Select(y => y!)
                                .ToList();
                if (container.Count > 0)
                {
                    LoadPluginMetadata(container);
                    PluginContainer? loaded;
                    lock (Plugins)
                    {
                        loaded = Plugins.LastOrDefault(plugin => plugin.Name == container[0].Name);
                    }

                    if (loaded?.Metadata.Enable == true)
                    {
                        // The assembly is newly loaded but its persisted metadata already says true.
                        // Temporarily clear it so the normal transition performs conflict cleanup
                        // and invokes OnEnable exactly once.
                        loaded.Metadata.Enable = false;
                        SetPluginEnabled(loaded, true);
                    }

                    return true;
                }
                else
                {
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }
#endif

        private static List<DirectoryInfo> GetPluginsDirectories()
        {
            return State.PluginsDirectory.GetDirectories().Where(
                x => (x.Attributes & FileAttributes.Hidden) == 0).ToList();
        }

        private static (Assembly assembly, PluginAssemblyLoadContext alc)? ReadPluginFiles(DirectoryInfo pluginDirectory)
        {
            PluginAssemblyLoadContext? alc = null;
            try
            {
                var dllFile = pluginDirectory.GetFiles($"{pluginDirectory.Name}.dll", SearchOption.TopDirectoryOnly).FirstOrDefault() ??
                              pluginDirectory.GetFiles($"{pluginDirectory.Name}*.dll", SearchOption.TopDirectoryOnly).FirstOrDefault();
                if (dllFile == null)
                {
                    Log.Warning(
                        $"Couldn't find plugin dll with name {pluginDirectory.Name} in directory {pluginDirectory.FullName}." +
                        " Please make sure DLL & the plugin got same name.",
                        "PManager");
                    return null;
                }

                // The assembly is loaded from memory, so the files are never locked.
                alc = new PluginAssemblyLoadContext(pluginDirectory.FullName);
                var assembly = PluginAssemblyLoadContext.LoadFromFiles(alc, dllFile.FullName);
                return (assembly, alc);
            }
            catch (Exception e)
            {
                alc?.Unload();
                Log.Error($"Failed to load plugin {pluginDirectory.FullName}.", e, "PManager");
                return null;
            }
        }


        private static PluginWithName? LoadPlugin(DirectoryInfo pluginDirectory)
        {
            var loaded = ReadPluginFiles(pluginDirectory);
            if (loaded != null)
            {
                var relativePluginDir = pluginDirectory.FullName.Replace(
                    State.PluginsDirectory.FullName, State.PluginsDirectory.Name);
                return LoadPlugin(loaded.Value.assembly, loaded.Value.alc, relativePluginDir);
            }

            return null;
        }

        private static PluginWithName? LoadPlugin(Assembly assembly, PluginAssemblyLoadContext alc, string pluginRootDirectory)
        {
            try
            {
                var types = assembly.GetTypes();
                if (types.Length <= 0)
                {
                    Log.Warning(
                        $"Plugin (in {pluginRootDirectory}) {assembly} doesn't contain any types (i.e. classes/stuctures).",
                        "PManager");
                    return null;
                }

                var iPluginClasses = types.Where(
                    type => typeof(IPCore).IsAssignableFrom(type) &&
                            type.IsSealed).ToList();
                if (iPluginClasses.Count != 1)
                {
                    Log.Warning(
                        $"Plugin (in {pluginRootDirectory}) {assembly} contains {iPluginClasses.Count} sealed classes derived from CoreBase<TSettings>." +
                        " It should have one sealed class derived from IPlugin.",
                        "PManager");
                    return null;
                }

                var pluginCore = Activator.CreateInstance(iPluginClasses[0]) as IPCore;
                if (pluginCore == null)
                {
                    Log.Warning($"Plugin (in {pluginRootDirectory}) {assembly} failed to instantiate IPCore-derived class.", "PManager");
                    return null;
                }

                pluginCore.SetPluginDllLocation(pluginRootDirectory);
                return new PluginWithName(assembly.GetName().Name ?? string.Empty, pluginCore, alc);
            }
            catch (Exception e)
            {
                Log.Error($"Error loading plugin {assembly.FullName}.", e, "PManager");
                return null;
            }
        }

        private static void LoadPluginMetadata(IEnumerable<PluginWithName> plugins)
        {
            var savedMetadata = JsonHelper.CreateOrLoadJsonFile<Dictionary<string, PluginMetadata>>(State.PluginsMetadataFile);

            lock (Plugins)
            {
                foreach (var (name, metadata) in savedMetadata)
                {
                    PluginMetadataByName.TryAdd(name, metadata);
                }

                var newContainers = plugins.Select(x =>
                {
                    if (!PluginMetadataByName.TryGetValue(x.Name, out var metadata))
                    {
                        metadata = new PluginMetadata();
                        PluginMetadataByName[x.Name] = metadata;
                    }

                    var manifest = PluginManifest.TryLoad(PluginDirectoryPath(x.Name));
                    var declared = manifest?.Conflicts?
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Select(name => name!.Trim())
                        .ToArray();
                    return new PluginContainer(x.Name, x.Plugin, metadata, x.Alc, declared ?? Array.Empty<string>(), manifest?.Author?.Trim());
                }).ToList();

                Plugins.AddRange(newContainers);
            }

            SavePluginMetadata();
        }

        private static void EnablePluginIfRequired(PluginContainer container)
        {
            if (!container.Metadata.Enable)
            {
                return;
            }

            try
            {
                InvokeOnEnable(container.Plugin);
            }
            catch (Exception ex)
            {
                // One failing plugin must not break start-up: leave it disabled (persisted).
                container.Metadata.Enable = false;
                Log.Error($"{container.Name} threw on enable and was left disabled.", ex, "PManager");
                SavePluginMetadata();
            }
        }

        // OnEnable inside a Begin/End scope: when it throws, the work it already started is cancelled.
        private static void InvokeOnEnable(IPCore plugin)
        {
            plugin.BeginEnabledWork();
            try
            {
                plugin.OnEnable(Core.Process.Address != IntPtr.Zero);
            }
            catch
            {
                plugin.EndEnabledWork();
                throw;
            }
        }

        /// <summary>
        ///     Changes a plugin's enabled state. Enabling a plugin first disables every active
        ///     conflicting plugin, ensuring its cleanup completes before the selected plugin loads.
        /// </summary>
        /// <returns>Names of the plugins that were disabled because they conflict with the enabled one.</returns>
        internal static IReadOnlyList<string> SetPluginEnabled(PluginContainer container, bool enabled)
        {
            var disabled = new List<string>();
            if (container.Metadata.Enable == enabled)
            {
                return disabled;
            }

            try
            {
                if (enabled)
                {
                    PluginContainer[] conflicts;
                    lock (Plugins)
                    {
                        conflicts = Plugins.Where(other =>
                            other != container &&
                            other.Metadata.Enable &&
                            PluginsConflict(container, other)).ToArray();
                    }

                    foreach (var conflict in conflicts)
                    {
                        DisablePlugin(conflict);
                        disabled.Add(conflict.Name);
                        Log.Info($"Disabled {conflict.Name} because it conflicts with {container.Name}.", "PManager");
                    }

                    container.Metadata.Enable = true;
                    InvokeOnEnable(container.Plugin);
                }
                else
                {
                    DisablePlugin(container);
                }
            }
            catch
            {
                if (enabled)
                {
                    container.Metadata.Enable = false;
                }

                throw;
            }
            finally
            {
                SavePluginMetadata();
            }

            return disabled;
        }

        /// <summary>
        ///     Reloads all plugin assemblies from disk and restores their enabled state.
        /// </summary>
        internal static int ReloadAllPlugins()
        {
            PluginContainer[] oldPlugins;
            Dictionary<string, PluginMetadata> desiredMetadata;
            lock (Plugins)
            {
                oldPlugins = Plugins.ToArray();
                desiredMetadata = oldPlugins.ToDictionary(
                    container => container.Name,
                    container => new PluginMetadata { Enable = container.Metadata.Enable },
                    StringComparer.OrdinalIgnoreCase);

                foreach (var (name, metadata) in desiredMetadata)
                {
                    PluginMetadataByName[name] = metadata;
                }

                // Stop render dispatch immediately while cleanup is in progress.
                foreach (var container in oldPlugins)
                {
                    container.Metadata.Enable = false;
                }

                Plugins.Clear();
            }

            foreach (var container in oldPlugins)
            {
                if (desiredMetadata[container.Name].Enable)
                {
                    try
                    {
                        SaveAndDisablePlugin(container);
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"{container.Name} threw during cleanup.", ex, "PManager.ReloadAllPlugins");
                    }
                }

                QueuePluginAssemblyUnload(container);
            }

            // Release this method's references. Other frame-local snapshots are allowed
            // to disappear naturally before the deferred unload collector runs.
            Array.Clear(oldPlugins);

            LoadPluginMetadata(LoadPlugins());

            PluginContainer[] newPlugins;
            lock (Plugins)
            {
                newPlugins = Plugins.ToArray();
            }

            ResolveStartupConflicts(newPlugins);

            foreach (var container in newPlugins)
            {
                try
                {
                    EnablePluginIfRequired(container);
                }
                catch (Exception ex)
                {
                    container.Metadata.Enable = false;
                    Log.Error($"{container.Name} threw on enable.", ex, "PManager.ReloadAllPlugins");
                }
            }

#if DEBUG
            PluginNames.Clear();
            GetAllPluginNames();
#endif
            SavePluginMetadata();
            return newPlugins.Length;
        }

        private static void DisablePlugin(PluginContainer container)
        {
            if (!container.Metadata.Enable)
            {
                return;
            }

            // Stop render dispatch immediately. SaveSettings and OnDisable then finish before a
            // conflicting plugin's OnEnable is called.
            container.Metadata.Enable = false;
            SaveAndDisablePlugin(container);
        }

        private static void SaveAndDisablePlugin(PluginContainer container)
        {
            // Enable is already false. Cancel the token first so background work stops while settings save.
            container.Plugin.CancelDisableToken();
            try
            {
                Exception? saveException = null;
                try
                {
                    container.Plugin.SaveSettings();
                }
                catch (Exception ex)
                {
                    saveException = ex;
                }

                try
                {
                    container.Plugin.OnDisable();
                }
                catch (Exception disableException) when (saveException != null)
                {
                    throw new AggregateException(saveException, disableException);
                }

                if (saveException != null)
                {
                    throw saveException;
                }
            }
            finally
            {
                container.Plugin.EndEnabledWork();
            }
        }

        private static void QueuePluginAssemblyUnload(PluginContainer container)
        {
            var pendingUnload = new PendingPluginUnload(container.Name, new WeakReference(container.Alc));
            container.Alc.Unload();
            lock (PendingPluginUnloads)
            {
                PendingPluginUnloads.Add(pendingUnload);
            }
        }

        private static void ResolveStartupConflicts(IReadOnlyList<PluginContainer> plugins)
        {
            var accepted = new List<PluginContainer>();
            foreach (var candidate in plugins.Where(plugin => plugin.Metadata.Enable)
                         .OrderByDescending(plugin => plugin.Plugin.ConflictPriority)
                         .ThenBy(plugin => plugin.Name, StringComparer.OrdinalIgnoreCase))
            {
                var winner = accepted.FirstOrDefault(active => PluginsConflict(active, candidate));
                if (winner == null)
                {
                    accepted.Add(candidate);
                    continue;
                }

                candidate.Metadata.Enable = false;
                Log.Warning($"Disabled {candidate.Name} because it conflicts with enabled plugin {winner.Name}.", "PManager");
            }

            SavePluginMetadata();
        }

        private static bool PluginsConflict(PluginContainer first, PluginContainer second) =>
            DeclaresConflict(first, second.Name) || DeclaresConflict(second, first.Name);

        // Effective list = code ConflictsWith plus the plugin.json "conflicts" read at load.
        private static bool DeclaresConflict(PluginContainer container, string otherName) =>
            container.Plugin.ConflictsWith.Concat(container.ManifestConflicts ?? Array.Empty<string>()).Any(name =>
                string.Equals(name, otherName, StringComparison.OrdinalIgnoreCase));

        /// <summary>Names of the other loaded plugins that conflict with this one (either side declaring it).</summary>
        internal static string[] GetConflictingPluginNames(PluginContainer container)
        {
            lock (Plugins)
            {
                return Plugins.Where(other => other != container && PluginsConflict(container, other))
                              .Select(other => other.Name)
                              .ToArray();
            }
        }

        /// <summary>
        ///     Names of loaded plugins that conflict with a plugin that is not loaded (catalog entry): either
        ///     <paramref name="declared" /> names them, or they declare <paramref name="pluginName" />.
        /// </summary>
        internal static string[] GetConflictingInstalledNames(string pluginName, IEnumerable<string?>? declared)
        {
            var declaredSet = new HashSet<string>(
                (declared ?? Array.Empty<string?>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()),
                StringComparer.OrdinalIgnoreCase);
            lock (Plugins)
            {
                return Plugins.Where(other =>
                                  declaredSet.Contains(other.Name) ||
                                  (!string.IsNullOrWhiteSpace(pluginName) && DeclaresConflict(other, pluginName)))
                              .Select(other => other.Name)
                              .ToArray();
            }
        }

        /// <summary>
        ///     Enables every plugin deterministically: higher <see cref="IPCore.ConflictPriority" /> first, then
        ///     name; a plugin that conflicts with one already kept is left off.
        /// </summary>
        /// <returns>The plugins left off or turned off (name, and the plugin it lost to).</returns>
        internal static List<(string Name, string Winner)> EnableAllPlugins()
        {
            PluginContainer[] ordered;
            lock (Plugins)
            {
                ordered = Plugins.OrderByDescending(p => p.Plugin.ConflictPriority)
                                 .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                                 .ToArray();
            }

            var accepted = new List<PluginContainer>();
            var leftOff = new List<(string Name, string Winner)>();
            foreach (var candidate in ordered)
            {
                var winner = accepted.FirstOrDefault(active => PluginsConflict(active, candidate));
                if (winner != null)
                {
                    DisablePlugin(candidate);
                    leftOff.Add((candidate.Name, winner.Name));
                    Log.Info($"Left {candidate.Name} off because it conflicts with {winner.Name}.", "PManager");
                    continue;
                }

                accepted.Add(candidate);
                SetPluginEnabled(candidate, true);
            }

            return leftOff;
        }

        private static void SavePluginMetadata()
        {
            Dictionary<string, PluginMetadata> snapshot;
            lock (Plugins)
            {
                foreach (var container in Plugins)
                {
                    PluginMetadataByName[container.Name] = container.Metadata;
                }

                snapshot = PluginMetadataByName.ToDictionary(
                    pair => pair.Key,
                    pair => new PluginMetadata { Enable = pair.Value.Enable },
                    StringComparer.OrdinalIgnoreCase);
            }

            JsonHelper.SafeToFile(snapshot, State.PluginsMetadataFile);
        }

        private static IEnumerator<Wait> SavePluginMetadataCoroutine()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.TimeToSaveAllSettings);
                SavePluginMetadata();
            }
        }

        private static IEnumerator<Wait> SavePluginSettingsCoroutine()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.TimeToSaveAllSettings);
                PluginContainer[] snapshot;
                lock (Plugins)
                {
                    snapshot = Plugins.ToArray();
                }

                foreach (var container in snapshot)
                {
                    // Only save enabled plugins. Disabled plugins never had OnEnable
                    // called, so they never loaded their settings file from disk - their
                    // in-memory Settings is still the empty `new TSettings()` default.
                    // Saving that would overwrite (wipe) the user's saved config on disk.
                    if (!container.Metadata.Enable)
                    {
                        continue;
                    }

                    try
                    {
                        container.Plugin.SaveSettings();
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"{container.Name} threw on save.", ex, "PManager.SavePluginSettingsCoroutine");
                    }
                }
            }
        }

        private static IEnumerator<Wait> CollectUnloadedPluginAssembliesCoroutine()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.OnPostRender);
                lock (PendingPluginUnloads)
                {
                    if (PendingPluginUnloads.Count == 0)
                    {
                        continue;
                    }
                }

                // Perform at most one full collection per frame for the entire batch,
                // rather than blocking the render thread with ten collections per plugin.
                GC.Collect();
                GC.WaitForPendingFinalizers();

                lock (PendingPluginUnloads)
                {
                    for (var i = PendingPluginUnloads.Count - 1; i >= 0; i--)
                    {
                        var pending = PendingPluginUnloads[i];
                        if (!pending.AlcReference.IsAlive)
                        {
                            PendingPluginUnloads.RemoveAt(i);
                            continue;
                        }

                        pending.Attempts++;
                        if (pending.Attempts < MaxUnloadGcAttempts)
                        {
                            continue;
                        }

                        Log.Warning(
                            $"{pending.Name}: ALC still alive after {MaxUnloadGcAttempts} GC cycles - likely retained by plugin state or a static reflection cache.",
                            "PManager");
                        PendingPluginUnloads.RemoveAt(i);
                    }
                }
            }
        }

        private static IEnumerator<Wait> DrawPluginUiRenderCoroutine()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.OnRender);
                if (CTOUtils.IsKeyPressedAndNotTimeout(Core.GHSettings.DisableAllRenderingKey))
                {
                    disableRendering = !disableRendering;
                }

                if (disableRendering)
                {
                    continue;
                }

                PluginContainer[] snapshot;
                lock (Plugins)
                {
                    snapshot = Plugins.ToArray();
                }

                foreach (var container in snapshot)
                {
                    if (container.Metadata.Enable)
                    {
                        try
                        {
                            using var _ = PerformanceProfiler.Profile(container.Plugin.GetType().FullName ?? string.Empty, "DrawUI");
                            container.Plugin.DrawUI();
                        }
                        catch (Exception ex)
                        {
                            Log.Error($"{container.Name} threw in DrawUI.", ex, "PManager.DrawPluginUiRenderCoroutine");
                        }
                    }
                }
            }
        }

        private sealed class PendingPluginUnload
        {
            internal PendingPluginUnload(string name, WeakReference alcReference)
            {
                this.Name = name;
                this.AlcReference = alcReference;
            }

            internal string Name { get; }

            internal WeakReference AlcReference { get; }

            internal int Attempts { get; set; }
        }
    }
}
