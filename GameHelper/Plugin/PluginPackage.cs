// <copyright file="PluginPackage.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using Settings;

    /// <summary>Extract only into a fresh directory outside discovery, on the same volume as Plugins.</summary>
    internal static class PluginPackage
    {
        internal static string WorkRoot => Path.Join(State.PluginsDirectory.Parent!.FullName, "PluginInstallWork");

        internal static string NewStagingDirectory()
        {
            var root = Directory.CreateDirectory(WorkRoot);
            RejectLink(root);
            return root.CreateSubdirectory(Guid.NewGuid().ToString("N")).FullName;
        }

        internal static void RejectLink(FileSystemInfo path)
        {
            if ((path.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException($"Refusing to replace or copy a link: {path.FullName}");
            }
        }

        internal static void Extract(Stream zip, string staging, PluginManifest expected)
        {
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count > 4096)
            {
                throw new InvalidDataException("Too many files in release ZIP.");
            }

            var prefix = archive.GetEntry(PluginManifest.FileName) != null ? "" : expected.Name + "/";
            long remaining = 256L * 1024 * 1024;
            var buffer = new byte[81920];
            foreach (var entry in archive.Entries)
            {
                var path = entry.FullName.Replace('\\', '/');
                if (!path.StartsWith(prefix, StringComparison.Ordinal) ||
                    (entry.ExternalAttributes & 0xF0000000) == 0xA0000000 ||
                    (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidDataException("Unexpected root folder or link in release ZIP.");
                }

                var relative = path[prefix.Length..].TrimEnd('/');
                if (relative.Length == 0 && prefix.Length > 0)
                {
                    continue;
                }

                var parts = relative.Split('/');
                if (parts[0].Equals("config", StringComparison.OrdinalIgnoreCase) ||
                    parts.Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ') ||
                        p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || PluginManifest.IsDeviceName(p)))
                {
                    throw new InvalidDataException("Unsafe path or reserved config folder in release ZIP.");
                }

                var destination = Path.GetFullPath(relative, staging);
                if (!destination.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Archive path outside staging.");
                }

                if (path.EndsWith('/'))
                {
                    Directory.CreateDirectory(destination);
                    continue;
                }

                if (entry.Length > remaining || (relative == PluginManifest.FileName && entry.Length > PluginManifest.MaxBytes))
                {
                    throw new InvalidDataException("Expanded package exceeds the size limit.");
                }

                remaining -= entry.Length;
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var input = entry.Open();
                using var output = File.Open(destination, FileMode.CreateNew, FileAccess.Write);
                int read;
                while ((read = input.Read(buffer)) > 0)
                {
                    if (read > entry.Length - output.Length)
                    {
                        throw new InvalidDataException("Archive entry exceeds its declared length.");
                    }

                    output.Write(buffer, 0, read);
                }

                if (output.Length != entry.Length)
                {
                    throw new InvalidDataException("Incorrect archive entry length.");
                }
            }

            Validate(staging, expected);
        }

        internal static void Validate(string staging, PluginManifest expected)
        {
            var manifest = PluginManifest.Read(staging);
            if (manifest.Name != expected.Name || manifest.Version != expected.Version ||
                !manifest.Repository.Equals(expected.Repository, StringComparison.OrdinalIgnoreCase) ||
                manifest.GameHelper != expected.GameHelper)
            {
                throw new InvalidDataException("Packaged plugin.json does not match the release.");
            }

            manifest.ValidateAssembly(staging);
        }

        internal static void CopyConfig(DirectoryInfo source, DirectoryInfo destination)
        {
            RejectLink(source);
            destination.Create();
            foreach (var item in source.EnumerateFileSystemInfos())
            {
                RejectLink(item);
                if (item is DirectoryInfo subdirectory)
                {
                    CopyConfig(subdirectory, destination.CreateSubdirectory(item.Name));
                }
                else
                {
                    File.Copy(item.FullName, Path.Join(destination.FullName, item.Name));
                }
            }
        }

        internal static void Clean(string directory)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (Exception ex)
            {
                PluginLog.Write($"Cannot clean {directory}.", ex);
            }
        }
    }
}
