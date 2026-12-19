// <copyright file="PluginGit.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Xml.Linq;

    internal enum GitOperation { Integrate, Fetch, Pull }

    internal sealed record GitResult(string Name, int? Behind = null);

    /// <summary>Developer-only operations on GitHub checkouts in the main solution.</summary>
    internal sealed class PluginGit(string root)
    {
        private const string Solution = "GameOverlay.sln";
        private static readonly SemaphoreSlim SolutionLock = new(1, 1);
        private readonly string? git = FindTool("git.exe");

        internal static PluginGit? Current { get; } = Detect(AppContext.BaseDirectory);
        internal bool Available => this.git != null;
        internal string Root => root;

        internal static PluginGit? Detect(string directory)
        {
#if DEBUG
            for (var dir = new DirectoryInfo(directory); dir != null; dir = dir.Parent)
            {
                if (Path.Exists(Path.Join(dir.FullName, ".git")) &&
                    File.Exists(Path.Join(dir.FullName, Solution)) &&
                    File.Exists(Path.Join(dir.FullName, "GameHelper", "GameHelper.csproj")) &&
                    File.Exists(Path.Join(dir.FullName, "Plugins", "Directory.Build.targets")))
                {
                    return new PluginGit(dir.FullName);
                }
            }
#endif
            return null;
        }

        private static string? FindTool(string file) =>
            (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(p => p.Trim('"')).Where(Path.IsPathFullyQualified)
                .Select(p => Path.Join(p, file)).FirstOrDefault(File.Exists);

        private static async Task<string> RunAsync(string? tool, string directory, params string[] arguments)
        {
            if (tool == null)
            {
                throw new InvalidOperationException("Install Git for Windows and the .NET SDK on PATH, then restart GameHelper.");
            }

            var start = new ProcessStartInfo(tool)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
            };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            start.Environment["GCM_INTERACTIVE"] = "Never";
            // An IDE launched from a Git hook may otherwise redirect operations to a different checkout.
            foreach (var key in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_COMMON_DIR" })
            {
                start.Environment.Remove(key);
            }

            using var process = Process.Start(start) ?? throw new IOException($"Could not start {tool}.");
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                throw new TimeoutException($"{Path.GetFileName(tool)} {arguments[0]} timed out.");
            }

            var stdout = (await output).Trim();
            var stderr = (await error).Trim();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"{Path.GetFileNameWithoutExtension(tool)} {arguments[0]} failed.\n{stderr}\n{stdout}".Trim());
            }

            return stdout;
        }

        /// <summary>Inspect local solution projects without evaluating MSBuild or contacting remotes.</summary>
        internal async Task<Dictionary<string, string>> DiscoverAsync()
        {
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var plugins = Path.Join(root, "Plugins");
            PluginPackage.RejectLink(new DirectoryInfo(plugins));
            var solution = Path.Join(root, Solution);
            PluginPackage.RejectLink(new FileInfo(solution));
            foreach (var relative in ProjectPaths(solution).ToArray())
            {
                var name = Path.GetFileNameWithoutExtension(relative);
                if (!PluginManifest.IsPluginName(name) ||
                    !relative.Equals(Path.Join("Plugins", name, name + ".csproj"), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var directory = new DirectoryInfo(Path.Join(plugins, name));
                if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    !Path.Exists(Path.Join(directory.FullName, ".git")) || !File.Exists(Path.Join(root, relative)))
                {
                    continue;
                }

                try
                {
                    PluginPackage.RejectLink(new FileInfo(Path.Join(root, relative)));
                    found[name] = await this.ReadOriginAsync(directory.FullName);
                }
                catch (Exception ex)
                {
                    // A missing or unsupported origin should only leave this one project local.
                    PluginLog.Write($"Skipping Git discovery for {name}.", ex);
                }
            }

            return found;
        }

        /// <summary>Read the checkout's declared minimum independently of the locally generated manifest.</summary>
        internal string? ReadDeclaredMinimum(string name)
        {
            var plugins = Path.Join(root, "Plugins");
            var directory = Path.Join(plugins, name);
            var file = new FileInfo(Path.Join(directory, PluginManifest.FileName));
            if (!file.Exists || !Path.Exists(Path.Join(directory, ".git")))
            {
                return null;
            }

            try
            {
                PluginPackage.RejectLink(new DirectoryInfo(plugins));
                PluginPackage.RejectLink(new DirectoryInfo(directory));
                PluginPackage.RejectLink(file);
                var manifest = PluginManifest.Read(directory);
                var min = manifest.GameHelper?.Min;
                if (!manifest.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(min))
                {
                    return null;
                }

                return min;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                PluginLog.Write($"Cannot read the GameHelper minimum from {file.FullName}.", ex);
                return null;
            }
        }

        private async Task<string> ReadOriginAsync(string directory)
        {
            // Never let Git walk up to the parent GameHelper repository.
            if (!Path.Exists(Path.Join(directory, ".git")))
            {
                throw new InvalidDataException($"Expected a separate Git checkout in {directory}.");
            }

            PluginPackage.RejectLink(new DirectoryInfo(directory));
            var top = await RunAsync(this.git, directory, "rev-parse", "--show-toplevel");
            if (!Path.GetFullPath(top).Equals(directory, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Unexpected Git working directory for {directory}.");
            }

            var origin = await RunAsync(this.git, directory, "config", "--local", "--get", "remote.origin.url");
            if (origin.StartsWith("git@github.com:", StringComparison.OrdinalIgnoreCase))
            {
                origin = "https://github.com/" + origin["git@github.com:".Length..];
            }
            else if (origin.StartsWith("ssh://git@github.com/", StringComparison.OrdinalIgnoreCase))
            {
                origin = "https://github.com/" + origin["ssh://git@github.com/".Length..];
            }

            return GitHubReleases.Normalize(origin);
        }

        private async Task VerifyCheckoutAsync(string directory, string repository)
        {
            var origin = await this.ReadOriginAsync(directory);
            if (!origin.Equals(repository, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The origin of {directory} does not match {repository}.");
            }
        }

        internal async Task<GitResult> UpdateAsync(string repository, string name, bool pull)
        {
            if (!PluginManifest.IsPluginName(name))
            {
                throw new InvalidDataException("Invalid or bundled plugin name.");
            }

            var directory = Path.Join(root, "Plugins", name);
            PluginPackage.RejectLink(new DirectoryInfo(Path.Join(root, "Plugins")));
            await this.VerifyCheckoutAsync(directory, repository);
            var upstream = await RunAsync(this.git, directory, "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}");
            if (!upstream.StartsWith("origin/", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Check out a branch tracking the linked origin before updating.");
            }

            if (pull)
            {
                await RunAsync(this.git, directory, "pull", "--ff-only", "--no-rebase", "--no-autostash", "--no-recurse-submodules");
            }
            else
            {
                await RunAsync(this.git, directory, "fetch", "--no-recurse-submodules", "origin");
            }

            var behind = await RunAsync(this.git, directory, "rev-list", "--count", "HEAD..@{upstream}");
            return new GitResult(name, int.Parse(behind, CultureInfo.InvariantCulture));
        }

        internal async Task<GitResult> IntegrateAsync(string repository, string? expectedName, string?[] linked)
        {
            repository = GitHubReleases.Normalize(repository);
            var plugins = new DirectoryInfo(Path.Join(root, "Plugins"));
            PluginPackage.RejectLink(plugins);
            var candidate = expectedName ?? repository[(repository.LastIndexOf('/') + 1)..];
            if (!PluginManifest.IsPluginName(candidate))
            {
                throw new InvalidDataException("Invalid or bundled plugin name.");
            }

            var checkout = Path.Join(plugins.FullName, candidate);
            string? temporary = null;
            try
            {
                if (!Directory.Exists(checkout))
                {
                    temporary = Path.Join(plugins.FullName, ".gh-clone-" + Guid.NewGuid().ToString("N"));
                    await RunAsync(this.git, root, "clone", "--", repository, temporary);
                    checkout = temporary;
                }

                await this.VerifyCheckoutAsync(checkout, repository);
                var projects = Directory.GetFiles(checkout, "*.csproj");
                if (projects.Length != 1)
                {
                    throw new InvalidDataException("Expected a single plugin .csproj at the repository root.");
                }

                var project = projects[0];
                PluginPackage.RejectLink(new FileInfo(project));
                var name = Path.GetFileNameWithoutExtension(project);
                if (!PluginManifest.IsPluginName(name) ||
                    (expectedName != null && !name.Equals(expectedName, StringComparison.OrdinalIgnoreCase)) ||
                    linked.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Unexpected, bundled or already linked plugin project: {name}.");
                }

                if (!XDocument.Load(project).Descendants().Any(e => e.Name.LocalName == "ProjectReference" &&
                    Path.GetFileName((string?)e.Attribute("Include"))?.Equals("GameHelper.csproj", StringComparison.OrdinalIgnoreCase) == true))
                {
                    throw new InvalidDataException($"{name}.csproj must reference GameHelper.csproj.");
                }

                // Check ownership of an existing runtime installation before editing the build.
                PManager.InstalledAssembly(name, repository);
                var destination = Path.Join(plugins.FullName, name);
                if (temporary != null && Directory.Exists(destination))
                {
                    // The repository and project can have different names. Reuse an existing
                    // checkout only if its origin and project agree with the clone.
                    await this.VerifyCheckoutAsync(destination, repository);
                    PluginPackage.RejectLink(new FileInfo(Path.Join(destination, name + ".csproj")));
                }
                else if (temporary != null)
                {
                    Directory.Move(temporary, destination);
                    temporary = null;
                }
                else if (!checkout.Equals(destination, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"The checkout must be in {destination}.");
                }

                await this.AddProjectAsync(name);
                // Older projects may have no PluginRepository property. Give the shared
                // Debug build target the URL without modifying files in the plugin checkout.
                var configs = Directory.CreateDirectory(Path.Join(root, "configs"));
                PluginPackage.RejectLink(configs);
                var config = configs.CreateSubdirectory("plugin-sources");
                PluginPackage.RejectLink(config);
                var link = new FileInfo(Path.Join(config.FullName, name + ".txt"));
                if (link.Exists)
                {
                    PluginPackage.RejectLink(link);
                }

                File.WriteAllText(link.FullName, repository);
                return new GitResult(name);
            }
            finally
            {
                if (temporary != null)
                {
                    PluginPackage.Clean(temporary);
                }
            }
        }

        private async Task AddProjectAsync(string name)
        {
            var solution = Path.Join(root, Solution);
            var relative = Path.Join("Plugins", name, name + ".csproj");
            var temporary = Path.Join(root, $".gh-{Guid.NewGuid():N}.sln");
            await SolutionLock.WaitAsync();
            try
            {
                PluginPackage.RejectLink(new FileInfo(solution));
                var original = File.ReadAllBytes(solution);
                if (ContainsProject(solution, relative))
                {
                    return;
                }

                // Let the SDK generate project IDs, build configurations and solution folders.
                // Only replace the real solution if the SDK succeeded and the user hasn't edited it.
                File.WriteAllBytes(temporary, original);
                await RunAsync(FindTool("dotnet.exe"), root, "sln", temporary, "add", relative, "--solution-folder", "Plugins");
                if (!ContainsProject(temporary, relative) || !File.ReadAllBytes(solution).SequenceEqual(original))
                {
                    throw new IOException($"Could not safely update {Solution}. Check the solution and retry.");
                }

                File.Move(temporary, solution, overwrite: true);
            }
            finally
            {
                SolutionLock.Release();
                File.Delete(temporary);
            }
        }

        private static bool ContainsProject(string solution, string relative) =>
            ProjectPaths(solution).Contains(relative, StringComparer.OrdinalIgnoreCase);

        private static IEnumerable<string> ProjectPaths(string solution)
        {
            foreach (var line in File.ReadLines(solution))
            {
                // Project("{type}") = "display name", "relative path", "{id}"
                if (line.TrimStart().StartsWith("Project(", StringComparison.Ordinal) &&
                    line.Split('"') is [_, _, _, _, _, var path, ..])
                {
                    yield return path.Replace('/', '\\');
                }
            }
        }
    }
}
