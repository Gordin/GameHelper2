namespace GameOffsets.Objects.Components
{
    using System.Runtime.InteropServices;

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct PositionedOffsets
    {
        // Int32 grid X/Y. Read on demand to avoid enlarging every per-frame component read.
        public const int GridPositionOffset = 0x44C;

        [FieldOffset(0x000)] public ComponentHeader Header;
        [FieldOffset(0x1E0)] public byte Reaction;
    }
}
