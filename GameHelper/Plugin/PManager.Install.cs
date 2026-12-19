// <copyright file="PManager.Install.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.IO;
    using System.Linq;
    using Settings;

    internal static partial class PManager
    {
        /// <summary>Refuse to take over an unrelated directory or a plugin from another repository.</summary>
        internal static PluginAssemblyInfo? InstalledAssembly(string name, string repository)
        {
            if (!PluginManifest.IsPluginName(name))
            {
                throw new InvalidDataException("Invalid or bundled plugin name.");
            }

            var directory = new DirectoryInfo(Path.Join(State.PluginsDirectory.FullName, name));
            if (!directory.Exists)
            {
                return null;
            }

            PluginPackage.RejectLink(directory);
            var dll = new FileInfo(Path.Join(directory.FullName, name + ".dll"));
            PluginPackage.RejectLink(dll);
            var assembly = PluginAssemblyInfo.Read(dll.FullName);
            if (!name.Equals(assembly.Name, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Plugin directory belongs to another assembly.");
            }

            if (File.Exists(Path.Join(directory.FullName, PluginManifest.FileName)))
            {
                var installed = PluginManifest.Read(directory.FullName);
                if (!name.Equals(installed.Name, StringComparison.OrdinalIgnoreCase) ||
                    !repository.Equals(installed.Repository, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Existing plugin belongs to another repository.");
                }
            }

            return assembly;
        }

        /// <summary>
        ///     Commit on the render thread between frames. Keep the old instance available for rollback
        ///     until the replacement has loaded, started if necessary, and saved its enabled state.
        /// </summary>
        internal static PluginAssemblyInfo Install(PluginManifest expected, string staging, Version? checkedVersion)
        {
            var name = expected.Name;
            PluginPackage.RejectLink(State.PluginsDirectory);
            var version = InstalledAssembly(name, expected.Repository)?.PluginVersion;
            if (version != checkedVersion || (version != null && PluginManifest.ParseVersion(expected.Version) <= version))
            {
                throw new InvalidOperationException("Installed version changed or is already current. Check again.");
            }

            var directory = Path.Join(State.PluginsDirectory.FullName, name);
            var previous = Path.Join(PluginPackage.WorkRoot, "previous-" + name);
            var old = Plugins.SingleOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (old != null && (version == null || !old.Alc.PluginDirectory.Equals(directory, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("Another plugin with this name is loaded.");
            }

            PluginPackage.Validate(staging, expected);
            var wasEnabled = old?.Metadata.Enable == true;
            PluginContainer? replacement = null;
            var backedUp = false;
            var committed = false;
            PluginMetadataByName.TryGetValue(name, out var saved);
            try
            {
                if (old != null)
                {
                    DisablePlugin(old);
                }

                if (version != null)
                {
                    var config = new DirectoryInfo(Path.Join(directory, "config"));
                    if (config.Exists)
                    {
                        PluginPackage.CopyConfig(config, new DirectoryInfo(Path.Join(staging, "config")));
                    }

                    // Keep the most recent prior installation outside plugin discovery.
                    PluginPackage.Clean(previous);
                    Directory.Move(directory, previous);
                    backedUp = true;
                }

                Directory.Move(staging, directory);
                committed = true;
                var loaded = LoadPlugin(new DirectoryInfo(directory))
                    ?? throw new InvalidDataException("Replacement could not be loaded.");
                replacement = new PluginContainer(name, loaded.Plugin, new PluginMetadata { Enable = false },
                    loaded.Alc, loaded.Manifest);
                if (wasEnabled && !Plugins.Any(p => p.Metadata.Enable && PluginsConflict(replacement, p)))
                {
                    InvokeOnEnable(replacement.Plugin);
                    replacement.Metadata.Enable = true;
                }

                lock (Plugins)
                {
                    if (old == null)
                    {
                        Plugins.Add(replacement);
                    }
                    else
                    {
                        Plugins[Plugins.IndexOf(old)] = replacement;
                    }

                    SavePluginMetadata();
                }
            }
            catch
            {
                lock (Plugins)
                {
                    if (replacement != null)
                    {
                        Plugins.Remove(replacement);
                    }

                    if (old != null && !Plugins.Contains(old))
                    {
                        Plugins.Add(old);
                    }

                    if (saved == null)
                    {
                        PluginMetadataByName.Remove(name);
                    }
                    else
                    {
                        PluginMetadataByName[name] = saved;
                    }
                }

                if (replacement != null)
                {
                    try
                    {
                        DisablePlugin(replacement);
                    }
                    catch (Exception ex)
                    {
                        PluginLog.Write($"Cannot stop failed replacement for {name}.", ex);
                    }

                    QueuePluginAssemblyUnload(replacement);
                }

                if (committed)
                {
                    Directory.Move(directory, staging);
                }

                if (backedUp)
                {
                    Directory.Move(previous, directory);
                }

                if (wasEnabled)
                {
                    old!.Metadata.Enable = true;
                    EnablePluginIfRequired(old);
                }

                throw;
            }

            if (old != null)
            {
                QueuePluginAssemblyUnload(old);
            }

#if DEBUG
            PluginNames.Clear();
            GetAllPluginNames();
#endif
            return replacement.AssemblyInfo;
        }
    }
}
