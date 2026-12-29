// <copyright file="MapContent.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Radar
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Numerics;
    using GameHelper;
    using GameHelper.Localization;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.RemoteObjects.States.InGameStateObjects;
    using ImGuiNET;

    /// <summary>Encounter summary for one area, independent of marker visibility and completion.</summary>
    internal sealed class MapContent
    {
        internal const string EssencePath = "Metadata/MiscellaneousObjects/Monolith";
        internal const string BreachInitiatorPath = "Metadata/MiscellaneousObjects/Brequel/BrequelInitiator";
        internal const string BreachStabiliserPath = "Metadata/MiscellaneousObjects/Brequel/BrequelStabiliser";
        internal const string BreachBlockerPath = "Metadata/MiscellaneousObjects/Brequel/BrequelBlocker";

        internal static bool IsBreachTarget(string path) => path is BreachInitiatorPath or BreachStabiliserPath;

        private readonly Dictionary<string, HashSet<uint>> spirits = new();
        private readonly List<(IconPicker Icon, string Label)> icons = new();
        private bool checkedTiles;
        private bool scanned;
        private volatile bool abyss;
        private bool ritual;
        private bool runestones;
        private bool essence;
        private bool breach;
        private int additionalBreaches;
        // Keep discoveries after they leave the network bubble. The per-frame Breaches
        // dictionary also contains estimates, so it cannot be used to count encounters.
        private readonly HashSet<(int X, int Y)> initiators = new();
        private readonly HashSet<(int X, int Y)> stabilisers = new();
        private bool stronghold;
        private volatile Vector2[] strongholdCenters = [];
        private volatile Vector2[] breachCenters = [];
        private volatile bool breachRoomsChecked;
        private long nextBreachRoomCheck;
        private long nextStatCheck;
        private bool hasSpirit;
        private readonly Dictionary<uint, string> essenceRewards = new();

        internal int StrongholdCount => Math.Max(this.stronghold ? 1 : 0, this.stabilisers.Count);

        // A Stronghold replaces a Breach. The atlas and area presence flags describe
        // the same base encounter, and repeated stat snapshots are not additive.
        internal int BreachCount => Math.Max(
            (this.breach ? 1 : 0) + this.additionalBreaches,
            this.StrongholdCount + this.initiators.Count);

        internal bool NeedsStrongholdScan => this.stronghold && this.StrongholdApproaches == null;

        internal volatile HashSet<(int, int)>? StrongholdApproaches;

        internal bool IsStronghold(Vector2 position) =>
            this.stabilisers.Contains(((int)position.X, (int)position.Y)) ||
            Array.IndexOf(this.strongholdCenters, position) >= 0;

        // Brequel_Established.arm puts the stabiliser at the center of a tile.
        // Hive FDE711D1 had 25 blockers at radius 40, plus 176 other wall pieces.
        // Vote for nearby tile centers and require coverage around the whole circle.
        internal void ObserveStrongholdWalls(IEnumerable<Vector2> walls)
        {
            var step = GameOffsets.Objects.States.InGameState.TileStructure.TileToGridConversion;
            var votes = new Dictionary<Vector2, (int Count, int Sectors)>();
            var blockers = walls.Distinct().ToArray();
            foreach (var wall in blockers)
            {
                if (!float.IsFinite(wall.X) || !float.IsFinite(wall.Y) || wall.X <= 0 || wall.Y <= 0)
                {
                    continue;
                }

                var origin = new Vector2(MathF.Floor(wall.X / step) + 0.5f, MathF.Floor(wall.Y / step) + 0.5f);
                for (var y = -2; y <= 2; y++)
                {
                    for (var x = -2; x <= 2; x++)
                    {
                        var center = (origin + new Vector2(x, y)) * step;
                        var delta = wall - center;
                        if (delta.LengthSquared() is < 38 * 38 or > 42 * 42)
                        {
                            continue;
                        }

                        var sector = (int)MathF.Floor(MathF.Atan2(delta.Y, delta.X) * 4 / MathF.PI) & 7;
                        var vote = votes.GetValueOrDefault(center);
                        votes[center] = (vote.Count + 1, vote.Sectors | (1 << sector));
                    }
                }
            }

            var matches = votes.Where(pair => pair.Value.Count >= 12 && pair.Value.Sectors == 0xff)
                .Select(pair => pair.Key).ToArray();
            if (matches.Length == 1)
            {
                // Publish once per area. A* can finish beside any layer of the walls,
                // but only on a cell it actually reached from the player.
                var approaches = new HashSet<(int, int)>();
                foreach (var wall in blockers)
                {
                    if (!(Vector2.DistanceSquared(wall, matches[0]) <= 300 * 300))
                    {
                        continue;
                    }

                    for (int y = -8; y <= 8; y++)
                    {
                        for (int x = -8; x <= 8; x++)
                        {
                            if (x * x + y * y <= 64)
                            {
                                approaches.Add(((int)wall.X + x, (int)wall.Y + y));
                            }
                        }
                    }
                }

                this.StrongholdApproaches = approaches;
                this.strongholdCenters = matches;
            }
        }

        internal bool ShouldCheckBreachRooms(long now)
        {
            if (!this.breach || this.stronghold || this.initiators.Count > 0 || this.breachCenters.Length == 0 || now < this.nextBreachRoomCheck)
            {
                return false;
            }

            this.nextBreachRoomCheck = now + 5000;
            return true;
        }

        // A supply room or Expedition camp may be the only isolated patch.
        // Publish all exclusions together so a partial scan cannot pick a winner.
        internal void ExcludeNonBreachRooms(IEnumerable<Vector2> furniture, IEnumerable<Vector2> supplies)
        {
            var remaining = new List<Vector2>(this.breachCenters);
            foreach (var piece in furniture)
            {
                remaining.RemoveAll(center => Vector2.DistanceSquared(center, piece) < 23f * 23f);
            }

            var halfWidth = 1.5f * GameOffsets.Objects.States.InGameState.TileStructure.TileToGridConversion;
            foreach (var supply in supplies)
            {
                remaining.RemoveAll(center => Math.Abs(center.X - supply.X) < halfWidth &&
                    Math.Abs(center.Y - supply.Y) < halfWidth);
            }

            this.breachCenters = remaining.ToArray();
            this.breachRoomsChecked = true;
        }

        // Wait for the first decoration scan before showing a terrain estimate.
        // Strongholds use their own wall scan and are superseded only by a stabiliser.
        internal Vector2? BreachPreview => this.breach &&
            (this.stronghold ? this.stabilisers.Count == 0 : this.breachRoomsChecked && this.initiators.Count == 0) &&
            (this.stronghold ? this.strongholdCenters : this.breachCenters) is [var center] ? center : null;

        // A Breach occupies a 3x3 forced blank. Sinkhole also uses forced blanks
        // for other features, including larger rectangles and a second 3x3 patch.
        internal static Vector2[] FindBreachCenters(Dictionary<string, List<Vector2>> tiles,
            byte[] walkable, int bytesPerRow, bool isPlaza = false)
        {
            if (bytesPerRow <= 0 || walkable.Length == 0)
            {
                return [];
            }

            const string halls = "Metadata/Terrain/Islands/Tiles/HallsOfTheDead/halls_";
            const string prison = "Metadata/Terrain/Islands/Tiles/Prison/Prison_Forced_Blank_01.tdtx:";
            const string forced = "forced_blank.tdtx:0-y:0";
            var step = GameOffsets.Objects.States.InGameState.TileStructure.TileToGridConversion;
            var right = Vector2.UnitX * step;
            var down = Vector2.UnitY * step;
            var blocks = new HashSet<Vector2>();
            var isHalls = false;
            var isPrison = false;
            var isSinterRift = false;
            foreach (var (key, locations) in tiles)
            {
                isSinterRift |= key.StartsWith("Metadata/Terrain/Maps/SinterRift/", StringComparison.OrdinalIgnoreCase);
                if (BreachTiles.IsForcedBlank(key))
                {
                    isHalls |= key.Equals(halls + forced, StringComparison.OrdinalIgnoreCase);
                    isPrison |= key.StartsWith(prison, StringComparison.OrdinalIgnoreCase);
                    blocks.UnionWith(locations);
                }
            }

            var blanks = isHalls && tiles.TryGetValue(halls + "blank.tdtx:0-y:0", out var ordinary)
                ? new HashSet<Vector2>(ordinary) : null;
            var result = new List<Vector2>();
            // In Plaza F239A0B2 every 3x3 patch touched other blanks. Only the
            // reserved room slots held encounters (a portal and a supply chest).
            var candidates = isPlaza ? PlazaRooms.FindEncounterTiles(blocks) : blocks;
            foreach (var center in candidates)
            {
                if (!FullLine(blocks, center - down, right) || !FullLine(blocks, center, right) ||
                    !FullLine(blocks, center + down, right))
                {
                    continue;
                }

                // Supply rooms can occupy an isolated 3x3 too. In Bastille 634B96A3
                // the crate blocked the center, while the portal had a clear floor.
                var position = center + new Vector2(step / 2f);
                if (!LineWalker.IsWalkable(walkable, bytesPerRow, (int)position.X, (int)position.Y))
                {
                    continue;
                }

                // Reject windows inside larger patches. Prison corridors can touch
                // the corners of a real portal room without extending its middle row.
                if (!isPlaza && (TouchesBlock(center, right, down) || TouchesBlock(center, down, right)) &&
                    !(isPrison && IsOpenPrisonRoom(center)))
                {
                    continue;
                }

                // The verified Sinkhole block has ordinary blank rows on opposite sides.
                if (isHalls && !Flanked(center, right, down) && !Flanked(center, down, right))
                {
                    continue;
                }

                result.Add(position);
            }

            // In Sinter Rift 8C75C567 the two competing rooms adjoined full
            // 3x3 blank tiles. The confirmed portal only had partial blank strips.
            if (isSinterRift && result.Count > 1 &&
                tiles.TryGetValue("Metadata/Terrain/Blank.tdtx:0-y:0", out var fill))
            {
                var cells = new HashSet<Vector2>(fill);
                bool FullBlank(Vector2 point) => FullLine(cells, point - down, right) &&
                    FullLine(cells, point, right) && FullLine(cells, point + down, right);
                var isolated = result.Where(position =>
                {
                    var point = position - new Vector2(step / 2f);
                    return !FullBlank(point + 3 * right) && !FullBlank(point - 3 * right) &&
                           !FullBlank(point + 3 * down) && !FullBlank(point - 3 * down);
                }).ToArray();
                if (isolated.Length == 1) return isolated;
            }

            return result.ToArray();

            static bool FullLine(HashSet<Vector2> set, Vector2 middle, Vector2 axis) =>
                set.Contains(middle) && set.Contains(middle - axis) && set.Contains(middle + axis);

            bool Flanked(Vector2 point, Vector2 axis, Vector2 normal) =>
                blanks != null && FullLine(blanks, point - 2 * normal, axis) && FullLine(blanks, point + 2 * normal, axis);

            bool IsOpenPrisonRoom(Vector2 point)
            {
                if (blocks.Contains(point - 2 * right) || blocks.Contains(point + 2 * right) ||
                    blocks.Contains(point - 2 * down) || blocks.Contains(point + 2 * down))
                {
                    return false;
                }

                for (var y = (int)point.Y - step; y < point.Y + 2 * step; y++)
                {
                    for (var x = (int)point.X - step; x < point.X + 2 * step; x++)
                    {
                        if (!LineWalker.IsWalkable(walkable, bytesPerRow, x, y))
                        {
                            return false;
                        }
                    }
                }

                return true;
            }

            bool TouchesBlock(Vector2 point, Vector2 axis, Vector2 normal)
            {
                for (var i = -1; i <= 1; i++)
                {
                    var offset = point + i * axis;
                    if (blocks.Contains(offset - 2 * normal) || blocks.Contains(offset + 2 * normal))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        internal void ReadArea(AreaInstance area, string runePrefix, string areaId)
        {
            // Preloads can be missed on re-entry. Read all presence flags together,
            // including late arrivals, independently of the discovery widget.
            var now = Environment.TickCount64;
            if (now >= this.nextStatCheck)
            {
                var stats = area.ReadAreaStats();
                this.nextStatCheck = now + (stats.Length == 0 ? 500 : 3000);
                this.ObserveStats(stats);
            }

            if (!this.checkedTiles && area.TgtTilesLocations.Count > 0)
            {
                this.checkedTiles = true;
                this.breachCenters = FindBreachCenters(area.TgtTilesLocations, area.GridWalkableData,
                    area.TerrainMetadata.BytesPerRow, areaId == "MapPlaza");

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

        internal void ObserveStats(GameOffsets.Objects.Components.StatArrayStruct[] stats)
        {
            bool essence = false, spirit = false, noEssences = false, noSpirits = false;
            foreach (var entry in stats)
            {
                if (entry.value <= 0) continue;
                switch ((GameStats)entry.key)
                {
                    // Bound the icon loop if a game update invalidates the stat layout.
                    case GameStats.map_contains_additional_breaches when entry.value <= 100:
                        this.additionalBreaches = entry.value;
                        break;
                    case GameStats.map_brequel_force_established_encounter:
                        this.stronghold = true;
                        this.breach = true;
                        break;
                    case GameStats.map_contains_breach:
                    case GameStats.map_atlas_node_has_breach:
                        this.breach = true;
                        break;
                    case GameStats.map_spawn_abysses:
                    case GameStats.map_num_extra_abysses:
                    case GameStats.map_atlas_node_has_abyss:
                        this.abyss = true;
                        break;
                    case GameStats.map_area_contains_rituals:
                    case GameStats.map_atlas_node_has_ritual:
                        this.ritual = true;
                        break;
                    case GameStats.map_spawn_expedition2_encounter:
                        this.runestones = true;
                        break;
                    // map_has_monoliths only permits spawns.
                    case GameStats.map_extra_monoliths:
                        essence = true;
                        break;
                    case GameStats.map_no_essences:
                        noEssences = true;
                        break;
                    case GameStats.map_spawn_extra_torment_spirits:
                    case GameStats.map_hidden_spawn_extra_torment_spirits:
                        spirit = true;
                        break;
                    case GameStats.map_disable_torment_spirits:
                        noSpirits = true;
                        break;
                }
            }

            this.essence |= essence && !noEssences;
            this.hasSpirit |= spirit && !noSpirits;
        }

        internal void ObservePreload(string path)
        {
            // PathNames strips @level. A preload proves a variant, never its multiplicity.
            if (path.StartsWith(RadarSettings.AzmeriSpiritPathPrefix, StringComparison.Ordinal) &&
                Radar.SpiritIconKey(path) is { } key)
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
            else if (IsBreachTarget(path))
            {
                this.stronghold |= path == BreachStabiliserPath;
                this.breach = true;
            }
        }

        // The sleeping scan also reports pits inferred from static scatter.
        internal void ObserveAbyss() => this.abyss = true;

        internal Dictionary<uint, (Vector2 Position, float Height)> Essences { get; } = new();

        internal void ObserveEssence(uint id, Vector2 position, float height, string? rewards)
        {
            this.essence = true;
            this.Essences[id] = (position, height);
            if (!string.IsNullOrEmpty(rewards))
            {
                this.essenceRewards[id] = rewards;
            }
        }

        internal string? RewardsFor(uint id) => this.essenceRewards.GetValueOrDefault(id);

        internal Dictionary<Vector2, float> Breaches { get; } = new();

        internal void ObserveBreach(Vector2 position, float height, bool stabiliser)
        {
            this.Breaches[position] = height;
            this.breach = true;
            this.stronghold |= stabiliser;
            (stabiliser ? this.stabilisers : this.initiators).Add(((int)position.X, (int)position.Y));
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
                        entity.TryGetComponent<Monolith>(out var monolith);
                        this.ObserveEssence(entity.Id, new Vector2(pos.X, pos.Y), crystal.TerrainHeight, monolith?.Rewards);
                    }
                }

                return;
            }

            if (IsBreachTarget(entity.Path) && entity.TryGetComponent<Render>(out var render))
            {
                var grid = render.GridPosition;
                this.ObserveBreach(new Vector2(grid.X, grid.Y), render.TerrainHeight, entity.Path == BreachStabiliserPath);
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

        internal static void ShowTooltip(string name)
        {
            var mouse = ImGui.GetMousePos();
            var tooltipSize = ImGui.CalcTextSize(name) + 2f * ImGui.GetStyle().WindowPadding;
            var tooltipPos = new Vector2(mouse.X - tooltipSize.X / 2, mouse.Y - tooltipSize.Y - 12f);
            var limit = Vector2.Max(Vector2.Zero, ImGui.GetIO().DisplaySize - tooltipSize);
            ImGui.SetNextWindowPos(Vector2.Clamp(tooltipPos, Vector2.Zero, limit));
            ImGui.SetTooltip(name);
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

            if (this.hasSpirit && this.spirits.Count == 0)
            {
                this.icons.Add((settings.AzmeriSpiritIcons[RadarSettings.UnknownSpiritKey],
                    text.T("content.unknown_spirit", "Azmeri Spirit (type unknown)")));
            }

            if (this.abyss) this.icons.Add((settings.AbyssIcons[RadarSettings.AbyssPitKey], text.T("content.abyss", "Abyss")));
            if (this.essence) this.icons.Add((settings.EssenceIcons["Essence"], text.T("content.essence", "Essences")));
            if (this.ritual) this.icons.Add((settings.RitualIcons["Ritual"], text.T("content.ritual", "Ritual")));
            if (this.runestones) this.icons.Add((settings.RunestoneIcons["Runestone Encounter"], text.T("content.runestones", "Runestones")));
            for (var i = 0; i < this.BreachCount; i++)
            {
                var name = i < this.StrongholdCount
                    ? text.T("content.breach_stronghold", "Breach Stronghold")
                    : text.T("content.breach", "Breach");
                this.icons.Add((settings.BreachIcons["Breach"], name));
            }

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
                    var details = this.essenceRewards.Count > 0 && ReferenceEquals(icon, settings.EssenceIcons["Essence"])
                        ? name + "\n" + string.Join("\n\n", this.essenceRewards.Values)
                        : name;
                    ShowTooltip(details);
                }

                pos.X += size + 4;
            }
        }
    }
}
