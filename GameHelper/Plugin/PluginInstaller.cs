// <copyright file="PluginInstaller.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Settings;

    /// <summary>Outcome of a <see cref="PluginInstaller.Install" /> request.</summary>
    public enum PluginInstallStatus
    {
        /// <summary>The new files are in place and the plugin is loaded (and re-enabled if it was enabled).</summary>
        Installed,

        /// <summary>The old version could not be released; the files are staged and applied on the next GameHelper start.</summary>
        PendingRestart,

        /// <summary>Nothing usable was installed; see the message.</summary>
        Failed,
    }

    /// <summary>Result passed to the <see cref="PluginInstaller.Install" /> callback.</summary>
    /// <param name="PluginName">Plugin (directory / assembly) name.</param>
    /// <param name="Status">What happened.</param>
    /// <param name="Message">Human-readable details.</param>
    public sealed record PluginInstallResult(string PluginName, PluginInstallStatus Status, string Message);

    /// <summary>
    ///     Lets a plugin (e.g. an updater) install or update other plugins at runtime: the target is
    ///     disabled and unloaded, its files are replaced from a staged directory, and it is loaded
    ///     again (re-enabled if it was enabled before). Works in Debug and Release builds.
    /// </summary>
    public static class PluginInstaller
    {
        /// <summary>Gets the absolute path of GameHelper's Plugins directory.</summary>
        public static string PluginsDirectory => State.PluginsDirectory.FullName;

        /// <summary>Gets the names of the currently loaded plugins.</summary>
        public static IReadOnlyList<string> LoadedPlugins => PManager.GetLoadedPluginNames();

        /// <summary>Returns true if a plugin with this name is currently loaded.</summary>
        public static bool IsLoaded(string pluginName) => PManager.IsPluginLoaded(pluginName);

        /// <summary>Returns true if Plugins/&lt;name&gt; exists on disk.</summary>
        public static bool IsInstalled(string pluginName) =>
            !string.IsNullOrWhiteSpace(pluginName) && Directory.Exists(Path.Join(PluginsDirectory, pluginName));

        /// <summary>
        ///     Queues an install/update. <paramref name="stagedDirectory" /> must contain the plugin's files
        ///     laid out as they should appear in Plugins/&lt;pluginName&gt; (the DLL named
        ///     &lt;pluginName&gt;*.dll at its top level). Files are overwritten, nothing is deleted, so the
        ///     plugin's config folder survives. The work runs on GameHelper's render thread over the next
        ///     frames; <paramref name="onCompleted" /> is invoked there.
        ///     A plugin must not update itself this way - use <see cref="StageForNextStart" />.
        /// </summary>
        public static void Install(string pluginName, string stagedDirectory, Action<PluginInstallResult>? onCompleted = null)
        {
            Validate(pluginName, stagedDirectory);
            PManager.EnqueueInstall(pluginName, stagedDirectory, onCompleted);
        }

        /// <summary>
        ///     Stages a plugin's files to be copied into Plugins/&lt;pluginName&gt; on the next GameHelper start
        ///     (used for self-updates, which cannot unload the running caller).
        /// </summary>
        public static void StageForNextStart(string pluginName, string stagedDirectory)
        {
            Validate(pluginName, stagedDirectory);
            PManager.StageForNextStart(pluginName, stagedDirectory);
        }

        private static void Validate(string pluginName, string stagedDirectory)
        {
            if (string.IsNullOrWhiteSpace(pluginName) ||
                pluginName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                pluginName is "." or "..")
            {
                throw new ArgumentException($"Invalid plugin name '{pluginName}'.", nameof(pluginName));
            }

            if (!Directory.Exists(stagedDirectory))
            {
                throw new DirectoryNotFoundException(stagedDirectory);
            }

            if (Directory.GetFiles(stagedDirectory, $"{pluginName}*.dll", SearchOption.TopDirectoryOnly).Length == 0)
            {
                throw new ArgumentException($"The staged directory has no {pluginName}*.dll at its top level.", nameof(stagedDirectory));
            }
        }
    }
}
