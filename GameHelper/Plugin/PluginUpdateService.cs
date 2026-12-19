// <copyright file="PluginUpdateService.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using Coroutine;
    using CoroutineEvents;
    using Utils;

    /// <summary>A failed release or source operation.</summary>
    internal sealed record PluginFailure(Exception Cause, string? Version, GitOperation? Git)
    {
        internal bool Pending { get; set; } = true;
    }

    /// <summary>One plugin repository. Only the render thread mutates this state.</summary>
    internal sealed class PluginSource(string repository, string? name = null)
    {
        internal string Repository { get; } = repository;
        internal string? Name { get; private set; } = name;
        internal PluginAssemblyInfo? InstalledAssembly { get; private set; }
        internal Version? Installed => this.InstalledAssembly?.PluginVersion;
        internal PluginRelease? Release { get; private set; }
        internal PluginFailure? Error { get; private set; }
        internal bool Busy => this.check != null || this.download != null || this.gitTask != null;
        internal bool Installing => this.download != null;
        internal bool Available { get; private set; }
        internal bool FromSource { get; set; }
        internal string? DeclaredMinimum { get; private set; }
        internal bool Discovered { get; init; }
        internal GitOperation? GitAction { get; private set; }
        internal int? Behind { get; private set; }
        internal bool NeedsBuild { get; private set; }

        private Task<PluginRelease>? check;
        private Task<string>? download;
        private Task<GitResult>? gitTask;

        internal void Check()
        {
            if (this.Busy)
            {
                return;
            }

            if (this.FromSource)
            {
                this.StartGit(GitOperation.Fetch);
                return;
            }

            this.Error = null;
            this.Release = null;
            this.Available = false;
            this.check = Task.Run(() => GitHubReleases.CheckAsync(this.Repository, this.Name));
        }

        internal void StartGit(GitOperation operation)
        {
            if (this.Busy || PluginGit.Current is not { Available: true } workspace ||
                (operation == GitOperation.Integrate ? this.FromSource : !this.FromSource) ||
                (operation == GitOperation.Pull && !this.Available))
            {
                return;
            }

            this.Error = null;
            this.Available = false;
            this.Release = null;
            this.Behind = null;
            this.GitAction = operation;
            var linked = PluginUpdateService.Sources.Where(s => s != this).Select(s => s.Name).ToArray();
            this.gitTask = Task.Run(() => operation == GitOperation.Integrate
                ? workspace.IntegrateAsync(this.Repository, this.Name, linked)
                : workspace.UpdateAsync(this.Repository, this.Name!, operation == GitOperation.Pull));
        }

        internal void Install()
        {
            if (this.Available && !this.Busy && this.Release is { } release)
            {
                this.download = Task.Run(() => GitHubReleases.StageAsync(release));
            }
        }

        internal void RefreshInstalled()
        {
            if (this.Name == null)
            {
                return;
            }

            try
            {
                this.DeclaredMinimum = this.FromSource ? PluginGit.Current?.ReadDeclaredMinimum(this.Name) : null;
                this.SetInstalled(PManager.InstalledAssembly(this.Name, this.Repository));
                if (this.Installed != null)
                {
                    this.NeedsBuild = false;
                }
            }
            catch (Exception ex)
            {
                this.Fail(ex);
            }
        }

        private void SetInstalled(PluginAssemblyInfo? assembly)
        {
            this.InstalledAssembly = assembly;
            this.Available = this.FromSource ? this.Behind > 0 :
                this.Release != null && (this.Installed == null || PluginManifest.ParseVersion(this.Release.Manifest.Version) > this.Installed);
        }

        internal void Poll()
        {
            var installing = this.Installing;
            try
            {
                if (this.gitTask is { IsCompleted: true } git)
                {
                    this.gitTask = null;
                    var result = git.GetAwaiter().GetResult();
                    if (this.GitAction == GitOperation.Integrate)
                    {
                        this.EnsureUnlinked(result.Name);
                        this.Name = result.Name;
                        this.FromSource = true;
                        PluginUpdateService.Save();
                        this.SetInstalled(PManager.InstalledAssembly(this.Name, this.Repository));
                    }

                    this.DeclaredMinimum = PluginGit.Current?.ReadDeclaredMinimum(result.Name);
                    this.Behind = result.Behind;
                    this.Available = this.Behind > 0;
                    this.NeedsBuild |= this.GitAction != GitOperation.Fetch;
                    PluginLog.Write($"{this.GitAction} completed for {this.Repository}.");
                    this.GitAction = null;
                }
                else if (this.check is { IsCompleted: true } checkTask)
                {
                    this.check = null;
                    var release = checkTask.GetAwaiter().GetResult();
                    var plugin = release.Manifest.Name;
                    this.EnsureUnlinked(plugin);
                    var installed = PManager.InstalledAssembly(plugin, this.Repository);
                    var isNew = this.Name == null;
                    this.Name = plugin;
                    this.Release = release;
                    this.SetInstalled(installed);
                    if (isNew)
                    {
                        PluginUpdateService.Save();
                    }

                    PluginLog.Write($"{this.Repository} returned {plugin} {release.Manifest.Version}.");
                }
                else if (this.download is { IsCompleted: true } downloadTask)
                {
                    this.download = null;
                    var staging = downloadTask.GetAwaiter().GetResult();
                    try
                    {
                        var installed = PManager.Install(this.Release!.Manifest, staging, this.Installed);
                        PluginLog.Write($"Installed {this.Name} {this.Release.Manifest.Version} from {this.Repository}.");
                        this.SetInstalled(installed);
                    }
                    finally
                    {
                        PluginPackage.Clean(staging);
                    }
                }
            }
            catch (Exception ex)
            {
                this.Fail(ex, installing ? this.Release?.Manifest.Version : null);
            }
        }

        private void EnsureUnlinked(string plugin)
        {
            if (PluginUpdateService.Sources.Any(s => s != this &&
                plugin.Equals(s.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException("This plugin is already linked.");
            }
        }

        private void Fail(Exception ex, string? version = null)
        {
            this.Error = new PluginFailure(ex, version, this.GitAction);
            this.Available = false;
            this.Release = null;
            var operation = this.GitAction?.ToString() ?? (version == null ? "check" : $"install {this.Name} {version} from");
            this.GitAction = null;
            PluginLog.Write($"Failed to {operation} {this.Repository}.", ex);
        }
    }

    /// <summary>Discover solution projects separately from saved links. Checks never install.</summary>
    internal static class PluginUpdateService
    {
        private static readonly FileInfo SettingsFile = new("configs/plugin-updates.json");
        internal static readonly List<PluginSource> Sources = new();
        internal static bool CheckOnStart;
        private static DateTime lastCheckUtc;
        private static readonly HashSet<string> IgnoredRepositories = new(StringComparer.OrdinalIgnoreCase);
        private static Task<Dictionary<string, string>>? discovery;
        private static bool checkAfterDiscovery;

        private sealed class Preferences
        {
            public Dictionary<string, string> Links { get; set; } = new();
            public List<string> SourcePlugins { get; set; } = new();
            public List<string> IgnoredRepositories { get; set; } = new();
            public bool CheckOnStart { get; set; }
            public DateTime LastCheckUtc { get; set; }
        }

        internal static void Initialize()
        {
            var settings = JsonHelper.CreateOrLoadJsonFile<Preferences>(SettingsFile);
            CheckOnStart = settings.CheckOnStart;
            lastCheckUtc = settings.LastCheckUtc;
            IgnoredRepositories.UnionWith(settings.IgnoredRepositories ?? new());
            foreach (var (name, repository) in settings.Links ?? new())
            {
                if (PluginManifest.IsPluginName(name))
                {
                    try
                    {
                        var source = Add(repository, name);
                        source.FromSource = settings.SourcePlugins?.Contains(name, StringComparer.OrdinalIgnoreCase) == true;
                        source.RefreshInstalled();
                    }
                    catch (Exception ex)
                    {
                        PluginLog.Write($"Ignoring invalid link for {name}.", ex);
                    }
                }
            }

            DiscoverProjects();
            CoroutineHandler.Start(FinishRequests());
            if (CheckOnStart && DateTime.UtcNow - lastCheckUtc >= TimeSpan.FromDays(1))
            {
                CheckAll();
            }
        }

        internal static void DiscoverProjects()
        {
            if (PluginGit.Current is { Available: true } workspace)
            {
                discovery ??= Task.Run(workspace.DiscoverAsync);
            }
        }

        private static void FinishDiscovery()
        {
            if (discovery is not { IsCompleted: true } completed)
            {
                return;
            }

            discovery = null;
            try
            {
                var projects = completed.GetAwaiter().GetResult();
                Sources.RemoveAll(s => s.Discovered && !s.Busy &&
                    (!projects.TryGetValue(s.Name!, out var url) || !s.Repository.Equals(url, StringComparison.OrdinalIgnoreCase)));
                foreach (var (name, repository) in projects)
                {
                    if (IgnoredRepositories.Contains(repository) || IsLinked(repository, name))
                    {
                        continue;
                    }

                    var source = new PluginSource(repository, name) { FromSource = true, Discovered = true };
                    source.RefreshInstalled();
                    Sources.Add(source);
                }
            }
            catch (Exception ex)
            {
                PluginLog.Write("Could not discover plugin projects in GameOverlay.sln.", ex);
            }

            if (checkAfterDiscovery)
            {
                checkAfterDiscovery = false;
                CheckAll();
            }
        }

        private static bool IsLinked(string repository, string? name) =>
            Sources.Any(s => s.Repository.Equals(repository, StringComparison.OrdinalIgnoreCase) ||
                (name != null && name.Equals(s.Name, StringComparison.OrdinalIgnoreCase)));

        internal static PluginSource Add(string url, string? name = null)
        {
            var normalized = GitHubReleases.Normalize(url);
            if (IsLinked(normalized, name))
            {
                throw new InvalidOperationException("Duplicate repository or plugin.");
            }

            var source = new PluginSource(normalized, name);
            Sources.Add(source);
            return source;
        }

        internal static void Remove(PluginSource source)
        {
            if (source.Busy || !Sources.Remove(source))
            {
                return;
            }

            if (PluginGit.Current != null && source.Name != null)
            {
                IgnoredRepositories.Add(source.Repository);
            }

            Save();
        }

        internal static void CheckAll()
        {
            // A startup check must include projects still being discovered.
            if (discovery != null)
            {
                checkAfterDiscovery = true;
                return;
            }

            if (Sources.Count == 0)
            {
                return;
            }

            foreach (var source in Sources)
            {
                // Discovery can finish while the user is still choosing DLL or Git for a new URL.
                if (source.Name != null || source.Error != null)
                {
                    source.Check();
                }
            }

            lastCheckUtc = DateTime.UtcNow;
            Save();
        }

        internal static void Save()
        {
            try
            {
                var manual = Sources.Where(s => !s.Discovered && s.Name != null).ToArray();
                JsonHelper.SafeToFile(new Preferences
                {
                    Links = manual.ToDictionary(s => s.Name!, s => s.Repository),
                    SourcePlugins = manual.Where(s => s.FromSource).Select(s => s.Name!).ToList(),
                    IgnoredRepositories = IgnoredRepositories.ToList(),
                    CheckOnStart = CheckOnStart,
                    LastCheckUtc = lastCheckUtc,
                }, SettingsFile);
            }
            catch (Exception ex)
            {
                PluginLog.Write("Failed to save plugin links.", ex);
            }
        }

        private static IEnumerator<Wait> FinishRequests()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.OnPostRender);
                FinishDiscovery();
                foreach (var source in Sources)
                {
                    source.Poll();
                }
            }
        }
    }
}
