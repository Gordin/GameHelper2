// <copyright file="SupplyRooms.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Radar
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Linq;
    using System.Numerics;

    /// <summary>Matches supply rooms without a dedicated supply decoration.</summary>
    internal sealed class SupplyRooms
    {
        private readonly record struct Prop(string Model, int X, int Y);
        private readonly record struct Observation(string Model, Vector2 Position, float Height);

        // Distinct decoration models from each .arm, relative to its first
        // ServerDoodadNoBlocking placement. See SupplyChestInvestigation.md.
        private static readonly Prop[][] Rooms =
        [
            // Mud Burrow, Act1/1_3/Rooms/Unique/Landmark_02.arm
            [
                new("Metadata/Terrain/Doodads/Leagues/Expedition/Encampment/ExpBox_01.ao", -11, 6),
                new("Metadata/Terrain/Doodads/Leagues/Expedition/Encampment/ExpBarrel_01.ao", -10, 12),
                new("Metadata/Terrain/Doodads/Islands/PirateBay/BrinerotProps/Crates07.ao", -12, -6),
                new("Metadata/Terrain/Doodads/Islands/PirateBay/BrinerotProps/Crates10.ao", -29, -1),
                new("Metadata/Terrain/Doodads/Islands/PirateBay/BrinerotProps/BarrelCrates01.ao", -18, 8),
                new("Metadata/Terrain/Doodads/Woods/Mudburrow/SmallPile.ao", -27, -13),
                new("Metadata/Terrain/Doodads/Woods/Mudburrow/LargePile.ao", -13, -5),
                new("Metadata/Terrain/Doodads/Woods/Mudburrow/MediumPile.ao", -31, -3),
            ],
            // act1_supplies_02.arm
            [
                new("Metadata/Terrain/Doodads/Woods/Village/wreckedWagon07.ao", 23, 0),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/ScatteredCrates/ScatteredCrates04.ao", 13, -1),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter67.ao", 3, 17),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter60.ao", 31, 16),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter53.ao", 40, 3),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter50.ao", 20, 18),
                new("Metadata/Terrain/Doodads/Woods/Village/villagescatter_5.ao", 10, -13),
            ],
            // act1_supplies_03.arm
            [
                new("Metadata/Terrain/Doodads/Woods/Village/Wagon01.ao", 5, -24),
                new("Metadata/Terrain/Doodads/Woods/Village/wreckedWagon01.ao", 14, -11),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter60.ao", 13, 4),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter67.ao", 26, 0),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/ScatteredCrates/ScatteredCrates03.ao", -6, -14),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/ScatteredCrates/ScatteredCrates04.ao", 21, -24),
            ],
            // act4_supplies_precursor_01.arm
            [
                new("Metadata/Terrain/Doodads/Islands/Precursor/PrecursorMachines/PrecursorMachine_02.ao", 1, 16),
                new("Metadata/Terrain/Doodads/Islands/Precursor/PrecursorProps/PrecursorProp058.ao", -15, 1),
                new("Metadata/Terrain/Doodads/Islands/Precursor/PrecursorProps/PrecursorProp04.ao", 20, 19),
                new("Metadata/Terrain/Doodads/Islands/Precursor/PrecursorProps/PrecursorProp012.ao", 6, 34),
                new("Metadata/Terrain/Doodads/Islands/Precursor/PrecursorRubble/PrecurserRubble03.ao", 11, 10),
                new("Metadata/Terrain/Doodads/Islands/Precursor/PrecursorRubble/PrecurserRubble_cnr04.ao", 2, 16),
                new("Metadata/Terrain/Doodads/Islands/Precursor/PrecursorRubble/PrecurserRubble_cnr05.ao", 13, 16),
            ],
            // act5_supplies_gemling_01.arm
            [
                new("Metadata/Terrain/Doodads/Oriath/Estates/DirtMossPiles/Moss07.ao", 4, 7),
                new("Metadata/Terrain/Doodads/Oriath/Temples/TemplesCourtyard/temples_planter16.ao", 16, 17),
                new("Metadata/Terrain/Doodads/Oriath/Estates/EstatesBrokenPottery/VaseShattered_08.ao", 13, -9),
                new("Metadata/Terrain/Doodads/Oriath/Temples/TemplesCourtyard/vase_planter01.ao", -8, 11),
                new("Metadata/Terrain/Doodads/Oriath/Slums/SlumsCrates/SlumsCrateSmallGroup02.ao", -2, 19),
                new("Metadata/Terrain/Doodads/Oriath/Slums/SlumsCrates/SlumsCrateBroken01.ao", 23, -10),
                new("Metadata/Terrain/Doodads/Oriath/Slums/SlumsCrates/SlumsCrateBroken02.ao", 11, -11),
                new("Metadata/Terrain/Doodads/Oriath/Slums/SlumsCrates/SlumsCrateBroken03.ao", 28, -9),
            ],
            // act6_supplies_beast_01.arm
            [
                new("Metadata/Terrain/Doodads/Nightmare/Nexus/NexusTeeth/TeethGroupLarge02.ao", 2, -6),
                new("Metadata/Terrain/Doodads/Nightmare/Nexus/NexusTeeth/TeethGroupMid02.ao", -2, -17),
                new("Metadata/Terrain/Doodads/Nightmare/Nexus/NexusTeeth/TeethGroupSmall01.ao", 5, 11),
                new("Metadata/Terrain/Doodads/Nightmare/Nexus/NexusTeeth/TeethGroupSmall03.ao", 11, 4),
                new("Metadata/Terrain/Doodads/Nightmare/Nexus/NexusTeeth/Tooth04.ao", 14, 7),
            ],
            // canopy_supplies_01.arm
            [
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Vat01.ao", 24, -7),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Storage03.ao", 20, -3),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Storage02.ao", 30, -5),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Storage01.ao", 22, 1),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_BranchBase_St_01.ao", 23, -11),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_backback.ao", 27, -15),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Basket01.ao", 19, -17),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Bowl01.ao", 21, -11),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Bowl03.ao", 20, -15),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Bowl02.ao", 17, -16),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Mallets02.ao", 28, -18),
                new("Metadata/Terrain/Doodads/Woods/Canopy/CanopyDangler_02.ao", 27, 2),
                new("Metadata/Terrain/Doodads/Woods/Canopy/CanopyBundle_05.ao", 24, -9),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Mallets01.ao", 7, -13),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Mallets03.ao", 42, -10),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Toy02.ao", 20, -18),
            ],
            // canopy_supplies_02.arm
            [
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Vat01.ao", -1, 9),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Storage03.ao", 15, 15),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Storage02.ao", 1, 18),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Storage01.ao", 9, 8),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_BranchBase_St_01.ao", 6, 21),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_backback.ao", 2, 25),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Basket01.ao", 10, 27),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Bowl01.ao", 8, 21),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Bowl03.ao", 9, 27),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Bowl02.ao", 9, 25),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Mallets02.ao", 1, 28),
                new("Metadata/Terrain/Doodads/Woods/Canopy/CanopyBundle_04.ao", 6, 19),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Mallets01.ao", 21, 23),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Mallets03.ao", -13, 20),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Toy02.ao", 2, 20),
            ],
            // canopy_supplies_03.arm
            [
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Vat01.ao", 20, 7),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Storage03.ao", 24, 3),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Storage02.ao", 14, 5),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Storage01.ao", 21, 0),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_BranchBase_St_01.ao", 21, 11),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_backback.ao", 27, -1),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Basket01.ao", 25, 17),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Bowl01.ao", 23, 11),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Bowl03.ao", 24, 15),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Bowl02.ao", 27, 16),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Mallets02.ao", 7, 11),
                new("Metadata/Terrain/Doodads/Woods/Canopy/CanopyDangler_02.ao", 9, 0),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Mallets01.ao", 37, 11),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Mallets03.ao", 10, 5),
                new("Metadata/Terrain/Doodads/Woods/Canopy/Canopy_Toy02.ao", 24, 18),
                new("Metadata/Terrain/Doodads/Woods/Canopy/CanopyBundle_04.ao", 40, 8),
                new("Metadata/Terrain/Doodads/Woods/Canopy/CanopyFrame_01.ao", 11, 20),
            ],
            // cemetery_supplies_01.arm
            [
                new("Metadata/Terrain/Doodads/Woods/Village/wheelbarrow02.ao", 36, 11),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter67.ao", 16, -8),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter60.ao", 2, 20),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter53.ao", 20, 19),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter50.ao", 10, 1),
                new("Metadata/Terrain/Doodads/Woods/Village/villagescatter_5.ao", 32, 2),
                new("Metadata/Terrain/Doodads/Woods/Village/Crates_03.ao", 19, 6),
                new("Metadata/Terrain/Doodads/Woods/Village/Crates_01.ao", 2, 12),
            ],
            // cemetery_supplies_02.arm
            [
                new("Metadata/Terrain/Doodads/Woods/Graveyard/GraveyardEdgeStack_01.ao", 26, 16),
                new("Metadata/Terrain/Doodads/Woods/Village/wreckedWagon10.ao", 29, -1),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/ScatteredCrates/ScatteredCrates04.ao", 45, -19),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter67.ao", 9, -16),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter60.ao", 30, -24),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter53.ao", 36, -19),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter50.ao", 6, 1),
                new("Metadata/Terrain/Doodads/Woods/Village/villagescatter_5.ao", 47, -3),
            ],
            // cemetery_supplies_03.arm
            [
                new("Metadata/Terrain/Doodads/Woods/Graveyard/GraveyardCorner_03.ao", -11, 7),
                new("Metadata/Terrain/Doodads/Woods/Village/Wagon01.ao", 12, 16),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/ScatteredCrates/ScatteredCrates04.ao", -3, 19),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter67.ao", -11, 14),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter60.ao", 2, -1),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter53.ao", -18, 2),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter50.ao", -3, -8),
                new("Metadata/Terrain/Doodads/Woods/Village/villagescatter_5.ao", 19, 8),
            ],
            // manor_supplies_01.arm
            [
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter67.ao", 24, 14),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter50.ao", 13, 24),
                new("Metadata/Terrain/Doodads/Woods/Village/Crates_01.ao", 19, 4),
                new("Metadata/Terrain/Doodads/Woods/Village/CeramicPot02.ao", 17, 6),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter59.ao", -1, 1),
                new("Metadata/Terrain/Doodads/Woods/Courtyard/BarrelTwoWet.ao", -4, 13),
                new("Metadata/Terrain/Doodads/Woods/Courtyard/BarrelWet.ao", 5, 18),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter53.ao", 15, -1),
            ],
            // manor_supplies_02.arm
            [
                new("Metadata/Terrain/Doodads/Woods/Manor/ManorCarpet_02.ao", 16, -8),
                new("Metadata/Terrain/Doodads/Woods/Village/Crates_01.ao", 19, -23),
                new("Metadata/Terrain/Doodads/Woods/Courtyard/BarrelTwoWet.ao", 18, 3),
                new("Metadata/Terrain/Doodads/Woods/Courtyard/BarrelWet.ao", 18, -10),
                new("Metadata/Terrain/Doodads/Woods/Courtyard/RockBucket.ao", 15, -16),
                new("Metadata/Terrain/Doodads/Woods/Manor/gothiccommode_2.ao", 5, -17),
            ],
            // manor_supplies_03.arm
            [
                new("Metadata/Terrain/Doodads/Woods/Village/wheelbarrow02.ao", -1, 9),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter67.ao", 16, 27),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter60.ao", 20, -5),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter53.ao", 16, 0),
                new("Metadata/Terrain/Doodads/Islands/KedgeBay/KedgeScatter50.ao", 19, 8),
                new("Metadata/Terrain/Doodads/Woods/Village/villagescatter_5.ao", 3, 18),
                new("Metadata/Terrain/Doodads/Woods/Village/wheelbarrow04.ao", 7, 27),
                new("Metadata/Terrain/Doodads/Woods/Village/Crates_01.ao", 25, 19),
            ],

        ];

        private static readonly HashSet<string> Models = Rooms.SelectMany(room => room)
            .Select(prop => prop.Model).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The sleeping map traversal invokes callbacks in parallel. Each scan owns its observations.
        private readonly ConcurrentBag<Observation> observations = new();

        internal static bool Uses(string model) => Models.Contains(model);

        internal void Add(string model, Vector2 position, float height) =>
            this.observations.Add(new Observation(model, position, height));

        internal void Find(Action<Vector2, float> report)
        {
            var byModel = this.observations.ToLookup(o => o.Model, StringComparer.OrdinalIgnoreCase);
            foreach (var room in Rooms)
            {
                var available = room.Where(p => byModel.Contains(p.Model)).ToArray();
                // Similar canopy rooms reuse several props. Allow only one missing model.
                var required = room.Length - 1;
                if (available.Length < required)
                {
                    continue;
                }

                for (var orientation = 0; orientation < 8; orientation++)
                {
                    // Each matching prop predicts a chest location. Allow rounding of the
                    // two local grid positions. Repeated copies of a model count only once.
                    foreach (var anchor in available)
                    {
                        var offset = Transform(anchor, orientation);
                        foreach (var sample in byModel[anchor.Model])
                        {
                            var candidate = sample.Position - offset;
                            var count = 0;
                            foreach (var prop in available)
                            {
                                var expected = candidate + Transform(prop, orientation);
                                foreach (var other in byModel[prop.Model])
                                {
                                    if (Vector2.DistanceSquared(other.Position, expected) <= 4f)
                                    {
                                        count++;
                                        break;
                                    }
                                }
                            }

                            if (count >= required)
                            {
                                report(candidate, sample.Height);
                            }
                        }
                    }
                }
            }
        }

        private static Vector2 Transform(Prop prop, int orientation)
        {
            var (x, y) = (orientation & 1) == 0 ? (prop.X, prop.Y) : (prop.Y, prop.X);
            return new Vector2((orientation & 2) == 0 ? x : -x, (orientation & 4) == 0 ? y : -y);
        }
    }
}
