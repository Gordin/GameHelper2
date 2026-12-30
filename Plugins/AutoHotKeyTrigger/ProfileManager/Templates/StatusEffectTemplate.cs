// <copyright file="StatusEffectTemplate.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace AutoHotKeyTrigger.ProfileManager.Templates
{
    using AutoHotKeyTrigger;
    using AutoHotKeyTrigger.ProfileManager.DynamicConditions;
    using AutoHotKeyTrigger.ProfileManager.Enums;
    using GameHelper.Utils;
    using ImGuiNET;
    using System.Collections.Generic;
    using System.Globalization;

    /// <summary>
    ///     ImGui widget that helps user modify the condition code in <see cref="DynamicCondition"/>.
    /// </summary>
    public static class StatusEffectTemplate
    {
        private static readonly List<string> SupportedOperatorTypes = new()
        {
            "has",
            "not has",
            ">",
            ">=",
            "<",
            "<="
        };

        private static string buffId = "grace_period";
        private static string selectedOperator = "has";
        private static StatusEffectCheckType checkType = StatusEffectCheckType.Charges;
        private static float threshold = 0;
        private static int chargesThreshold = 1;

        /// <summary>
        ///     Display the ImGui widget for adding the condition in <see cref="DynamicCondition"/>.
        /// </summary>
        /// <returns>
        ///     condition in string format if user press Add button otherwise empty string.
        /// </returns>
        public static string Add()
        {
            ImGui.PushID("StatusEffectDuration");
            if (selectedOperator == "has" || selectedOperator == "not has")
            {
                ImGui.Text(AhkText.T("template.player", "Player"));
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 4);
                ImGuiHelper.IEnumerableComboBox("##StatusEffectOperator", SupportedOperatorTypes, ref selectedOperator);
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
                ImGui.InputText(AhkText.Label("template.debuff", "(de)buff", "StatusEffectBuff"), ref buffId, 200);
                HelpBox();
            }
            else
            {
                ImGui.Text(AhkText.T("template.player_has_debuff", "Player has (de)buff"));
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
                ImGui.InputText(AhkText.Label("template.with", "with", "StatusEffectWith"), ref buffId, 200);
                HelpBox();
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 9);
                ImGuiHelper.EnumComboBox("##checkType", ref checkType);
                ImGuiHelper.ToolTip(AhkText.T(
                    "template.status_compare.tooltip2",
                    "What to compare. Charges is the number of stacks of the (de)buff (0 when it is not " +
                    "active). TimeLeft is the remaining time in seconds. PercentTimeLeft ranges from " +
                    "0 to 100, 0 being the buff will expire imminently and 100 meaning it was just applied."));
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 3);
                ImGuiHelper.IEnumerableComboBox("##StatusEffectOperator", SupportedOperatorTypes, ref selectedOperator);
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 6);
                if (checkType == StatusEffectCheckType.Charges)
                {
                    ImGui.InputInt("##chargesThreshold", ref chargesThreshold);
                    if (chargesThreshold < 0)
                    {
                        chargesThreshold = 0;
                    }
                }
                else
                {
                    ImGui.InputFloat("##threshold", ref threshold);
                }
            }

            ImGui.PopID();
            ImGui.SameLine();
            if (ImGui.Button(AhkText.Label("button.add", "Add", "StatusEffect")))
            {
                switch (selectedOperator)
                {
                    case "has":
                        return $"PlayerBuffs.Has(\"{buffId}\")";
                    case "not has":
                        return $"!PlayerBuffs.Has(\"{buffId}\")";
                    default:
                        var value = checkType == StatusEffectCheckType.Charges
                            ? chargesThreshold.ToString(CultureInfo.InvariantCulture)
                            : threshold.ToString(CultureInfo.InvariantCulture);
                        return $"PlayerBuffs[\"{buffId}\"].{checkType} {selectedOperator} {value}";
                }
            }
            else
            {
                return string.Empty;
            }
        }

        private static void HelpBox()
        {
            ImGuiHelper.ToolTip(AhkText.T("template.status_effect.tooltip", "Open Core -> DV -> States -> InGameStateObject -> " +
                "CurrentAreaInstance -> Player -> Components -> Buffs -> Status Effect to figure " +
                "out what value to put here. Make sure that (de)buff is active."));
        }
    }
}
