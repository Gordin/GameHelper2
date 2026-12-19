// <copyright file="MapContent.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Radar
{
    using System;
    using System.Collections.Generic;
    using System.Numerics;
    using GameHelper;
    using GameHelper.Localization;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.RemoteObjects.States.InGameStateObjects;
    using ImGuiNET;

    /// <summary>Encounter summary for one area, independent of marker visibility and completion.</summary>
    internal sealed class MapContent
    {
        internal const string EssencePath = "Metadata/MiscellaneousObjects/Monolith";
        internal const string BreachInitiatorPath = "Metadata/MiscellaneousObjects/Brequel/BrequelInitiator";
        private readonly Dictionary<string, HashSet<uint>> spirits = new();
        private readonly List<(IconPicker Icon, string Label)> icons = new();
        private bool checkedTiles;
        private bool scanned;
        private volatile bool abyss;
        private bool ritual;
        private bool runestones;
        private bool essence;
        private bool breach;
        private bool foundInitiator;
        private Vector2? breachCenter;

        internal Vector2? BreachPreview => this.breach && !this.foundInitiator ? this.breachCenter : null;

        // Razed Fields had a single 3x3 forced blank centered exactly on the initiator.
        // Ordinary Blank.tdt patches nearby had no initiator. Reject ambiguous layouts.
        internal static Vector2? FindBreachCenter(List<Vector2> tiles)
        {
            if (tiles.Count != 9)
            {
                return null;
            }

            var origin = tiles[0];
            foreach (var tile in tiles)
            {
                origin = Vector2.Min(origin, tile);
            }

            var step = GameOffsets.Objects.States.InGameState.TileStructure.TileToGridConversion;
            for (var y = 0; y < 3; y++)
            {
                for (var x = 0; x < 3; x++)
                {
                    if (!tiles.Contains(origin + new Vector2(x, y) * step))
                    {
                        return null;
                    }
                }
            }

            return origin + new Vector2(1.5f * step);
        }

        internal void ReadArea(AreaInstance area, string runePrefix)
        {
            if (!this.checkedTiles && area.TgtTilesLocations.Count > 0)
            {
                this.checkedTiles = true;
                if (area.TgtTilesLocations.TryGetValue("Metadata/Terrain/forced_blank.tdtx:0-y:0", out var tiles))
                {
                    this.breachCenter = FindBreachCenter(tiles);
                }

                foreach (var tile in area.TgtTilesLocations.Keys)
                {
                    if (tile.StartsWith(runePrefix, StringComparison.Ordinal))
                    {
                        this.runestones = true;
                        break;
                    }
                }
            }

            if (this.scanned || string.IsNullOrEmpty(area.AreaHash) ||
                Core.CurrentAreaLoadedFiles.ScannedAreaHash != area.AreaHash)
            {
                return;
            }

            this.scanned = true;
            foreach (var entry in Core.CurrentAreaLoadedFiles.PathNames)
            {
                this.ObservePreload(entry.Key);
            }
        }

        internal void ObservePreload(string path)
        {
            // PathNames strips @level. A preload proves a variant, never its multiplicity.
            if (RadarSettings.AzmeriSpiritPathMap.TryGetValue(path, out var key))
            {
                if (!this.spirits.ContainsKey(key))
                {
                    this.spirits.Add(key, new());
                }
            }
            else if (path.StartsWith("Metadata/Terrain/Doodads/Leagues/AbyssNew/Scatter/", StringComparison.OrdinalIgnoreCase) ||
                     path.StartsWith("Metadata/MiscellaneousObjects/Abyss/AbyssFinalNodeBase", StringComparison.Ordinal))
            {
                this.abyss = true;
            }
            else if (path.StartsWith("Metadata/MiscellaneousObjects/Expedition2/Expedition2Encounter", StringComparison.Ordinal))
            {
                this.runestones = true;
            }
            // Monolith and MiniMonolith are also loaded in areas without a known pack.
            // Match the monster modifiers, excluding generic effects and BreachEssenceDaemon.
            else if (path.StartsWith("Metadata/Monsters/EssenceModDaemons/MonsterEssenceMod", StringComparison.Ordinal))
            {
                this.essence = true;
            }
            else if (path == BreachInitiatorPath)
            {
                this.breach = true;
            }
        }

        // The sleeping scan also reports pits inferred from static scatter.
        internal void ObserveAbyss() => this.abyss = true;

        internal Dictionary<uint, (Vector2 Position, float Height)> Essences { get; } = new();

        internal void ObserveEssence(uint id, Vector2 position, float height)
        {
            this.essence = true;
            this.Essences[id] = (position, height);
        }

        internal Dictionary<Vector2, float> Breaches { get; } = new();

        internal void ObserveBreach(Vector2 position, float height)
        {
            this.Breaches[position] = height;
            this.breach = true;
            this.foundInitiator = true;
        }

        internal void Observe(Entity entity)
        {
            if (entity.Path == EssencePath)
            {
                this.essence = true;
                // Monolith remains after activation. Useless entities skip normal component refresh.
                if (entity.TryGetComponent<Targetable>(out var target))
                {
                    target.Address = target.Address;
                    if (target.IsTargetable && entity.TryGetComponent<Render>(out var crystal))
                    {
                        var pos = crystal.GridPosition;
                        this.ObserveEssence(entity.Id, new Vector2(pos.X, pos.Y), crystal.TerrainHeight);
                    }
                }

                return;
            }

            if (entity.Path == BreachInitiatorPath && entity.TryGetComponent<Render>(out var render))
            {
                var grid = render.GridPosition;
                this.ObserveBreach(new Vector2(grid.X, grid.Y), render.TerrainHeight);
                return;
            }

            switch (entity.EntityCustomGroup)
            {
                case RadarSettings.RitualGroup: this.ritual = true; break;
                case RadarSettings.RuneEncounterGroup: this.runestones = true; break;

                case RadarSettings.AbyssGroup: this.abyss = true; break;
            }

            if (entity.Path.StartsWith(RadarSettings.AzmeriSpiritPathPrefix, StringComparison.Ordinal) &&
                Radar.SpiritIconKey(entity.Path) is { } key && entity.TryGetComponent<MinimapIcon>(out _))
            {
                this.ObserveSpirit(key, entity.Id);
            }
        }

        internal void ObserveSpirit(string key, uint id)
        {
            if (!this.spirits.TryGetValue(key, out var ids))
            {
                this.spirits.Add(key, ids = new());
            }

            ids.Add(id);
        }

        internal void Draw(RadarSettings settings, PluginLocalization text)
        {
            this.icons.Clear();
            foreach (var key in RadarSettings.AzmeriSpiritPathMap.Values)
            {
                if (this.spirits.TryGetValue(key, out var ids) && settings.AzmeriSpiritIcons.TryGetValue(key, out var icon))
                {
                    for (int i = 0; i < Math.Max(1, ids.Count); i++)
                    {
                        this.icons.Add((icon, key));
                    }
                }
            }

            if (this.abyss) this.icons.Add((settings.AbyssIcons[RadarSettings.AbyssPitKey], text.T("content.abyss", "Abyss")));
            if (this.essence) this.icons.Add((settings.EssenceIcons["Essence"], text.T("content.essence", "Essences")));
            if (this.ritual) this.icons.Add((settings.RitualIcons["Ritual"], text.T("content.ritual", "Ritual")));
            if (this.runestones) this.icons.Add((settings.RunestoneIcons["Runestone Encounter"], text.T("content.runestones", "Runestones")));
            if (this.breach) this.icons.Add((settings.BreachIcons["Breach"], text.T("content.breach", "Breach")));
            if (this.icons.Count == 0) return;

            var title = text.T("content.title", "Map Content");
            var label = ImGui.CalcTextSize(title);
            float size = Math.Clamp(settings.MapContentSize, 20f, 72f);
            float row = this.icons.Count * (size + 4) - 4;
            float width = Math.Max(row, label.X) + 20;
            var bounds = ImGui.GetIO().DisplaySize;
            var panel = new Vector2(width, label.Y + size + 22);
            var native = Core.States.InGameStateObject.GameUi.MapContentPanel;
            var top = native.IsVisible && native.Size.Y > 0 ? native.Position.Y + native.Size.Y : 0f;
            var offset = settings.MapContentOffset;
            var origin = Vector2.Clamp(new Vector2(bounds.X - width - offset.X, top + offset.Y),
                Vector2.Zero, Vector2.Max(Vector2.Zero, bounds - panel));
            var draw = ImGui.GetBackgroundDrawList();
            draw.AddRectFilled(origin, origin + panel, 0xD91F1711, 7);
            draw.AddRect(origin, origin + panel, 0xAA856B46, 7);
            draw.AddText(origin + new Vector2((width - label.X) / 2, 5), 0xFFF9E5BB, title);
            var pos = origin + new Vector2((width - row) / 2, label.Y + 12);
            foreach (var (icon, name) in this.icons)
            {
                var center = pos + new Vector2(size / 2);
                draw.AddCircleFilled(center, size / 2, 0xFF100D0A);
                draw.AddCircle(center, size / 2, 0xFF72624C);
                draw.AddImage(icon.TexturePtr, pos, pos + new Vector2(size), icon.UV0, icon.UV1);
                if (ImGui.IsMouseHoveringRect(pos, pos + new Vector2(size), false))
                {
                    var mouse = ImGui.GetMousePos();
                    var tooltipSize = ImGui.CalcTextSize(name) + 2f * ImGui.GetStyle().WindowPadding;
                    var tooltipPos = new Vector2(mouse.X - tooltipSize.X / 2, mouse.Y - tooltipSize.Y - 12f);
                    ImGui.SetNextWindowPos(Vector2.Clamp(tooltipPos, Vector2.Zero, Vector2.Max(Vector2.Zero, bounds - tooltipSize)));
                    ImGui.SetTooltip(name);
                }

                pos.X += size + 4;
            }
        }
    }
}
