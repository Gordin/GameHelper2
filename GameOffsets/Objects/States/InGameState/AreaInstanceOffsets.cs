namespace GameOffsets.Objects.States.InGameState
{
    using System;
    using System.Runtime.InteropServices;
    using Natives;

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct AreaInstanceOffsets
    {
        public const int ContentTagsOffset = 0x110;
        public const int MapModsOffset = 0x168;

        [FieldOffset(ContentTagsOffset)] public StdVector ContentTags; // int32 tags
        [FieldOffset(0x148)] public StdVector AreaStats; // int32 stat id/value pairs
        [FieldOffset(MapModsOffset)] public StdVector MapMods; // int32 stat id/value pairs
        [FieldOffset(0x0CC)] public byte CurrentAreaLevel;
        [FieldOffset(0x12C)] public uint CurrentAreaHash;
        [FieldOffset(0x4CC)] public uint GenerationSeed;
        [FieldOffset(0x4D8)] public StdVector GraphRegions; // 0x98-byte region records
        // Env which are activated. Keys can be found in Environments.dat file.
        [FieldOffset(0x508)] public StdVector Environments; // EnvironmentStruct
        [FieldOffset(0x5C8)] public LocalPlayerStruct PlayerInfo;
        [FieldOffset(0x750)] public EntityListStruct Entities;
        [FieldOffset(0x940)] public TerrainStruct TerrainMetadata;
    }

    // Each region stores its bounds followed by an Environments.dat row index.
    [StructLayout(LayoutKind.Explicit, Pack = 1, Size = 0x14)]
    public struct EnvironmentStruct
    {
        [FieldOffset(0x10)] public ushort Key;
    }

    public static class AreaInstanceConstants
    {
        // should be few points less than the real value (200)
        // real value manually calculating by checking when entity leave the bubble.
        // BTW real value is different for different entity types.
        // Updating it to 150 to remove false positive.
        public const int NETWORK_BUBBLE_RADIUS = 150;
    }

    public static class EntityFilter
    {
        public static Func<EntityNodeKey, bool> IgnoreVisualsAndDecorations = param =>
        {
            // from the game code
            //     if (0x3fffffff < *(uint *)(lVar1 + 0x60)) {}
            //     CMP    dword ptr [RSI + 0x60],0x40000000
            return param.id < 0x40000000;
        };
    }

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct LocalPlayerStruct
    {
        [FieldOffset(0x00)] public IntPtr ServerDataPtr;
        [FieldOffset(0x20)] public IntPtr LocalPlayerPtr;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct EntityListStruct
    {
        public StdMap AwakeEntities;
        public StdMap SleepingEntities;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct EntityNodeKey
    {
        public uint id;
        public int pad_0x24;

        public override string ToString()
        {
            return $"id: {this.id}";
        }

        public override bool Equals(object? ob)
        {
            if (ob is EntityNodeKey c)
            {
                return this.id == c.id;
            }

            return false;
        }

        public override int GetHashCode()
        {
            return this.id.GetHashCode();
        }

        public static bool operator ==(EntityNodeKey left, EntityNodeKey right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(EntityNodeKey left, EntityNodeKey right)
        {
            return !(left == right);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct EntityNodeValue
    {
        public IntPtr EntityPtr;
        // public int pad_0x30;

        public override string ToString()
        {
            return $"EntityPtr: {this.EntityPtr.ToInt64():X}";
        }
    }

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct TerrainStruct
    {
        //[FieldOffset(0x08)] public IntPtr Unknown0;
        [FieldOffset(0x18)] public StdTuple2D<long> TotalTiles;

        [FieldOffset(0x28)] public StdVector TileDetailsPtr; // TileStructure

        //[FieldOffset(0x40)] public StdTuple2D<long> TotalTilesPlusOne;
        //[FieldOffset(0x50)] public StdVector Unknown1;
        //[FieldOffset(0x68)] public StdVector Unknown2;


        //[FieldOffset(0x8C)] public StdTuple2D<int> TotalTilesAgain;
        [FieldOffset(0xD0)] public StdVector GridWalkableData;
        [FieldOffset(0xE8)] public StdVector GridLandscapeData;
        [FieldOffset(0x130)] public int BytesPerRow; // for walkable/landscape data.
        [FieldOffset(0x134)] public short TileHeightMultiplier;
        public static float TileHeightFinalMultiplier = 7.8125f;
    }

    [StructLayout(LayoutKind.Explicit, Pack = 1, Size = 0x38)]
    public struct TileStructure
    {
        [FieldOffset(0x0)] public IntPtr SubTileDetailsPtr; // SubTileStruct
        [FieldOffset(0x8)] public IntPtr TgtFilePtr; // TgtFileStruct
        [FieldOffset(0x30)] public short TileHeight;
        [FieldOffset(0x34)] public byte tileIdX;
        [FieldOffset(0x35)] public byte tileIdY;
        [FieldOffset(0x36)] public byte RotationSelector;
        
        public static int TileToGridConversion = 0x17;
        public static float TileToWorldConversion = 250f;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct SubTileStruct
    {
        // tile used to be 23x23 subtiles but now they compressed the array so it's variable length.
        public StdVector SubTileHeight;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct TgtFileStruct
    {
        public IntPtr Vtable;
        public StdWString TgtPath;
        //public int Unknown0;
        //public int Unknown1;
        //public IntPtr TgtDetailPtr; // TgtDetailStruct
        //public int Unknown2;
        //public int Unknown3;
        //public int Unknown4;
    }

    //[StructLayout(LayoutKind.Explicit, Pack = 1)]
    //public struct TgtDetailStruct
    //{
    //    [FieldOffset(0x00)] public StdWString name;
    //}
}
