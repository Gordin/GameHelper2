// <copyright file="PowerPanel.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Numerics;
    using GameHelper.Localization;
    using ImGuiNET;

    /// <summary>Ranks unallocated passives beside the open tree and marks them. Display only.</summary>
    internal sealed class PowerPanel
    {
        // PoB stat names. The worker accepts exactly this list.
        internal static readonly (string Stat, string Label)[] Stats =
        [
            ("FullDPS", "Full DPS"),
            ("CombinedDPS", "Combined DPS"),
            ("TotalEHP", "Effective hit pool"),
            ("EnergyShield", "Energy shield"),
            ("Life", "Life"),
            ("Armour", "Armour"),
            ("Evasion", "Evasion"),
            ("Mana", "Mana"),
            ("Spirit", "Spirit"),
            ("EffectiveMovementSpeedMod", "Movement speed"),
        ];

        private const uint Best = 0xFF33FF77;
        private const uint Other = 0xFF33C8FF;
        private const uint Route = 0xFFFFC040;

        // One color per meaning, shared by the rings in the tree and the list in the window.
        private const uint SeedSocket = 0xFFFF55FF;
        private const uint SeedOwned = 0xFF55FF55;
        private const uint SeedNew = 0xFF30D0FF;
        private const uint SeedPath = 0xFFD0D0D0;
        private readonly TreeNodes tree = new();
        // Type numbers of the game's AlternateTreeVersions, with the printed range.
        private static readonly (int Kind, string Name, int Min, int Max)[] Jewels =
        [
            (6, "Heroic Tragedy", 100, 8000),
            (7, "Undying Hate", 79, 30977),
        ];

        private ushort? selected;
        private readonly List<(Vector2 From, Vector2 To)> labels = [];
        private readonly List<(Vector2 At, Vector2 Extent, uint Color, string Text)> texts = [];

        /// <summary>Set while the results use the tree of the saved build instead of the character.</summary>
        public string? TreeProblem { get; set; }
        private bool timeless;
        private int jewel;
        private int seed;
        private int chosenSeed;
        private ushort chosenSocket;
        private int chosenPoints;
        private ushort chosenNode;
        private (SeedRow Row, string Key)? active;
        private bool shown;
        private long focusedAt;
        private readonly HashSet<string> searched = [];
        private bool noBrowser, toBrowser;

        /// <summary>
        ///     Clicking the window moves the focus from the game to the overlay and back. Windows can
        ///     report another or no window for a moment, so a short gap does not close the panel.
        /// </summary>
        public bool Visible(long now)
        {
            if (GameFocus.Game || (this.shown && GameFocus.Overlay)) this.focusedAt = now;
            else if (!this.shown || now - this.focusedAt > 700) return false;
            return true;
        }

        public void Hide()
        {
            if (!this.shown) return;
            this.shown = false;
            this.active = null;
            this.tree.Reset();
        }

        public void Draw(PoBCompareSettings settings, PluginLocalization text, ComparisonSession session, nint ui, ushort? hoveredNode, long now)
        {
            this.shown = true;
            this.tree.Update(ui);
            if (hoveredNode is { } id) this.tree.CheckAlignment(id, ImGui.GetIO().MousePos, now);
            this.tree.Recover(now);
            this.labels.Clear();
            var kind = Jewels[this.jewel];
            // Unfinished typing is out of range. Keep searching all numbers until it fits.
            var number = this.seed >= kind.Min && this.seed <= kind.Max ? this.seed : 0;
            session.WantPower(this.timeless
                ? PowerReport.Timeless(settings.PowerStat, kind.Kind, number, settings.SeedPoints, settings.SeedView == 0)
                : PowerReport.Request(settings.PowerStat, settings.PowerPoints, settings.PowerSmallNodes));
            var report = session.Power;
            var nodes = report?.Nodes ?? [];
            if (this.tree.Aligned) this.DrawMarkers(settings, nodes);
            // Nothing is marked until a row was clicked.
            this.active = this.Chosen(settings, report) is { } picked ? (picked, report!.Key) : null;
            if (this.tree.Aligned && this.active is { } marked) this.DrawSeedMarkers(marked.Row, report!.Base);
            this.DrawTexts();
            this.DrawWindow(settings, text, session, report, nodes);
        }

        private static SeedRow[]? Rows(PoBCompareSettings settings, PowerReport? report) =>
            settings.SeedView == 1 ? report?.Steps : report?.Seeds;

        private SeedRow? Chosen(PoBCompareSettings settings, PowerReport? report) => settings.SeedView == 0
            ? report?.Notables?.FirstOrDefault(n => n.Id == this.chosenNode)?.Row
            : Rows(settings, report)?.FirstOrDefault(r => r.Seeds[0] == this.chosenSeed &&
                r.Socket == this.chosenSocket && r.Points == this.chosenPoints);

        /// <summary>Replaces the normal passive comparison while the selected jewel changes this node.</summary>
        public string Hover(string item) =>
            this.active is var (row, key) && item.StartsWith("passive:", StringComparison.Ordinal) &&
            ushort.TryParse(item.AsSpan(8), out var id) && row.Steps.Any(s => s.Id == id)
                ? $"seeded:{id}:{row.Id}:{key}" : item;

        private void DrawMarkers(PoBCompareSettings settings, PowerNode[] nodes)
        {
            var draw = ImGui.GetBackgroundDrawList();
            var screen = ImGui.GetIO().DisplaySize;
            var chosen = nodes.FirstOrDefault(n => n.Id == this.selected);
            if (chosen != null)
            {
                foreach (var step in chosen.Path)
                    if (step != chosen.Id) this.Ring(draw, screen, step, Route, 2f, null);
            }

            var count = Math.Min(nodes.Length, Math.Clamp(settings.PowerMarkers, 0, 25));
            for (var i = 0; i < count; i++)
            {
                var node = nodes[i];
                this.Ring(draw, screen, node.Id, i < 3 ? Best : Other, node == chosen ? 5f : 3f, $"{i + 1}");
            }

            if (chosen != null && Array.IndexOf(nodes, chosen) >= count)
                this.Ring(draw, screen, chosen.Id, Other, 5f, $"{Array.IndexOf(nodes, chosen) + 1}");
        }

        private void DrawSeedMarkers(SeedRow row, double current)
        {
            var draw = ImGui.GetBackgroundDrawList();
            var screen = ImGui.GetIO().DisplaySize;
            // Reversed, so the socket and the passives you have are drawn on top.
            foreach (var step in row.Steps.Reverse())
            {
                var path = step.Kind == "path";
                var name = step.Kind == "socket" ? $"{Jewels[this.jewel].Name} {row.Seeds[0]}" : step.To ?? step.Name;
                this.Ring(draw, screen, step.Id, SeedColor(step.Kind), path ? 2f : 4f,
                    path ? Math.Abs(step.Gain) > current * 0.0005 ? Format(step.Gain, current) : null : $"{name} {Format(step.Gain, current)}");
            }
        }

        private static uint SeedColor(string kind) => kind switch
        {
            "socket" => SeedSocket,
            "owned" => SeedOwned,
            "new" => SeedNew,
            _ => SeedPath,
        };

        private void Ring(ImDrawListPtr draw, Vector2 screen, ushort id, uint color, float thickness, string? label)
        {
            if (!this.tree.TryGetRect(id, out var position, out var size)) return;
            var center = position + size / 2;
            var radius = Math.Max(8f, Math.Max(size.X, size.Y) / 2 + 3);
            if (radius > screen.Y / 4 || center.X < 0 || center.Y < 0 || center.X > screen.X || center.Y > screen.Y) return;
            draw.AddCircle(center, radius, 0xFF000000, 0, thickness + 2);
            draw.AddCircle(center, radius, color, 0, thickness);
            if (label == null) return;
            var at = center + new Vector2(radius * 0.7f, -radius * 0.7f - ImGui.GetTextLineHeight());
            var extent = ImGui.CalcTextSize(label);
            // Neighbouring labels move down instead of covering each other.
            for (var i = 0; i < 12 && this.labels.Any(l => at.X < l.To.X + 6 && at.X + extent.X + 6 > l.From.X &&
                at.Y < l.To.Y + 2 && at.Y + extent.Y + 2 > l.From.Y); i++) at.Y += extent.Y + 3;
            this.labels.Add((at, at + extent));
            this.texts.Add((at, extent, color, label));
        }

        /// <summary>Labels are drawn after all rings, so no ring can cover them.</summary>
        private void DrawTexts()
        {
            var draw = ImGui.GetBackgroundDrawList();
            foreach (var (at, extent, color, label) in this.texts)
            {
                draw.AddRectFilled(at - new Vector2(3, 1), at + extent + new Vector2(3, 1), 0xE0000000, 3f);
                draw.AddText(at, color, label);
            }

            this.texts.Clear();
        }

        private void DrawWindow(PoBCompareSettings settings, PluginLocalization text, ComparisonSession session, PowerReport? report, PowerNode[] nodes)
        {
            var line = ImGui.GetTextLineHeightWithSpacing();
            var screen = ImGui.GetIO().DisplaySize;
            ImGui.SetNextWindowPos(new Vector2(line, screen.Y * 0.2f), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSize(new Vector2(24 * line, 22 * line), ImGuiCond.FirstUseEver);
            if (ImGui.Begin(text.Title("power.title", "Power finder", "PoBComparePower"), ref settings.ShowPower,
                ImGuiWindowFlags.NoFocusOnAppearing))
            {
                if (this.TreeProblem is { } problem)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, 0xFF5050FF);
                    ImGui.TextWrapped(text.F("power.tree.missing",
                        "Your passive tree was not taken from the game. All results use the saved build. ({0})", problem));
                    ImGui.PopStyleColor();
                }

                if (ImGui.BeginTabBar("##powerTabs"))
                {
                    if (ImGui.BeginTabItem(text.Label("power.tab.nodes", "Passives", "powerNodes")))
                    {
                        this.timeless = false;
                        ImGui.EndTabItem();
                    }

                    if (ImGui.BeginTabItem(text.Label("power.tab.timeless", "Timeless Jewels", "powerTimeless")))
                    {
                        this.timeless = true;
                        ImGui.EndTabItem();
                    }

                    ImGui.EndTabBar();
                }

                DrawStat(settings, text);
                if (this.timeless) this.DrawSeedOptions(settings, text);
                else DrawOptions(settings, text);
                if (session.PowerError is { Length: > 0 } error) ImGui.TextWrapped(error);
                else if (report == null) ImGui.TextWrapped(text.T("power.waiting", "Waiting for Path of Building..."));
                if (session.PowerProgress is var (done, total) && total > 0)
                    ImGui.ProgressBar((float)done / total, new Vector2(-1, 0), text.F("power.progress", "Calculating {0} of {1}", done, total));
                if (!this.tree.Aligned)
                    ImGui.TextWrapped(text.T("power.misaligned", "Markers are hidden because they do not match the tree position. The list is still valid."));
                if (report?.Nodes is { Length: 0 })
                    ImGui.TextWrapped(text.T("power.none", "No node in range improves this stat."));
                if (nodes.Length > 0) this.DrawTable(text, report!, nodes);
                if (this.timeless && (settings.SeedView == 0 ? report?.Notables?.Length : report?.Seeds?.Length) == 0)
                    ImGui.TextWrapped(text.T("power.seed.none", "No jewel socket has a notable in range. Allow more points."));
                if (settings.SeedView == 0 && report?.Notables is { Length: > 0 } notables) this.DrawNotables(settings, text, report, notables);
                if (settings.SeedView != 0 && Rows(settings, report) is { Length: > 0 } seeds) this.DrawSeeds(settings, text, report!, seeds);
                ReturnFocus();
            }

            ImGui.End();
        }

        private static void DrawStat(PoBCompareSettings settings, PluginLocalization text)
        {
            var current = Array.FindIndex(Stats, s => s.Stat == settings.PowerStat);
            if (current < 0) settings.PowerStat = Stats[current = 0].Stat;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##powerStat", Label(text, current)))
            {
                for (var i = 0; i < Stats.Length; i++)
                    if (ImGui.Selectable(Label(text, i), i == current)) settings.PowerStat = Stats[i].Stat;
                ImGui.EndCombo();
            }
        }

        private void DrawSeedOptions(PoBCompareSettings settings, PluginLocalization text)
        {
            var kind = Jewels[this.jewel];
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##powerJewel", kind.Name))
            {
                for (var i = 0; i < Jewels.Length; i++)
                    if (ImGui.Selectable(Jewels[i].Name, i == this.jewel)) (this.jewel, this.seed) = (i, 0);
                ImGui.EndCombo();
            }

            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 7);
            ImGui.InputInt(text.Label("power.seed.number", "Number on the jewel (0 = search all)", "powerSeed"), ref this.seed, 0);
            if (this.seed != 0 && (this.seed < kind.Min || this.seed > kind.Max))
                ImGui.TextWrapped(text.F("power.seed.range", "This jewel uses numbers from {0} to {1}.", kind.Min, kind.Max));
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 7);
            ImGui.SliderInt(text.Label("power.seed.points", "Points for new passives", "powerSeedPoints"), ref settings.SeedPoints, 0, 20);
            string[] views =
            [
                text.T("power.seed.view.nodes", "Every passive on its own"),
                text.T("power.seed.view.steps", "Best plan for each number of points"),
                text.T("power.seed.view.best", "The 25 best plans"),
            ];
            settings.SeedView = Math.Clamp(settings.SeedView, 0, views.Length - 1);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##powerSeedView", views[settings.SeedView]))
            {
                for (var i = 0; i < views.Length; i++)
                    if (ImGui.Selectable(views[i], i == settings.SeedView)) settings.SeedView = i;
                ImGui.EndCombo();
            }

            ImGui.TextWrapped(text.T("power.seed.note", "Compared with the jewel you have now. Timeless Jewel calculations by FrZRyZe, github.com/FrZRyZe/poe2-timeless-jewels"));
            ImGui.Separator();
        }

        private void DrawNotables(PoBCompareSettings settings, PluginLocalization text, PowerReport report, SeedNotable[] nodes)
        {
            ImGui.Checkbox(text.Label("power.seed.sort", "Sort by change per point", "powerSeedSort"), ref settings.SeedPerPoint);
            // Passives you have cost nothing, so they come first when sorted per point.
            var sorted = settings.SeedPerPoint
                ? nodes.OrderByDescending(n => n.PerPoint is null && n.Change > 0).ThenByDescending(n => n.PerPoint ?? n.Change).ToArray() : nodes;
            ImGui.TextWrapped(text.T("power.seed.click", "Click a row to show it in the tree. Click it again to hide it."));
            var lines = Math.Min(nodes.Length, 14) + 1.5f;
            if (ImGui.BeginTable("##seedNodes", 7, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.ScrollX |
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingFixedFit, new Vector2(0, lines * ImGui.GetTextLineHeightWithSpacing())))
            {
                ImGui.TableSetupScrollFreeze(1, 1);
                ImGui.TableSetupColumn(text.T("power.node", "Passive"));
                ImGui.TableSetupColumn(text.T("power.seed.before", "Without jewel"));
                ImGui.TableSetupColumn(text.T("power.seed.after", "Best number"));
                ImGui.TableSetupColumn(text.T("power.seed.change", "Change"));
                ImGui.TableSetupColumn(text.T("power.cost", "Points"));
                ImGui.TableSetupColumn(text.T("power.per_point", "Per point"));
                ImGui.TableSetupColumn(text.T("power.seed.result", "Becomes (number)"));
                ImGui.TableHeadersRow();
                foreach (var node in sorted) this.DrawNotable(text, report, node);
                ImGui.EndTable();
            }

            ImGui.TextWrapped(text.T("power.seed.one", "One jewel has one number for all passives in range. The changes of several rows cannot be added up."));
            if (this.active is var (row, _)) this.DrawSeedDetails(settings, text, report, row);
        }

        private void DrawNotable(PluginLocalization text, PowerReport report, SeedNotable node)
        {
            var shown = node.Id == this.chosenNode;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.PushStyleColor(ImGuiCol.Text, node.Taken ? SeedOwned : SeedNew);
            if (ImGui.Selectable($"{node.Name}###notable{node.Id}", shown, ImGuiSelectableFlags.SpanAllColumns))
                this.chosenNode = shown ? (ushort)0 : node.Id;
            ImGui.PopStyleColor();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Short(node.Before));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Short(node.After));
            ImGui.TableNextColumn();
            Colored(node.Change > 0 ? SeedOwned : 0xFF7070FF, $"{(node.Change > 0 ? "+" : string.Empty)}{Short(node.Change)} ({Format(node.Change, report.Base)})");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(node.Points > 0 ? $"{node.Points}" : text.T("power.seed.taken", "have it"));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(node.PerPoint is { } per ? $"{(per > 0 ? "+" : string.Empty)}{Short(per)}" : "-");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{node.To} ({node.Row.Seeds[0]})");
        }

        private static string Short(double value) => Math.Abs(value) switch
        {
            >= 999_500 => (value / 1_000_000).ToString("0.00", CultureInfo.CurrentCulture) + "M",
            >= 10_000 => (value / 1000).ToString("0", CultureInfo.CurrentCulture) + "k",
            _ => value.ToString("#,0", CultureInfo.CurrentCulture),
        };

        private void DrawSeeds(PoBCompareSettings settings, PluginLocalization text, PowerReport report, SeedRow[] rows)
        {
            if (rows.Any(r => r.Keystones > 0))
                ImGui.TextWrapped(text.T("power.seed.keystone", "A keystone in range is replaced too. It is counted as lost, because the new one depends on the name on the jewel."));
            if (report.Reference is { Points: > 0 } plain)
            {
                ImGui.TextWrapped(text.F("power.seed.reference", "Without this jewel, {0} points give {1}: {2}",
                    plain.Points, Format(plain.Gain, report.Base), string.Join(", ", plain.Names)));
            }

            ImGui.Spacing();
            ImGui.TextWrapped(text.T("power.seed.click", "Click a row to show it in the tree. Click it again to hide it."));
            var lines = Math.Min(rows.Length, 9) + 1.5f;
            if (ImGui.BeginTable("##seedTable", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV |
                ImGuiTableFlags.SizingFixedFit, new Vector2(0, lines * ImGui.GetTextLineHeightWithSpacing())))
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn(text.T("power.cost", "Points"));
                ImGui.TableSetupColumn(text.T("power.seed.with", "With jewel"));
                ImGui.TableSetupColumn(text.T("power.seed.without", "Without"));
                ImGui.TableSetupColumn(text.T("power.seed.numbers", "Numbers"), ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableHeadersRow();
                for (var i = 0; i < rows.Length; i++) this.DrawSeed(report, rows[i], i);
                ImGui.EndTable();
            }

            if (this.active is var (row, _)) this.DrawSeedDetails(settings, text, report, row);
        }

        private void DrawSeed(PowerReport report, SeedRow row, int index)
        {
            var shown = row == this.active?.Row;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (ImGui.Selectable($"{row.Points}###seed{index}", shown, ImGuiSelectableFlags.SpanAllColumns))
                (this.chosenSeed, this.chosenSocket, this.chosenPoints) = shown ? (0, (ushort)0, 0) : (row.Seeds[0], row.Socket, row.Points);
            var steps = report.Reference?.Steps ?? [];
            double? plain = row.Points < steps.Length ? steps[row.Points] : null;
            ImGui.TableNextColumn();
            // Green only when the jewel beats spending the same points without it.
            Colored(row.Gain > (plain ?? 0) ? SeedOwned : 0xFF7070FF, Format(row.Gain, report.Base));
            ImGui.TableNextColumn();
            if (plain is { } gain) ImGui.TextUnformatted(Format(gain, report.Base));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(string.Join(", ", row.Seeds.Take(3)) + (row.Count > 3 ? $" (+{row.Count - 3})" : string.Empty));
        }

        /// <summary>The selected row in words, in the same colors as the rings in the tree.</summary>
        private void DrawSeedDetails(PoBCompareSettings settings, PluginLocalization text, PowerReport report, SeedRow row)
        {
            ImGui.SeparatorText(text.F("power.seed.shown", "What each passive changes (number {0})", row.Seeds[0]));
            if (!row.NewSocket)
                ImGui.TextWrapped(text.F("power.seed.current", "In this socket now: {0}", row.Current?.ToString() ?? text.T("power.seed.empty", "nothing")));
            if (ImGui.BeginTable("##seedSteps", 2, ImGuiTableFlags.SizingFixedFit))
            {
                ImGui.TableSetupColumn("gain");
                ImGui.TableSetupColumn("step", ImGuiTableColumnFlags.WidthStretch);
                Line(0xFFFFFFFF, Number(report.Base), text.T("power.seed.now", "Now"));
                foreach (var step in row.Steps.Where(s => s.Kind != "path"))
                {
                    Line(SeedColor(step.Kind), Format(step.Gain, report.Base), step switch
                    {
                        { Kind: "socket" } when row.NewSocket => text.T("power.seed.socket.new", "New jewel socket and its path"),
                        { Kind: "socket" } when row.Current is { } old => text.F("power.seed.socket.swap", "Without {0}", old),
                        { Kind: "socket" } => text.T("power.seed.socket.owned", "Empty socket"),
                        { Kind: "owned" } => text.F("power.seed.owned", "{0} becomes {1}", step.Name, step.To ?? string.Empty),
                        { To: { } to } => text.F("power.seed.take.changed", "New: {0} becomes {1}", step.Name, to),
                        _ => text.F("power.seed.take", "New: {0}", step.Name),
                    });
                }

                var path = row.Steps.Where(s => s.Kind == "path").ToArray();
                if (path.Length > 0)
                    Line(SeedPath, Format(path.Sum(s => s.Gain), report.Base), text.F("power.seed.path", "Way there ({0} points)", path.Length));
                Line(0xFFFFFFFF, "= " + Format(row.Gain, report.Base), text.F("power.seed.total", "Together: {0}", Number(report.Base + row.Gain)));
                ImGui.EndTable();
            }

            ImGui.Spacing();
            ImGui.TextWrapped(text.F("power.seed.same", "Exactly this result: {0}", List(row.SameSeeds, row.Same)));
            if (row.Current is { Seed: > 0 } mine && mine.Name == Jewels[this.jewel].Name && row.SameSeeds.Contains(mine.Seed))
                ImGui.TextWrapped(text.T("power.seed.mine", "Your jewel already gives this result."));
            if (row.OtherSeeds.Length > 0) ImGui.TextWrapped(this.OnlyOne(settings, text, report, row));
            ImGui.TextWrapped(text.T("power.seed.hover", "Hover a marked passive in the tree to compare before and after."));
            this.DrawTrade(settings, text, row);
        }

        private static string List(int[] seeds, int count) =>
            string.Join(", ", seeds) + (count > seeds.Length ? $" (+{count - seeds.Length})" : string.Empty);

        private string OnlyOne(PoBCompareSettings settings, PluginLocalization text, PowerReport report, SeedRow row) =>
            text.F("power.seed.other", "Only {0} turns out the same, the other passives differ: {1}",
                report.Notables?.FirstOrDefault(n => settings.SeedView == 0 && n.Id == this.chosenNode)?.Name ?? string.Empty,
                List(row.OtherSeeds, row.Count - row.Same));

        /// <summary>One button per search, because the trade site only accepts a few numbers at once.</summary>
        private void DrawTrade(PoBCompareSettings settings, PluginLocalization text, SeedRow row)
        {
            var kind = Jewels[this.jewel].Kind;
            if (!TradeLink.Knows(kind) || row.Seeds.Length == 0) return;
            ImGui.Spacing();
            ImGui.SeparatorText(text.T("power.trade", "Find this jewel on the trade site"));
            // A button never mixes numbers with exactly this result and numbers that differ elsewhere.
            var exact = TradeLink.Searches(kind, row.SameSeeds, settings.TradeNumbers);
            var searches = exact.Concat(TradeLink.Searches(kind, row.OtherSeeds, settings.TradeNumbers)).ToArray();
            ImGui.TextWrapped(text.F("power.trade.note", "Opens your browser. Each button searches {0} of the numbers above.", TradeLink.PerSearch(kind, settings.TradeNumbers)));
            var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
            for (var i = 0; i < searches.Length; i++)
            {
                var label = string.Join(", ", searches[i].Take(3)) + (searches[i].Length > 3 ? " ..." : string.Empty);
                var width = ImGui.CalcTextSize(label).X + (ImGui.GetStyle().FramePadding.X * 2);
                if (i == exact.Length) ImGui.TextWrapped(text.T("power.trade.other", "Only this one passive the same:"));
                else if (i > 0 && ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width < right) ImGui.SameLine();
                // Searches already opened are dimmed, so none is opened twice by accident.
                var key = $"{kind}:{string.Join(',', searches[i])}";
                var seen = this.searched.Contains(key);
                if (seen) ImGui.PushStyleVar(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * 0.5f);
                if (ImGui.Button($"{label}###trade{i}"))
                {
                    this.toBrowser = TradeLink.Open(TradeLink.Build(settings.TradeLeague, kind, searches[i]));
                    this.noBrowser = !this.toBrowser;
                    if (this.toBrowser) this.searched.Add(key);
                }

                if (seen) ImGui.PopStyleVar();
            }

            if (this.noBrowser) ImGui.TextWrapped(text.T("power.trade.failed", "The browser could not be opened."));
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 7);
            ImGui.SliderInt(text.Label("power.trade.numbers", "Numbers per search (more than 3 needs a login there)", "powerTradeNumbers"), ref settings.TradeNumbers, 1, 40);
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 14);
            ImGui.InputText(text.Label("power.trade.league", "League", "powerTradeLeague"), ref settings.TradeLeague, 80);
        }

        private static void Line(uint color, string value, string label)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            Colored(color, value);
            ImGui.TableNextColumn();
            Colored(color, label);
        }

        private static string Number(double value) => value.ToString("#,0", CultureInfo.CurrentCulture);

        private static void Colored(uint color, string value)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, color);
            ImGui.TextUnformatted(value);
            ImGui.PopStyleColor();
        }

        private static void DrawOptions(PoBCompareSettings settings, PluginLocalization text)
        {
            var width = ImGui.GetFontSize() * 7;
            ImGui.SetNextItemWidth(width);
            ImGui.SliderInt(text.Label("power.points", "Maximum points", "powerPoints"), ref settings.PowerPoints, 1, 20);
            ImGui.SetNextItemWidth(width);
            ImGui.SliderInt(text.Label("power.markers", "Markers in the tree", "powerMarkers"), ref settings.PowerMarkers, 0, 25);
            ImGui.Checkbox(text.Label("power.small", "Include small passives", "powerSmall"), ref settings.PowerSmallNodes);
            ImGui.Separator();
        }

        private static string Label(PluginLocalization text, int index) =>
            text.T("power.stat." + Stats[index].Stat.ToLowerInvariant(), Stats[index].Label);

        private void DrawTable(PluginLocalization text, PowerReport report, PowerNode[] nodes)
        {
            if (!ImGui.BeginTable("##powerTable", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit)) return;
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("#");
            ImGui.TableSetupColumn(text.T("power.node", "Passive"), ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn(text.T("power.cost", "Points"));
            ImGui.TableSetupColumn(text.T("power.gain", "Gain"));
            ImGui.TableSetupColumn(text.T("power.per_point", "Per point"));
            ImGui.TableHeadersRow();
            for (var i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (ImGui.Selectable($"{i + 1}###power{node.Id}", node.Id == this.selected, ImGuiSelectableFlags.SpanAllColumns))
                    this.selected = node.Id == this.selected ? null : node.Id;
                if (ImGui.IsItemHovered())
                {
                    ImGui.BeginTooltip();
                    ImGui.TextUnformatted(text.T("power.select", "Click to show the path in the tree"));
                    ImGui.EndTooltip();
                }

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(node.Name);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{node.Points}");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(Format(node.Gain, report.Base));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(Format(node.PerPoint, report.Base));
            }

            ImGui.EndTable();
        }

        internal static string Format(double gain, double current) =>
            PowerNode.Percent(gain, current) is { } percent
                ? (percent < 0 ? string.Empty : "+") + percent.ToString("0.0", CultureInfo.CurrentCulture) + "%"
                : (gain < 0 ? string.Empty : "+") + gain.ToString("#,0.##", CultureInfo.CurrentCulture);

        /// <summary>After a finished click the game gets the focus back, so hovering the tree works at once.</summary>
        private void ReturnFocus()
        {
            if (this.toBrowser)
            {
                // The browser is about to come to the front. Do not put the game before it.
                this.toBrowser = GameFocus.Overlay;
                return;
            }

            if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) && !ImGui.IsAnyMouseDown() && !ImGui.IsAnyItemActive() &&
                !ImGui.GetIO().WantTextInput && !ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopup) && GameFocus.Overlay)
                GameFocus.Return();
        }
    }
}
