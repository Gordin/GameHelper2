// <copyright file="ValidationReader.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System.Collections.Generic;
    using GameHelper;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.Components;

    /// <summary>Samples the player's effective stats, including active buffs, using PoB output names.</summary>
    internal static class ValidationReader
    {
        private static readonly (GameStats Stat, string Key)[] Outputs =
        [
            (GameStats.maximum_life, "Life"),
            (GameStats.maximum_mana, "Mana"),
            (GameStats.spirit, "Spirit"),
            (GameStats.spirit_unreserved, "SpiritUnreserved"),
            (GameStats.strength, "Str"),
            (GameStats.dexterity, "Dex"),
            (GameStats.intelligence, "Int"),
            (GameStats.armour, "Armour"),
            (GameStats.evasion_rating, "Evasion"),
            (GameStats.maximum_energy_shield, "EnergyShield"),
            (GameStats.uncapped_fire_damage_resistance_percentage, "FireResistTotal"),
            (GameStats.uncapped_cold_damage_resistance_percentage, "ColdResistTotal"),
            (GameStats.uncapped_lightning_damage_resistance_percentage, "LightningResistTotal"),
            (GameStats.uncapped_chaos_damage_resistance_percentage, "ChaosResistTotal"),
        ];

        internal static Dictionary<string, int> Read()
        {
            var result = new Dictionary<string, int>(Outputs.Length + 1);
            var player = Core.States.InGameStateObject.CurrentAreaInstance.Player;
            if (!player.IsValid || !player.TryGetComponent<Stats>(out var stats)) return result;

            var values = stats.StatsChangedByBuffAndActions;
            lock (values)
            {
                if (!values.TryGetValue(GameStats.maximum_life, out var life) || life <= 0) return result;

                // This is a sparse table. Skip unavailable outputs instead of reporting false mismatches.
                foreach (var (stat, key) in Outputs)
                    if (values.TryGetValue(stat, out var value)) result[key] = value;

                // The game omits the area modifier in unpenalized zones. PoB uses campaign progression.
                result["ResistancePenalty"] = values.GetValueOrDefault(GameStats.resist_all_elements_percentage_from_map);
            }

            return result;
        }
    }
}
