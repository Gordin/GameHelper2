// <copyright file="MouseOverBuffWindow.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace AutoHotKeyTrigger
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Numerics;
    using GameHelper;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.Utils;
    using ImGuiNET;

    /// <summary>
    ///     Overlay window that lists every buff/debuff (status effect) on the entity currently
    ///     under the mouse cursor. Use it to find the real status effect ids (e.g. the freeze id)
    ///     of monsters so they can be added to StatusEffectGroup.json.
    ///     The last hovered entity stays on screen, so you can move the mouse onto this window
    ///     and read it (or click an id to copy it).
    /// </summary>
    internal static class MouseOverBuffWindow
    {
        private static readonly List<BuffRow> Rows = new();
        private static string entityPath = string.Empty;
        private static string entityInfo = string.Empty;
        private static bool hasSnapshot;
        private static bool isLive;
        private static bool lockSnapshot;

        /// <summary>
        ///     Draws the window. Call every frame from DrawUI while the feature is enabled.
        /// </summary>
        /// <param name="open">Set to false when the user closes the window.</param>
        internal static void Draw(ref bool open)
        {
            if (Core.States.GameCurrentState != GameStateTypes.InGameState)
            {
                return;
            }

            if (!lockSnapshot)
            {
                Refresh();
            }

            ImGui.SetNextWindowSize(new Vector2(560, 300), ImGuiCond.FirstUseEver);
            if (ImGui.Begin(AhkText.Title("window.mouse_over_buffs", "Mouse Over Entity Buffs", "AhkMouseOverBuffs"), ref open))
            {
                ImGui.Checkbox(AhkText.Label("mouse_over.lock", "Lock current entity", "AhkMouseOverLock"), ref lockSnapshot);
                ImGuiHelper.ToolTip(AhkText.T("mouse_over.lock.tooltip", "Stop updating so the list stays as it is. " +
                    "Not needed to read the window: the last hovered entity is kept automatically."));
                if (!hasSnapshot)
                {
                    ImGui.Text(AhkText.T("mouse_over.hint", "Hover the mouse over a monster in the game."));
                }
                else
                {
                    ImGui.TextColored(
                        isLive ? new Vector4(0, 1, 0, 1) : new Vector4(1, 1, 0, 1),
                        isLive
                            ? AhkText.T("mouse_over.live", "Hovered now")
                            : AhkText.T("mouse_over.last", "Last hovered"));
                    ImGui.TextWrapped(entityInfo);
                    ImGui.TextWrapped(entityPath);
                    DrawTable();
                }
            }

            ImGui.End();
        }

        private static void Refresh()
        {
            var hovered = Core.States.InGameStateObject.MouseOverEntity;
            if (!hovered.IsValid)
            {
                isLive = false;
                return;
            }

            isLive = true;
            hasSnapshot = true;
            entityPath = hovered.Path ?? string.Empty;
            entityInfo = $"Id: {hovered.Id}   Type: {hovered.EntityType}";
            Rows.Clear();
            if (!hovered.TryGetComponent<Buffs>(out var buffs))
            {
                return;
            }

            foreach (var pair in buffs.StatusEffects)
            {
                var id = pair.Key;
                var effect = pair.Value;
                double timeLeft = effect.TimeLeft;
                double totalTime = effect.TotalTime;
                var groups = string.Join(
                    ", ",
                    JsonDataHelper.StatusEffectGroups
                        .Where(g => g.Value.Contains(id, StringComparer.OrdinalIgnoreCase))
                        .Select(g => g.Key));
                Rows.Add(new BuffRow(id, effect.Charges, timeLeft, totalTime, effect.Effectiveness, groups));
            }
        }

        private static void DrawTable()
        {
            ImGui.Text(AhkText.F("mouse_over.count", "{0} status effect(s). Click an id to copy it.", Rows.Count));
            var flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY;
            if (!ImGui.BeginTable("##MouseOverBuffsTable", 5, flags, new Vector2(0, ImGui.GetContentRegionAvail().Y)))
            {
                return;
            }

            ImGui.TableSetupColumn(AhkText.T("mouse_over.col.id", "Status effect id"));
            ImGui.TableSetupColumn(AhkText.T("mouse_over.col.charges", "Charges"));
            ImGui.TableSetupColumn(AhkText.T("mouse_over.col.time", "Time left"));
            ImGui.TableSetupColumn(AhkText.T("mouse_over.col.effectiveness", "Effectiveness"));
            ImGui.TableSetupColumn(AhkText.T("mouse_over.col.groups", "In group(s)"));
            ImGui.TableHeadersRow();
            for (var i = 0; i < Rows.Count; i++)
            {
                var row = Rows[i];
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (ImGui.Selectable($"{row.Id}##buffRow{i}"))
                {
                    ImGui.SetClipboardText(row.Id);
                }

                ImGui.TableNextColumn();
                ImGui.Text($"{row.Charges}");
                ImGui.TableNextColumn();
                ImGui.Text(double.IsInfinity(row.TimeLeft) ? "inf" : $"{row.TimeLeft:0.0} / {row.TotalTime:0.0}");
                ImGui.TableNextColumn();
                ImGui.Text($"{row.Effectiveness}");
                ImGui.TableNextColumn();
                if (row.Groups.Length > 0)
                {
                    ImGui.TextColored(new Vector4(0, 1, 0, 1), row.Groups);
                }
                else
                {
                    ImGui.TextColored(new Vector4(1, 1, 0, 1), AhkText.T("mouse_over.no_group", "not in any group"));
                }
            }

            ImGui.EndTable();
        }

        private sealed record BuffRow(string Id, int Charges, double TimeLeft, double TotalTime, int Effectiveness, string Groups);
    }
}
