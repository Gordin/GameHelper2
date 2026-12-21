// <copyright file="CompareUi.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Numerics;
    using System.Text.RegularExpressions;
    using GameHelper.Localization;
    using ImGuiNET;

    /// <summary>Renders PoB's formatted comparison without taking focus from the game.</summary>
    internal static class CompareUi
    {
        private const float Margin = 8f;
        private const float Padding = 10f;
        private const float LineHeight = 1.15f;
        private const uint Border = 0xFF577FAD;
        private static readonly Regex ColorCode = new(@"\^(?:x[0-9a-fA-F]{6}|[0-9])");
        private static readonly uint[] Palette =
        [
            0xFF000000, 0xFF0000FF, 0xFF00FF00, 0xFF00FFFF, 0xFFFF0000,
            0xFFFFFF00, 0xFFFF00FF, 0xFFFFFFFF, 0xFFAAAAAA, 0xFF777777,
        ];

        private readonly record struct Run(string Text, uint Color, float Width);
        private readonly record struct Row(List<Run> Runs, float Width, bool Header);

        // A comparison stays visible for many frames. Parse and measure it once in font-relative units.
        private static readonly List<Row> Rows = new();
        private static string[]? previous;
        private static float measuredFont;
        private static float widest;

        public static bool DrawSettings(PoBCompareSettings settings, PluginLocalization text, string status)
        {
            ImGui.TextUnformatted(text.T("settings.pob_path", "Path of Building 2 folder"));
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##pobPath", text.T("settings.pob_hint", "Auto-detect the PoB2 checkout"), ref settings.PobPath, 2048);
            ImGui.TextUnformatted(text.T("settings.build_path", "Saved build (.xml)"));
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##buildPath", text.T("settings.build_hint", "Use the most recently saved build"), ref settings.BuildPath, 2048);
            ImGui.TextWrapped(text.T("settings.build_help", "Save your imported character in PoB to set the baseline and Full DPS settings. Leave both paths blank for automatic detection."));
            var changed = ImGui.Checkbox(text.Label("settings.live", "Sync equipment, gems, passives, jewels and level from the imported character", "live"), ref settings.LiveSync);
            if (settings.LiveSync)
            {
                ImGui.TextWrapped(text.T("settings.live_help", "Sync uses the active weapon set and campaign stats. Hover an unsupported unique to try its tooltip. Unreadable slots keep their previous PoB values. Sync never edits the source file."));
                changed |= ImGui.Checkbox(text.Label("settings.export", "Save a separate copy to PoBCompare/config/Live.xml", "export"), ref settings.ExportLiveBuild);
            }
            ImGui.Spacing();
            ImGui.SliderInt(text.Label("settings.delay", "Hover delay (ms)", "hoverDelay"), ref settings.HoverDelayMs, 0, 1000);
            ImGui.SliderInt(text.Label("settings.font_size", "Tooltip text size (px)", "tooltipSize"), ref settings.FontSize, 12, 28);
            var reload = ImGui.Button(text.Label("settings.reload", "Reload build", "reloadBuild"));
            ImGui.PushTextWrapPos();
            ImGui.TextUnformatted(status);
            ImGui.PopTextWrapPos();
            return reload || changed;
        }

        public static void DrawTooltip(PoBCompareSettings settings, string[] lines, Vector2 topLeft, Vector2 bottomRight)
        {
            var screen = ImGui.GetIO().DisplaySize;
            if (screen.X < 100 || screen.Y < 100 || lines.Length == 0) return;
            if (!ReferenceEquals(previous, lines) || measuredFont != ImGui.GetFontSize()) Measure(lines);
            if (Rows.Count == 0 || widest <= 0) return;

            // Prefer a single panel beside the game tooltip. Split between equipment slots if
            // that keeps the text larger on a short display.
            var sideRoom = Math.Max(topLeft.X, screen.X - bottomRight.X) - 2 * Margin;
            var width = sideRoom >= widest * 12 + 2 * Padding ? sideRoom : screen.X - 2 * Margin;
            var height = screen.Y - 2 * Margin;
            var requested = Math.Clamp(settings.FontSize, 12, 28);
            float Fit(int count, float available) => Math.Min(requested,
                Math.Min((available - 2 * Padding) / widest, (height - 2 * Padding) / (count * LineHeight)));

            var split = Rows.Count;
            var fontSize = Fit(split, width);
            for (var i = 1; i < Rows.Count && fontSize < requested; i++)
            {
                if (!Rows[i].Header) continue;
                var candidate = Fit(Math.Max(i, Rows.Count - i), (width - Margin) / 2);
                if (candidate <= fontSize) continue;
                split = i;
                fontSize = candidate;
            }

            var columnWidth = widest * fontSize + 2 * Padding;
            var panelWidth = split == Rows.Count ? columnWidth : columnWidth * 2 + Margin;
            var panelHeight = Math.Max(split, Rows.Count - split) * LineHeight * fontSize + 2 * Padding;
            var x = screen.X - bottomRight.X >= topLeft.X ? bottomRight.X + Margin : topLeft.X - Margin - panelWidth;
            var y = topLeft.Y;
            if (panelWidth > sideRoom && Math.Max(topLeft.Y, screen.Y - bottomRight.Y) >= panelHeight + 2 * Margin)
            {
                y = topLeft.Y >= panelHeight + 2 * Margin ? topLeft.Y - Margin - panelHeight : bottomRight.Y + Margin;
                x = topLeft.X;
            }

            var origin = Vector2.Clamp(new Vector2(x, y), new Vector2(Margin), screen - new Vector2(panelWidth, panelHeight) - new Vector2(Margin));
            DrawColumn(origin, columnWidth, fontSize, 0, split);
            if (split < Rows.Count)
            {
                DrawColumn(origin + new Vector2(columnWidth + Margin, 0), columnWidth, fontSize, split, Rows.Count);
            }
        }

        private static void DrawColumn(Vector2 origin, float width, float size, int first, int end)
        {
            var draw = ImGui.GetForegroundDrawList();
            var font = ImGui.GetFont();
            var step = size * LineHeight;
            var corner = origin + new Vector2(width, (end - first) * step + 2 * Padding);
            draw.AddRectFilled(origin, corner, 0xF709090B, 3f);
            draw.AddRect(origin, corner, Border, 3f);
            for (var i = first; i < end; i++)
            {
                var row = Rows[i];
                var y = origin.Y + Padding + (i - first) * step;
                if (row.Header && i > first)
                {
                    draw.AddLine(new Vector2(origin.X + Padding, y - 2), new Vector2(corner.X - Padding, y - 2), Border);
                }

                var x = origin.X + (width - row.Width * size) / 2;
                foreach (var run in row.Runs)
                {
                    draw.AddText(font, size, new Vector2(x, y), run.Color, run.Text);
                    x += run.Width * size;
                }
            }
        }

        private static void Measure(string[] lines)
        {
            Rows.Clear();
            widest = 0;
            measuredFont = ImGui.GetFontSize();
            foreach (var source in lines)
            {
                var color = Palette[7];
                foreach (var line in source.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var runs = new List<Run>();
                    var width = 0f;
                    var start = 0;
                    void AddRun(int end)
                    {
                        if (end == start) return;
                        var value = line[start..end];
                        var advance = ImGui.CalcTextSize(value).X / measuredFont;
                        runs.Add(new Run(value, color, advance));
                        width += advance;
                    }

                    foreach (Match code in ColorCode.Matches(line))
                    {
                        AddRun(code.Index);
                        start = code.Index + code.Length;
                        if (code.Length == 2)
                        {
                            color = Palette[line[code.Index + 1] - '0'];
                            continue;
                        }

                        // PoB encodes RGB. ImGui expects ABGR.
                        var rgb = uint.Parse(line.AsSpan(code.Index + 2, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        color = 0xFF000000u | ((rgb & 255) << 16) | (rgb & 0xFF00) | (rgb >> 16);
                    }

                    AddRun(line.Length);
                    if (runs.Count == 0) continue;
                    Rows.Add(new Row(runs, width, line.StartsWith("^7", StringComparison.Ordinal)));
                    widest = Math.Max(widest, width);
                }
            }

            previous = lines;
        }
    }
}
