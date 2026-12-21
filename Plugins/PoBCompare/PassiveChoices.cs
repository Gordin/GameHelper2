// <copyright file="PassiveChoices.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System.Collections.Generic;
    using GameHelper;
    using GameOffsets.Natives;

    /// <summary>Reads the selected effects for attribute, ascendancy and quest nodes.</summary>
    internal static class PassiveChoices
    {
        // PoE2 1.0 stores sorted (ushort node hash, ushort effect hash) pairs.
        private const int ChoicesOffset = 0x1E8;

        internal static bool TryRead(nint tree, out Dictionary<int, string> attributes, out Dictionary<int, int> variants)
        {
            attributes = new();
            variants = new();
            if (tree == 0 || !Core.Process.TryRead(tree + ChoicesOffset, out StdVector choices))
                return false;

            var bytes = choices.TotalElements(1);
            if (bytes is < 0 or > 1024 || bytes % sizeof(uint) != 0 ||
                choices.First < 0 || choices.Last > choices.End || (bytes > 0 && choices.First == 0))
                return false;

            var previous = -1;
            for (var address = choices.First; address < choices.Last; address += sizeof(uint))
            {
                if (!Core.Process.TryRead(address, out uint pair))
                    return false;

                var node = (int)(pair & 0xFFFF);
                var effect = (int)(pair >> 16);
                if (node <= previous)
                    return false;
                previous = node;

                // Generic attribute hashes are shared across travel nodes. PoB
                // represents those by attribute name and other choices by hash.
                switch (effect)
                {
                    case 26297: attributes.Add(node, "Strength"); break;
                    case 14927: attributes.Add(node, "Dexterity"); break;
                    case 57022: attributes.Add(node, "Intelligence"); break;
                    default: variants.Add(node, effect); break;
                }
            }

            return Core.Process.TryRead(tree + ChoicesOffset, out StdVector after) &&
                   choices.First == after.First && choices.Last == after.Last;
        }
    }
}
