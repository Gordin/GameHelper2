namespace GameOffsets.Objects.States
{
    using System;
    using System.Runtime.InteropServices;

    // Ghidra function ref: search for "Abnormal disconnect: "
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct InGameStateOffset
    {
        [FieldOffset(0x290)] public IntPtr AreaInstanceData; // contains area level
        [FieldOffset(0x328)] public IntPtr WorldData; // contains area name
        [FieldOffset(0x2F0)] public IntPtr MouseOverHostPtr;
        [FieldOffset(0x300)] public IntPtr InputStatePtr;
        [FieldOffset(0x308)] public IntPtr GameUiPtr; // Active keyboard or controller widget.
    }

    // Pointer chain to the "MouseOver" entity (the TRUE entity currently under the cursor,
    // monsters included). PoE2 1.0:
    //   host = ReadPtr(InGameState + 0x2F0)
    //   sub  = ReadPtr(host        + 0x3F0)
    //   ent  = ReadPtr(sub         + 0xA8)   // 0 when nothing hovered
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct MouseOverHostStruct
    {
        [FieldOffset(0x3F0)] public IntPtr MouseOverSubPtr;
    }

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct MouseOverSubStruct
    {
        [FieldOffset(0xA8)] public IntPtr EntityPtr; // 0 when nothing hovered
    }
    
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct InputStateOffsets
    {
        // FUN_141115af0 stores the mode used to construct the active UI (0 keyboard, 1 controller).
        [FieldOffset(0x290)] public byte Mode;
    }
}
