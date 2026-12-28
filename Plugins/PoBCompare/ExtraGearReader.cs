// <copyright file="ExtraGearReader.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using GameHelper.RemoteEnums;
    using GameOffsets.Objects.States.InGameState;
    using static PoBCompare.GearReader;

    /// <summary>Reads the shared flask and charm grid and the Assassin's coin inventory.</summary>
    internal sealed class ExtraGearReader
    {
        // PoE2 1.0. PoB models the first two cells of the four-cell AssassinCoins grid.
        private const int AssassinCoins = 96;
        private static readonly string[] BeltSlots =
            ["Flask 1", "Flask 2", "Charm 1", "Charm 2", "Charm 3", "Charm 4", "Charm 5", "Charm 6"];
        private static readonly string[] CoinSlots = ["Prospero's Coin 1", "Prospero's Coin 2"];

        private readonly Dictionary<string, string?> emitted = new();
        private Dictionary<string, (nint Cell, nint Entity, string? Value)> previous = new();
        public string Status { get; private set; } = "";

        public Dictionary<string, string?>? Read(GearReader gear)
        {
            if (!Inventories(out var rows, out var count))
            {
                this.previous.Clear();
                this.Status = "";
                return null;
            }

            var snapshot = new Dictionary<string, (nint Cell, nint Entity, string? Value)>();
            var available = 0;
            for (var i = 0; i < count; i++)
            {
                if (!ReadAt(rows.First + i * Unsafe.SizeOf<InventoryArrayStruct>(), out InventoryArrayStruct row)) break;
                var belt = row.InventoryId == (int)InventoryName.Flask1;
                if (!belt && row.InventoryId != AssassinCoins) continue;
                var slots = belt ? BeltSlots : CoinSlots;
                available += slots.Length;
                var address = row.InventoryPtr0;
                if (address != 0 && row.InventoryPtr1 + 16 == address)
                    ReadGrid(gear, address, slots, belt ? 8 : 4, belt ? 2 : 1, snapshot);
                if (available == BeltSlots.Length + CoinSlots.Length) break;
            }

            var changes = new Dictionary<string, string?>();
            foreach (var (slot, sample) in snapshot)
            {
                if (sample.Entity != 0) gear.TrackEquipped(sample.Entity, slot, sample.Cell);
                if (this.previous.TryGetValue(slot, out var prior) && prior == sample &&
                    (!this.emitted.TryGetValue(slot, out var last) || last != sample.Value))
                    changes[slot] = this.emitted[slot] = sample.Value;
            }

            this.previous = snapshot;
            this.Status = $"{snapshot.Count}/{available}";
            return changes.Count == 0 ? null : changes;
        }

        private static void ReadGrid(GearReader gear, nint address, string[] slots, int width, int height,
            Dictionary<string, (nint Cell, nint Entity, string? Value)> snapshot)
        {
            if (!ReadAt(address, out InventoryStruct inv) || inv.TotalBoxes.X != width || inv.TotalBoxes.Y != height ||
                !Count<nint>(inv.ItemList, width * height, out var cells) || cells != width * height) return;

            for (var x = 0; x < slots.Length; x++)
            {
                var cell = inv.ItemList.First + x * 8;
                if (!ReadAt(cell, out nint entry)) continue;
                // Flasks occupy two rows. A partial update must never look like a removal.
                var flask = height == 2 && x < 2;
                if (flask && (!ReadAt(cell + width * 8, out nint lower) || lower != entry)) continue;
                if (entry == 0)
                {
                    snapshot[slots[x]] = (cell, 0, null);
                    continue;
                }

                if (!ReadAt(entry, out InventoryItemStruct item) || item.Item == 0 ||
                    item.SlotStart.X != x || item.SlotStart.Y != 0 || item.SlotEnd.X != x + 1 ||
                    item.SlotEnd.Y != (flask ? 2 : 1) ||
                    !TryDescribe(item.Item, out var raw, out _, out _) ||
                    !gear.TryResolve(item.Item, raw, out var value)) continue;
                snapshot[slots[x]] = (cell, item.Item, value);
            }

            if (!ReadAt(address, out InventoryStruct after) || inv.ServerRequestCounter != after.ServerRequestCounter ||
                inv.ItemList.First != after.ItemList.First || inv.ItemList.Last != after.ItemList.Last)
            {
                foreach (var slot in slots) snapshot.Remove(slot);
            }
        }
    }
}
