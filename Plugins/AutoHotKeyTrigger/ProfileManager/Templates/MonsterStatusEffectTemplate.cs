// <copyright file="MonsterStatusEffectTemplate.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace AutoHotKeyTrigger.ProfileManager.Templates
{
    using System;
    using System.Collections.Generic;
    using AutoHotKeyTrigger;
    using AutoHotKeyTrigger.ProfileManager.DynamicConditions;
    using GameHelper.Utils;
    using ImGuiNET;

    /// <summary>
    ///     ImGui widget that helps user create a condition based on whether a monster currently
    ///     has a status effect from one of the groups in StatusEffectGroup.json
    ///     (e.g. "Frozen", "Chilled", "Shocked"). The monster is either any nearby monster
    ///     (<see cref="DynamicConditionState.AnyNearbyMonsterHasStatusGroup(string, int)"/>) or
    ///     the monster under the mouse cursor
    ///     (<see cref="DynamicConditionState.MouseOverEntityHasStatusGroup(string)"/>).
    /// </summary>
    public static class MonsterStatusEffectTemplate
    {
        private const int MinRange = 1;
        private const int MaxRange = 150;
        private const string HoverHas = "Monster under the mouse has";
        private const string HoverNotHas = "Monster under the mouse does not have";
        private const string AnyHas = "Any nearby monster has";
        private const string NoneHas = "No nearby monster has";

        private static readonly List<string> SupportedOperatorTypes = new() { HoverHas, HoverNotHas, AnyHas, NoneHas };

        private static string selectedOperator = HoverHas;
        private static string statusEffectGroupKey = "Frozen";
        private static int range = 60;

        /// <summary>
        ///     Display the ImGui widget for adding the condition in <see cref="DynamicCondition"/>.
        /// </summary>
        /// <returns>
        ///     condition in string format if user press Add button otherwise empty string.
        /// </returns>
        public static string Add()
        {
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 19);
            ImGuiHelper.IEnumerableComboBox("##MonsterStatusEffectOperator", SupportedOperatorTypes, ref selectedOperator);
            ImGui.SameLine();
            if (JsonDataHelper.StatusEffectGroups.Count == 0)
            {
                ImGui.Text(AhkText.T("template.no_status_groups", "NO_STATUS_GROUPS, check StatusEffectGroup.json."));
                return string.Empty;
            }

            if (!JsonDataHelper.StatusEffectGroups.ContainsKey(statusEffectGroupKey))
            {
                using var e = JsonDataHelper.StatusEffectGroups.Keys.GetEnumerator();
                statusEffectGroupKey = e.MoveNext() ? e.Current : string.Empty;
            }

            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 11);
            ImGuiHelper.IEnumerableComboBox(
                AhkText.Label("template.monster_status_group", "status effect", "MonsterStatusEffectGroup"),
                JsonDataHelper.StatusEffectGroups.Keys,
                ref statusEffectGroupKey);

            var useMouse = selectedOperator == HoverHas || selectedOperator == HoverNotHas;
            if (useMouse)
            {
                ImGuiHelper.ToolTip(AhkText.T("template.monster_status.mouse_tooltip", "Only the monster under your mouse cursor is checked. " +
                    "Nothing hovered (or a dead/friendly target) counts as 'does not have'."));
            }
            else
            {
                ImGui.Text(AhkText.T("template.within_range", "within range"));
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 12);
                ImGui.SliderInt("##MonsterStatusEffectRange", ref range, MinRange, MaxRange);
                range = Math.Clamp(range, MinRange, MaxRange);
                ImGuiHelper.ToolTip(AhkText.T("template.monster_status.tooltip", "Distance is in the same units as the inner/outer circle. " +
                    "Only living, hostile monsters are checked. Capped at ~150 (the network bubble)."));
            }

            ImGui.SameLine();
            if (ImGui.Button(AhkText.Label("button.add", "Add", "MonsterStatusEffectAdd")) &&
                !string.IsNullOrEmpty(statusEffectGroupKey))
            {
                var expr = useMouse
                    ? $"MouseOverEntityHasStatusGroup(\"{statusEffectGroupKey}\")"
                    : $"AnyNearbyMonsterHasStatusGroup(\"{statusEffectGroupKey}\", {range})";
                var negate = selectedOperator == HoverNotHas || selectedOperator == NoneHas;
                return negate ? $"!{expr}" : expr;
            }

            return string.Empty;
        }
    }
}