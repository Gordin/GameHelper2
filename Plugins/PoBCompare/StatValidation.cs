// <copyright file="StatValidation.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Collections.Generic;
    using System.Numerics;
    using GameHelper.Localization;
    using ImGuiNET;

    /// <summary>Compares a live player sample with the synced PoB baseline independently of item hovers.</summary>
    internal sealed class StatValidation
    {
        private static readonly (string Key, string Label)[] Fields =
        [
            ("Life", "Maximum life"),
            ("Mana", "Maximum mana"),
            ("Spirit", "Spirit"),
            ("SpiritUnreserved", "Unreserved Spirit"),
            ("Str", "Strength"),
            ("Dex", "Dexterity"),
            ("Int", "Intelligence"),
            ("Armour", "Armour"),
            ("Evasion", "Evasion"),
            ("EnergyShield", "Energy shield"),
            ("FireResistTotal", "Fire resistance"),
            ("ColdResistTotal", "Cold resistance"),
            ("LightningResistTotal", "Lightning resistance"),
            ("ChaosResistTotal", "Chaos resistance"),
        ];

        internal sealed record Row(string Key, string Label, int? Game, int? Pob, bool Percent)
        {
            public int? Difference => Pob - Game;
        }

        public List<Row> Rows { get; } = new(Fields.Length);
        public int Compared { get; private set; }
        public int Matched { get; private set; }
        public int? GameSet { get; private init; }
        public int? PobSet { get; private init; }
        public int? AreaPenalty { get; private init; }
        public int? BuildPenalty { get; private init; }
        public DateTime Sampled { get; } = DateTime.Now;

        internal static StatValidation? Compare(Dictionary<string, int> game, Dictionary<string, double>? pob, int? weaponSet)
        {
            if (game.Count == 0 || pob == null) return null;
            int? Calculated(string key) => pob.TryGetValue(key, out var value) && value is >= int.MinValue and <= int.MaxValue
                ? (int)Math.Round(value, MidpointRounding.AwayFromZero) : null;

            var result = new StatValidation
            {
                GameSet = weaponSet,
                PobSet = Calculated("WeaponSet"),
                AreaPenalty = game.TryGetValue("ResistancePenalty", out var penalty) ? penalty : null,
                BuildPenalty = Calculated("ResistancePenalty"),
            };
            if (weaponSet == null || weaponSet != result.PobSet) return result;

            foreach (var (key, label) in Fields)
            {
                int? actual = game.TryGetValue(key, out var value) ? value : null;
                var percent = key.EndsWith("ResistTotal", StringComparison.Ordinal);
                if (percent && key != "ChaosResistTotal")
                    actual += result.BuildPenalty - result.AreaPenalty;

                var row = new Row(key, label, actual, Calculated(key), percent);
                result.Rows.Add(row);
                if (row.Difference == null) continue;
                result.Compared++;
                if (row.Difference == 0) result.Matched++;
            }

            return result;
        }

        internal static void Draw(PluginLocalization text, StatValidation? sample)
        {
            if (sample?.GameSet == null || sample.PobSet == null)
            {
                ImGui.TextWrapped(text.T("validation.waiting", "Stat check awaits live sync. Focus PoE2 on the imported character."));
                return;
            }

            if (sample.GameSet != sample.PobSet)
            {
                ImGui.TextWrapped(text.F("validation.set", "Stat check paused. The game uses weapon set {0} and PoB calculates set {1}.", sample.GameSet, sample.PobSet));
                return;
            }

            ImGui.TextUnformatted(text.F("validation.summary", "{0} of {1} match · {2} unavailable · {3:T}",
                sample.Matched, sample.Compared, Fields.Length - sample.Compared, sample.Sampled));
            ImGui.TextWrapped(text.T("validation.help", "Temporary buffs and PoB Configuration can change these values. Resistances are uncapped. A dash means a value was unavailable."));
            if (sample.AreaPenalty != sample.BuildPenalty && sample.AreaPenalty != null && sample.BuildPenalty != null)
                ImGui.TextWrapped(text.F("validation.penalty", "Game elemental resistances are adjusted from the area penalty ({0}%) to the build penalty ({1}%).", sample.AreaPenalty, sample.BuildPenalty));

            if (!ImGui.BeginTable("pobStats", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp)) return;
            ImGui.TableSetupColumn(text.T("validation.stat", "Stat"), ImGuiTableColumnFlags.None, 2f);
            ImGui.TableSetupColumn(text.T("validation.game", "Game"), ImGuiTableColumnFlags.None, 1f);
            ImGui.TableSetupColumn(text.T("validation.pob", "PoB"), ImGuiTableColumnFlags.None, 1f);
            ImGui.TableSetupColumn(text.T("validation.delta", "PoB − game"), ImGuiTableColumnFlags.None, 1.3f);
            ImGui.TableHeadersRow();
            foreach (var row in sample.Rows)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(text.T("validation." + row.Key.ToLowerInvariant(), row.Label));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(Format(row.Game, row.Percent));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(Format(row.Pob, row.Percent));
                ImGui.TableNextColumn();
                var delta = row.Difference;
                if (delta is > 0 or < 0)
                    ImGui.TextColored(new Vector4(1f, 0.75f, 0.32f, 1f), delta.Value.ToString("+0;-0"));
                else ImGui.TextUnformatted(delta?.ToString() ?? "—");
            }
            ImGui.EndTable();
        }

        private static string Format(int? value, bool percent) =>
            value.HasValue ? value.ToString() + (percent ? "%" : "") : "—";
    }
}
