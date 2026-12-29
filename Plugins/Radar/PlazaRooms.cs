// <copyright file="PlazaRooms.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Radar
{
    using System.Collections.Generic;
    using System.Numerics;
    using GameOffsets.Objects.States.InGameState;

    /// <summary>Finds encounter slots in Plaza, where ordinary floors also use forced blanks.</summary>
    internal static class PlazaRooms
    {
        // Maps/Plaza/Rooms/2x2/*.arm: 30x30 rooms on a 15-tile lattice. Count and
        // sum the local X,Y indices and their products for fixed forced blanks,
        // excluding the 3x3 's' slots. SumXY distinguishes mirrored 8open_08 rooms
        // whose filled slots give the same count and centroid.
        private readonly record struct Room(int Count, int SumX, int SumY, int SumXY, params (int X, int Y)[] Slots);

        private static readonly Room[] Rooms =
        [
            new(138, 1582, 1710, 20161, (16, 5), (19, 13)),           // 5open_01
            new(134, 2210, 2354, 36083, (22, 7), (10, 24)),           // 6open_01
            new(100, 1283, 1582, 17819, (10, 7), (19, 21)),           // 6open_02
            new(110, 1678, 1954, 28664, (22, 4), (19, 19), (10, 24)), // 6open_03
            new(176, 2552, 2268, 32886, (7, 17), (22, 17)),           // 6open_04
            new(133, 1696, 2257, 26806, (4, 10), (19, 16), (10, 22)), // 8open_01
            new(97, 1029, 1081, 12156, (12, 10), (25, 22)),           // 8open_02
            new(151, 2335, 2135, 32291, (7, 4), (25, 19), (7, 20)),   // 8open_03
            new(67, 538, 793, 6169, (22, 4), (4, 22)),                // 8open_04
            new(128, 2078, 1770, 29622, (23, 7), (16, 10)),           // 8open_05
            new(114, 1620, 1944, 25545, (22, 4), (10, 7), (19, 25)),  // 8open_06
            new(184, 2425, 2617, 33712, (16, 25)),                    // 8open_07
            new(163, 2431, 1738, 26443, (7, 22), (19, 22)),           // 8open_08
            new(148, 2090, 2470, 34758, (7, 19), (22, 23)),           // 8open_09
        ];

        internal static HashSet<Vector2> FindEncounterTiles(HashSet<Vector2> blocks)
        {
            var step = TileStructure.TileToGridConversion;
            var windows = new Dictionary<(int X, int Y), (int Count, int SumX, int SumY, int SumXY)>();
            foreach (var point in blocks)
            {
                var x = (int)point.X / step;
                var y = (int)point.Y / step;
                // Each cell belongs to at most four possible room windows.
                for (var left = x - x % 15; left >= 0 && x - left < 30; left -= 15)
                {
                    for (var top = y - y % 15; top >= 0 && y - top < 30; top -= 15)
                    {
                        var (count, sx, sy, sxy) = windows.GetValueOrDefault((left, top));
                        windows[(left, top)] = (count + 1, sx + x - left, sy + y - top, sxy + (x - left) * (y - top));
                    }
                }
            }

            var result = new HashSet<Vector2>();
            foreach (var (origin, window) in windows)
            {
                foreach (var room in Rooms)
                {
                    var added = window.Count - room.Count;
                    if (added <= 0 || added > 9 * room.Slots.Length || added % 9 != 0)
                    {
                        continue;
                    }

                    for (var orientation = 0; orientation < 8; orientation++)
                    {
                        Vector2 SlotPosition(int x, int y)
                        {
                            if ((orientation & 1) != 0) (x, y) = (y, x);
                            if ((orientation & 2) != 0) x = 29 - x;
                            if ((orientation & 4) != 0) y = 29 - y;
                            return new Vector2(origin.X + x, origin.Y + y) * step;
                        }

                        // Compare in template coordinates. Reflecting x replaces
                        // sum(x*y) with sum((29-x)*y), and likewise for y.
                        var (count, sx, sy, sxy) = window;
                        if ((orientation & 2) != 0) (sx, sxy) = (29 * count - sx, 29 * sy - sxy);
                        if ((orientation & 4) != 0) (sy, sxy) = (29 * count - sy, 29 * sx - sxy);
                        if ((orientation & 1) != 0) (sx, sy) = (sy, sx);

                        foreach (var (x, y) in room.Slots)
                        {
                            if (blocks.Contains(SlotPosition(x, y)))
                            {
                                count -= 9;
                                sx -= 9 * x;
                                sy -= 9 * y;
                                sxy -= 9 * x * y;
                            }
                        }

                        if ((count, sx, sy, sxy) != (room.Count, room.SumX, room.SumY, room.SumXY))
                        {
                            continue;
                        }

                        // The caller verifies all nine tiles and the walkable center.
                        foreach (var (x, y) in room.Slots)
                        {
                            result.Add(SlotPosition(x, y));
                        }
                    }
                }
            }

            return result;
        }
    }
}
