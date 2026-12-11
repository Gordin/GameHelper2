namespace GameOffsets.Objects.Components
{
    using System;
    using System.Runtime.InteropServices;

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct AnimatedOffsets
    {
        [FieldOffset(0x0000)] public ComponentHeader Header;
        [FieldOffset(0x0280)] public IntPtr AnimatedEntityPtr;

        [FieldOffset(0x0440)] public IntPtr ModelPtr;
    }

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct AnimatedModelOffsets
    {
        [FieldOffset(0x18)] public IntPtr FileRecordPtr;
    }
}
