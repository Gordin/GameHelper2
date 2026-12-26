// <copyright file="LootValueCore.Runeshape.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace LootValue
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Numerics;
    using System.Text.RegularExpressions;
    using GameHelper;
    using GameHelper.Plugin;
    using GameHelper.RemoteObjects.UiElement;
    using GameOffsets.Objects.UiElement;
    using ImGuiNET;

    /// <summary>
    ///     Prices the rewards in the Expedition "Runeshape Combinations" panel.
    /// </summary>
    public sealed partial class LootValueCore
    {
        // PoE2 1.0.0c: the reward rows are children of GameUi[41][3][2][1][0]. Each row holds the reward
        // label ("1x Warding Rune of Hollowing") and one square icon per rune in the combination.
        // Child indexes shift (seen [41] -> [42] within one session), so the path is only the first guess.
        // When it doesn't validate, nearby top-level indexes are tried, then (rarely) the visible UI tree is
        // searched for the row shape. Everything here is optional: a failure only hides these labels.
        private static readonly int[] RuneshapeRowsPath = { 41, 3, 2, 1, 0 };
        private const int RuneshapeTopIndexProbe = 6;
        private static readonly Regex RuneshapeRewardRegex = new(@"^(\d+)\s*x\s+(.+)$", RegexOptions.Compiled);
        private static readonly TimeSpan RuneshapeSearchInterval = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan RuneshapeErrorPause = TimeSpan.FromSeconds(60);

        private readonly List<RuneshapeLabel> cachedRuneshapeLabels = new();
        private IntPtr runeshapeRowsAddress = IntPtr.Zero;
        private DateTime nextRuneshapeScanUtc = DateTime.MinValue;
        private DateTime nextRuneshapeSearchUtc = DateTime.MinValue;
        private DateTime runeshapePausedUntilUtc = DateTime.MinValue;

        /// <summary>
        ///     Entry point from <see cref="DrawUI" />. Any exception pauses only this overlay for a minute
        ///     (logged once per pause) and never reaches the rest of LootValue.
        /// </summary>
        private void DrawRuneshapeValuesGuarded()
        {
            var now = DateTime.UtcNow;
            if (now < this.runeshapePausedUntilUtc) return;
            try
            {
                this.DrawRuneshapeValues();
            }
            catch (Exception ex)
            {
                this.ResetRuneshapeState();
                this.runeshapePausedUntilUtc = now + RuneshapeErrorPause;
                Console.WriteLine($"[LootValue] Runeshape overlay paused for {RuneshapeErrorPause.TotalSeconds:0} s after an error: {ex}");
            }
        }

        private void ResetRuneshapeState()
        {
            this.cachedRuneshapeLabels.Clear();
            this.runeshapeRowsAddress = IntPtr.Zero;
            this.nextRuneshapeScanUtc = DateTime.MinValue;
            this.nextRuneshapeSearchUtc = DateTime.MinValue;
        }

        private void DrawRuneshapeValues()
        {
            if (!this.EnsureReflection()) return;

            var now = DateTime.UtcNow;
            if (now >= this.nextRuneshapeScanUtc)
            {
                this.nextRuneshapeScanUtc = now.AddMilliseconds(Math.Clamp(this.Settings.SlotRescanIntervalMs, 100, 2000));
                this.ScanRuneshapeCombinations(now);
            }

            if (this.cachedRuneshapeLabels.Count == 0) return;
            var drawList = ImGui.GetBackgroundDrawList();
            var font = ImGui.GetFont();
            var baseSize = ImGui.GetFontSize();
            var bestColor = ImGui.ColorConvertFloat4ToU32(this.Settings.HighlightColor);
            foreach (var label in this.cachedRuneshapeLabels)
            {
                var best = label.Best && this.Settings.HighlightBestRuneshapeReward;
                var highlight = label.Highlight || best;
                var color = best ? bestColor : label.Color;
                if (best)
                {
                    drawList.AddRect(label.RowPos - new Vector2(2f, 2f), label.RowPos + label.RowSize + new Vector2(2f, 2f), bestColor, 4f, ImDrawFlags.None, 2.5f);
                }

                var fontSize = highlight ? this.Settings.HighlightFontSize : this.Settings.FontSize;
                var position = new Vector2(label.RowPos.X + label.RowSize.X + 8f, label.RowPos.Y + (label.RowSize.Y * 0.5f) - (fontSize * 0.5f));
                this.DrawValueLabel(drawList, font, baseSize, position, label.Text, color, highlight);
            }
        }

        private void ScanRuneshapeCombinations(DateTime now)
        {
            this.cachedRuneshapeLabels.Clear();
            var gameUi = Core.States.InGameStateObject.GameUi.Address;
            if (gameUi == IntPtr.Zero) return;

            var rowsAddress = this.runeshapeRowsAddress;
            if (!this.TryReadRuneshapeRows(rowsAddress, out var rows))
            {
                rowsAddress = this.ProbeRuneshapeRows(gameUi, out rows);
                if (rowsAddress == IntPtr.Zero)
                {
                    this.runeshapeRowsAddress = IntPtr.Zero;
                    if (now < this.nextRuneshapeSearchUtc) return;
                    this.nextRuneshapeSearchUtc = now + RuneshapeSearchInterval;
                    rowsAddress = this.FindRuneshapeRows(gameUi);
                    if (!this.TryReadRuneshapeRows(rowsAddress, out rows)) return;
                }
            }

            this.runeshapeRowsAddress = rowsAddress;

            // The rows scroll inside their parent: only label rows that are inside its rectangle.
            var viewportPos = Vector2.Zero;
            var viewportSize = Vector2.Zero;
            var viewportOk = this.TryGetParent(rowsAddress, out var viewportAddress) &&
                             PluginUiElementReflection.TryGetAbsoluteRect(viewportAddress, out viewportPos, out viewportSize);
            foreach (var row in rows)
            {
                if (!PluginUiElementReflection.TryGetAbsoluteRect(row.Row, out var rowPos, out var rowSize)) continue;
                var centerY = rowPos.Y + (rowSize.Y * 0.5f);
                if (viewportOk && (centerY < viewportPos.Y || centerY > viewportPos.Y + viewportSize.Y)) continue;
                if (!this.TryPriceNamedStack(row.Name, row.Count, out var text, out var color, out var highlight, applyMinValue: false)) continue;
                var price = PoeNinjaPriceFetcher.GetPrice(row.Name);
                var (exValue, _) = PoeNinjaPriceFetcher.GetDisplayPrice(new PoeNinjaPrice { PriceChaos = (price?.PriceChaos ?? 0) * row.Count }, 1);
                this.cachedRuneshapeLabels.Add(new RuneshapeLabel(rowPos, rowSize, text, color, highlight, exValue));
            }

            // Mark the most valuable visible reward (ties all get marked).
            if (this.cachedRuneshapeLabels.Count > 0)
            {
                var max = this.cachedRuneshapeLabels.Max(l => l.ExValue);
                for (var i = 0; i < this.cachedRuneshapeLabels.Count; i++)
                {
                    var label = this.cachedRuneshapeLabels[i];
                    if (max > 0 && label.ExValue >= max - 1e-6) this.cachedRuneshapeLabels[i] = label with { Best = true };
                }
            }
        }

        /// <summary>
        ///     Tries the known path, then the same path under nearby top-level indexes (cheap: a few reads each).
        /// </summary>
        private IntPtr ProbeRuneshapeRows(IntPtr gameUi, out List<RuneshapeRow> rows)
        {
            rows = new List<RuneshapeRow>();
            var top = RuneshapeRowsPath[0];
            var tail = RuneshapeRowsPath.Skip(1).ToArray();
            for (var delta = 0; delta <= RuneshapeTopIndexProbe; delta++)
            {
                foreach (var index in delta == 0 ? new[] { top } : new[] { top + delta, top - delta })
                {
                    if (index < 0) continue;
                    var candidate = this.ResolveUiPath(gameUi, new[] { index }.Concat(tail).ToArray());
                    if (this.TryReadRuneshapeRows(candidate, out rows)) return candidate;
                }
            }

            return IntPtr.Zero;
        }

        /// <summary>
        ///     Reads the reward rows under <paramref name="rowsAddress" />. A row is a visible element whose
        ///     first child is a "Nx Name" label and whose other children (at least two) are same-sized,
        ///     square, childless rune icons. That shape keeps ground-loot labels ("3x Exalted Orb") out.
        /// </summary>
        private bool TryReadRuneshapeRows(IntPtr rowsAddress, out List<RuneshapeRow> rows)
        {
            rows = new List<RuneshapeRow>();
            if (rowsAddress == IntPtr.Zero || !this.TryGetVisibleChildren(rowsAddress, out var candidates)) return false;
            foreach (var candidate in candidates)
            {
                if (this.TryReadRuneshapeRow(candidate, out var row)) rows.Add(row);
            }

            return rows.Count > 0;
        }

        private bool TryReadRuneshapeRow(IntPtr rowAddress, out RuneshapeRow row)
        {
            row = default;
            if (!this.TryGetVisibleChildren(rowAddress, out var children) || children.Length < 3 || children.Length > 12) return false;

            var match = RuneshapeRewardRegex.Match(UiElementBase.ReadLabelText(children[0]).Split('\n')[0].Trim());
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out var count) || count <= 0) return false;

            Vector2? iconSize = null;
            for (var i = 1; i < children.Length; i++)
            {
                if (!this.TryGetChildren(children[i], requireVisible: true, out var iconChildren) || iconChildren.Length != 0 ||
                    !PluginUiElementReflection.TryGetAbsoluteRect(children[i], out _, out var size) ||
                    MathF.Abs(size.X - size.Y) > 2f) return false;
                iconSize ??= size;
                if (Vector2.Distance(iconSize.Value, size) > 2f) return false;
            }

            row = new RuneshapeRow(rowAddress, count, match.Groups[2].Value.Trim());
            return true;
        }

        /// <summary>Searches the visible UI tree for a reward row; returns the element holding the rows.</summary>
        private IntPtr FindRuneshapeRows(IntPtr gameUi)
        {
            var queue = new Queue<IntPtr>();
            var visited = new HashSet<IntPtr>();
            queue.Enqueue(gameUi);
            while (queue.Count > 0 && visited.Count < 20000)
            {
                var element = queue.Dequeue();
                if (element == IntPtr.Zero || !visited.Add(element)) continue;
                if (this.readUiOffsetMethod?.Invoke(this.handleObj, new object[] { element }) is not UiElementBaseOffset offset) continue;
                if (element != gameUi && !UiElementBaseFuncs.IsVisibleChecker(offset.Flags)) continue;

                if (element != gameUi && RuneshapeRewardRegex.IsMatch(UiElementBase.ReadLabelText(element).Split('\n')[0].Trim()) &&
                    offset.ParentPtr != IntPtr.Zero && this.TryReadRuneshapeRow(offset.ParentPtr, out _) &&
                    this.TryGetParent(offset.ParentPtr, out var rowsAddress))
                {
                    return rowsAddress;
                }

                if (this.readStdVectorMethod?.Invoke(this.handleObj, new object[] { offset.ChildrensPtr }) is IntPtr[] kids)
                {
                    foreach (var kid in kids) queue.Enqueue(kid);
                }
            }

            return IntPtr.Zero;
        }

        private bool TryGetParent(IntPtr address, out IntPtr parent)
        {
            parent = IntPtr.Zero;
            if (address == IntPtr.Zero ||
                this.readUiOffsetMethod?.Invoke(this.handleObj, new object[] { address }) is not UiElementBaseOffset offset) return false;
            parent = offset.ParentPtr;
            return parent != IntPtr.Zero;
        }

        private readonly record struct RuneshapeRow(IntPtr Row, int Count, string Name);

        private readonly record struct RuneshapeLabel(Vector2 RowPos, Vector2 RowSize, string Text, uint Color, bool Highlight, double ExValue)
        {
            public bool Best { get; init; }
        }
    }
}
