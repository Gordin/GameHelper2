// <copyright file="LocalTest.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Settings
{
    using System.IO;
    using System.Threading.Tasks;
    using GameHelper.Updates;

    /// <summary>Compiled only into disposable test installations. Drive the same settings operations headlessly.</summary>
    internal static partial class SettingsWindow
    {
        internal static async Task<bool> RunLocalTest()
        {
            if (!File.Exists("test-command"))
            {
                selectedSettingsPage = UpdatePageId;
                return false;
            }

            var command = File.ReadAllText("test-command");
            if (UpdateWorker.Notice == UpdateNotice.None)
            {
                switch (command)
                {
                    case "auto":
                        Core.GHSettings.CheckGameHelperUpdates = true;
                        Core.GHSettings.DownloadGameHelperUpdates = true;
                        InitializeUpdates();
                        break;
                    case "restart-now":
                    case "download":
                        CheckRelease(true);
                        break;
                    case "restore":
                        if (await UpdateWorker.Start(true))
                        {
                            return true;
                        }

                        break;
                    case "clear":
                        UpdateInstaller.Clear();
                        break;
                }
            }

            if (updateTask != null)
            {
                await updateTask;
                if (command == "restart-now" && downloadDigest != null && await RestartToInstall())
                {
                    return true;
                }
            }

            File.WriteAllLines("test-result.tmp", [OfficialRelease.Current.ToString(), UpdateWorker.Notice.ToString(),
                updateStatus, downloadDigest ?? "", UpdateInstaller.HasBackup.ToString()]);
            File.Move("test-result.tmp", "test-result", true);
            return true;
        }
    }
}
