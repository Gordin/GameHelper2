namespace GameOffsets.Objects.States.InGameState
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>
    ///     All offsets over here are UiElements.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct ImportantUiElementsOffsets
    {
        [FieldOffset(0x668)] public IntPtr ChatParentPtr;
        [FieldOffset(0x710)] public IntPtr LeftPanelPtr;
        [FieldOffset(0x718)] public IntPtr RightPanelPtr;
        [FieldOffset(0x770)] public IntPtr PassiveSkillTreePanel;
        [FieldOffset(0x7B0)] public IntPtr GemcuttingPanelPtr;
        [FieldOffset(0x7B8)] public IntPtr SupportGemcuttingPanelPtr;
        [FieldOffset(0x808)] public IntPtr MapParentPtr;
        [FieldOffset(0x7C8)] public IntPtr WorldMapPanelPtr;
        [FieldOffset(0x778)] public IntPtr AtlasSkillsPanelPtr;
        [FieldOffset(0x988)] public IntPtr SekhemasTrialMapParentPtr;
        [FieldOffset(0x9D8)] public IntPtr BrequelSkillTreeWindowPtr;
        [FieldOffset(0x9E0)] public IntPtr BrequelExchangeWindowPtr;
        [FieldOffset(0x9E8)] public IntPtr LoreweaveExchangeWindowPtr;
        [FieldOffset(0x9F0)] public IntPtr VerisiumSmithingWindowPtr;
        [FieldOffset(0xCC8)] public IntPtr ControllerModeMapParentPtr; // Controller GameUi child 2
        [FieldOffset(0xCF0)] public IntPtr GenericItemContainerPtr;
    }

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct MapParentStruct
    {
        [FieldOffset(0x28)] public IntPtr LargeMapPtr; // 1st child ~ reading from cache location
        [FieldOffset(0x30)] public IntPtr MiniMapPtr; // 2nd child ~ reading from cache location
    }

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct PassiveSkillTreeStruct
    {
        // TODO/Update: cache location isn't working, wait for EA to be over to see if cache location start
        // working again...updated to use NonCache location.
        // [FieldOffset(0x5B0)] public IntPtr SkillTreeNodeUiElements; // 3nd child ~ reading from cache location
        public static int ChildNumber = (3 - 1) * 0x08;
    }
}
