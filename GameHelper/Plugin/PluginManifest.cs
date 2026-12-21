// <copyright file="PluginManifest.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Reflection.Metadata;
    using System.Reflection.PortableExecutable;
    using System.Text.Json;
    using System.Text.RegularExpressions;

    /// <summary>The release tag and the ZIP must identify the same plugin and target.</summary>
    internal sealed record PluginManifest(
        string Name, string Version, string Repository, PluginManifest.Target? GameHelper,
        string? Description = null, string[]? Conflicts = null)
    {
        internal const string FileName = "plugin.json";
        internal const int MaxBytes = 64 * 1024;
        internal static readonly Version Host = typeof(Core).Assembly.GetName().Version!;

        // Reserve these even if the user deleted a bundled plugin directory.
        private static readonly HashSet<string> Bundled = new(StringComparer.OrdinalIgnoreCase)
        {
            "Atlas2", "AutoHotKeyTrigger", "Conquerors", "HealthBars", "LootValue",
            "PickupHelper", "PlayerBuffBar", "PoBCompare", "PreloadAlert", "Radar", "RitualWispAlert",
        };

        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            AllowDuplicateProperties = false,
        };

        internal sealed record Target(string? Min = null, string? Max = null);

        internal static bool IsBundled(string name) => Bundled.Contains(name);

        internal static bool IsPluginName(string? name) =>
            name != null && Regex.IsMatch(name, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}\z") &&
            !name.EndsWith('.') && !IsDeviceName(name) && !IsBundled(name);

        internal static bool IsDeviceName(string name) =>
            Regex.IsMatch(name, @"\A(?:con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]) *(?:\.|\z)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static Version ParseVersion(string? text)
        {
            if (!System.Version.TryParse(text, out var value) ||
                value.Revision >= 0 || text != value.ToString())
            {
                throw new InvalidDataException("Expected a numeric major.minor or major.minor.patch version.");
            }

            return value.Build < 0 ? new Version(value.Major, value.Minor, 0) : value;
        }

        // Canonicalize at both entry points so tags, manifests, ZIPs and DLLs compare identically.
        internal static Target? NormalizeTarget(Target? target)
        {
            var min = string.IsNullOrEmpty(target?.Min) ? null : ParseVersion(target.Min).ToString();
            var max = string.IsNullOrEmpty(target?.Max) ? null : ParseVersion(target.Max).ToString();
            return min == null && max == null ? null : new Target(min, max);
        }

        internal static PluginManifest Parse(string json)
        {
            var manifest = JsonSerializer.Deserialize<PluginManifest>(json.TrimStart('\uFEFF'), Options);
            if (manifest == null || !IsPluginName(manifest.Name))
            {
                throw new InvalidDataException("Invalid or bundled plugin name.");
            }

            return manifest with
            {
                Version = ParseVersion(manifest.Version).ToString(),
                Repository = GitHubReleases.Normalize(manifest.Repository),
                GameHelper = NormalizeTarget(manifest.GameHelper),
            };
        }

        internal static PluginManifest Read(string directory)
        {
            var file = new FileInfo(Path.Join(directory, FileName));
            if (file.Length > MaxBytes)
            {
                throw new InvalidDataException("Oversized plugin.json.");
            }

            return Parse(File.ReadAllText(file.FullName));
        }

        internal void CheckCompatibility()
        {
            var min = string.IsNullOrEmpty(this.GameHelper?.Min) ? null : ParseVersion(this.GameHelper.Min);
            var max = string.IsNullOrEmpty(this.GameHelper?.Max) ? null : ParseVersion(this.GameHelper.Max);
            if (min != null && max != null && min > max)
            {
                throw new InvalidDataException("gameHelper.min cannot be greater than gameHelper.max.");
            }

            var host = new Version(Host.Major, Host.Minor, Host.Build);
            if ((min != null && host < min) || (max != null && host > max))
            {
                var target = (min, max) switch
                {
                    (null, _) => $"{max} or earlier",
                    (_, null) => $"{min} or later",
                    _ when min == max => $"{min}",
                    _ => $"{min}–{max}",
                };
                var owner = new Uri(this.Repository).Segments[1].TrimEnd('/');
                throw new InvalidDataException($"The plugin requires GameHelper {target}. You are running {host}. " +
                    $"Ask the plugin author ({owner}) for a compatible build.");
            }
        }

        /// <summary>Inspect metadata before executing any code from the package.</summary>
        internal void ValidateAssembly(string directory)
        {
            this.CheckCompatibility();
            var assembly = PluginAssemblyInfo.Read(Path.Join(directory, this.Name + ".dll"));
            if (assembly.Name != this.Name || assembly.Version.Revision != 0 || assembly.PluginVersion != ParseVersion(this.Version))
            {
                throw new InvalidDataException(
                    $"The DLL contains {assembly.Name} {assembly.Version}, but plugin.json declares {this.Name} {this.Version}.");
            }
        }
    }

    /// <summary>The DLL's compile-time reference is informational. Only the manifest declares compatibility.</summary>
    internal sealed record PluginAssemblyInfo(string Name, Version Version, Version? GameHelperVersion)
    {
        internal Version PluginVersion { get; } = new(Version.Major, Version.Minor, Version.Build);

        internal static PluginAssemblyInfo FromAssembly(Assembly assembly)
        {
            var identity = assembly.GetName();
            var references = assembly.GetReferencedAssemblies()
                .Where(r => string.Equals(r.Name, "GameHelper", StringComparison.OrdinalIgnoreCase)).ToArray();
            return new PluginAssemblyInfo(identity.Name!, identity.Version!, references.Length == 1 ? references[0].Version : null);
        }

        internal static PluginAssemblyInfo Read(string path)
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            var metadata = pe.GetMetadataReader();
            var assembly = metadata.GetAssemblyDefinition();
            var references = metadata.AssemblyReferences.Select(metadata.GetAssemblyReference)
                .Where(r => metadata.StringComparer.Equals(r.Name, "GameHelper", ignoreCase: true))
                .Select(r => r.Version).ToArray();
            return new PluginAssemblyInfo(metadata.GetString(assembly.Name), assembly.Version,
                references.Length == 1 ? references[0] : null);
        }
    }
}
