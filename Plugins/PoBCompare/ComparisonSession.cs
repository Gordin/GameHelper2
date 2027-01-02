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
    using System.Xml.Linq;
    using GameHelper.Localization;
    using Newtonsoft.Json;

    /// <summary>One background consumer owns PoB and the cache. Only the latest hover matters.</summary>
    internal sealed class ComparisonSession : IDisposable
    {
        private sealed record Reply(string? Build, string[]? Lines, string? Error, bool Compared,
            string? CharacterHash, string? Xml, string? Warning, bool NeedsTooltip, int? PassiveCount,
            int? JewelCount, string? JewelWarning, int? WeaponSet, int? SkillSet,
            int? ResistancePenalty, int? BrokenFaces, Dictionary<string, double>? Stats, PowerReport? Power);

        internal sealed record Update(Dictionary<string, string?>? gear, object? skills, object? passives,
            Dictionary<string, string?>? jewels, Campaign? campaign, int level, bool export);

        internal sealed record Campaign(int? resistancePenalty, int? brokenFaces);

        // A new build gets its own queue so delayed observations can never cross build reloads.
        internal sealed class LiveBuild(string? characterHash)
        {
            public string? CharacterHash { get; } = characterHash;
            internal readonly ConcurrentQueue<(int Revision, Update Data)> Updates = new();
            internal int Revision;
            internal volatile Baseline? Applied;
            internal sealed record Baseline(int Revision, Dictionary<string, double>? Stats);
            internal volatile string TreeStatus = string.Empty;

            /// <summary>Until this is true every result uses the tree of the saved build, not the character.</summary>
            internal volatile bool TreeApplied;
            internal volatile string TreeProblem = string.Empty;
            internal volatile string JewelStatus = string.Empty;
            internal volatile string SetStatus = string.Empty;
            internal volatile string CampaignStatus = string.Empty;
        }

        internal sealed record Installation(string Folder, string Version, bool Checkout);
        public volatile Installation? Detected;
        public volatile bool DetectionFailed;
        public volatile LiveBuild? Live;
        public volatile string SyncStatus = string.Empty;
        private sealed record Result(string Item, string[] Lines, bool NeedsTooltip);
        private readonly CancellationTokenSource stop = new();
        private readonly PluginLocalization text;
        private volatile Result? result;
        private volatile string? requested;
        private volatile string status;
        private volatile string? wantedPower;
        private volatile string? failedPower;
        private volatile PowerReport? power;
        private volatile PowerReport? running;

        /// <summary>Last finished ranking for the current request. It stays visible while a new one runs.</summary>
        public PowerReport? Power => this.power is { } last && last.Key == this.wantedPower ? last : null;
        public (int Done, int Total)? PowerProgress => this.running is { } now ? (now.Checked, now.Total) : null;
        public string? PowerError => this.wantedPower == this.failedPower ? this.powerError : null;
        private volatile string? powerError;

        public ComparisonSession(string directory, string pobPath, string buildPath, PluginLocalization text)
        {
            this.text = text;
            this.status = text.T("status.loading", "Loading Path of Building…");
            var token = this.stop.Token;
            _ = Task.Run(() => this.RunAsync(Path.GetFullPath(directory), pobPath, buildPath, token));
        }

        private volatile string upstream = string.Empty;

        public string Status => this.status + this.upstream;

        public bool NeedsTooltip(string raw) => this.result is { NeedsTooltip: true } failed && failed.Item == raw;

        public string[]? Request(string? item)
        {
            this.requested = item;
            var current = this.result;
            return current?.Item == item ? current?.Lines : null;
        }

        /// <summary>Requests a ranking. Null pauses the work so nothing is calculated with the tree closed.</summary>
        public void WantPower(string? request) => this.wantedPower = request;

        public void Dispose() => this.stop.Cancel();

        private async Task RunAsync(string directory, string pobPath, string buildPath, CancellationToken token)
        {
            try
            {
                var root = FindRoot(pobPath);
                while (!token.IsCancellationRequested)
                {
                    var source = Path.Combine(root, "src");
                    var packaged = !IsCheckout(root);
                    var scripts = packaged ? root : source;
                    var builds = packaged && File.Exists(Path.Combine(root, "installed.cfg"))
                        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Path of Building (PoE2)", "Builds")
                        : Path.Combine(scripts, "Builds");
                    var manifest = Path.Combine(root, "manifest.xml");
                    var modified = File.GetLastWriteTimeUtc(manifest);
                    var version = File.Exists(manifest)
                        ? (string?)XDocument.Load(manifest).Root?.Element("Version")?.Attribute("number")
                        : null;
                    version ??= this.text.T("status.unknown_version", "Unknown version");
                    if (packaged && (!Version.TryParse(version, out var number) || number.ToString() != version))
                        throw new InvalidDataException(manifest);
                    this.Detected = new Installation(root, version, !packaged);
                    var save = FindBuild(builds, buildPath);
                    string? helpers = null;
                    using var polling = CancellationTokenSource.CreateLinkedTokenSource(token);
                    this.upstream = string.Empty;
                    if (packaged)
                    {
                        helpers = Path.Combine(directory, "cache", version);
                        this.status = this.text.F("status.helpers", "Checking headless files for PoB {0}…", version);
                        try
                        {
                            await HeadlessFiles.EnsureAsync(helpers, version, token);
                        }
                        catch (Exception ex) when (!token.IsCancellationRequested)
                        {
                            throw new InvalidDataException(this.text.F("status.download_failed",
                                "Could not verify the files for PoB {0}. Check your connection or use a PoB source checkout. {1}", version, ex.Message), ex);
                        }
                    }
                    this.Live = null;
                    this.SyncStatus = string.Empty;
                    this.result = null;
                    this.status = this.text.F("status.opening", "Loading {0}…", save.Path);
                    using var worker = StartWorker(directory, scripts, save.Path, helpers);
                    try
                    {
                        if (helpers != null) _ = MonitorAsync(helpers, Path.GetFileName(helpers), polling.Token);
                        var loaded = await ReadAsync(worker, token);
                        if (loaded.Error != null) throw new InvalidDataException(loaded.Error);
                        var ready = $"{save.Path}\n{loaded.Build}";
                        this.status = ready;
                        var cache = new Dictionary<string, Reply>();
                        string? rankedPower = null;
                        this.power = this.running = null;
                        this.powerError = this.failedPower = null;
                        var live = new LiveBuild(loaded.CharacterHash);
                        this.Live = live;
                        long checkAt = Environment.TickCount64 + 2500;
                        while (!token.IsCancellationRequested)
                        {
                            if (Environment.TickCount64 >= checkAt)
                            {
                                if (FindBuild(builds, buildPath) != save ||
                                    (packaged && File.GetLastWriteTimeUtc(manifest) != modified)) break;
                                checkAt = Environment.TickCount64 + 2500;
                            }

                            if (live.Updates.TryDequeue(out var queued))
                            {
                                var (revision, update) = queued;
                                var json = JsonConvert.SerializeObject(update);
                                await worker.StandardInput.WriteLineAsync(json.AsMemory(), token);
                                var sync = await ReadAsync(worker, token);
                                live.Applied = new(revision, sync.Error == null ? sync.Stats : null);
                                if (sync.WeaponSet is int active && sync.SkillSet is int main)
                                    live.SetStatus = this.text.F("status.weapon_sets", "PoB weapon set {0} · Main skill set {1}", active, main);
                                if (update.campaign != null && sync.Error == null)
                                    live.CampaignStatus = this.text.F("status.campaign", "PoB resistance penalty {0}% · Broken Boss Faces {1}",
                                        sync.ResistancePenalty?.ToString() ?? "—", sync.BrokenFaces?.ToString() ?? "—");
                                if (update.passives != null)
                                {
                                    live.TreeApplied = sync.PassiveCount != null;
                                    live.TreeProblem = live.TreeApplied ? string.Empty : sync.Error ?? sync.Warning ?? "rejected";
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
                                rankedPower = null;
                                this.powerError = this.failedPower = null;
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
                                // Hovers and live updates always go first. One request is a slice
                                // of about 0.1 seconds, so neither has to wait for the ranking.
                                var wanted = this.wantedPower;
                                if (wanted == null || wanted == rankedPower || wanted == this.failedPower)
                                {
                                    this.running = null;
                                    await Task.Delay(30, token);
                                    continue;
                                }

                                await worker.StandardInput.WriteLineAsync(JsonConvert.SerializeObject(wanted).AsMemory(), token);
                                var slice = await ReadAsync(worker, token);
                                if (slice.Power is not { } report)
                                {
                                    this.running = null;
                                    this.powerError = slice.Error ?? string.Empty;
                                    this.failedPower = wanted;
                                }
                                else if (!report.Finished) this.running = report;
                                else
                                {
                                    this.running = null;
                                    this.power = report;
                                    // Seed tooltips use the finished search, so older answers are stale.
                                    cache.Clear();
                                    this.result = null;
                                    rankedPower = wanted;
                                }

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
                        this.power = this.running = null;
                        polling.Cancel();
                        if (!worker.HasExited) worker.Kill();
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                this.DetectionFailed = this.Detected == null;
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

        private async Task MonitorAsync(string cache, string version, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var changed = await HeadlessFiles.CheckAsync(cache, version, token);
                    if (token.IsCancellationRequested) return;
                    this.upstream = changed ? "\n" + this.text.T("status.upstream",
                        "Upstream helpers changed. Using the verified release files.") : string.Empty;
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    this.upstream = "\n" + this.text.T("status.offline",
                        "Upstream check unavailable. Using verified cached files.");
                }
                catch (OperationCanceledException) { return; }
                try { await Task.Delay(TimeSpan.FromHours(1), token); }
                catch (OperationCanceledException) { return; }
            }
        }

        private static Process StartWorker(string directory, string scripts, string save, string? helpers)
        {
            var info = new ProcessStartInfo(Path.Combine(directory, "Worker", "PobWorker.exe"))
            {
                WorkingDirectory = scripts,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                ArgumentList = { save },
            };
            if (helpers != null) info.ArgumentList.Add(helpers);
            var runtime = helpers == null ? Path.GetFullPath(Path.Combine(scripts, "..", "runtime")) : scripts;
            info.Environment["PATH"] = runtime + ";" + info.Environment["PATH"];
            var worker = Process.Start(info) ?? throw new InvalidOperationException();
            worker.BeginErrorReadLine();
            return worker;
        }

        private static bool IsCheckout(string root) =>
            File.Exists(Path.Combine(root, "src", "Launch.lua")) &&
            File.Exists(Path.Combine(root, "src", "HeadlessWrapper.lua")) &&
            File.Exists(Path.Combine(root, "src", "_SimpleGraphic.def.lua")) &&
            File.Exists(Path.Combine(root, "runtime", "lua51.dll"));

        private static bool IsPackage(string root) =>
            File.Exists(Path.Combine(root, "Launch.lua")) && File.Exists(Path.Combine(root, "manifest.xml")) &&
            File.Exists(Path.Combine(root, "lua51.dll"));

        private string FindRoot(string path)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                var selected = Path.GetFullPath(path.Trim().Trim('"'));
                if (IsCheckout(selected) || IsPackage(selected)) return selected;
            }
            else
            {
                foreach (var name in new[] { "Path{space}of{space}Building-PoE2", "Path of Building-PoE2" })
                {
                    foreach (var process in Process.GetProcessesByName(name))
                    {
                        using (process)
                        {
                            try
                            {
                                var folder = Path.GetDirectoryName(process.MainModule?.FileName);
                                if (folder == null) continue;
                                if (IsPackage(folder)) return folder;
                                if (Directory.GetParent(folder) is { } parent && IsCheckout(parent.FullName))
                                    return parent.FullName;
                            }
                            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                        }
                    }
                }

                var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Path of Building Community (PoE2)");
                if (IsPackage(installed)) return installed;
            }

            throw new DirectoryNotFoundException(this.text.T("status.no_checkout", "Select an installed, portable or source PoB2 folder."));
        }

        private (string Path, DateTime Modified) FindBuild(string builds, string path)
        {
            var file = string.IsNullOrWhiteSpace(path)
                ? Directory.Exists(builds) ? new DirectoryInfo(builds).EnumerateFiles("*.xml", SearchOption.AllDirectories)
                    .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() : null
                : new FileInfo(path.Trim().Trim('"'));
            if (file == null || !file.Exists)
                throw new FileNotFoundException(this.text.T("status.no_build", "Save a build in PoB2 or select an existing XML build."));
            return (file.FullName, file.LastWriteTimeUtc);
        }
    }
}
