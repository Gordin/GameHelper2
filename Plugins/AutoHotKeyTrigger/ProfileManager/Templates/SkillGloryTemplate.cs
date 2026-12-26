// <copyright file="SkillGloryTemplate.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace AutoHotKeyTrigger.ProfileManager.Templates
{
    using System;
    using System.Linq;
    using GameHelper;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.Utils;
    using ImGuiNET;
    using Newtonsoft.Json;

    /// <summary>Builds a Glory readiness or threshold condition for an equipped skill.</summary>
    public static class SkillGloryTemplate
    {
        private static readonly string[] Operators = [">=", ">", "==", "<", "<="];
        private static string skillId = string.Empty;
        private static string comparison = ">=";
        private static int threshold;
        private static bool ready = true;

        public static string Add()
        {
            var player = Core.States.InGameStateObject.CurrentAreaInstance.Player;
            var skills = player.IsValid && player.TryGetComponent<Actor>(out var actor, true)
                ? actor.ReadGloryBySkillId() : null;
            if (skills == null || skills.Count == 0)
            {
                ImGui.TextWrapped(AhkText.T("template.glory_empty", "Equip a skill that uses Glory to select it."));
                return string.Empty;
            }

            if (!skills.ContainsKey(skillId)) skillId = skills.Keys.First();
            ImGuiHelper.IEnumerableComboBox("###GlorySkill", skills.Keys, ref skillId);
            var skill = skills[skillId];
            ImGui.TextUnformatted($"{SkillInfo.Rows[skill.ActiveSkillsRow].Name} {skill.Current}/{skill.Required}");
            ImGui.Checkbox(AhkText.Label("template.glory_ready", "Has enough Glory", "GloryReady"), ref ready);
            if (!ready)
            {
                ImGui.PushItemWidth(ImGui.GetFontSize() * 6);
                ImGuiHelper.IEnumerableComboBox("###GloryOperator", Operators, ref comparison);
                ImGui.SameLine();
                ImGui.InputInt("###GloryThreshold", ref threshold);
                threshold = Math.Max(0, threshold);
                ImGui.PopItemWidth();
            }

            ImGui.SameLine();
            if (!ImGui.Button(AhkText.Label("button.add", "Add", "SkillGlory"))) return string.Empty;
            var id = JsonConvert.ToString(skillId);
            return ready ? $"GloryReady({id})" : $"GloryCurrent({id}) {comparison} {threshold}";
        }
    }
}
