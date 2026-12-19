// <copyright file="Monolith.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameOffsets.Objects.Components
{
    using System;
    using System.Runtime.InteropServices;
    using GameOffsets.Natives;

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct MonolithOffsets
    {
        [FieldOffset(0)] public ComponentHeader Header;
        [FieldOffset(0xC8)] public StdVector Essences;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct EssenceReference
    {
        public IntPtr Row;
        public IntPtr Table;

        // Essences.dat starts with a BaseItemTypes reference.
        public const int BaseItemNameOffset = 0x20;
    }
}
