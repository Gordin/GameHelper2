// <copyright file="ComparisonSession.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Concurrent;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using GameHelper.Localization;
    using Newtonsoft.Json;

    /// <summary>One background consumer owns PoB and the cache. Only the latest hover matters.</summary>
    internal sealed class ComparisonSession : IDisposable
    {
        private sealed record Reply(string? Build, string[]? Lines, string? Error, bool Compared,
            string? CharacterHash, string? Xml, string? Warning, bool NeedsTooltip, int? PassiveCount,
            int? JewelCount, string? JewelWarning, int? WeaponSet, int? SkillSet,
            int? ResistancePenalty, int? BrokenFaces);

        internal sealed record Update(Dictionary<string, string?>? gear, object? skills, object? passives,
            Dictionary<string, string?>? jewels, Campaign? campaign, int level, bool export);

        internal sealed record Campaign(int? resistancePenalty, int? brokenFaces);

        // A new build gets its own queue so delayed observations can never cross build reloads.
        internal sealed class LiveBuild(string? characterHash)
        {
            public string? CharacterHash { get; } = characterHash;
            internal readonly ConcurrentQueue<Update> Updates = new();
            internal volatile string TreeStatus = string.Empty;
            internal volatile string JewelStatus = string.Empty;
            internal volatile string SetStatus = string.Empty;
            internal volatile string CampaignStatus = string.Empty;
        }

        public volatile LiveBuild? Live;
        public volatile string SyncStatus = string.Empty;
        private sealed record Result(string Item, string[] Lines, bool NeedsTooltip);
        private readonly CancellationTokenSource stop = new();
        private readonly PluginLocalization text;
        private volatile Result? result;
        private volatile string? requested;
        private volatile string status;

        public ComparisonSession(string directory, string pobPath, string buildPath, PluginLocalization text)
        {
            this.text = text;
            this.status = text.T("status.loading", "Loading Path of Building…");
            var token = this.stop.Token;
            _ = Task.Run(() => this.RunAsync(Path.GetFullPath(directory), pobPath, buildPath, token));
        }

        public string Status => this.status;

        public bool NeedsTooltip(string raw) => this.result is { NeedsTooltip: true } failed && failed.Item == raw;

        public string[]? Request(string? item)
        {
            this.requested = item;
            var current = this.result;
            return current?.Item == item ? current?.Lines : null;
        }

        public void Dispose() => this.stop.Cancel();

        private async Task RunAsync(string directory, string pobPath, string buildPath, CancellationToken token)
        {
            try
            {
                var root = FindCheckout(pobPath);
                while (!token.IsCancellationRequested)
                {
                    var save = FindBuild(root, buildPath);
                    this.Live = null;
                    this.SyncStatus = string.Empty;
                    this.result = null;
                    this.status = this.text.F("status.opening", "Loading {0}…", save.Path);
                    using var worker = StartWorker(directory, root, save.Path);
                    try
                    {
                        var loaded = await ReadAsync(worker, token);
                        if (loaded.Error != null) throw new InvalidDataException(loaded.Error);
                        var ready = $"{save.Path}\n{loaded.Build}";
                        this.status = ready;
                        var cache = new Dictionary<string, Reply>();
                        var live = new LiveBuild(loaded.CharacterHash);
                        this.Live = live;
                        long checkAt = Environment.TickCount64 + 2500;
                        while (!token.IsCancellationRequested)
                        {
                            if (Environment.TickCount64 >= checkAt)
                            {
                                if (FindBuild(root, buildPath) != save) break;
                                checkAt = Environment.TickCount64 + 2500;
                            }

                            if (live.Updates.TryDequeue(out var update))
                            {
                                var json = JsonConvert.SerializeObject(update);
                                await worker.StandardInput.WriteLineAsync(json.AsMemory(), token);
                                var sync = await ReadAsync(worker, token);
                                if (sync.WeaponSet is int active && sync.SkillSet is int main)
                                    live.SetStatus = this.text.F("status.weapon_sets", "PoB weapon set {0} · Main skill set {1}", active, main);
                                if (update.campaign != null && sync.Error == null)
                                    live.CampaignStatus = this.text.F("status.campaign", "PoB resistance penalty {0}% · Broken Boss Faces {1}",
                                        sync.ResistancePenalty?.ToString() ?? "—", sync.BrokenFaces?.ToString() ?? "—");
                                if (update.passives != null)
                                {
                                    live.TreeStatus = sync.PassiveCount is int count
                                        ? this.text.F("status.tree", "PoB applied {0} passive allocations", count)
                                        : this.text.T("status.tree_failed", "PoB kept the previous passive tree.");
                                }
                                if (update.jewels != null)
                                {
                                    live.JewelStatus = sync.JewelWarning ?? (sync.JewelCount is int count
                                        ? this.text.F("status.jewels", "Jewels socketed in PoB {0}", count)
                                        : this.text.T("status.jewels_failed", "PoB kept the previous jewels."));
                                }
                                this.result = null;
                                cache.Clear();
                                if (sync.Build != null) this.status = ready = $"{save.Path}\n{sync.Build}";
                                this.SyncStatus = sync.Error ?? sync.Warning ??
                                    this.text.F("status.synced", "Last synced at {0:T}", DateTime.Now);
                                if (sync.Error == null && sync.Xml is { Length: > 0 } xml)
                                {
                                    try
                                    {
                                        var target = Path.Combine(directory, "config", "Live.xml");
                                        if (string.Equals(target, save.Path, StringComparison.OrdinalIgnoreCase))
                                            throw new IOException(this.text.T("status.source", "Select a different source build before exporting."));
                                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                                        await File.WriteAllTextAsync(target + ".tmp", xml, token);
                                        File.Move(target + ".tmp", target, true);
                                    }
                                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                                    {
                                        this.SyncStatus = ex.Message;
                                    }
                                }

                                continue;
                            }

                            var item = this.requested;
                            if (item == null || item == this.result?.Item)
                            {
                                await Task.Delay(30, token);
                                continue;
                            }

                            if (!cache.TryGetValue(item, out var reply))
                            {
                                await worker.StandardInput.WriteLineAsync(JsonConvert.SerializeObject(item).AsMemory(), token);
                                reply = await ReadAsync(worker, token);
                                if (cache.Count >= 128) cache.Clear();
                                cache.Add(item, reply);
                            }

                            this.status = reply.Error == null ? ready : ready + "\n" + reply.Error;
                            var lines = reply.Lines ?? [];
                            if (reply.Compared && lines.Length == 0)
                                lines = [this.text.T("tooltip.unchanged", "No change to displayed stats")];
                            this.result = new Result(item, lines, reply.NeedsTooltip);
                        }
                    }
                    finally
                    {
                        this.Live = null;
                        if (!worker.HasExited) worker.Kill();
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                this.result = null;
                this.status = this.text.F("status.error", "{0}\nCheck the paths and click Reload build.", ex.Message);
            }
        }

        private static async Task<Reply> ReadAsync(Process process, CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var line = await process.StandardOutput.ReadLineAsync(timeout.Token);
            if (line == null) throw new EndOfStreamException();
            return JsonConvert.DeserializeObject<Reply>(line) ?? throw new InvalidDataException();
        }

        private static Process StartWorker(string directory, string root, string save)
        {
            var info = new ProcessStartInfo(Path.Combine(directory, "Worker", "PobWorker.exe"))
            {
                WorkingDirectory = Path.Combine(root, "src"),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                ArgumentList = { save },
            };
            info.Environment["PATH"] = Path.Combine(root, "runtime") + ";" + info.Environment["PATH"];
            var worker = Process.Start(info) ?? throw new InvalidOperationException();
            worker.BeginErrorReadLine();
            return worker;
        }

        private string FindCheckout(string path)
        {
            if (!string.IsNullOrWhiteSpace(path)) return Path.GetFullPath(path.Trim().Trim('"'));
            foreach (var process in Process.GetProcessesByName("Path{space}of{space}Building-PoE2"))
            {
                using (process)
                {
                    try
                    {
                        var root = Directory.GetParent(process.MainModule!.FileName)?.Parent?.FullName;
                        if (root != null && File.Exists(Path.Combine(root, "src", "HeadlessWrapper.lua"))) return root;
                    }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                }
            }

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var candidate in new[] { Path.Combine(home, "code", "PathOfBuilding-PoE2"), Path.Combine(home, "PathOfBuilding-PoE2") })
            {
                if (File.Exists(Path.Combine(candidate, "src", "HeadlessWrapper.lua"))) return candidate;
            }

            throw new DirectoryNotFoundException(this.text.T("status.no_checkout", "Select the PoB2 checkout containing src and runtime."));
        }

        private (string Path, DateTime Modified) FindBuild(string root, string path)
        {
            var file = string.IsNullOrWhiteSpace(path)
                ? new DirectoryInfo(Path.Combine(root, "src", "Builds")).EnumerateFiles("*.xml", SearchOption.AllDirectories)
                    .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()
                : new FileInfo(path.Trim().Trim('"'));
            if (file == null || !file.Exists)
                throw new FileNotFoundException(this.text.T("status.no_build", "Save a build in PoB2 or select an existing XML build."));
            return (file.FullName, file.LastWriteTimeUtc);
        }
    }
}
