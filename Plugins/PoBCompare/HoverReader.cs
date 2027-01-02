// <copyright file="HoverReader.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Collections.Generic;
    using System.Numerics;
    using System.Text.RegularExpressions;
    using GameHelper;
    using GameHelper.Plugin;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.UiElement;
    using GameOffsets.Objects.States.InGameState;
    using GameOffsets.Objects.UiElement;

    /// <summary>Uses the hovered tile to resolve the underlying item and position its comparison.</summary>
    internal sealed class HoverReader
    {
        // PoE2 1.0. The hover owner lives in the shared UI context. Its tooltip
        // is not a normal child, but does point back to the owner as its parent.
        private const int UiContext = 0x90;
        private const int HoverOwner = 0x770;
        private const int TileEntity = 0x4E0;
        private const int TooltipLink = 0x120;
        // PoE2 1.0 tree node -> skill info -> PassiveSkills.dat row.
        private const int NodeSkillInfo = 0x2C8;
        private const int GraphId = 0x30;

        private static readonly Regex Markup = new(@"<[^>\n]+>\{|\}|\[(?:[^\]|\n]+\|)?([^\]\n]+)\]", RegexOptions.CultureInvariant);

        private IntPtr cachedTooltip;
        private IntPtr cachedOwner;
        private IntPtr cachedEntity;
        private string? fallbackRaw;
        private string? checkedJewellery;
        private long refreshAt;
        private string cachedText = string.Empty;

        public string Status { get; private set; } = string.Empty;

        public bool TryRead(ComparisonSession session, GearReader gear, bool passives, out string itemText, out Vector2 topLeft, out Vector2 bottomRight)
        {
            itemText = string.Empty;
            topLeft = bottomRight = default;
            var ui = Core.States.InGameStateObject.GameUi;
            if (Core.States.GameCurrentState != GameStateTypes.InGameState || ui.Address == IntPtr.Zero ||
                !Pointer(ui.Address, UiContext, out var context) ||
                !Pointer(context, HoverOwner, out var owner) ||
                !Pointer(owner, TooltipLink, out var link) ||
                !Pointer(link, 0, out var tooltip) ||
                !Core.Process.TryRead<UiElementBaseOffset>(tooltip, out var header) ||
                header.Self != tooltip || header.ParentPtr != owner)
            {
                this.cachedTooltip = IntPtr.Zero;
                return false;
            }

            if (ui.IsPassiveSkillTreeOpen && TryGetPassive(ui.Address, owner, out var id))
            {
                this.cachedTooltip = IntPtr.Zero;
                if (!passives || !PassiveBounds(header, out topLeft, out bottomRight) ||
                    !Pointer(context, HoverOwner, out var currentOwner) || currentOwner != owner) return false;
                this.Status = itemText = $"passive:{id}";
                return true;
            }

            if (!Pointer(owner, TileEntity, out var entity) ||
                !PluginUiElementReflection.TryGetAbsoluteRect(tooltip, out topLeft, out var size)) return false;
            bottomRight = topLeft + size;
            var now = Environment.TickCount64;
            if (entity != this.cachedEntity || owner != this.cachedOwner || tooltip != this.cachedTooltip ||
                now >= this.refreshAt || session.NeedsTooltip(this.cachedText))
            {
                if (tooltip != this.cachedTooltip || entity != this.cachedEntity) this.checkedJewellery = null;
                this.cachedText = string.Empty;
                this.cachedOwner = owner;
                this.cachedTooltip = tooltip;
                this.cachedEntity = entity;
                this.refreshAt = now + 16;
                if (!GearReader.TryDescribe(entity, out var raw, out var baseName, out var rarity)) return false;

                // Jewellery can lack a Quality component even when the tooltip
                // describes a catalyst. Prefer raw rolls unless that line is present.
                var jewellery = raw.Contains("Metadata/Items/Rings/", StringComparison.Ordinal)
                    || raw.Contains("Metadata/Items/Amulets/", StringComparison.Ordinal)
                    || raw.Contains("Metadata/Items/Belts/", StringComparison.Ordinal);
                // Keep using that fallback until the item's actual rolls change.
                var rawKey = gear.HoverKey(entity, raw);
                if (raw == this.fallbackRaw || session.NeedsTooltip(rawKey))
                {
                    this.fallbackRaw = raw;
                    if (!TryReadFallback(header, baseName, rarity, out itemText)) return false;
                }
                else if (jewellery && raw != this.checkedJewellery &&
                    TryReadFallback(header, baseName, rarity, out var jewelleryText))
                {
                    this.checkedJewellery = raw;
                    this.fallbackRaw = jewelleryText.Contains("\nQuality (", StringComparison.Ordinal) ? raw : null;
                    itemText = this.fallbackRaw == null ? raw : jewelleryText;
                }
                else
                {
                    this.fallbackRaw = null;
                    itemText = raw;
                }

                if (!Pointer(owner, TileEntity, out var current) || current != entity) return false;
                if (raw == this.fallbackRaw) gear.ObserveFallback(entity, raw, itemText);
                this.Status = baseName;
                this.cachedText = itemText == raw ? rawKey : gear.HoverKey(entity, itemText);
                this.refreshAt = now + 250;
            }

            itemText = this.cachedText;
            return itemText.Length != 0;
        }

        private static bool Pointer(IntPtr address, int offset, out IntPtr value) =>
            Core.Process.TryRead(address + offset, out value) && value != IntPtr.Zero;

        private static bool TryGetPassive(nint ui, nint owner, out ushort id)
        {
            id = 0;
            // Items can be hovered while the tree is open. Verify the node's group
            // belongs to the character tree before interpreting any node fields.
            return TryGetTree(ui, out var tree) &&
                Core.Process.TryRead(owner, out UiElementBaseOffset node) && node.Self == owner &&
                node.ParentPtr != 0 && Core.Process.TryRead(node.ParentPtr, out UiElementBaseOffset group) &&
                group.Self == node.ParentPtr && group.ParentPtr == tree.Self &&
                TryGetGraphId(owner, out id);
        }

        internal static bool TryGetTree(nint ui, out UiElementBaseOffset tree)
        {
            tree = default;
            return Core.Process.TryRead(ui, out ImportantUiElementsOffsets panels) &&
                panels.PassiveSkillTreePanel != 0 &&
                Core.Process.TryRead(panels.PassiveSkillTreePanel, out UiElementBaseOffset panel) &&
                panel.Self == panels.PassiveSkillTreePanel && Child(panel, 2, out tree);
        }

        internal static bool TryGetGraphId(nint node, out ushort id)
        {
            id = 0;
            return Pointer(node, NodeSkillInfo, out var info) && Pointer(info, 0, out var row) &&
                Core.Process.TryRead(row + GraphId, out id) && id != 0;
        }

        private static bool PassiveBounds(UiElementBaseOffset tooltip, out Vector2 start, out Vector2 end)
        {
            // The container has no usable size. Its title and body are separate rectangles.
            start = end = default;
            if (!Child(tooltip, 0, out var title) || !Visible(title) ||
                !PluginUiElementReflection.TryGetAbsoluteRect(title.Self, out start, out var size)) return false;
            end = start + size;
            if (Child(tooltip, 1, out var body) && Visible(body) &&
                PluginUiElementReflection.TryGetAbsoluteRect(body.Self, out var pos, out var bodySize))
            {
                start = Vector2.Min(start, pos);
                end = Vector2.Max(end, pos + bodySize);
            }
            return true;
        }

        // Tooltip children are transient. Read bounded snapshots without putting them into
        // GameHelper's persistent UI parent cache.
        private static bool Child(UiElementBaseOffset parent, int index, out UiElementBaseOffset child)
        {
            child = default;
            return GearReader.Count<nint>(parent.ChildrensPtr, 100, out var count) && index < count &&
                Pointer(parent.ChildrensPtr.First, index * IntPtr.Size, out var address) &&
                Core.Process.TryRead(address, out child) && child.Self == address && child.ParentPtr == parent.Self;
        }

        private static bool Visible(UiElementBaseOffset node) => UiElementBaseFuncs.IsVisibleChecker(node.Flags);

        private static bool TryReadFallback(UiElementBaseOffset tooltip, string baseName, Rarity rarity, out string text)
        {
            text = string.Empty;
            if (!Child(tooltip, 0, out var item) || !Visible(item) ||
                !Child(item, 0, out var heading) || !Child(heading, 0, out var title) || !Visible(title) ||
                !Child(item, 1, out var body) || !Visible(body)) return false;

            var name = Clean(UiElementBase.ReadLabelText(title.Self));
            if (!name.Contains(baseName, StringComparison.OrdinalIgnoreCase) ||
                name.Contains('\n') != (rarity is Rarity.Rare or Rarity.Unique)) return false;

            var labels = new List<string>();
            var budget = 100;
            if (!Collect(body, labels, 0, ref budget) || labels.Count == 0) return false;
            var properties = new List<string>();
            var mods = new List<string>();
            var quality = "Quality: 0";
            // The first label is the item class. PoB derives weapon totals from the mods.
            for (var i = 1; i < labels.Count; i++)
            {
                foreach (var line in labels[i].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (line is "Unidentified" or "Prefix" or "Suffix") return false;
                    var colon = line.IndexOf(':');
                    switch (colon > 0 ? line[..colon] : "")
                    {
                        case string property when property.StartsWith("Quality (", StringComparison.Ordinal)
                            && property.EndsWith(" Modifiers)", StringComparison.Ordinal):
                        case "Quality":
                            quality = line;
                            break;
                        case "Armour" or "Evasion" or "Evasion Rating" or "Energy Shield" or "Ward" or "Runic Ward"
                            or "Radius" or "Spirit" or "Charm Slots" or "Requires" or "Item Level":
                            properties.Add(line);
                            break;
                        case "Physical Damage" or "Fire Damage" or "Cold Damage" or "Lightning Damage"
                            or "Chaos Damage" or "Critical Hit Chance" or "Attacks per Second":
                            break;
                        default:
                            mods.Add(line);
                            break;
                    }
                }
            }

            if (mods.Count == 0) return false;
            properties.Add(quality);
            text = $"Rarity: {rarity}\n{name}\n--------\n{string.Join('\n', properties)}\n--------\n{string.Join('\n', mods)}";
            return true;
        }

        private static bool Collect(UiElementBaseOffset group, List<string> labels, int depth, ref int budget)
        {
            if (!GearReader.Count<nint>(group.ChildrensPtr, budget, out var count)) return false;
            for (var i = 0; i < count; i++)
            {
                if (--budget < 0 || !Child(group, i, out var child)) return false;
                if (!Visible(child)) continue;
                var text = UiElementBase.ReadLabelText(child.Self);
                if (text.Length != 0) labels.Add(Clean(text));
                else if (depth < 3 && !Collect(child, labels, depth + 1, ref budget)) return false;
            }

            return true;
        }

        private static string Clean(string text) => Markup.Replace(text, "$1").Replace("\r", "").Trim();
    }
}
