// <copyright file="AtlasNodeOffsets.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameOffsets.Objects.UiElement
{
    using System;
    using System.Runtime.InteropServices;
    using GameOffsets.Natives;

    /// <summary>Atlas map-node widget layout (not region-action buttons).</summary>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct AtlasNodeOffsets
    {
        public const int DataOffset = 0x60;
        public const int PlayerHideoutOffset = 0x3D8;
        // FUN_140cc0ab0 sets node flag bit 20 and stores the localized Rite-mod text child here.
        public const int RitualModsChildOffset = 0x420;
        // The inline data overlaps the widget fields, including the atlas-wide grid at +0x348.
        [FieldOffset(DataOffset)] public AtlasNodeDataOffsets Data;
        [FieldOffset(0x348)] public StdTuple2D<int> GridPosition;
        [FieldOffset(0x388)] public StdVector ContentVector;
        [FieldOffset(0x3A0)] public AtlasBadgeRange BadgeVector;
    }

    /// <summary>PlayerAtlasHideout widget fields relative to PlayerHideoutOffset.</summary>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct AtlasPlayerHideoutOffsets
    {
        [FieldOffset(0x00)] public StdWString Owner;
        [FieldOffset(0x20)] public IntPtr RewardRow;
    }

    /// <summary>EndgamePlayerHideoutRewards.dat row.</summary>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct AtlasHideoutRewardOffsets
    {
        [FieldOffset(0x08)] public short Key;
        [FieldOffset(0x1E)] public IntPtr Name;
    }

    /// <summary>Known begin/end portion of the persistent badge byte vector.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct AtlasBadgeRange
    {
        public IntPtr Begin;
        public IntPtr End;
    }

    /// <summary>Node data relative to widget + 0x60.</summary>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct AtlasNodeDataOffsets
    {
        [FieldOffset(0x2B0)] public IntPtr MapDataPtr;
        [FieldOffset(0x2C0)] public IntPtr WorldAreasRowPtr;
        [FieldOffset(0x2C8)] public IntPtr WorldAreasTablePtr;
        [FieldOffset(0x2D8)] public IntPtr AtlasRowPtr;
        [FieldOffset(0x2F6)] public byte BiomeId;
        [FieldOffset(0x2F7)] public byte StatusBits;
    }
}
