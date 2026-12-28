// <copyright file="GearReader.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;
    using System.Text;
    using GameHelper;
    using GameHelper.RemoteEnums;
    using GameOffsets.Natives;
    using GameOffsets.Objects.Components;
    using GameOffsets.Objects.States.InGameState;
    using Newtonsoft.Json;

    /// <summary>Reads both weapon sets and equipped gear independently of inventory panel visibility.</summary>
    internal sealed class GearReader
    {
        private static readonly Dictionary<InventoryName, string> Slots = new()
        {
            [InventoryName.BodyArmour1] = "Body Armour",
            [InventoryName.Helm1] = "Helmet",
            [InventoryName.Amulet1] = "Amulet",
            [InventoryName.Ring1] = "Ring 1",
            [InventoryName.Ring2] = "Ring 2",
            [InventoryName.Ring3] = "Ring 3",
            [InventoryName.Gloves1] = "Gloves",
            [InventoryName.Boots1] = "Boots",
            [InventoryName.Belt1] = "Belt",
            [InventoryName.Weapon1] = "Weapon 1",
            [InventoryName.Offhand1] = "Weapon 2",
            [InventoryName.Weapon2] = "Weapon 1 Swap",
            [InventoryName.Offhand2] = "Weapon 2 Swap",
        };

        // PoE2 1.0: Sockets holds six inline socket kinds and six item entity pointers.
        private const int SocketKinds = 0x18;
        private const int SocketItems = 0x30;
        private const int QualityValue = 0x18;
        private const int NameParts = 0x18;
        private const int NameText = 4;
        private const int Identified = 0x90;

        [InlineArray(32)] private struct AsciiName { private byte first; }
        [InlineArray(128)] private struct WideName { private char first; }

        private sealed record Roll(string id, int[] values,
            [property: JsonProperty(NullValueHandling = NullValueHandling.Ignore)] string[]? hiddenStats);
        // PoE2 1.0 Armour points to the immutable base row. Local affixes and quality are applied by PoB.
        private readonly record struct BaseDefences(int Evasion, int Armour, int EnergyShield, int Ward);
        private sealed record GearSample(nint Entity, nint Entry, int Revision, string Data, long RefreshAt);
        private readonly Dictionary<string, GearSample> samples = new();
        private Dictionary<string, string?> previous = new();
        private readonly Dictionary<string, string?> emitted = new();
        private readonly Dictionary<nint, (string Data, string Text)> observed = new();
        private readonly Dictionary<nint, (string Slots, nint Cell)> equipped = new();
        private nint server;
        public string Status { get; private set; } = "";
        public int SharedWeapons { get; private set; }

        internal void TrackEquipped(nint entity, string slot, nint cell) =>
            this.equipped[entity] = (slot, cell);

        internal string HoverKey(nint entity, string item)
        {
            // Recheck the cell between sync scans. An item moved into the backpack
            // can keep its entity, and two distinct rings can have identical rolls.
            if (this.equipped.TryGetValue(entity, out var worn) &&
                ReadAt(worn.Cell, out nint entry) && entry != 0 &&
                ReadAt(entry, out nint current) && current == entity)
                return $"equipped:{worn.Slots}\n{item}";

            return item;
        }

        // Use visible text only for unsupported items. Require an exact roll
        // fingerprint as well as a matching entity so a reused address cannot inherit stale text.
        internal void ObserveFallback(nint entity, string raw, string itemText)
        {
            if (this.observed.Count >= 128) this.observed.Clear();
            this.observed[entity] = (raw, itemText);
        }

        // A tooltip is only needed when the worker cannot translate the raw rolls.
        internal bool TryResolve(nint entity, string raw, out string text)
        {
            text = raw;
            if (this.observed.TryGetValue(entity, out var known) && known.Data == raw)
                text = known.Text;
            return text.Length != 0;
        }

        public Dictionary<string, string?>? Read()
        {
            this.equipped.Clear();
            var address = Core.States.InGameStateObject.CurrentAreaInstance.ServerDataObject.Address;
            if (this.server != address)
            {
                this.previous.Clear();
                this.observed.Clear();
                this.samples.Clear();
                this.server = address;
            }

            if (!Inventories(out var inventories, out var count, out var player))
            {
                this.previous.Clear();
                return null;
            }

            var snapshot = new Dictionary<string, string?>();
            var seen = 0;
            var expected = Slots.Count - 1;
            var equipped = 0;
            var now = Environment.TickCount64;
            for (var index = 0; index < count && seen < Slots.Count; index++)
            {
                if (!ReadAt(inventories.First + index * Unsafe.SizeOf<InventoryArrayStruct>(), out InventoryArrayStruct row) ||
                    !Slots.TryGetValue((InventoryName)row.InventoryId, out var slot)) continue;
                // The optional third ring may have no inventory row. Only a readable
                // empty slot can clear it, and its absence must not block other gear.
                if (row.InventoryId == (int)InventoryName.Ring3) expected = Slots.Count;
                seen++;
                if (row.InventoryPtr0 == 0 || row.InventoryPtr1 + 16 != row.InventoryPtr0 ||
                    !TrySlot(row.InventoryPtr0, out var entity, out var entry, out var revision, out var cell)) continue;
                if (entity == 0)
                {
                    this.samples.Remove(slot);
                    snapshot[slot] = null;
                    continue;
                }

                equipped++;
                this.TrackEquipped(entity, slot, cell);
                // Swaps change the entry, entity, or inventory revision. Recheck one unchanged
                // slot per scan as well, so in-place crafting that leaves all three intact is seen.
                if (!this.samples.TryGetValue(slot, out var sample) || sample.Entity != entity ||
                    sample.Entry != entry || sample.Revision != revision || now >= sample.RefreshAt)
                {
                    if (!TryDescribe(entity, out var raw, out _, out _)) continue;
                    var refresh = now + (sample == null ? seen : Slots.Count) * 500;
                    this.samples[slot] = sample = new GearSample(entity, entry, revision, raw, refresh);
                }

                if (this.TryResolve(entity, sample.Data, out var text)) snapshot[slot] = text;
            }

            // Reject incomplete inventory tables and loading screens. Accept removals only after
            // two consistent complete cell scans. A failed component read never counts as empty.
            if (seen != expected || equipped == 0 || !this.ApplyWeaponLinks(player, snapshot, out var linked))
            {
                this.equipped.Clear();
                this.previous.Clear();
                return null;
            }

            var changes = new Dictionary<string, string?>();
            foreach (var (slot, value) in snapshot)
            {
                if (this.previous.TryGetValue(slot, out var prior) && prior == value &&
                    (!this.emitted.TryGetValue(slot, out var last) || last != value))
                    changes[slot] = this.emitted[slot] = value;
            }

            this.previous = snapshot;
            this.SharedWeapons = linked;
            this.Status = $"{snapshot.Count}/{expected}";
            return changes.Count == 0 ? null : changes;
        }

        // PoE2 1.0 stores shared weapons as (destination, source) zero-based
        // inventory ids. The destination inventory itself stays empty.
        private bool ApplyWeaponLinks(nint player, Dictionary<string, string?> snapshot, out int linked)
        {
            linked = 0;
            const int linksOffset = 0x338;
            if (!ReadAt(player + linksOffset, out StdVector links) ||
                !Count<ulong>(links, 12, out var count)) return false;
            for (var i = 0; i < count; i++)
            {
                if (!ReadAt(links.First + i * 8, out ulong pair)) return false;
                var target = (InventoryName)((int)pair + 1);
                var source = (InventoryName)((int)(pair >> 32) + 1);
                if (target is not (InventoryName.Weapon1 or InventoryName.Offhand1 or InventoryName.Weapon2 or InventoryName.Offhand2))
                    continue;
                var slot = Slots[target];
                if (!snapshot.TryGetValue(slot, out var item) || item != null) continue;
                if (source is (InventoryName.Weapon1 or InventoryName.Offhand1 or InventoryName.Weapon2 or InventoryName.Offhand2)
                    && snapshot.TryGetValue(Slots[source], out var shared) && shared != null)
                {
                    snapshot[slot] = shared;
                    // A locked hand occupies one game cell but two PoB slots.
                    if (this.samples.TryGetValue(Slots[source], out var sample) &&
                        this.equipped.TryGetValue(sample.Entity, out var worn))
                        this.equipped[sample.Entity] = (worn.Slots + "|" + slot, worn.Cell);
                    linked++;
                }
                else
                    snapshot.Remove(slot);
            }

            return ReadAt(player + linksOffset, out StdVector after) &&
                after.First == links.First && after.Last == links.Last;
        }

        internal static bool Inventories(out StdVector inventories, out int count) =>
            Inventories(out inventories, out count, out _);

        private static bool Inventories(out StdVector inventories, out int count, out nint player)
        {
            player = 0;
            inventories = default;
            count = 0;
            var address = Core.States.InGameStateObject.CurrentAreaInstance.ServerDataObject.Address;
            if (Core.States.GameCurrentState != GameStateTypes.InGameState || address == 0 ||
                !ReadAt(address, out ServerDataOffsets data) || data.PlayerServerDataPtr.TotalElements(8) < 1 ||
                !ReadAt(data.PlayerServerDataPtr.First, out player) || player == 0 ||
                !ReadAt(player, out ServerDataStructure details)) return false;
            inventories = details.PlayerInventories;
            return Count<InventoryArrayStruct>(inventories, 512, out count);
        }

        private static bool TrySlot(nint address, out nint entity, out nint selected, out int revision, out nint cell)
        {
            entity = selected = cell = 0;
            revision = 0;
            if (!ReadAt(address, out InventoryStruct inv) || !Count<nint>(inv.ItemList, 16, out var cells) ||
                cells == 0 || cells != inv.TotalBoxes.X * inv.TotalBoxes.Y) return false;
            revision = inv.ServerRequestCounter;
            for (var j = 0; j < cells; j++)
            {
                if (!ReadAt(inv.ItemList.First + j * 8, out nint entry)) return false;
                if (entry == 0) continue;
                if (selected != 0 && selected != entry) return false;
                selected = entry;
                cell = inv.ItemList.First + j * 8;
            }

            return selected == 0 || (ReadAt(selected, out entity) && entity != 0);
        }

        internal static bool TryDescribe(nint entity, out string raw, out string baseName, out Rarity rarity)
        {
            raw = baseName = "";
            rarity = default;
            if (!ReadAt(entity, out ItemStruct item) || item.EntityDetailsPtr == 0 ||
                !Text(item.EntityDetailsPtr + 8, out var metadata) || !metadata.StartsWith("Metadata/Items/", StringComparison.Ordinal) ||
                !Components(entity, out var components) || !BaseName(components, out baseName) ||
                !components.TryGetValue("Mods", out var mods) || !ReadAt(mods, out ModsOffsets details) ||
                details.Details0.Rarity is < 0 or > 3) return false;
            rarity = (Rarity)details.Details0.Rarity;
            var quality = 0;
            if (components.TryGetValue("Quality", out var q) &&
                (!ReadAt(q + QualityValue, out quality) || quality is < 0 or > 100)) return false;
            var name = "";
            if (rarity == Rarity.Unique)
            {
                // Identified uniques have one complete title row instead of a rare's two parts.
                if (!ReadAt(mods + Identified, out byte identified) || identified != 1) return false;
                if (ReadAt(mods + NameParts, out StdVector unique) && unique.Last - unique.First == 16 &&
                    ReadAt(unique.First, out nint row) && row != 0 && Text(row + NameText, out var title))
                    name = title.Trim();
            }
            if (rarity == Rarity.Rare)
            {
                if (!ReadAt(mods + NameParts, out StdVector names) || names.Last - names.First != 32 ||
                    !ReadAt(names.First, out nint first) || !ReadAt(names.First + 16, out nint second) ||
                    !Text(first + NameText, out var prefix) || !Text(second + NameText, out var suffix)) return false;
                name = prefix.Trim() + " " + suffix.Trim();
            }

            var groups = details.Details0.Mods;
            var weapon = metadata.StartsWith("Metadata/Items/Weapons/", StringComparison.Ordinal);
            if (!Rolls(groups.ImplicitMods, out var implicitMods, weapon) || !Rolls(groups.ExplicitMods, out var explicitMods) ||
                !Rolls(groups.EnchantMods, out var enchantMods)) return false;

            // Reject incomplete or unidentified magic and rare items instead of comparing an empty base.
            if (rarity is Rarity.Magic or Rarity.Rare && explicitMods.Count == 0) return false;

            var runes = new List<string>();
            BaseDefences? defences = null;
            if (components.TryGetValue("Armour", out var armour) &&
                ReadAt(armour + 0x10, out nint rowPtr) && rowPtr != 0 &&
                ReadAt(rowPtr + 0x10, out BaseDefences rowData) &&
                rowData.Evasion is >= 0 and <= 10000 && rowData.Armour is >= 0 and <= 10000 &&
                rowData.EnergyShield is >= 0 and <= 10000 && rowData.Ward is >= 0 and <= 10000 &&
                rowData != default)
                defences = rowData;
            var socketCount = 0;
            if (components.TryGetValue("Sockets", out var sockets))
            {
                for (var j = 0; j < 6; j++)
                {
                    if (!ReadAt(sockets + SocketKinds + 4 * j, out int kind)) return false;
                    if (kind == 0) continue;
                    socketCount++;
                    if (!ReadAt(sockets + SocketItems + 8 * j, out nint rune)) return false;
                    if (rune == 0)
                    {
                        runes.Add("None");
                        continue;
                    }
                    if (!Components(rune, out var parts) || !BaseName(parts, out var runeName)) return false;
                    runes.Add(runeName);
                }
            }

            raw = JsonConvert.SerializeObject(new { name, baseName, metadata, rarity = rarity.ToString(), quality, implicitMods, explicitMods, enchantMods, runes, socketCount, defences });
            return true;
        }

        // PoE2 1.0 Mods.dat has four consecutive Stats.dat references starting
        // at 0x1E. Only classify a whole modifier when every roll is accounted for.
        private static string[]? HiddenWeaponStats(nint row, int count)
        {
            if (count is < 1 or > 4) return null;
            var stats = new string[count];
            for (var i = 0; i < count; i++)
            {
                if (!ReadAt(row + 0x1E + 16 * i, out nint stat) || stat == 0 ||
                    !Text(stat, out var name) || !name.StartsWith("local_weapon_implicit_hidden_", StringComparison.Ordinal))
                    return null;
                stats[i] = name;
            }

            return stats;
        }

        private static bool Rolls(StdVector vector, out List<Roll> rolls, bool weaponImplicit = false)
        {
            rolls = new();
            if (!Count<ModArrayStruct>(vector, 32, out var count)) return false;
            for (var j = 0; j < count; j++)
            {
                if (!ReadAt(vector.First + j * Unsafe.SizeOf<ModArrayStruct>(), out ModArrayStruct mod) ||
                    !Text(mod.ModsPtr, out var id) || !Count<int>(mod.Values, 16, out var length)) return false;
                var values = new int[length];
                for (var k = 0; k < length; k++)
                    if (!ReadAt(mod.Values.First + k * 4, out values[k])) return false;
                rolls.Add(new Roll(id, values, weaponImplicit ? HiddenWeaponStats(mod.ModsPtr, length) : null));
            }

            return true;
        }

        internal static bool Components(nint entity, out Dictionary<string, nint> components)
        {
            components = new();
            if (!ReadAt(entity, out ItemStruct item) || !ReadAt(item.EntityDetailsPtr, out EntityDetails details) ||
                !ReadAt(details.ComponentLookUpPtr, out ComponentLookUpStruct lookup) ||
                !Count<ComponentNameAndIndexStruct>(lookup.ComponentsNameAndIndex, 50, out var count) ||
                !Count<nint>(item.ComponentListPtr, 50, out var length)) return false;

            for (var j = 0; j < count; j++)
            {
                if (!ReadAt(lookup.ComponentsNameAndIndex.First + j * Unsafe.SizeOf<ComponentNameAndIndexStruct>(), out ComponentNameAndIndexStruct part) ||
                    !ReadAt(part.NamePtr, out AsciiName bytes)) return false;
                ReadOnlySpan<byte> buffer = bytes;
                var end = buffer.IndexOf((byte)0);
                if (end < 1) continue;
                var name = Encoding.ASCII.GetString(buffer[..end]);
                if (name is not ("Base" or "Mods" or "Quality" or "Sockets" or "SkillGem" or "Armour")) continue;
                if (part.Index < 0 || part.Index >= length ||
                    !ReadAt(item.ComponentListPtr.First + 8 * part.Index, out nint component) ||
                    !ReadAt(component, out ComponentHeader header) || header.EntityPtr != entity) return false;
                components[name] = component;
            }

            return true;
        }

        internal static bool BaseName(Dictionary<string, nint> components, out string name)
        {
            name = "";
            if (!components.TryGetValue("Base", out var address) || !ReadAt(address, out BaseOffsets data) ||
                data.DisplayNameRowPtr == 0 ||
                !ReadAt(data.DisplayNameRowPtr + BaseOffsets.DisplayNameOffset, out StdWString display) ||
                display.Length is <= 0 or >= 128 || display.Length > display.Capacity) return false;

            // MSVC stores up to seven UTF-16 characters inline, including names
            // like Emerald. Only longer buffers hold a pointer to the text.
            if (display.Capacity < 8)
            {
                var inline = MemoryMarshal.Cast<StdWString, char>(new ReadOnlySpan<StdWString>(in display));
                name = new string(inline[..display.Length]);
            }
            else
            {
                if (!ReadAt(display.Buffer, out WideName buffer)) return false;
                name = new string(buffer[..display.Length]);
            }

            return !name.Contains('\0');
        }

        internal static bool Text(nint field, out string value)
        {
            value = "";
            if (!ReadAt(field, out nint ptr) || !ReadAt(ptr, out WideName data)) return false;
            ReadOnlySpan<char> chars = data;
            var end = chars.IndexOf('\0');
            if (end <= 0) return false;
            value = new string(chars[..end]);
            return true;
        }

        internal static bool Count<T>(StdVector v, int maximum, out int count) where T : unmanaged
        {
            var bytes = v.Last - v.First;
            count = (int)v.TotalElements(Unsafe.SizeOf<T>());
            return bytes >= 0 && bytes <= maximum * Unsafe.SizeOf<T>() && bytes % Unsafe.SizeOf<T>() == 0 &&
                (bytes == 0 || v.First != 0) && v.Last <= v.End;
        }

        internal static bool ReadAt<T>(nint address, out T value) where T : unmanaged =>
            Core.Process.TryRead(address, out value);
    }
}
