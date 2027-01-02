// <copyright file="PassiveReader.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using GameHelper;
    using GameHelper.RemoteEnums;
    using GameOffsets.Natives;
    using GameOffsets.Objects.States.InGameState;
    using Newtonsoft.Json;
    using static PoBCompare.GearReader;

    /// <summary>Reads allocated passives and their choices from the server player, even with the tree closed.</summary>
    internal sealed class PassiveReader
    {
        private const int PlayerTree = 0x7910;
        private const int Allocations = 0x1B8;
        private const int BatchSize = 8;

        [InlineArray(BatchSize)] private struct Batch { private uint first; }

        private string? pending;
        private string? emitted;
        private nint pendingTree;
        public string Status { get; private set; } = "";

        /// <summary>Why the last read gave no tree, or empty after a valid read.</summary>
        public string Problem { get; private set; } = "";

        public object? Read()
        {
            var address = Core.States.InGameStateObject.CurrentAreaInstance.ServerDataObject.Address;
            nint tree = 0, self = 0;
            int[] hashes = [];
            Dictionary<int, int> specialisations = [], variants = [];
            Dictionary<int, string> attributes = [];
            var detail = "";
            // The steps are named so that a game patch can be told apart from a loading screen.
            var problem =
                Core.States.GameCurrentState != GameStateTypes.InGameState || address == 0 ? "not in game" :
                !ReadAt(address, out ServerDataOffsets server) ||
                !Count<nint>(server.PlayerServerDataPtr, 16, out var players) || players == 0 ||
                !ReadAt(server.PlayerServerDataPtr.First, out nint player) || player == 0 ? "no server player" :
                !ReadAt(player + PlayerTree, out tree) || tree == 0 ? "no tree pointer" :
                !ReadAt(tree + 8, out self) || self != tree ? $"tree check {self - tree:X}" :
                !TryAllocations(tree, out hashes, out specialisations, out detail) ? "allocations " + detail :
                !PassiveChoices.TryRead(tree, out attributes, out variants) ? "choices" :
                Missing(hashes, attributes.Keys) is { } attribute ? $"attribute {attribute} not allocated" :
                Missing(hashes, variants.Keys) is { } variant ? $"choice {variant} not allocated" : "";
            this.Problem = problem;
            if (problem.Length > 0)
            {
                this.pending = null;
                this.Status = "";
                return null;
            }

            var snapshot = new { complete = true, hashes, specialisations, attributes, variants };
            var fingerprint = JsonConvert.SerializeObject(snapshot);
            // Allocation and choice vectors update independently. Require two complete
            // identical samples on the same player tree before publishing a replacement.
            if (this.pendingTree != tree || this.pending != fingerprint)
            {
                this.pendingTree = tree;
                this.pending = fingerprint;
                return null;
            }

            this.Status = $"{hashes.Length} / {attributes.Count + variants.Count}";
            if (this.emitted == fingerprint) return null;
            this.emitted = fingerprint;
            return snapshot;
        }

        private static int? Missing(int[] hashes, IEnumerable<int> keys)
        {
            foreach (var key in keys)
                if (Array.BinarySearch(hashes, key) < 0) return key;
            return null;
        }

        private static bool TryAllocations(nint tree, out int[] hashes, out Dictionary<int, int> specialisations, out string problem)
        {
            problem = "vector";
            hashes = [];
            specialisations = new();
            if (!ReadAt(tree + Allocations, out StdVector vector) ||
                !Count<uint>(vector, 512, out var count) || count == 0) return false;

            problem = "read";
            hashes = new int[count];
            Batch batch = default;
            for (var i = 0; i < count; i++)
            {
                var address = vector.First + i * sizeof(uint);
                uint row;
                if (i < count - count % BatchSize)
                {
                    if (i % BatchSize == 0 && !ReadAt(address, out batch)) return false;
                    row = batch[i % BatchSize];
                }
                else if (!ReadAt(address, out row)) return false;

                // Server records are sorted by graph ID. The last byte contains
                // uninitialised padding and must never affect the fingerprint.
                var hash = (int)(row & 0xFFFF);
                var set = (int)((row >> 16) & 0xFF);
                if (set > 3 || (i > 0 && hash <= hashes[i - 1]))
                {
                    problem = $"record {i} of {count}: {row:X8} after {(i > 0 ? hashes[i - 1] : 0)}";
                    return false;
                }

                hashes[i] = hash;
                if (set != 0) specialisations.Add(hash, set);
            }

            problem = "changed while reading";
            return ReadAt(tree + Allocations, out StdVector after) &&
                   vector.First == after.First && vector.Last == after.Last;
        }
    }
}
