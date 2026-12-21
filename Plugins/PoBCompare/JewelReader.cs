// <copyright file="JewelReader.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System.Collections.Generic;
    using System.Globalization;
    using System.Runtime.CompilerServices;
    using GameHelper.RemoteEnums;
    using GameOffsets.Objects.States.InGameState;
    using static PoBCompare.GearReader;

    /// <summary>Reads passive jewels by inventory X. PoB maps X to a node using its own tree version.</summary>
    internal sealed class JewelReader
    {
        private const int BatchSize = 8;
        [InlineArray(BatchSize)] private struct Batch { private nint first; }

        private readonly Dictionary<int, string?> emitted = new();
        private Dictionary<int, string?> previous = new();
        private nint previousInventory;

        public string Status { get; private set; } = "";

        public Dictionary<string, string?>? Read(GearReader gear)
        {
            if (!TryReadInventory(gear, out var address, out var snapshot, out var occupied, out var readable))
            {
                this.previous.Clear();
                this.Status = "";
                return null;
            }

            if (address != this.previousInventory)
            {
                this.previousInventory = address;
                this.previous.Clear();
            }

            // Only confirmed empty cells clear a socket. Missing entries mean that
            // an item was present but could not be described safely.
            this.Status = $"{readable} / {occupied}";
            var changes = new Dictionary<string, string?>();
            foreach (var (index, value) in snapshot)
            {
                if (this.previous.TryGetValue(index, out var prior) && prior == value &&
                    (!this.emitted.TryGetValue(index, out var last) || last != value))
                    changes[index.ToString(CultureInfo.InvariantCulture)] = this.emitted[index] = value;
            }

            this.previous = snapshot;
            return changes.Count == 0 ? null : changes;
        }

        private static bool TryReadInventory(GearReader gear, out nint address, out Dictionary<int, string?> snapshot,
            out int occupied, out int readable)
        {
            address = 0;
            snapshot = new();
            occupied = readable = 0;
            if (!Inventories(out var inventories, out var count)) return false;
            for (var i = 0; i < count; i++)
            {
                if (!ReadAt(inventories.First + i * Unsafe.SizeOf<InventoryArrayStruct>(), out InventoryArrayStruct row))
                    return false;
                if (row.InventoryId != (int)InventoryName.PassiveJewels1) continue;
                address = row.InventoryPtr0;
                if (address == 0 || row.InventoryPtr1 + 16 != address) return false;
                break;
            }

            if (address == 0 || !ReadAt(address, out InventoryStruct inv) || inv.TotalBoxes.Y != 1 ||
                !Count<nint>(inv.ItemList, 256, out var cells) || cells == 0 || cells != inv.TotalBoxes.X) return false;

            Batch batch = default;
            for (var x = 0; x < cells; x++)
            {
                var location = inv.ItemList.First + x * 8;
                nint entry;
                if (x < cells - cells % BatchSize)
                {
                    if (x % BatchSize == 0 && !ReadAt(location, out batch)) return false;
                    entry = batch[x % BatchSize];
                }
                else if (!ReadAt(location, out entry)) return false;

                if (entry == 0)
                {
                    snapshot[x] = null;
                    continue;
                }

                occupied++;
                if (!ReadAt(entry, out InventoryItemStruct item) || item.Item == 0 ||
                    item.SlotStart.X != x || item.SlotStart.Y != 0 || item.SlotEnd.X != x + 1 || item.SlotEnd.Y != 1 ||
                    !TryDescribe(item.Item, out var raw, out _, out var rarity)) continue;
                if (!gear.TryResolve(item.Item, raw, rarity, out var value)) continue;
                snapshot[x] = value;
                readable++;
            }

            return ReadAt(address, out InventoryStruct after) && inv.ServerRequestCounter == after.ServerRequestCounter &&
                   inv.ItemList.First == after.ItemList.First && inv.ItemList.Last == after.ItemList.Last;
        }
    }
}
