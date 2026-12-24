// <copyright file="Radar.PathHistory.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Radar
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using GameHelper;
    using GameHelper.RemoteEnums;
    using Newtonsoft.Json;

    public sealed partial class Radar
    {
        private sealed class AreaPaths
        {
            public DateTime LastSeenUtc { get; set; }
            public HashSet<string> Reached { get; } = new();
            public Dictionary<string, bool> Overrides { get; } = new();
        }

        // Only the render thread accesses this state. Path workers receive filtered snapshots.
        private Dictionary<string, AreaPaths> pathHistory = new();
        private AreaPaths areaPaths = new();
        private string pathAreaHash = string.Empty;
        private int savedReachedCount;
        private long nextHistoryCheck;

        private string PathHistoryFile => Path.Join(this.DllDirectory, "config", "path_history.json");

        private void LoadPathHistory()
        {
            this.pathAreaHash = string.Empty;
            this.areaPaths = new();
            this.savedReachedCount = 0;
            this.pathHistory = new();
            try
            {
                if (File.Exists(this.PathHistoryFile))
                {
                    this.pathHistory = JsonConvert.DeserializeObject<Dictionary<string, AreaPaths>>(
                        File.ReadAllText(this.PathHistoryFile)) ?? new();
                    if (this.PrunePathHistory(DateTime.UtcNow))
                    {
                        this.WritePathHistory();
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Console.WriteLine($"[Radar] Could not load path history: {ex.Message}");
            }
        }

        private void SwitchPathHistory(string hash)
        {
            if (hash == this.pathAreaHash)
            {
                return;
            }

            // Stamp the outgoing instance and expire old visits before selecting the next one.
            this.SavePathHistory();
            this.pathAreaHash = hash;
            this.areaPaths = this.pathHistory.GetValueOrDefault(hash) ?? new();
            this.savedReachedCount = this.areaPaths.Reached.Count;
            // Earlier builds tracked the second door separately under either key.
            if (this.areaPaths.Reached.Contains(AlcovePathPrefix + "1") ||
                this.areaPaths.Reached.Contains("area|landmark:OtherAlcoveDoors|0"))
            {
                this.areaPaths.Reached.Add(AlcovePathPrefix + "0");
            }
        }

        private bool PrunePathHistory(DateTime now)
        {
            var cutoff = now.AddHours(-2);
            var count = this.pathHistory.Count;
            foreach (var (hash, state) in this.pathHistory)
            {
                if (state == null || string.IsNullOrEmpty(hash) ||
                    (hash != this.pathAreaHash && state.LastSeenUtc <= cutoff))
                {
                    this.pathHistory.Remove(hash);
                    this.trackedNodesByArea.Remove(hash);
                }
            }

            return count != this.pathHistory.Count;
        }

        private void UpdatePathHistory()
        {
            if (this.pathAreaHash.Length > 0 &&
                Core.States.GameCurrentState is GameStateTypes.LoginState or GameStateTypes.SelectCharacterState)
            {
                this.SwitchPathHistory(string.Empty);
                this.observedAreaHash = string.Empty;
                return;
            }

            // Batch proximity changes from both maps into one write on the next frame.
            var ticks = Environment.TickCount64;
            if (this.savedReachedCount != this.areaPaths.Reached.Count)
            {
                this.SavePathHistory();
            }
            else if (ticks >= this.nextHistoryCheck)
            {
                this.nextHistoryCheck = ticks + 60_000;
                var now = DateTime.UtcNow;
                // Checkpoint long visits in case the overlay is stopped without a settings save.
                if (this.pathHistory.ContainsKey(this.pathAreaHash) && this.areaPaths.LastSeenUtc <= now.AddMinutes(-10))
                {
                    this.SavePathHistory();
                }
                else if (this.PrunePathHistory(now))
                {
                    this.WritePathHistory();
                }
            }
        }

        private void SavePathHistory()
        {
            var now = DateTime.UtcNow;
            var changed = this.PrunePathHistory(now);
            this.savedReachedCount = this.areaPaths.Reached.Count;
            if (this.pathAreaHash.Length > 0)
            {
                if (this.savedReachedCount == 0 && this.areaPaths.Overrides.Count == 0)
                {
                    changed |= this.pathHistory.Remove(this.pathAreaHash);
                }
                else
                {
                    this.areaPaths.LastSeenUtc = now;
                    this.pathHistory[this.pathAreaHash] = this.areaPaths;
                    changed = true;
                }
            }

            if (changed)
            {
                this.WritePathHistory();
            }
        }

        private void WritePathHistory()
        {
            var file = this.PathHistoryFile;
            try
            {
                if (this.pathHistory.Count == 0)
                {
                    if (File.Exists(file))
                    {
                        File.Delete(file);
                    }

                    return;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file + ".tmp", JsonConvert.SerializeObject(this.pathHistory));
                File.Move(file + ".tmp", file, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Console.WriteLine($"[Radar] Could not save path history: {ex.Message}");
            }
        }
    }
}
