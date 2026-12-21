// <copyright file="SkillReader.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;
    using GameHelper;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.Components;
    using GameOffsets.Natives;
    using GameOffsets.Objects.States.InGameState;
    using Newtonsoft.Json;
    using static PoBCompare.GearReader;

    /// <summary>Reads actual gems, independent of the skills panel and active weapon set.</summary>
    internal sealed class SkillReader
    {
        // Live PoE2 inventories (the older InventoryName.SkillSlots1 enum does not match).
        // Each socket holds an item entity, not an inventory cell. SkillGem gives the
        // intrinsic level, unlike Actor skills which may include bonuses from equipment.
        private const int NormalSkills = 47;
        private const int WeaponSkills = 75;
        private const int AscendancySkills = 76;
        private const int GemLevel = 0x24;
        private const int WeaponSetMask = 0x38;
        private const int GemQuality = 0x18;
        private const int SocketKindsOffset = 0x18;
        private const int SocketItemsOffset = 0x30;

        private sealed record Gem(string gemId, int level, int quality);
        private sealed record Group(string gemId, int level, int quality, bool granted, List<Gem> supports,
            int? setMask, int? activeMask, int[]? reservations, string? grantSource);

        // Server-side configuration persists when a buff temporarily disappears.
        // Normal socket skill IDs use 0x86, the inventory index, then the subskill ID.
        private const int SkillSettings = 0x7AC0;
        [StructLayout(LayoutKind.Explicit, Size = 0x44)]
        private struct SkillSetting
        {
            [FieldOffset(0)] public uint Id;
            [FieldOffset(0xA)] public byte Assignment;
            [FieldOffset(0xB)] public byte Set1;
            [FieldOffset(0xC)] public byte Set2;
            [FieldOffset(0xD)] public byte Set3;
        }

        private static Dictionary<int, SkillSetting>? ReadActivation()
        {
            var address = Core.States.InGameStateObject.CurrentAreaInstance.ServerDataObject.Address;
            if (!ReadAt(address, out ServerDataOffsets server) ||
                !Count<nint>(server.PlayerServerDataPtr, 16, out var players) || players == 0 ||
                !ReadAt(server.PlayerServerDataPtr.First, out nint player) || player == 0 ||
                !ReadAt(player + SkillSettings, out StdVector vector) ||
                !Count<SkillSetting>(vector, 256, out var count)) return null;

            var result = new Dictionary<int, SkillSetting>();
            for (var i = 0; i < count; i++)
            {
                if (!ReadAt(vector.First + i * Unsafe.SizeOf<SkillSetting>(), out SkillSetting setting)) return null;
                if ((setting.Id & 0xFF00FFFF) != 0x86000000 || setting.Assignment > 7) continue;
                var index = (int)(setting.Id >> 16) & 0xFF;
                if (!result.TryAdd(index, setting)) return null;
            }

            return ReadAt(player + SkillSettings, out StdVector after) &&
                after.First == vector.First && after.Last == vector.Last ? result : null;
        }

        private string? pending;
        private string? emitted;
        public string Status { get; private set; } = "";
        public int? WeaponSet { get; private set; }

        public object? Read()
        {
            var groups = new List<Group>();
            if (Core.States.GameCurrentState != GameStateTypes.InGameState || !Snapshot(groups))
            {
                this.pending = null;
                this.Status = "";
                this.WeaponSet = null;
                return null;
            }

            // Inventory changes can transiently expose empty sockets. Only a second
            // complete, identical sample can replace the last known configuration.
            var player = Core.States.InGameStateObject.CurrentAreaInstance.Player;
            int? weaponSet = player.TryGetComponent<Stats>(out var stats) && stats.CurrentWeaponIndex is >= 0 and <= 2
                ? stats.CurrentWeaponIndex + 1 : null;
            var snapshot = new { complete = true, groups, weaponSet };
            var fingerprint = JsonConvert.SerializeObject(snapshot);
            if (fingerprint != this.pending)
            {
                this.pending = fingerprint;
                return null;
            }

            var sockets = 0;
            foreach (var group in groups) sockets += group.supports.Count;
            this.Status = $"{groups.Count} / {sockets}";
            this.WeaponSet = weaponSet;
            if (this.emitted == fingerprint) return null;
            this.emitted = fingerprint;
            return snapshot;
        }

        private static bool Snapshot(List<Group> groups)
        {
            if (!Inventories(out var inventories, out var count)) return false;
            var activation = ReadActivation();
            var found = new HashSet<int>();
            for (var i = 0; i < count && found.Count < 3; i++)
            {
                if (!ReadAt(inventories.First + i * Unsafe.SizeOf<InventoryArrayStruct>(), out InventoryArrayStruct row)) return false;
                if (row.InventoryId is not (NormalSkills or WeaponSkills or AscendancySkills)) continue;
                if (!found.Add(row.InventoryId) || row.InventoryPtr0 == 0 || row.InventoryPtr1 + 16 != row.InventoryPtr0 ||
                    !ReadAt(row.InventoryPtr0, out InventoryStruct inv) || !Count<nint>(inv.ItemList, 32, out var slots) ||
                    slots != inv.TotalBoxes.X * inv.TotalBoxes.Y || inv.TotalBoxes.X <= 0) return false;

                for (var j = 0; j < slots; j++)
                {
                    if (!ReadAt(inv.ItemList.First + j * 8, out nint cell)) return false;
                    if (cell == 0) continue;
                    if (!ReadAt(cell, out InventoryItemStruct entry) ||
                        entry.SlotStart.X != j % inv.TotalBoxes.X || entry.SlotStart.Y != j / inv.TotalBoxes.X ||
                        !TryGem(entry.Item, out var active, out var sockets, out var skill) || sockets == 0) return false;
                    if (active.gemId.EndsWith("/SkillGemUnusable", StringComparison.Ordinal) ||
                        active.gemId.EndsWith("/SkillGemPlayerDefaultUnarmed", StringComparison.Ordinal)) continue;

                    var supports = new List<Gem>();
                    for (var n = 0; n < 6; n++)
                    {
                        if (!ReadAt(sockets + SocketKindsOffset + n * 4, out int kind) ||
                            !ReadAt(sockets + SocketItemsOffset + n * 8, out nint entity)) return false;
                        if (entity == 0) continue;
                        if (kind == 0 || !TryGem(entity, out var gem, out _, out _)) return false;
                        supports.Add(gem);
                    }

                    // Granted gems follow their source weapon. Normal gems use
                    // the player's assignment, independent of eligible weapons.
                    int? mask = null;
                    int? activeMask = null;
                    int[]? reservations = null;
                    if (row.InventoryId == NormalSkills)
                    {
                        if (activation != null && activation.TryGetValue(j, out var state))
                        {
                            mask = state.Assignment;
                            // Persistent summon settings use these bytes as requested counts.
                            // Preserve the per-set values until PoB identifies the gem type.
                            if (state.Set1 <= 100 && state.Set2 <= 100)
                                reservations = [state.Set1, state.Set2];
                            if (state.Set1 <= 1 && state.Set2 <= 1 && state.Set3 <= 1)
                                activeMask = state.Set1 | (state.Set2 << 1) | (state.Set3 << 2);
                        }
                    }
                    else if (ReadAt(skill + WeaponSetMask, out int bits) && bits is >= 1 and <= 7)
                    {
                        mask = bits;
                    }
                    var source = row.InventoryId == WeaponSkills ? "weapon" : row.InventoryId == AscendancySkills ? "tree" : null;
                    groups.Add(new Group(active.gemId, active.level, active.quality, source != null, supports, mask,
                        activeMask, reservations, source));
                }
            }

            // An empty skill inventory can indicate a character or area transition.
            return found.Count == 3 && groups.Exists(g => !g.granted);
        }

        private static bool TryGem(nint item, out Gem gem, out nint sockets, out nint skill)
        {
            gem = null!;
            sockets = 0;
            skill = 0;
            if (item == 0 || !ReadAt(item, out ItemStruct entity) || entity.EntityDetailsPtr == 0 ||
                !Text(entity.EntityDetailsPtr + 8, out var id) ||
                !(id.StartsWith("Metadata/Items/Gems/", StringComparison.Ordinal) ||
                  id.StartsWith("Metadata/Items/Gem/", StringComparison.Ordinal)) ||
                !Components(item, out var parts) || !parts.TryGetValue("SkillGem", out skill) ||
                !parts.TryGetValue("Quality", out var q) ||
                !ReadAt(skill + GemLevel, out int level) || level is < 1 or > 100 ||
                !ReadAt(q + GemQuality, out int quality) || quality is < 0 or > 100) return false;

            parts.TryGetValue("Sockets", out sockets);
            gem = new Gem(id, level, quality);
            return true;
        }
    }
}
