namespace GameOffsets.Natives
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>
    ///     Not sure the name of this structure. POE game uses it in a lot of different places
    ///     it might be a stdbucket, std unordered_set or std_unordered_multiset.
    ///     TODO: Create c++ HelloWorld program,
    ///     Create these structures (name it var),
    ///     Fill 1 value,
    ///     Use cheat engine on that HelloWorld Program.
    ///     HINT: use cout << &var << endl; to print memory address.
    ///     NOTE: A reader function that uses this datastructure exists
    ///     in SafeMemoryHandle class. If you modify this datastructure
    ///     modify that function too.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct StdBucket
    {
        public StdVector Data; // ComponentArrayStructure
        // The second vector occupies 0x18..0x2F. Reading its Last pointer as
        // capacity drops valid buckets and misaligns subsequent file roots.
        public StdVector Index;
        public int Capacity;
        public int PAD_0x34;
        public float MaxLoadFactor;
        public int PAD_0x3C;
    }
}
