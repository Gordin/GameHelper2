// <copyright file="UpdateWorker.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Updates
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using System.Threading.Tasks;

    internal enum UpdateNotice { None, Invalid, Signature, Offline, Failed, Installed, Restored, BackupInvalid }

    /// <summary>Run outside the files being replaced. The parent stays alive until validation succeeds.</summary>
    internal static class UpdateWorker
    {
        private const string Result = "GH_UPDATE_RESULT";
        private static readonly string[] HostFiles = ["GameHelper.exe", "GameHelper.dll", "GameHelper.runtimeconfig.json"];
        internal static UpdateNotice Notice;

        internal static async Task<bool> Startup()
        {
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);
            var result = Environment.GetEnvironmentVariable(Result);
            Environment.SetEnvironmentVariable(Result, null);
            if (result?.Split('|') is [var notice, var id] && Guid.TryParseExact(id, "N", out _)
                && Enum.TryParse(notice, out Notice))
            {
                Cleanup(".gh-" + id);
                return false;
            }

            return Directory.Exists(OfficialRelease.Pending) && Directory.EnumerateFiles(OfficialRelease.Pending, "*.zip").Any()
                && await Start(false);
        }

        internal static async Task<bool> Start(bool restore)
        {
            var folder = Path.Combine(AppContext.BaseDirectory, ".gh-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var file in HostFiles)
                {
                    File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(folder, file));
                }

                var info = new ProcessStartInfo(Path.Combine(folder, HostFiles[0]))
                {
                    WorkingDirectory = AppContext.BaseDirectory,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                    ArgumentList = { "--gh-worker", Environment.ProcessId.ToString(), restore ? "restore" : "install" },
                };
                using var worker = Process.Start(info)!;
                var status = await worker.StandardOutput.ReadLineAsync();
                if (status == "ready")
                {
                    return true;
                }

                Notice = Enum.TryParse<UpdateNotice>(status, out var error) ? error : UpdateNotice.Failed;
                await worker.WaitForExitAsync();
            }
            catch (Exception)
            {
                Notice = UpdateNotice.Failed;
            }

            Cleanup(folder);
            return false;
        }

        private static void Cleanup(string folder)
        {
            try
            {
                if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
                {
                    return;
                }

                foreach (var file in HostFiles)
                {
                    File.Delete(Path.Combine(folder, file));
                }

                Directory.Delete(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal static async Task Run(int pid, bool restore)
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            if (!folder.Name.StartsWith(".gh-", StringComparison.Ordinal) || !Guid.TryParseExact(folder.Name[4..], "N", out _))
            {
                return;
            }

            Directory.SetCurrentDirectory(folder.Parent!.FullName);
            var ready = false;
            var result = UpdateNotice.Failed;
            try
            {
                using var parent = Process.GetProcessById(pid);
                using var gate = new FileStream(".gh-update.lock", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                string? pending = null;
                OfficialRelease? release = null;
                if (!restore)
                {
                    UpdateInstaller.CheckPath(OfficialRelease.Pending);
                    var candidates = Directory.GetFiles(OfficialRelease.Pending, "*.zip");
                    if (candidates.Length != 1)
                    {
                        throw new InvalidDataException();
                    }

                    pending = candidates[0];
                    UpdateInstaller.CheckPath(pending);
                    release = await OfficialRelease.Fetch(OfficialRelease.ParseName(Path.GetFileName(pending)));
                }

                using (var file = restore ? UpdateInstaller.OpenBackup() : File.OpenRead(pending!))
                {
                    // Verify and parse the same read-locked handle. Never inspect an unverified ZIP.
                    release?.Verify(file);
                    using var archive = new ZipArchive(file, ZipArchiveMode.Read);
                    var plan = UpdateInstaller.Plan(archive, restore);
                    Console.WriteLine("ready");
                    ready = true;
                    if (!parent.WaitForExit(60000))
                    {
                        return;
                    }

                    UpdateInstaller.Apply(plan, restore);
                }

                result = restore ? UpdateNotice.Restored : UpdateNotice.Installed;
                if (restore)
                {
                    UpdateInstaller.Clear();
                }
                else
                {
                    UpdateInstaller.TryDelete(pending!);
                }
            }
            catch (Exception ex)
            {
                if (!ready)
                {
                    Console.WriteLine(restore ? UpdateNotice.BackupInvalid : ex switch
                    {
                        ReleaseSignatureException => UpdateNotice.Signature,
                        InvalidDataException => UpdateNotice.Invalid,
                        System.Net.Http.HttpRequestException or OperationCanceledException => UpdateNotice.Offline,
                        _ => UpdateNotice.Failed,
                    });
                    return;
                }

                try { File.AppendAllText("Error.log", $"Updater: {ex}{Environment.NewLine}"); }
                catch (Exception) { }
            }

            var restart = new ProcessStartInfo(Path.GetFullPath("Launcher.exe")) { WorkingDirectory = Environment.CurrentDirectory };
            restart.Environment[Result] = result + "|" + folder.Name[4..];
            try { Process.Start(restart); }
            catch (Exception)
            {
                restart.FileName = Path.GetFullPath("GameHelper.exe");
                Process.Start(restart);
            }
        }
    }
}
