// <copyright file="PlayerBuffBarCore.Skills.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PlayerBuffBar
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Numerics;
    using GameHelper;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.Utils;
    using ImGuiNET;
    using Newtonsoft.Json;

    public sealed partial class PlayerBuffBarCore
    {
        private readonly Dictionary<string, BuffDisplayEntry> skillEntries = new();
        private sealed record SkillInfo(string Id, string Name, int Slot);
        private SkillInfo[] skills = [];
        private readonly Dictionary<string, int> skillRowsById = new();
        private IntPtr skillTexture;
        private int skillColumns;
        private int skillRows;

        private void LoadSkillIcons()
        {
            this.skillTexture = IntPtr.Zero;
            var index = Path.Join(this.DllDirectory, "SkillIcons.json");
            var sheet = Path.Join(this.DllDirectory, "SkillIcons.png");
            this.skillRowsById.Clear();
            this.skills = File.Exists(index)
                ? JsonConvert.DeserializeObject<SkillInfo[]>(File.ReadAllText(index)) ?? []
                : [];
            for (var row = 0; row < this.skills.Length; row++)
            {
                this.skillRowsById[this.skills[row].Id] = row;
            }

            if (!File.Exists(sheet)) return;
            Core.Overlay.AddOrGetImagePointer(sheet, false, out var texture, out var width, out var height);
            this.skillColumns = (int)(width / 64);
            this.skillRows = (int)(height / 64);
            this.skillTexture = texture;
        }

        private bool TryGetSkillIcon(int row, out Vector2 start, out Vector2 end)
        {
            start = end = default;
            if (this.skillTexture == IntPtr.Zero || (uint)row >= this.skills.Length) return false;
            var slot = this.skills[row].Slot;
            if (slot < 0 || slot >= this.skillColumns * this.skillRows) return false;

            var cells = new Vector2(this.skillColumns, this.skillRows);
            var cell = new Vector2(slot % this.skillColumns, slot / this.skillColumns);
            // Inset half a texel to avoid sampling the adjacent icon.
            var inset = new Vector2(0.5f / 64f);
            start = (cell + inset) / cells;
            end = (cell + Vector2.One - inset) / cells;
            return true;
        }

        private string SkillName(string id) =>
            this.skillRowsById.TryGetValue(id, out var row) && !string.IsNullOrWhiteSpace(this.skills[row].Name)
                ? this.skills[row].Name : PrettyName(id);

        // Old settings used the granted effect. Resolve it once, while equipped, before
        // persisting the stable ActiveSkills ID. Never persist a patch-dependent row number.
        private void ResolveLegacySkills(BuffBarSlotSettings bar, Actor actor)
        {
            for (var i = bar.CooldownSkills.Count - 1; i >= 0; i--)
            {
                var id = bar.CooldownSkills[i];
                if (this.skillRowsById.ContainsKey(id) || !actor.TryGetCooldownRow(id, out var row) ||
                    (uint)row >= this.skills.Length) continue;

                var key = this.skills[row].Id;
                if (bar.CooldownSkills.Contains(key)) bar.CooldownSkills.RemoveAt(i);
                else bar.CooldownSkills[i] = key;
            }
        }

        private static string RechargeLabel(float seconds) =>
            seconds < 10f ? $"{MathF.Ceiling(seconds * 10f) / 10f:0.0}s" : FormatSeconds(seconds);

        private void DrawSkillSettings(int index, BuffBarSlotSettings bar)
        {
            if (!ImGui.TreeNodeEx(this.PluginText.Label("section.cooldowns", "Skill cooldowns", $"skills_{index}"),
                ImGuiTreeNodeFlags.DefaultOpen))
            {
                return;
            }

            ImGui.TextWrapped(this.PluginText.T("settings.cooldowns_help",
                "Select skills to show available uses and the time until the next use recovers. Only equipped skills with cooldowns appear on the bar."));
            var player = Core.States.InGameStateObject.CurrentAreaInstance.Player;
            var choices = new HashSet<string> { PlayerBuffBarSettings.ShroudId };
            if (player.IsValid && player.TryGetComponent<Actor>(out var actor, true))
            {
                this.ResolveLegacySkills(bar, actor);
                foreach (var row in actor.CooldownSkillRows)
                {
                    if ((uint)row < this.skills.Length) choices.Add(this.skills[row].Id);
                }
            }

            choices.UnionWith(bar.CooldownSkills);
            foreach (var id in choices.OrderBy(this.SkillName))
            {
                if (this.skillRowsById.TryGetValue(id, out var row) && this.TryGetSkillIcon(row, out var uv0, out var uv1))
                {
                    ImGui.Image(this.skillTexture, new Vector2(ImGui.GetFrameHeight()), uv0, uv1);
                    ImGui.SameLine();
                }

                var selected = bar.CooldownSkills.Contains(id);
                if (ImGui.Checkbox($"{this.SkillName(id)}##{id}", ref selected))
                {
                    if (selected) bar.CooldownSkills.Add(id);
                    else bar.CooldownSkills.Remove(id);
                }
            }

            ImGui.TreePop();
        }

        private void UpdateActorEntries()
        {
            this.skillEntries.Clear();
            this.totemEntries.Clear();
            var bars = this.Settings.BuffBars;
            var showTotems = bars.Any(b => b.Enabled && b.ShowTotems);
            if (!showTotems && !bars.Any(b => b.Enabled && b.CooldownSkills.Count > 0)) return;

            var player = Core.States.InGameStateObject.CurrentAreaInstance.Player;
            if (!player.TryGetComponent<Actor>(out var actor, true)) return;
            if (showTotems) this.UpdateTotemEntries(actor);

            foreach (var bar in bars)
            {
                if (!bar.Enabled) continue;
                this.ResolveLegacySkills(bar, actor);
                foreach (var id in bar.CooldownSkills)
                {
                    if (this.skillEntries.ContainsKey(id) || !this.skillRowsById.TryGetValue(id, out var row) ||
                        !actor.TryGetSkillCooldown(row, out var cd)) continue;
                    var name = this.SkillName(id);
                    var time = this.Settings.ShowDurations && cd.NextUseSeconds is float seconds
                        ? $" {RechargeLabel(seconds)}" : string.Empty;
                    this.skillEntries[id] = new BuffDisplayEntry
                    {
                        WatchId = name,
                        Cooldown = cd,
                        IsActive = cd.Available > 0,
                        Display = $"{name} {cd.Available}/{cd.Maximum}{time}",
                    };
                }
            }
        }

        private void DrawSkillCell(ImDrawListPtr draw, Vector2 pos, float size, string name, Actor.SkillCooldown cd)
        {
            var end = pos + new Vector2(size);
            var border = cd.Available > 0 ? this.Settings.ActiveColor : new Vector4(1f, 0.32f, 0.24f, 1f);
            draw.AddRectFilled(pos, end, ImGuiHelper.Color(new Vector4(0.04f, 0.05f, 0.08f, 0.9f)), 4f);
            var timer = this.Settings.ShowDurations ? cd.NextUseSeconds : null;
            if (this.TryGetSkillIcon(cd.ActiveSkillsRow, out var uv0, out var uv1))
            {
                draw.AddImage(this.skillTexture, pos, end, uv0, uv1,
                    cd.Available > 0 ? 0xFFFFFFFFu : 0xFF888888u);
            }
            else
            {
                var label = name.Length <= 7 && size >= 48 ? name : name[..Math.Min(3, name.Length)];
                DrawLine(label, timer.HasValue && size < 60f ? 0.5f : 0.33f, 0.26f, this.GetBuffTextColor(1f));
            }

            var count = $"{cd.Available}/{cd.Maximum}";
            var caption = count;
            if (timer is float seconds)
            {
                if (size >= 60f)
                {
                    caption += $"  {RechargeLabel(seconds)}";
                }
                else
                {
                    draw.AddRectFilled(pos, pos + new Vector2(size, size * 0.35f), 0xDF000000u);
                    DrawLine(RechargeLabel(seconds), 0.19f, 0.31f, this.GetBuffTextColor(1f));
                }
            }

            draw.AddRectFilled(pos + new Vector2(0, size * 0.65f), end, 0xDF000000u);
            DrawLine(caption, 0.8f, 0.3f, this.GetBuffTextColor(1f));
            draw.AddRect(pos, end, ImGuiHelper.Color(border), 4f, ImDrawFlags.None, 2f);

            void DrawLine(string text, float center, float height, Vector4 color)
            {
                var bounds = ImGui.CalcTextSize(text);
                var scale = MathF.Min(size * height / bounds.Y, (size - 5f) / bounds.X);
                var origin = pos + new Vector2(size * 0.5f, size * center) - bounds * scale * 0.5f;
                draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * scale, origin, ImGuiHelper.Color(color), text);
            }
        }
    }
}
