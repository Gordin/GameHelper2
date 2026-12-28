// <copyright file="UpdateInstaller.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Updates
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using System.Security.Cryptography;

    /// <summary>Snapshot affected files, including which paths did not exist before installation.</summary>
    internal static class UpdateInstaller
    {
        private const string Pointer = "configs/gh-backup.sha256";
        private static readonly string[] Required = ["GameHelper.exe", "GameHelper.dll", "Launcher.exe", "Launcher.dll", "GameHelper.runtimeconfig.json", "Launcher.runtimeconfig.json"];
        internal static bool HasBackup => File.Exists(Pointer);

        private static string BackupPath(string digest)
        {
            if (digest.Length != 64 || !digest.All(Uri.IsHexDigit))
            {
                throw new InvalidDataException();
            }

            return $"configs/gh-backup-{digest}.bin";
        }

        internal static void Clear()
        {
            CheckPath(Pointer);
            if (HasBackup)
            {
                File.Delete(BackupPath(File.ReadAllText(Pointer)));
                File.Delete(Pointer);
            }
        }

        internal static FileStream OpenBackup()
        {
            CheckPath(Pointer);
            var expected = File.ReadAllText(Pointer);
            var path = BackupPath(expected);
            CheckPath(path);
            var file = File.OpenRead(path);
            try
            {
                if (Convert.ToHexString(SHA256.HashData(file)) != expected)
                {
                    throw new InvalidDataException();
                }

                file.Position = 0;
                return file;
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        internal static void CheckPath(string path)
        {
            for (var item = path; !string.IsNullOrEmpty(item); item = Path.GetDirectoryName(item))
            {
                try
                {
                    if (File.GetAttributes(item).HasFlag(FileAttributes.ReparsePoint))
                    {
                        throw new InvalidDataException();
                    }
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }

        internal static Dictionary<string, ZipArchiveEntry?> Plan(ZipArchive zip, bool restore)
        {
            var files = new Dictionary<string, ZipArchiveEntry?>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith('/'))
                {
                    continue;
                }

                var remove = restore && name.StartsWith("Absent/", StringComparison.Ordinal);
                if (!remove && !name.StartsWith("GameHelper/", StringComparison.Ordinal))
                {
                    throw new InvalidDataException();
                }

                var path = name[(name.IndexOf('/') + 1)..];
                var parts = path.Split('/');
                if (parts.Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    || parts[0].Equals("configs", StringComparison.OrdinalIgnoreCase)
                    || parts[0].Equals("Updates", StringComparison.OrdinalIgnoreCase)
                    || (parts.Length >= 3 && parts[0].Equals("Plugins", StringComparison.OrdinalIgnoreCase)
                        && parts[2].Equals("config", StringComparison.OrdinalIgnoreCase))
                    || (total = checked(total + entry.Length)) > 1024L * 1024 * 1024
                    || !files.TryAdd(path, remove ? null : entry))
                {
                    throw new InvalidDataException();
                }

                CheckPath(path);
            }

            if (Required.Any(path => !files.TryGetValue(path, out var file) || file == null))
            {
                throw new InvalidDataException();
            }

            return files;
        }

        internal static void Apply(Dictionary<string, ZipArchiveEntry?> files, bool restore)
        {
            CheckPath(Pointer);
            Directory.CreateDirectory("configs");
            var snapshot = Path.Combine("configs", Path.GetRandomFileName());
            var old = HasBackup ? BackupPath(File.ReadAllText(Pointer)) : null;
            try
            {
                using var backup = ZipFile.Open(snapshot, ZipArchiveMode.Create);
                foreach (var path in files.Keys)
                {
                    if (File.Exists(path))
                    {
                        backup.CreateEntryFromFile(path, "GameHelper/" + path, CompressionLevel.Fastest);
                    }
                    else
                    {
                        backup.CreateEntry("Absent/" + path);
                    }
                }
            }
            catch
            {
                TryDelete(snapshot);
                throw;
            }

            var changed = new List<string>();
            try
            {
                foreach (var (path, entry) in files)
                {
                    Replace(path, entry);
                    changed.Add(path);
                }

                if (!restore)
                {
                    using var saved = File.OpenRead(snapshot);
                    var digest = Convert.ToHexString(SHA256.HashData(saved));
                    saved.Close();
                    var next = BackupPath(digest);
                    File.Move(snapshot, next, true);
                    snapshot = next;
                    var marker = Path.Combine("configs", Path.GetRandomFileName());
                    using (var writer = new StreamWriter(File.Open(marker, FileMode.CreateNew)))
                    {
                        writer.Write(digest);
                    }

                    File.Move(marker, Pointer, true);
                    if (old != null && old != next)
                    {
                        TryDelete(old);
                    }
                }
                else
                {
                    TryDelete(snapshot);
                }
            }
            catch
            {
                // Retain the snapshot for manual recovery if rollback itself fails.
                using (var backup = ZipFile.OpenRead(snapshot))
                {
                    foreach (var path in changed.AsEnumerable().Reverse())
                    {
                        Replace(path, backup.GetEntry("GameHelper/" + path));
                    }
                }

                if (snapshot != old)
                {
                    TryDelete(snapshot);
                }

                throw;
            }
        }

        private static void Replace(string path, ZipArchiveEntry? entry)
        {
            CheckPath(path);
            if (entry == null)
            {
                File.Delete(path);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + "." + Path.GetRandomFileName();
            try
            {
                entry.ExtractToFile(temp);
                File.Move(temp, path, true);
            }
            finally
            {
                TryDelete(temp);
            }
        }

        internal static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
        }
    }
}
