// <copyright file="PluginManifest.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Newtonsoft.Json;

    /// <summary>
    ///     Optional <c>plugin.json</c> shipped next to a plugin DLL (and at the root of the plugin's
    ///     repository). Every field is optional except <see cref="Name" />; a missing file or field
    ///     means "no information", and a plugin without a GameHelper range is treated as compatible
    ///     with every GameHelper version.
    /// </summary>
    public sealed class PluginManifest
    {
        /// <summary>The manifest file name.</summary>
        public const string FileName = "plugin.json";

        /// <summary>Gets or sets the plugin name (must match the plugin directory / DLL name).</summary>
        [JsonProperty("name")]
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the plugin version, e.g. "1.4.0". Informational; updates are detected by release tag.</summary>
        [JsonProperty("version")]
        public string? Version { get; set; }

        /// <summary>Gets or sets a short description.</summary>
        [JsonProperty("description")]
        public string? Description { get; set; }

        /// <summary>Gets or sets the plugin author (a single name).</summary>
        [JsonProperty("author")]
        public string? Author { get; set; }

        /// <summary>Gets or sets the GitHub repository URL the plugin is released from.</summary>
        [JsonProperty("repository")]
        public string? Repository { get; set; }

        /// <summary>Gets or sets the GameHelper versions this plugin works with.</summary>
        [JsonProperty("gameHelper")]
        public VersionRange? GameHelper { get; set; }

        /// <summary>
        ///     Gets or sets the directory names of plugins that cannot be enabled together with this one
        ///     (case-insensitive). Optional; one side declaring the conflict is enough.
        /// </summary>
        [JsonProperty("conflicts")]
        public System.Collections.Generic.List<string?>? Conflicts { get; set; }

        /// <summary>Reads Plugins/&lt;name&gt;/plugin.json, or returns null when it is missing or unreadable.</summary>
        /// <param name="pluginDirectory">The plugin's directory.</param>
        /// <returns>The manifest or null.</returns>
        public static PluginManifest? TryLoad(string pluginDirectory)
        {
            var path = Path.Join(pluginDirectory, FileName);
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                return TryParse(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PluginManifest] Failed to read {path}: {ex.Message}");
                return null;
            }
        }

        /// <summary>Parses manifest JSON, or returns null when it is not a valid manifest.</summary>
        /// <param name="json">The file content.</param>
        /// <returns>The manifest or null.</returns>
        public static PluginManifest? TryParse(string json)
        {
            try
            {
                return JsonConvert.DeserializeObject<PluginManifest>(json);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        ///     Inclusive GameHelper version range. <c>min</c> is a plain version ("3.0.8");
        ///     <c>max</c> may end in a wildcard segment ("3.0.*" = any 3.0.x). A missing bound is open.
        /// </summary>
        public sealed class VersionRange
        {
            /// <summary>Gets or sets the lowest supported version (inclusive).</summary>
            [JsonProperty("min")]
            public string? Min { get; set; }

            /// <summary>Gets or sets the highest supported version (inclusive, last segment may be "*").</summary>
            [JsonProperty("max")]
            public string? Max { get; set; }
        }
    }

    /// <summary>Whether a plugin declares itself compatible with the running GameHelper.</summary>
    public enum PluginCompatibilityState
    {
        /// <summary>No range declared (no manifest or no gameHelper field): assumed compatible.</summary>
        Unknown,

        /// <summary>The running GameHelper is inside the declared range.</summary>
        Compatible,

        /// <summary>The running GameHelper is outside the declared range.</summary>
        Incompatible,
    }

    /// <summary>Version helpers for plugin compatibility checks.</summary>
    public static class PluginCompatibility
    {
        /// <summary>Gets the running GameHelper version (major.minor.build).</summary>
        public static Version GameHelperVersion { get; } = Normalize(typeof(Core).Assembly.GetName().Version);

        /// <summary>Checks a manifest's GameHelper range against the running GameHelper.</summary>
        /// <param name="manifest">The manifest, or null.</param>
        /// <returns>The compatibility state.</returns>
        public static PluginCompatibilityState Check(PluginManifest? manifest) => Check(manifest?.GameHelper, GameHelperVersion);

        /// <summary>Checks a version range against a GameHelper version.</summary>
        /// <param name="range">The declared range, or null.</param>
        /// <param name="version">The GameHelper version to test.</param>
        /// <returns>The compatibility state.</returns>
        public static PluginCompatibilityState Check(PluginManifest.VersionRange? range, Version version)
        {
            var hasMin = !string.IsNullOrWhiteSpace(range?.Min);
            var hasMax = !string.IsNullOrWhiteSpace(range?.Max);
            if (!hasMin && !hasMax)
            {
                return PluginCompatibilityState.Unknown;
            }

            // A bound that does not parse makes the result Unknown: neither blocked nor claimed compatible.
            if (hasMin)
            {
                if (!TryParseVersion(range!.Min, out var min))
                {
                    return PluginCompatibilityState.Unknown;
                }

                if (version < min)
                {
                    return PluginCompatibilityState.Incompatible;
                }
            }

            if (hasMax)
            {
                var withinMax = MatchesMax(range!.Max!, version);
                if (withinMax == null)
                {
                    return PluginCompatibilityState.Unknown;
                }

                if (withinMax == false)
                {
                    return PluginCompatibilityState.Incompatible;
                }
            }

            return PluginCompatibilityState.Compatible;
        }

        /// <summary>Formats a range for display, e.g. "3.0.8 - 3.0.*" or "3.0.8+".</summary>
        /// <param name="range">The range.</param>
        /// <returns>Display text.</returns>
        public static string Describe(PluginManifest.VersionRange? range)
        {
            var min = range?.Min?.Trim();
            var max = range?.Max?.Trim();
            return (string.IsNullOrEmpty(min), string.IsNullOrEmpty(max)) switch
            {
                (false, false) => $"{min} - {max}",
                (false, true) => $"{min}+",
                (true, false) => $"<= {max}",
                _ => string.Empty,
            };
        }

        /// <summary>Gets the GameHelper version a plugin assembly was compiled against, if it references GameHelper.</summary>
        /// <param name="pluginAssembly">The plugin assembly.</param>
        /// <returns>The referenced version or null.</returns>
        public static Version? BuiltAgainst(Assembly pluginAssembly)
        {
            var reference = pluginAssembly.GetReferencedAssemblies()
                                          .FirstOrDefault(a => string.Equals(a.Name, "GameHelper", StringComparison.OrdinalIgnoreCase));
            return reference?.Version == null ? null : Normalize(reference.Version);
        }

        /// <summary>
        ///     Parses "1.2", "1.2.3", "v1.2.3" or "1.2.3-beta" into a three-part version (suffixes ignored).
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="version">The parsed version.</param>
        /// <returns>True on success.</returns>
        public static bool TryParseVersion(string? text, out Version version)
        {
            version = new Version(0, 0, 0);
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            var core = text.Trim().TrimStart('v', 'V');
            var cut = core.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut >= 0)
            {
                core = core[..cut];
            }

            var parts = core.Split('.');
            if (parts.Length is < 1 or > 4)
            {
                return false;
            }

            // Up to four numeric parts; the fourth (revision) must be valid but is not compared.
            var numbers = new int[4];
            for (var i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                {
                    return false;
                }
            }

            version = new Version(numbers[0], numbers[1], numbers[2]);
            return true;
        }

        // True / false = within / above the bound; null = the bound is malformed.
        private static bool? MatchesMax(string max, Version version)
        {
            var parts = max.Trim().TrimStart('v', 'V').Split('.');
            var wildcard = Array.FindIndex(parts, p => p == "*");
            if (wildcard < 0)
            {
                return TryParseVersion(max, out var limit) ? version <= limit : null;
            }

            // "3.0.*": the wildcard must be the last segment; every segment before it must match exactly.
            if (wildcard != parts.Length - 1 || wildcard > 3)
            {
                return null;
            }

            var expected = new int[wildcard];
            for (var i = 0; i < wildcard; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out expected[i]))
                {
                    return null;
                }
            }

            var actual = new[] { version.Major, version.Minor, version.Build };
            for (var i = 0; i < wildcard && i < 3; i++)
            {
                if (actual[i] != expected[i])
                {
                    return actual[i] < expected[i];
                }
            }

            return true;
        }

        private static Version Normalize(Version? v) =>
            v == null ? new Version(0, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }
}
