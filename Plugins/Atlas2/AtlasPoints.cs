// <copyright file="AtlasPoints.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Atlas2
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Numerics;
    using System.Text.RegularExpressions;
    using GameHelper.RemoteObjects.States.InGameStateObjects;
    using GameHelper.Utils;
    using ImGuiNET;
    using Grid = GameOffsets.Natives.StdTuple2D<int>;

    /// <summary>
    ///     Finds Atlas maps that grant points when completed (Atlas passive points, or any other
    ///     content point the game describes with the word "Point"), highlights them on the Atlas,
    ///     optionally draws a route to the nearest one, and lists them in a window.
    ///
    ///     The game only exposes a node's content while the node is loaded on screen, so every map
    ///     that was seen granting points is remembered for the session (see <see cref="pointMemory"/>).
    /// </summary>
    public sealed partial class Atlas2
    {
        private static readonly string[] PointKinds = { "Atlas", "Breach", "Delirium", "Ritual", "Expedition", "Abyss", "Other" };
        private static readonly Dictionary<string, Vector4> DefaultPointColors = Atlas2Settings.CreateDefaultPointColors();
        private static readonly Regex LeadingNumber = new(@"^\s*\+?(\d+)", RegexOptions.Compiled);
        private static readonly Regex PointWord = new(@"\bPoints?\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly List<PointReward> NoRewards = new();

        private readonly Dictionary<Grid, PointMemoryEntry> pointMemory = new();
        private readonly List<PointEntry> pointEntries = new();
        private readonly Dictionary<(bool IsBadge, uint Id), UnmappedEntry> unmappedContent = new();

        private sealed record PointReward(string Kind, string Text, int Amount, string Detail, Vector4? CustomColor);

        private sealed class PointMemoryEntry
        {
            public string MapId;
            public List<PointReward> Rewards;
        }

        private sealed class PointEntry
        {
            public NodeData Node;
            public int Hops = int.MaxValue;
            public bool Completed => Node.State == AtlasNodeState.CompletedBase;
        }

        private sealed class UnmappedEntry
        {
            public int Count;
            public string Sample;
        }

        // ── Detection ───────────────────────────────────────────────────────

        /// <summary>
        ///     Recomputes which cached nodes grant points. Called right after the node cache refresh.
        /// </summary>
        private void RebuildPointCache()
        {
            pointEntries.Clear();
            unmappedContent.Clear();
            var rules = ParsePointRules();
            foreach (var nd in nodeCache)
            {
                var rewards = ReadPointRewards(nd, rules);
                if (rewards.Count > 0)
                {
                    pointMemory[nd.GridPosition] = new PointMemoryEntry { MapId = nd.InternalId, Rewards = rewards };
                }
                else if (pointMemory.TryGetValue(nd.GridPosition, out var remembered))
                {
                    // Content is only readable while the node is rendered, so fall back to what was
                    // seen before, as long as it is still the same map at that position.
                    if (string.Equals(remembered.MapId, nd.InternalId, StringComparison.OrdinalIgnoreCase))
                        rewards = remembered.Rewards;
                    else
                        pointMemory.Remove(nd.GridPosition);
                }

                nd.Points = rewards;
                nd.PointTag = rewards.Count > 0 ? BuildPointTag(rewards) : string.Empty;
                if (rewards.Count == 0)
                    continue;

                var path = cachedBfsTree != null && cachedAccessible != null
                    ? PathFromAccessible(nd.GridPosition, cachedBfsTree, cachedAccessible)
                    : null;
                pointEntries.Add(new PointEntry { Node = nd, Hops = path == null ? int.MaxValue : path.Count - 1 });
            }

            pointEntries.Sort(ComparePointEntries);
        }

        private static int ComparePointEntries(PointEntry a, PointEntry b)
        {
            static int Rank(PointEntry e) => e.Node.State switch
            {
                AtlasNodeState.AccessibleNow => 0,
                AtlasNodeState.None => 1,
                _ => 2,
            };

            var byRank = Rank(a).CompareTo(Rank(b));
            if (byRank != 0)
                return byRank;

            var byHops = a.Hops.CompareTo(b.Hops);
            return byHops != 0
                ? byHops
                : string.Compare(a.Node.MapName, b.Node.MapName, StringComparison.OrdinalIgnoreCase);
        }

        private List<(PointRule Rule, uint Id)> ParsePointRules()
        {
            var result = new List<(PointRule, uint)>();
            if (Settings.PointRules == null)
                return result;

            foreach (var rule in Settings.PointRules)
            {
                if (rule != null && rule.Enabled && TryParseContentId(rule.IdHex, out var id))
                    result.Add((rule, id));
            }

            return result;
        }

        private static bool TryParseContentId(string text, out uint id)
        {
            id = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            var trimmed = text.Trim();
            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed[2..];

            if (!uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id))
                return false;

            id &= 0xFFFFu;
            return true;
        }

        private List<PointReward> ReadPointRewards(NodeData nd, List<(PointRule Rule, uint Id)> rules)
        {
            List<PointReward> list = null;
            var source = nd.Source;

            foreach (var token in source.ContentTokens)
            {
                var id = token & 0xFFFFu;
                var text = AtlasMapNode.GetContentTokenName(token);
                if (text == null)
                    TrackUnmapped(false, id, nd.MapName);
                else if (PointWord.IsMatch(text))
                    (list ??= new()).Add(MakeEffectReward(text));

                foreach (var (rule, ruleId) in rules)
                {
                    if (!rule.IsBadge && ruleId == id)
                        (list ??= new()).Add(MakeRuleReward(rule, text, (int)((token >> 16) / 64u)));
                }
            }

            foreach (var badgeValue in source.BadgeContentIds)
            {
                var id = badgeValue & 0xFFFFu;
                var badge = source.Badges.FirstOrDefault(b => b.Id == id);
                if (badge == null)
                    TrackUnmapped(true, id, nd.MapName);
                else if (PointWord.IsMatch(badge.Description ?? string.Empty))
                    (list ??= new()).Add(MakeBadgeReward(badge));

                foreach (var (rule, ruleId) in rules)
                {
                    if (rule.IsBadge && ruleId == id)
                        (list ??= new()).Add(MakeRuleReward(rule, badge?.Name, 0));
                }
            }

            return list ?? NoRewards;
        }

        private void TrackUnmapped(bool isBadge, uint id, string mapName)
        {
            var key = (isBadge, id);
            if (!unmappedContent.TryGetValue(key, out var entry))
                unmappedContent[key] = entry = new UnmappedEntry { Sample = mapName };

            entry.Count++;
        }

        private static PointReward MakeEffectReward(string text)
        {
            var match = LeadingNumber.Match(text);
            var amount = match.Success && int.TryParse(match.Groups[1].Value, out var parsed) ? parsed : 0;
            return new PointReward(ClassifyPointKind(text), text, amount, text, null);
        }

        private static PointReward MakeBadgeReward(AtlasMapNodeBadge badge) =>
            new(ClassifyPointKind(badge.Description), badge.Name, 0, $"{badge.Name}: {badge.Description}", null);

        private static PointReward MakeRuleReward(PointRule rule, string text, int amount)
        {
            var kind = string.IsNullOrWhiteSpace(rule.Label) ? "Other" : rule.Label.Trim();
            var shown = string.IsNullOrWhiteSpace(text) ? kind : text;
            return new PointReward(kind, shown, Math.Max(0, amount), $"{shown} (custom rule 0x{rule.IdHex?.Trim()})", rule.Color);
        }

        private static string ClassifyPointKind(string text)
        {
            foreach (var kind in PointKinds)
            {
                if (kind != "Atlas" && kind != "Other" && text.Contains(kind, StringComparison.OrdinalIgnoreCase))
                    return kind;
            }

            return text.Contains("Atlas", StringComparison.OrdinalIgnoreCase) ||
                   text.Contains("Passive", StringComparison.OrdinalIgnoreCase)
                ? "Atlas"
                : "Other";
        }

        private static string BuildPointTag(IReadOnlyList<PointReward> rewards)
        {
            var parts = rewards
                .GroupBy(r => r.Kind)
                .Select(group =>
                {
                    var total = group.Sum(r => r.Amount);
                    return total > 0 ? $"+{total} {group.Key}" : $"{group.Key} pts";
                });
            return "★ " + string.Join("  ", parts);
        }

        private Vector4 PointColor(PointReward reward)
        {
            if (reward.CustomColor.HasValue)
                return reward.CustomColor.Value;

            if (Settings.PointColors != null && Settings.PointColors.TryGetValue(reward.Kind, out var configured))
                return configured;

            return DefaultPointColors.TryGetValue(reward.Kind, out var fallback) ? fallback : DefaultPointColors["Other"];
        }

        // ── Drawing on the Atlas ────────────────────────────────────────────

        private void DrawPointHighlight(ImDrawListPtr draw, NodeData nd, Vector2 bgPos, Vector2 bgSize, float uiScale, bool completed)
        {
            var rewards = nd.Points;
            if (rewards == null || rewards.Count == 0)
                return;

            if (completed && !Settings.PointShowCompleted)
                return;

            var color = PointColor(rewards[0]);
            if (completed)
                color.W *= 0.4f;

            var pulse = 1f;
            if (Settings.PointPulse && !completed)
                pulse = 0.6f + (0.4f * (0.5f + (0.5f * MathF.Sin((float)ImGui.GetTime() * 4f))));

            var thickness = MathF.Max(1.5f, uiScale * Settings.PointBorderThickness);
            var padding = new Vector2(3f, 3f) * uiScale;
            var frame = new Vector4(color.X, color.Y, color.Z, color.W * pulse);
            var glow = new Vector4(color.X, color.Y, color.Z, color.W * 0.35f * pulse);

            draw.AddRect(bgPos - (padding * 2f), bgPos + bgSize + (padding * 2f), ImGuiHelper.Color(glow),
                6f * uiScale, ImDrawFlags.RoundCornersAll, thickness * 0.6f);
            draw.AddRect(bgPos - padding, bgPos + bgSize + padding, ImGuiHelper.Color(frame),
                4f * uiScale, ImDrawFlags.RoundCornersAll, thickness);

            var tag = nd.PointTag;
            if (string.IsNullOrEmpty(tag))
                return;

            var tagSize = ImGui.CalcTextSize(tag);
            var tagPos = new Vector2(bgPos.X + ((bgSize.X - tagSize.X) * 0.5f), bgPos.Y - tagSize.Y - (9f * uiScale));
            var tagPad = new Vector2(4f, 1f) * uiScale;
            draw.AddRectFilled(tagPos - tagPad, tagPos + tagSize + tagPad,
                ImGuiHelper.Color(new Vector4(0.06f, 0.05f, 0.02f, 0.92f)), 3f * uiScale);
            draw.AddRect(tagPos - tagPad, tagPos + tagSize + tagPad, ImGuiHelper.Color(frame), 3f * uiScale);
            draw.AddText(tagPos, ImGuiHelper.Color(new Vector4(color.X, color.Y, color.Z, 1f)), tag);
        }

        // ── Window ──────────────────────────────────────────────────────────

        private void DrawPointsWindow()
        {
            ImGui.SetNextWindowSize(new Vector2(560, 400), ImGuiCond.FirstUseEver);
            if (!ImGui.Begin(Loc.Title("atlas.points_title", "Point rewards", "Atlas2PointRewards"),
                ref Settings.ShowPointsWindow))
            {
                ImGui.End();
                return;
            }

            var open = pointEntries.Where(e => !e.Completed).ToList();
            var accessibleNow = open.Count(e => e.Node.State == AtlasNodeState.AccessibleNow);
            ImGui.TextDisabled(Loc.F("atlas.points_summary", "{0} maps with points still to collect, {1} reachable now.", open.Count, accessibleNow));
            foreach (var kind in open
                .SelectMany(e => e.Node.Points.Select(r => (r.Kind, r.Amount)))
                .GroupBy(x => x.Kind))
            {
                var total = kind.Sum(x => x.Amount);
                var sample = new PointReward(kind.Key, kind.Key, 0, string.Empty, null);
                ImGui.ColorButton($"##sum{kind.Key}", PointColor(sample), ImGuiColorEditFlags.NoTooltip, new Vector2(12f, 12f));
                ImGui.SameLine();
                ImGui.TextUnformatted(total > 0
                    ? Loc.F("atlas.points_kind_total", "{0}: {1} maps, +{2} points", kind.Key, kind.Count(), total)
                    : Loc.F("atlas.points_kind_unknown", "{0}: {1} maps", kind.Key, kind.Count()));
            }

            ImGui.Checkbox(Loc.Label("atlas.points_only_accessible", "Only reachable now", "Atlas2PointsOnlyAccessible"), ref Settings.PointsOnlyAccessible);
            ImGui.SameLine();
            ImGui.Checkbox(Loc.Label("atlas.points_show_completed", "Show completed", "Atlas2PointsShowCompleted"), ref Settings.PointShowCompleted);
            ImGui.SameLine();
            if (ImGui.SmallButton(Loc.Label("atlas.points_clear_track", "Stop tracking", "Atlas2PointsStopTrack")))
                Settings.SearchQuery = string.Empty;

            if (ImGui.BeginTable("##atlasPoints", 5,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable,
                new Vector2(0f, MathF.Max(120f, ImGui.GetContentRegionAvail().Y - 140f))))
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn(L("atlas.points_col_map", "Map"), ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn(L("atlas.points_col_reward", "Reward"), ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn(L("atlas.points_col_status", "Status"), ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn(L("atlas.points_col_away", "Maps away"), ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableHeadersRow();

                foreach (var entry in pointEntries)
                {
                    var node = entry.Node;
                    if (entry.Completed && !Settings.PointShowCompleted)
                        continue;
                    if (Settings.PointsOnlyAccessible && node.State != AtlasNodeState.AccessibleNow)
                        continue;

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(node.MapName);
                    ImGui.TableNextColumn();
                    var first = node.Points[0];
                    var color = PointColor(first);
                    ImGui.TextColored(color, string.Join(", ", node.Points.Select(r => r.Text).Distinct()));
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(string.Join("\n", node.Points.Select(r => r.Detail).Distinct()));

                    ImGui.TableNextColumn();
                    switch (node.State)
                    {
                        case AtlasNodeState.CompletedBase:
                            ImGui.TextDisabled(L("atlas.points_state_done", "Completed"));
                            break;
                        case AtlasNodeState.AccessibleNow:
                            ImGui.TextColored(new Vector4(0.4f, 1f, 0.4f, 1f), L("atlas.points_state_open", "Reachable"));
                            break;
                        default:
                            ImGui.TextColored(new Vector4(1f, 0.7f, 0.3f, 1f), L("atlas.points_state_locked", "Locked"));
                            break;
                    }

                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(entry.Hops == int.MaxValue ? "—" : entry.Hops.ToString(CultureInfo.InvariantCulture));
                    ImGui.TableNextColumn();
                    if (ImGui.SmallButton($"{L("atlas.points_track", "Track")}##pt{node.GridPosition.X}_{node.GridPosition.Y}"))
                        Settings.SearchQuery = node.MapName;
                }

                ImGui.EndTable();
            }

            DrawUnmappedContent();
            ImGui.End();
        }

        private void DrawUnmappedContent()
        {
            if (!ImGui.CollapsingHeader(L("atlas.points_unmapped", "Unrecognised map content (find new point types)")))
                return;

            ImGui.TextWrapped(L("atlas.points_unmapped_hint",
                "Content ids on the maps currently loaded that the plugin does not know. If a map says it gives a point but is not highlighted, find its id here and press Make rule."));
            if (unmappedContent.Count == 0)
            {
                ImGui.TextDisabled(L("atlas.points_unmapped_none", "Nothing unrecognised on the loaded maps."));
                return;
            }

            if (!ImGui.BeginTable("##atlasUnmapped", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
                return;

            ImGui.TableSetupColumn("Id", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn(L("atlas.points_col_type", "Type"), ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn(L("atlas.points_col_maps", "Maps"), ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn(L("atlas.points_col_example", "Example map"), ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableHeadersRow();
            foreach (var pair in unmappedContent.OrderByDescending(p => p.Value.Count).Take(60))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"0x{pair.Key.Id:X4}");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(pair.Key.IsBadge ? L("atlas.points_type_badge", "Badge") : L("atlas.points_type_effect", "Effect"));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(pair.Value.Count.ToString(CultureInfo.InvariantCulture));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(pair.Value.Sample ?? string.Empty);
                ImGui.TableNextColumn();
                if (ImGui.SmallButton($"{L("atlas.points_make_rule", "Make rule")}##ur{pair.Key.IsBadge}{pair.Key.Id}"))
                {
                    Settings.PointRules ??= new();
                    Settings.PointRules.Add(new PointRule
                    {
                        Enabled = true,
                        Label = "Other",
                        IdHex = pair.Key.Id.ToString("X4", CultureInfo.InvariantCulture),
                        IsBadge = pair.Key.IsBadge,
                        Color = new Vector4(1f, 0.5f, 0f, 1f),
                    });
                }
            }

            ImGui.EndTable();
        }

        // ── Settings UI ─────────────────────────────────────────────────────

        private void DrawPointSettings()
        {
            ImGui.SeparatorText(L("atlas.points", "Point rewards"));
            ImGui.Checkbox(Loc.Label("atlas.points_highlight", "Highlight maps that give points", "Atlas2PointHighlight"), ref Settings.HighlightPointMaps);
            ImGuiHelper.ToolTip(L("atlas.points_highlight_hint",
                "Marks maps that grant Atlas passive points (or any other content point the game describes) with a coloured frame and a star tag. The game only shows a map's content while it is loaded, so maps you have seen stay marked until completed."));
            if (Settings.HighlightPointMaps)
            {
                ImGui.Indent();
                ImGui.Checkbox(Loc.Label("atlas.points_pulse", "Pulse the frame", "Atlas2PointPulse"), ref Settings.PointPulse);
                ImGui.Checkbox(Loc.Label("atlas.points_show_completed", "Show completed", "Atlas2PointShowCompletedSetting"), ref Settings.PointShowCompleted);
                ImGui.SliderFloat(Loc.Label("atlas.points_thickness", "Frame thickness", "Atlas2PointThickness"), ref Settings.PointBorderThickness, 1f, 8f, "%.1f");
                ImGui.Unindent();
            }

            PathRow(L("atlas.points_path", "Points"), ref Settings.DrawLinesToPoints, ref Settings.PointPathColor, ref Settings.PointMaxHops);
            ImGui.Checkbox(Loc.Label("atlas.points_window", "Show point rewards window", "Atlas2PointsWindow"), ref Settings.ShowPointsWindow);
            ImGuiHelper.ToolTip(L("atlas.points_window_hint", "Lists every map seen granting points with its status and distance. Track sets the map search so the path to it is drawn."));

            if (ImGui.TreeNode(L("atlas.points_colors", "Point colours")))
            {
                Settings.PointColors ??= Atlas2Settings.CreateDefaultPointColors();
                foreach (var kind in PointKinds)
                {
                    var color = Settings.PointColors.TryGetValue(kind, out var configured) ? configured : DefaultPointColors[kind];
                    ColorSwatch($"##PointColor{kind}", ref color);
                    ImGui.SameLine();
                    ImGui.TextUnformatted(kind);
                    Settings.PointColors[kind] = color;
                }

                ImGui.TreePop();
            }

            if (ImGui.TreeNode(L("atlas.points_rules", "Custom point rules")))
            {
                ImGui.TextWrapped(L("atlas.points_rules_hint",
                    "Use this for point types the plugin does not recognise. Label is the kind shown on the tag (for example Breach), Id is the hex content id (see the point rewards window), Badge selects a map badge instead of an effect line."));
                Settings.PointRules ??= new();
                var remove = -1;
                for (var i = 0; i < Settings.PointRules.Count; i++)
                {
                    var rule = Settings.PointRules[i];
                    ImGui.PushID(i);
                    ImGui.Checkbox("##en", ref rule.Enabled);
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(110f);
                    ImGui.InputText("##label", ref rule.Label, 32);
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(70f);
                    ImGui.InputText("##id", ref rule.IdHex, 12);
                    ImGui.SameLine();
                    ImGui.Checkbox(L("atlas.points_badge", "Badge"), ref rule.IsBadge);
                    ImGui.SameLine();
                    ColorSwatch("##color", ref rule.Color);
                    ImGui.SameLine();
                    if (ImGui.SmallButton("X"))
                        remove = i;

                    ImGui.PopID();
                }

                if (remove >= 0)
                    Settings.PointRules.RemoveAt(remove);

                if (ImGui.Button(L("atlas.points_add_rule", "Add rule")))
                    Settings.PointRules.Add(new PointRule());

                ImGui.TreePop();
            }
        }
    }
}
