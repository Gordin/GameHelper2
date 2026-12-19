// <copyright file="PluginBuilder.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>Build-time entry point used by Plugins/Directory.Build.targets. Never loads the plugin.</summary>
    internal static class PluginBuilder
    {
        internal static void Build(string inputs)
        {
            // The first four lines are fixed, followed by optional metadata and this build's outputs.
            var lines = File.ReadAllLines(inputs);
            var dll = lines[0];
            var source = Path.GetDirectoryName(dll)!;
            var name = Path.GetFileNameWithoutExtension(dll);
            var repository = GitHubReleases.Normalize(lines[1]);
            var version = PluginManifest.ParseVersion(lines[2]);
            var release = lines[3].Equals("Release", StringComparison.OrdinalIgnoreCase);
            if (!PluginManifest.IsPluginName(name) || !name.Equals(new DirectoryInfo(".").Name, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Use a non-bundled plugin name matching the project directory and DLL: {name}.");
            }

            var items = lines.Skip(4).ToArray();
            var min = items.SingleOrDefault(x => x.StartsWith("min:", StringComparison.Ordinal))?[4..];
            var max = items.SingleOrDefault(x => x.StartsWith("max:", StringComparison.Ordinal))?[4..];
            var conflicts = items.Where(x => x.StartsWith("conflict:", StringComparison.Ordinal))
                .Select(x => x["conflict:".Length..].Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var files = CollectFiles(source, name, items);
            var description = FileVersionInfo.GetVersionInfo(dll).Comments;
            const string english = @"Localization\en-US.json";
            if (files.Contains(english))
            {
                using var text = JsonDocument.Parse(File.ReadAllText(Path.Join(source, english)));
                if (text.RootElement.TryGetProperty("plugin.description", out var value))
                {
                    description = value.GetString();
                }
            }

            var manifest = new PluginManifest(name, version.ToString(), repository,
                PluginManifest.NormalizeTarget(new PluginManifest.Target(min ?? PluginManifest.Host.ToString(3), max)),
                string.IsNullOrWhiteSpace(description) ? null : description, conflicts.Length == 0 ? null : conflicts);
            manifest.ValidateAssembly(source);
            Stage(source, files, manifest, release);
        }

        private static HashSet<string> CollectFiles(string source, string name, IEnumerable<string> items)
        {
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name + ".dll" };
            foreach (var item in items)
            {
                if (item.StartsWith("conflict:", StringComparison.Ordinal) ||
                    item.StartsWith("min:", StringComparison.Ordinal) || item.StartsWith("max:", StringComparison.Ordinal))
                {
                    continue;
                }

                var path = Path.GetFullPath(item, source);
                if (!path.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Plugin output must be under {source}: {item}");
                }

                var relative = Path.GetRelativePath(source, path);
                if (relative.Equals(PluginManifest.FileName, StringComparison.OrdinalIgnoreCase) ||
                    relative.StartsWith("config\\", StringComparison.OrdinalIgnoreCase) ||
                    relative.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) ||
                    relative.EndsWith(".log", StringComparison.OrdinalIgnoreCase) ||
                    (relative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                     File.Exists(Path.Join(AppContext.BaseDirectory, Path.GetFileName(relative)))))
                {
                    continue;
                }

                files.Add(relative);
            }

            return files;
        }

        private static void Stage(string source, HashSet<string> files, PluginManifest manifest, bool release)
        {
            var name = manifest.Name;
            var staging = Directory.CreateTempSubdirectory("gh-pack-");
            try
            {
                var json = JsonSerializer.SerializeToUtf8Bytes(manifest, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                    WriteIndented = true,
                });
                using var buffer = new FileStream(staging.FullName + ".zip", FileMode.CreateNew,
                    FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
                using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var file in files)
                    {
                        archive.CreateEntryFromFile(Path.Join(source, file), file.Replace('\\', '/'));
                    }

                    using var entry = archive.CreateEntry(PluginManifest.FileName).Open();
                    entry.Write(json);
                }

                // Exercise the same archive, manifest and DLL checks as an actual install.
                if (buffer.Length > GitHubReleases.MaxZipBytes)
                {
                    throw new InvalidDataException("Release ZIP exceeds the updater's 100 MiB limit.");
                }

                buffer.Position = 0;
                PluginPackage.Extract(buffer, staging.FullName, manifest);
                var runtime = Path.Join(AppContext.BaseDirectory, "Plugins", name);
                files.Add(PluginManifest.FileName);
                foreach (var file in files)
                {
                    var path = Path.Join(runtime, file);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.Copy(Path.Join(staging.FullName, file), path, overwrite: true);
                }

                var symbols = Path.Join(source, name + ".pdb");
                if (File.Exists(symbols))
                {
                    File.Copy(symbols, Path.Join(runtime, Path.GetFileName(symbols)), overwrite: true);
                }

                if (release)
                {
                    var output = Directory.CreateDirectory(Path.Join("bin", "PluginRelease")).FullName;
                    using var zip = File.Create(Path.Join(output, name + ".zip"));
                    buffer.Position = 0;
                    buffer.CopyTo(zip);
                    File.WriteAllBytes(Path.Join(output, PluginManifest.FileName), json);
                    Console.WriteLine($"Publish both files from {output} as v{manifest.Version}.");
                }
            }
            finally
            {
                PluginPackage.Clean(staging.FullName);
            }
        }
    }
}
