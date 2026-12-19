// <copyright file="BreachTiles.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Radar
{
    using System;
    using System.Collections.Generic;

    // Generated from the exact "forcedblank" string in the installed .tdt string tables.
    // BrequelPortal.arm calls for nine cells with that tag. File names alone are unreliable.
    internal static class BreachTiles
    {
        private static readonly HashSet<string> Tagged = new(StringComparer.OrdinalIgnoreCase)
        {
            "metadata/terrain/desert/cavepath/forced_blank_01_02.tdt",
            "metadata/terrain/desert/cavetitans/abyss/crucible/abyss_fill_forcedblank.tdt",
            "metadata/terrain/desert/cavetitans/forced_blank_fill_01.tdt",
            "metadata/terrain/desert/farudincarts/largecart/largecart_fill_forced.tdt",
            "metadata/terrain/desert/maraketh/abyss/sanctum/sandfill_01_blank.tdt",
            "metadata/terrain/desert/maraketh/features/forcedblank_01.tdt",
            "metadata/terrain/desert/maraketh/floor/blank_fill_01_forced.tdt",
            "metadata/terrain/desert/oasis/mudpool/mudfill_01_forcedblank.tdt",
            "metadata/terrain/dungeon/nextfeatures/dungeon_blank_fill_forced.tdt",
            "metadata/terrain/endgame/mapatlasprimordial/primordialboss1/tiles/doomswampislands/swamppoolflowing_middle_forcedblank.tdt",
            "metadata/terrain/forced_blank.tdt",
            "metadata/terrain/forced_blank_nodlp.tdt",
            "metadata/terrain/forcedblank_roofshadow.tdt",
            "metadata/terrain/gallows/act4/4_14/tiles/waterfill_forcedblank.tdt",
            "metadata/terrain/gallows/leagues/conquerors/castles/ezomyte/tiles/battlefieldsfill_01_forced.tdt",
            "metadata/terrain/gallows/leagues/conquerors/castles/maraketh/tiles/outerflatedge/nonwalkablefill_blank.tdt",
            "metadata/terrain/gallows/leagues/delirium/act3town/tiles/dungeon/nextfeatures/dungeon_blank_fill_forced.tdt",
            "metadata/terrain/gallows/leagues/delirium/hungerboss/tiles/doomswampislands/swamppoolflowing_middle_forcedblank.tdt",
            "metadata/terrain/hideouts/vampiremanor/tiles/forcedblank_01.tdt",
            "metadata/terrain/interlude/part2/gates/canyon_fill_blank_3x3.tdt",
            "metadata/terrain/islands/tiles/coraldungeon/fill_01_forcedblank.tdt",
            "metadata/terrain/islands/tiles/hallsofthedead/halls_forced_blank.tdt",
            "metadata/terrain/islands/tiles/island/volcano/goblins/goblinblankground_forced.tdt",
            "metadata/terrain/islands/tiles/prison/prison_forced_blank_01.tdt",
            "metadata/terrain/islands/tiles/prison/thinwall/dungeon_prison_wall_thin_v02_01_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/settlementground_01_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/settlementground_02_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/settlementground_03_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/settlementground_04_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/settlementground_05_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/settlementground_06_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_01_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_02_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_03_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_04_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_05_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_06_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_07_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_08_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_09_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_10_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_11_blank.tdt",
            "metadata/terrain/islands/tiles/tropicalisland/ground/tropicalground_12_blank.tdt",
            "metadata/terrain/islands/tiles/twilightisland/fills/townground_blank.tdt",
            "metadata/terrain/islands/tiles/whalestranding/rockpool/poolfill_01_forced.tdt",
            "metadata/terrain/islands/tiles/whalestranding/shore/shallow_forceblank_01.tdt",
            "metadata/terrain/jungle/chaostemple/ground_fill_forcedblank.tdt",
            "metadata/terrain/jungle/jungleexterior/bog/bogforcedblank_upper_01.tdt",
            "metadata/terrain/jungle/jungleexterior/sandtowater/sand_forcedblank.tdt",
            "metadata/terrain/jungle/snakepit/forcedblank_04.tdt",
            "metadata/terrain/jungle/snakepit/forcedblank_05.tdt",
            "metadata/terrain/leagues/expedition/tiles/kalguurdungeon/groundseals/groundseal_fill_02.tdt",
            "metadata/terrain/maps/archives/tiles/upperground_forced_blank_01.tdt",
            "metadata/terrain/maps/asylum/tiles/asylum_forced_blank_01.tdt",
            "metadata/terrain/maps/catacombs/tiles/forced_blank_blighted.tdt",
            "metadata/terrain/maps/cloister/tiles/templescourtyard/courtyard_fill_forcedblank_01.tdt",
            "metadata/terrain/maps/cloister/tiles/templesinterior/temples_interiorground_fill_forcedblank.tdt",
            "metadata/terrain/maps/decay/tiles/grimtangle/forcedblank_01.tdt",
            "metadata/terrain/maps/decay/tiles/grimtangle/forcedblank_02.tdt",
            "metadata/terrain/maps/decay/tiles/grimtangle/forcedblank_03.tdt",
            "metadata/terrain/maps/decay/tiles/grimtangle/forcedblank_04.tdt",
            "metadata/terrain/maps/decay/tiles/grimtangle/forcedblank_05.tdt",
            "metadata/terrain/maps/derelict/tiles/courtyard/courtyardfillblank_01.tdt",
            "metadata/terrain/maps/derelict/tiles/forcedblank_01.tdt",
            "metadata/terrain/maps/karst/tiles/interior/karstinterior_forcedblank.tdt",
            "metadata/terrain/maps/mire/tiles/mire_blank_feature_01.tdt",
            "metadata/terrain/maps/mire/tiles/mire_blank_feature_02.tdt",
            "metadata/terrain/maps/mire/tiles/mire_blank_feature_03.tdt",
            "metadata/terrain/maps/mothersoul/tiles/female/features/precursor_forcedblank_02.tdt",
            "metadata/terrain/maps/seepage/tiles/nextfeatures/dungeon_blank_fill_forced.tdt",
            "metadata/terrain/maps/snowfall/tiles/fills/townground_blank.tdt",
            "metadata/terrain/maps/swamptower/tiles/swamptower_basementforcedblank.tdt",
            "metadata/terrain/maps/swamptower/tiles/swamptower_forcedblank.tdt",
            "metadata/terrain/maps/swamptower/tiles/upper_exterior/swamptower_upstairsforcedblank.tdt",
            "metadata/terrain/nightmare/countess/walkway/countess_walkway_st_forcedblank.tdt",
            "metadata/terrain/oriath/cistern/channels_fill_small_forcedblank_01.tdt",
            "metadata/terrain/oriath/cradle/fill_blank_01.tdt",
            "metadata/terrain/oriath/denofpleasure/denfill_01_blank2.tdt",
            "metadata/terrain/oriath/denofpleasure/denfill_01_forcedblank.tdt",
            "metadata/terrain/oriath/dominus/dominusfill_forcedblank_01.tdt",
            "metadata/terrain/oriath/procession/upperground_forced_blank_01.tdt",
            "metadata/terrain/oriath/temples/templescourtyard/courtyard_fill_forcedblank_01.tdt",
            "metadata/terrain/oriath/temples/templesinterior/temples_interiorground_fill_forcedblank.tdt",
            "metadata/terrain/woods/canopy/canopyforcedblank.tdt",
            "metadata/terrain/woods/graveyard/forced_blankgrass1.tdt",
            "metadata/terrain/woods/graveyard/forced_blankgrass2.tdt",
            "metadata/terrain/woods/graveyard/forced_blankgrass3.tdt",
            "metadata/terrain/woods/grimtangle/forcedblank_01.tdt",
            "metadata/terrain/woods/grimtangle/forcedblank_02.tdt",
            "metadata/terrain/woods/grimtangle/forcedblank_03.tdt",
            "metadata/terrain/woods/grimtangle/forcedblank_04.tdt",
            "metadata/terrain/woods/grimtangle/forcedblank_05.tdt",
            "metadata/terrain/woods/huntinggrounds/forced_blankgrass1.tdt",
            "metadata/terrain/woods/huntinggrounds/forced_blankgrass2.tdt",
            "metadata/terrain/woods/huntinggrounds/forced_blankgrass3.tdt",
            "metadata/terrain/woods/manor/interior/features/forcedblank_01.tdt",
        };

        // AreaInstance appends local tile coordinates, including on multi-cell tiles.
        internal static bool IsForcedBlank(string key)
        {
            var end = key.LastIndexOf(".tdtx:", StringComparison.OrdinalIgnoreCase);
            return end >= 0 && Tagged.Contains(key[..(end + 4)]);
        }
    }
}
