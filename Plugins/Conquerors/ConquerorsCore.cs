// <copyright file="ConquerorsCore.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Conquerors
{
    using GameHelper;
    using GameHelper.Plugin;
    using GameHelper.RemoteEnums;
    using ImGuiNET;
    using Newtonsoft.Json;

    public sealed class ConquerorsSettings : IPSettings
    {
        public bool AnnotateCards = true;
        public bool ShowMatchups = true;
    }

    /// <summary>Read-only formation suggestions while browsing Conquerors missions.</summary>
    public sealed partial class ConquerorsCore : PCore<ConquerorsSettings>
    {
        private readonly BattleReader reader = new();
        private string SettingsPath => Path.Join(this.DllDirectory, "config", "settings.txt");
        private nint mapAddress;
        private nint playerAddress;
        private long nextRead;
        private Battle? battle;
        private Enemy? target;
        private bool pinned;
        private Plan? plan;
        private Stack[] roster = [];

        public override void OnEnable(bool isGameOpened)
        {
            this.Reset();
            if (File.Exists(this.SettingsPath))
            {
                this.Settings = JsonConvert.DeserializeObject<ConquerorsSettings>(File.ReadAllText(this.SettingsPath)) ?? new();
            }
        }

        public override void OnDisable() => this.Reset();

        public override void SaveSettings()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(this.SettingsPath)!);
            File.WriteAllText(this.SettingsPath, JsonConvert.SerializeObject(this.Settings, Formatting.Indented));
        }

        public override void DrawSettings()
        {
            ImGui.TextWrapped(this.PluginText.T("settings.help",
                "Select a battle on the world map, then open your army. Lock the enemy to keep planning against it while browsing other missions."));
            ImGui.Checkbox(this.PluginText.Label("settings.cards", "Mark army and reserve cards", "cards"),
                ref this.Settings.AnnotateCards);
            ImGui.Checkbox(this.PluginText.Label("settings.ratings", "Show effective and base power", "ratings"),
                ref this.Settings.ShowMatchups);
            ImGui.TextWrapped(this.PluginText.T("settings.estimate",
                "The top number estimates the stack's contribution, including bonuses to allies. Green means above base power, red below and white equal. Base power appears in gray underneath. Other reserves show their best slot."));

            ImGui.Spacing();
            ImGui.TextColored(ImGui.GetStyle().Colors[(int)ImGuiCol.CheckMark], this.PluginText.T("settings.about.title", "About"));
            ImGui.Separator();
            ImGui.Spacing();
            ImGui.PushTextWrapPos();
            ImGui.TextColored(new System.Numerics.Vector4(1f, 1f, 0f, 1f), this.PluginText.T("settings.about.credit",
                "Most of the Conquerors UI was recreated from Arsenic's plugin for OriathHub."));
            ImGui.PopTextWrapPos();
        }

        private void Reset()
        {
            this.reader.Clear();
            this.mapAddress = this.playerAddress = 0;
            this.pinned = false;
            this.battle = null;
            this.target = null;
            this.plan = null;
            this.roster = [];
            this.nextRead = 0;
        }

        private void UpdatePlan(Battle current)
        {
            if (!this.pinned && current.Enemy is { } enemy &&
                (this.target?.Name != enemy.Name || !this.target.Slots.SequenceEqual(enemy.Slots) ||
                 this.target.RequiredPower != enemy.RequiredPower || this.target.Layout != enemy.Layout))
            {
                this.target = enemy;
                this.plan = null;
            }

            if (this.target == null) return;
            // Moving a stack between the army and reserve must not change the search order.
            var stacks = current.Army.Concat(current.Reserves).Select(card => card.Stack).OfType<Stack>()
                .OrderBy(s => s.Type.Id, StringComparer.Ordinal).ThenByDescending(s => s.Count).ToArray();
            if (this.plan == null || !this.roster.SequenceEqual(stacks))
            {
                this.roster = stacks;
                this.plan = FormationPlanner.Suggest(stacks, this.target);
            }
        }

        public override void DrawUI()
        {
            var state = Core.States.InGameStateObject;
            var ui = state.GameUi;
            if (Core.States.GameCurrentState != GameStateTypes.InGameState ||
                ui.WorldMapContainer is not { IsVisible: true } map)
            {
                if (this.mapAddress != 0) this.Reset();
                return;
            }

            var player = state.CurrentAreaInstance.Player.Address;
            if (this.mapAddress != map.Address || this.playerAddress != player)
            {
                this.Reset();
                this.mapAddress = map.Address;
                this.playerAddress = player;
            }

            var now = Environment.TickCount64;
            if (now >= this.nextRead)
            {
                this.nextRead = now + 90;
                this.battle = this.reader.Read(ui, map, this.pinned);
                if (this.battle != null) this.UpdatePlan(this.battle);
            }

            if (this.battle is not { } current || (!current.Editing && current.Enemy == null && !this.pinned))
                return;

            if (this.Settings.AnnotateCards && current.Editing && this.plan != null && this.target != null)
                this.DrawCards(current, this.plan, this.target.Layout);
            this.DrawSummary(current);
        }
    }
}
