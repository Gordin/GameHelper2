// <copyright file="PoBCompareCore.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.IO;
    using System.Numerics;
    using System.Security.Cryptography;
    using System.Text;
    using GameHelper.RemoteObjects.Components;
    using GameHelper;
    using GameHelper.Plugin;
    using GameHelper.RemoteEnums;
    using ImGuiNET;
    using Newtonsoft.Json;

    /// <summary>Shows PoB's equipment deltas alongside the hovered game item.</summary>
    public sealed class PoBCompareCore : PCore<PoBCompareSettings>
    {
        private HoverReader reader = new();
        private readonly PowerPanel power = new();
        private ComparisonSession? session;
        private string folderInput = string.Empty;
        private ComparisonSession.Installation? displayed;
        private string? hovered;
        private long since;
        private GearReader gear = new();
        private ExtraGearReader extras = new();
        private ComparisonSession.Campaign? pendingCampaign;
        private ComparisonSession.Campaign? lastCampaign;
        private SkillReader skills = new();
        private PassiveReader passives = new();
        private string treeState = string.Empty;
        private JewelReader jewels = new();
        private ComparisonSession.LiveBuild? activeBuild;
        private string? character;
        private string syncInfo = string.Empty;
        private StatValidation? validation;
        private bool validationDue;
        private long nextScan;
        private int lastLevel;
        private long lastSeen;
        private Vector2 lastCursor;
        private Vector2 tooltipStart;
        private Vector2 tooltipEnd;

        private string SettingsPath => Path.Combine(this.DllDirectory, "config", "settings.json");

        public override void OnEnable(bool isGameOpened)
        {
            if (File.Exists(this.SettingsPath))
            {
                this.Settings = JsonConvert.DeserializeObject<PoBCompareSettings>(File.ReadAllText(this.SettingsPath)) ?? new();
            }

            this.reader = new HoverReader();
            this.folderInput = this.Settings.PobPath;
            this.Reload();
        }

        public override void OnDisable()
        {
            this.session?.Dispose();
            this.session = null;
            this.hovered = null;
            this.power.Hide();
        }

        public override void SaveSettings()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(this.SettingsPath)!);
            File.WriteAllText(this.SettingsPath, JsonConvert.SerializeObject(this.Settings, Formatting.Indented));
        }

        public override void DrawSettings()
        {
            this.RememberFolder();
            var action = CompareUi.DrawSettings(this.Settings, this.PluginText, this.session, ref this.folderInput,
                string.Join("\n", this.session?.Status, this.syncInfo, this.session?.SyncStatus, this.reader.Status));
            if (this.session == null) return;
            if (this.Settings.LiveSync && ImGui.CollapsingHeader(this.PluginText.Title("validation.title", "Stat check", "pobValidation")))
            {
                var live = this.session.Live;
                if (live == null || live != this.activeBuild)
                    this.validation = null;
                else if (this.validationDue && Core.Process.Foreground && Core.States.GameCurrentState == GameStateTypes.InGameState)
                {
                    this.validationDue = false;
                    this.validation = live.Applied is { Stats: { } stats } applied && applied.Revision == live.Revision
                        ? StatValidation.Compare(ValidationReader.Read(), stats, this.skills.WeaponSet)
                        : null;
                }

                StatValidation.Draw(this.PluginText, this.validation);
            }
            if (action == CompareUi.Action.Find) this.Reload(string.Empty);
            else if (action == CompareUi.Action.Apply) this.Reload(this.folderInput);
            else if (action == CompareUi.Action.Reload) this.Reload();
        }

        // Discovery runs on the worker task. Only the overlay thread updates settings.
        private void RememberFolder()
        {
            if (this.session?.Detected is not { } found || ReferenceEquals(found, this.displayed)) return;
            this.displayed = found;
            this.folderInput = found.Folder;
            if (this.Settings.PobPath != found.Folder)
            {
                this.Settings.PobPath = found.Folder;
                this.SaveSettings();
            }
        }

        public override void DrawUI()
        {
            if (this.session == null) return;
            this.RememberFolder();
            this.DrawPower(Environment.TickCount64);
            if (!GameFocus.Game || Core.States.GameCurrentState != GameStateTypes.InGameState)
            {
                this.hovered = null;
                this.session.Request(null);
                return;
            }

            var now = Environment.TickCount64;
            if (this.Settings.LiveSync && now >= this.nextScan)
            {
                this.nextScan = now + 500;
                this.Scan();
            }

            var found = this.reader.TryRead(this.session, this.gear, this.Settings.ComparePassives, out var item, out var from, out var to);
            this.UpdateHover(now, ImGui.GetIO().MousePos, found ? item : null, from, to);
            if (this.hovered == null || now - this.since < Math.Clamp(this.Settings.HoverDelayMs, 0, 1000))
            {
                this.session.Request(null);
                return;
            }

            if (this.session.Request(this.power.Hover(this.hovered)) is { Length: > 0 } lines)
            {
                CompareUi.DrawTooltip(this.Settings, lines, this.tooltipStart, this.tooltipEnd);
            }
        }

        private void DrawPower(long now)
        {
            var ui = Core.States.InGameStateObject.GameUi;
            if (!this.Settings.ShowPower || Core.States.GameCurrentState != GameStateTypes.InGameState ||
                ui.Address == IntPtr.Zero || !ui.IsPassiveSkillTreeOpen ||
                !this.power.Visible(now))
            {
                this.power.Hide();
                this.session!.WantPower(null);
                return;
            }

            // Only a node that is hovered right now can confirm the marker positions.
            ushort? node = GameFocus.Game && now - this.lastSeen < 50 && this.hovered is { } item &&
                item.StartsWith("passive:", StringComparison.Ordinal) && ushort.TryParse(item.AsSpan(8), out var id) ? id : null;
            this.power.TreeProblem = this.session!.Live is { TreeApplied: false } live
                ? live.TreeProblem.Length > 0 ? live.TreeProblem : this.passives.Problem.Length > 0 ? this.passives.Problem : "waiting" : null;
            this.power.Draw(this.Settings, this.PluginText, this.session!, ui.Address, node, now);
        }

        private void UpdateHover(long now, Vector2 cursor, string? item, Vector2 from, Vector2 to)
        {
            // PoE can briefly detach the tooltip during a stationary hover. Keep the last
            // good bounds and delay timer, but never extend the grace period on a miss.
            if (item == null)
            {
                if (now - this.lastSeen >= 160 || Vector2.DistanceSquared(cursor, this.lastCursor) > 16)
                    this.hovered = null;
                return;
            }

            if (this.hovered != item)
            {
                this.hovered = item;
                this.since = now;
            }

            this.lastSeen = now;
            this.lastCursor = cursor;
            this.tooltipStart = from;
            this.tooltipEnd = to;
        }

        private void Scan()
        {
            this.validationDue = false;
            var live = this.session?.Live;
            var player = Core.States.InGameStateObject.CurrentAreaInstance.Player;
            if (live == null || !player.IsValid || !player.TryGetComponent<Player>(out var info)
                || string.IsNullOrEmpty(info.Name) || info.Level is < 1 or > 100)
            {
                this.validation = null;
                return;
            }

            if (this.character != null && this.character != info.Name)
            {
                this.Reload();
                return;
            }

            if (this.activeBuild != live)
            {
                this.validation = null;
                // PoB stores SHA-1 of the UTF-8 character name on imported builds.
                var id = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(info.Name)));
                if (!string.Equals(id, live.CharacterHash, StringComparison.OrdinalIgnoreCase))
                {
                    this.syncInfo = this.PluginText.T("status.mismatch", "Sync paused. Select a build imported from this character.");
                    this.activeBuild = null;
                    return;
                }

                this.gear = new GearReader();
                this.extras = new ExtraGearReader();
                this.pendingCampaign = this.lastCampaign = null;
                this.skills = new SkillReader();
                this.passives = new PassiveReader();
                this.jewels = new JewelReader();
                this.character = info.Name;
                this.activeBuild = live;
                this.lastLevel = 0;
            }

            var gear = this.gear.Read();
            if (this.extras.Read(this.gear) is { } extras)
            {
                gear ??= new();
                foreach (var (slot, item) in extras) gear[slot] = item;
            }

            var campaign = this.ReadCampaign(player.TryGetComponent<Stats>(out var stats) ? stats : null);
            var skills = this.skills.Read();
            var passives = this.passives.Read();
            var jewels = this.jewels.Read(this.gear);
            this.LogTree(live, passives);
            this.syncInfo = this.PluginText.F("status.readers", "Gear slots read {0} · Skills / supports {1} · Passives / choices {2}",
                this.gear.Status, this.skills.Status, this.passives.Status);
            if (live.TreeStatus.Length > 0) this.syncInfo += "\n" + live.TreeStatus;
            this.syncInfo += "\n" + this.PluginText.F("status.jewels_read", "Passive jewels read {0}", this.jewels.Status);
            if (live.JewelStatus.Length > 0) this.syncInfo += " · " + live.JewelStatus;
            this.syncInfo += "\n" + this.PluginText.F("status.extras", "Flask, charm and coin slots {0} · Weapon set {1} · Shared weapons {2}",
                this.extras.Status, this.skills.WeaponSet?.ToString() ?? "—", this.gear.SharedWeapons);
            if (live.SetStatus.Length > 0) this.syncInfo += "\n" + live.SetStatus;
            if (live.CampaignStatus.Length > 0) this.syncInfo += "\n" + live.CampaignStatus;
            if (gear == null && skills == null && passives == null && jewels == null && campaign == null &&
                (this.lastLevel == info.Level || this.lastLevel == 0))
            {
                // Only the expanded settings section consumes this tick. Missed ticks never queue up.
                this.validationDue = true;
                return;
            }
            this.validation = null;
            this.lastLevel = info.Level;
            live.Updates.Enqueue((++live.Revision, new(gear, skills, passives, jewels, campaign, info.Level, this.Settings.ExportLiveBuild)));
        }

        /// <summary>Writes one line per change, so a failed tree sync can be explained afterwards.</summary>
        private void LogTree(ComparisonSession.LiveBuild live, object? snapshot)
        {
            var state = $"read: {(this.passives.Problem.Length > 0 ? this.passives.Problem : "ok " + this.passives.Status)} | " +
                $"applied: {(live.TreeApplied ? "yes" : "no " + live.TreeProblem)}";
            if (state == this.treeState && snapshot == null) return;
            this.treeState = state;
            try
            {
                var path = Path.Join(this.DllDirectory, "config", "tree-sync.log");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > 200_000) File.Delete(path);
                File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss} {state}{(snapshot != null ? " | " + JsonConvert.SerializeObject(snapshot) : string.Empty)}\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The log is only a help. Never disturb the overlay because of it.
            }
        }

        private static int? ReadProgressionPenalty(int visited)
        {
            // PoE2 1.0 stores the character's waypoint flags in ServerData, even in a hideout.
            var server = Core.States.InGameStateObject.CurrentAreaInstance.ServerDataObject.Address;
            if (server == 0 || !Core.Process.TryRead(server + 0x2498, out ulong low)
                || !Core.Process.TryRead(server + 0x24A0, out ulong high)) return null;
            return ProgressionPenalty(low, high, visited);
        }

        internal static int? ProgressionPenalty(ulong low, ulong high, int visited)
        {
            // Reject partial reads during area changes. The first 100 waypoint bits follow
            // WorldAreas order from G1_town through G6_6_2. Side activities (including
            // Abyss and Incursion) occupy later bits and do not imply endgame access.
            if (visited <= 0 || BitOperations.PopCount(low) + BitOperations.PopCount(high) != visited)
                return null;
            if ((high & (1UL << (104 - 64))) != 0) return -60; // G_Endgame_Town
            var campaignHigh = high & ((1UL << (100 - 64)) - 1);
            if ((low | campaignHigh) == 0) return null;
            var highest = campaignHigh != 0 ? 64 + BitOperations.Log2(campaignHigh) : BitOperations.Log2(low);
            return highest switch
            {
                >= 92 => -50,
                >= 74 => -40,
                >= 51 => -30,
                >= 33 => -20,
                >= 14 => -10,
                _ => 0,
            };
        }

        private ComparisonSession.Campaign? ReadCampaign(Stats? stats)
        {
            int? penalty = null, faces = null;
            if (stats != null)
            {
                var values = stats.StatsChangedByBuffAndActions;
                lock (values)
                {
                    if (values.TryGetValue(GameStats.number_of_waypoints_visited, out var visited))
                        penalty = ReadProgressionPenalty(visited);
                    if (values.TryGetValue(GameStats.number_of_broken_faces, out var f) && f >= 0) faces = f;
                }
            }

            var sample = new ComparisonSession.Campaign(penalty, faces);
            if (sample != this.pendingCampaign)
            {
                this.pendingCampaign = sample;
                return null;
            }

            if (penalty == null && faces == null) return null;
            // A partial waypoint list must never roll back confirmed progression.
            if (this.lastCampaign?.resistancePenalty is int previous)
                penalty = Math.Min(previous, penalty ?? previous);
            var current = new ComparisonSession.Campaign(penalty,
                faces ?? this.lastCampaign?.brokenFaces);
            if (current == this.lastCampaign) return null;
            return this.lastCampaign = current;
        }

        private void Reload(string? folder = null)
        {
            this.session?.Dispose();
            this.activeBuild = null;
            this.validation = null;
            this.validationDue = false;
            this.character = null;
            this.nextScan = 0;
            this.syncInfo = string.Empty;
            this.session = new ComparisonSession(this.DllDirectory, folder ?? this.Settings.PobPath, this.Settings.BuildPath, this.PluginText);
        }
    }
}
