// <copyright file="BattleReader.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Conquerors
{
    using System.Numerics;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;
    using GameHelper;
    using GameHelper.RemoteObjects.States.InGameStateObjects;
    using GameHelper.RemoteObjects.UiElement;

    internal sealed record Troop(string Id, string Name, int Power, HashSet<string> Traits)
    {
        public int Life { get; init; }
        public int Damage { get; init; }
        public int AttackTimeMs { get; init; } = 1500;

        public bool Has(string trait) => this.Traits.Contains(trait);
        public bool BackLine => this.Has("Ranged") || this.Has("ThrownWeapon");
    }

    internal sealed record Stack(Troop Type, int Count)
    {
        public int Power => this.Type.Power * this.Count;
    }

    internal readonly record struct Rect(Vector2 Min, Vector2 Max)
    {
        public static Rect Of(UiElementBase element) => new(element.Position, element.Position + element.Size);
    }

    internal sealed record Card(Rect Bounds, Stack? Stack);

    // Keep a four-slot stride for both rows, even on smaller battlefields.
    internal readonly record struct FormationLayout(int Columns, bool RequiresSiege)
    {
        public bool InGrid(int slot) => slot % 4 < this.Columns;
        public bool IsSiegeSlot(int slot) => this.RequiresSiege && slot == 6; // Back 3
        public bool CanPlace(int slot) => this.InGrid(slot) && !this.IsSiegeSlot(slot);
    }

    internal sealed record Enemy(string Name, Stack?[] Slots, int RequiredPower)
    {
        public FormationLayout Layout { get; init; } = new(4, false);
        public int Power => this.Slots.Sum(s => s?.Power ?? 0);
    }

    internal sealed record Battle(Enemy? Enemy, Card[] Army, Card[] Reserves, Rect? ReserveClip, bool Editing, bool RosterLoaded);

    /// <summary>Reads the league-specific children of the shared world map. No game input.</summary>
    internal sealed class BattleReader
    {
        private const int ArmyPanelOffset = 0xA10;
        private const int PortraitDataOffset = 0x2D8;
        private const int SelectedMissionOffset = 0x3F0;
        private readonly Dictionary<nint, Troop> types = new();

        // ConquerorsMissions. The boolean is inferred from Arid Reservoir,
        // fortified campaign missions and their matching endgame variants.
        [StructLayout(LayoutKind.Explicit, Pack = 1)]
        private struct MissionRow
        {
            [FieldOffset(24)] public nint Name;
            [FieldOffset(40)] public byte RequiresSiege;
            [FieldOffset(41)] public int RequiredPower;
            [FieldOffset(65)] public int Rows;
            [FieldOffset(69)] public int Columns;
        }

        [StructLayout(LayoutKind.Explicit, Pack = 1)]
        private struct Portrait
        {
            [FieldOffset(0)] public nint Row;
            [FieldOffset(16)] public int Count;
        }

        // Dat lists contain an element count and pointer to 16-byte foreign row references.
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct References
        {
            public long Count;
            public nint First;
        }

        [StructLayout(LayoutKind.Explicit, Pack = 1)]
        private struct TroopRow
        {
            [FieldOffset(0)] public nint Id;
            [FieldOffset(29)] public nint Name;
            [FieldOffset(45)] public References Properties;
            [FieldOffset(61)] public nint Unit;
            [FieldOffset(77)] public int Power;
            [FieldOffset(221)] public References Tags;
            [FieldOffset(257)] public References Resistances;
        }

        // ConquerorsUnitTypes references MonsterVarieties for the base attack duration.
        [StructLayout(LayoutKind.Explicit, Pack = 1)]
        private struct UnitRow
        {
            [FieldOffset(8)] public nint Monster;
            [FieldOffset(24)] public int Power;
            [FieldOffset(28)] public int Life;
            [FieldOffset(32)] public int Damage;
        }

        [InlineArray(96)]
        private struct TextBuffer
        {
            private ushort first;
        }

        public void Clear() => this.types.Clear();

        private static string Text(nint address)
        {
            if (!Core.Process.TryRead<TextBuffer>(address, out var buffer)) return string.Empty;
            var words = (ReadOnlySpan<ushort>)buffer;
            var end = words.IndexOf((ushort)0);
            return end <= 0 ? string.Empty : new string(MemoryMarshal.Cast<ushort, char>(words[..end]));
        }

        private static bool AddTraits(References refs, HashSet<string> traits)
        {
            if (refs.Count is < 0 or > 32 || (refs.Count > 0 && refs.First == 0)) return false;
            for (var i = 0; i < refs.Count; i++)
            {
                if (!Core.Process.TryRead<nint>(refs.First + i * 16, out var row) ||
                    !Core.Process.TryRead<nint>(row, out var name) || Text(name) is not { Length: > 0 } id)
                    return false;
                traits.Add(id);
            }

            return true;
        }

        private Troop? ReadType(nint address)
        {
            if (this.types.TryGetValue(address, out var cached)) return cached;
            if (!Core.Process.TryRead<TroopRow>(address, out var row) || row.Power is <= 0 or > 10000)
                return null;

            var id = Text(row.Id);
            var name = Text(row.Name);
            var traits = new HashSet<string>(StringComparer.Ordinal);
            if (id.Length == 0 || name.Length == 0 || !AddTraits(row.Tags, traits) ||
                !AddTraits(row.Properties, traits) || !AddTraits(row.Resistances, traits)) return null;

            var troop = new Troop(id, name, row.Power, traits);
            // Stats are optional. A missing or mismatched unit must not hide the whole roster.
            if (row.Unit != 0 && Core.Process.TryRead<UnitRow>(row.Unit, out var unit) &&
                unit.Power == row.Power && unit.Life is > 0 and <= 100000 && unit.Damage is > 0 and <= 10000)
            {
                troop = troop with { Life = unit.Life, Damage = unit.Damage };
                const int attackDuration = 0x120;
                if (unit.Monster != 0 && Core.Process.TryRead<int>(unit.Monster + attackDuration, out var ms) &&
                    ms is >= 250 and <= 5000)
                    troop = troop with { AttackTimeMs = ms };
            }

            return this.types[address] = troop;
        }

        private Card[]? ReadCards(UiElementBase? grid, bool reserve = false)
        {
            if (grid == null || (reserve ? grid.TotalChildrens > 256 : grid.TotalChildrens is not (4 or 6 or 8))) return null;
            var cards = new Card[grid.TotalChildrens];
            for (var i = 0; i < cards.Length; i++)
            {
                if (grid[i] is not { } slot) return null;
                Stack? stack = null;
                // Empty slots have only the placeholder child. A portrait can move between slots.
                if (slot.TotalChildrens >= 2 && slot[0] is { } portrait)
                {
                    if (!Core.Process.TryRead<Portrait>(portrait.Address + PortraitDataOffset, out var data))
                        return null;
                    if (data.Row != 0 && data.Count > 0)
                    {
                        if (data.Count > 100000 || this.ReadType(data.Row) is not { } type) return null;
                        stack = new Stack(type, data.Count);
                    }
                }

                cards[i] = new Card(Rect.Of(slot), stack);
            }

            return cards;
        }

        private Card[]? ReadReserves(UiElementBase? scroll)
        {
            if (scroll == null) return null;

            // The content grid and scrollbar can trade child indices. Both can
            // have one child, but only the grid contains troop portraits.
            var emptyGrid = false;
            for (var i = 0; i < scroll.TotalChildrens; i++)
            {
                if (scroll[i] is not { } child) continue;
                if (child.TotalChildrens == 0)
                {
                    // A genuinely empty grid still spans the reserve panel.
                    emptyGrid |= child.Size.X > scroll.Size.X / 2;
                    continue;
                }

                if (child[0] is not { TotalChildrens: >= 2 }) continue;
                var cards = this.ReadCards(child, reserve: true);
                if (cards != null && cards.All(card => card.Stack != null)) return cards;
            }

            return emptyGrid ? [] : null;
        }

        private static int Number(UiElementBase? label)
        {
            var text = UiElementBase.ReadLabelText(label?.Address ?? 0);
            return int.TryParse(new string(text.Where(char.IsAsciiDigit).ToArray()), out var n) ? n : 0;
        }

        private static FormationLayout ReadLayout(string name, int requiredPower, int gridWidth, params ReadOnlySpan<nint> controllers)
        {
            foreach (var controller in controllers)
            {
                if (controller != 0 &&
                    Core.Process.TryRead<nint>(controller + SelectedMissionOffset, out var address) &&
                    address != 0 && Core.Process.TryRead<MissionRow>(address, out var mission) &&
                    mission.Rows == 2 && mission.Columns is >= 2 and <= 4 && mission.RequiresSiege <= 1 &&
                    (mission.RequiredPower == 0 || requiredPower == 0 || mission.RequiredPower == requiredPower) &&
                    (Text(mission.Name) is not { Length: > 0 } title || string.Equals(title, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return new FormationLayout(mission.Columns, mission.RequiresSiege == 1 && mission.Columns >= 3);
                }
            }

            return new FormationLayout(gridWidth, false);
        }

        private static Enemy? BuildEnemy(
            string name,
            Card[] cards,
            int required,
            int shown,
            int width,
            FormationLayout layout)
        {
            if (name.Length == 0) return null;
            // Row II is above row I. Corrupted Hamlet still has eight UI children,
            // with columns 3 and 4 hidden at the end of each row.
            var slots = new Stack?[8];
            for (var column = 0; column < Math.Min(width, layout.Columns); column++)
            {
                slots[column] = cards[width + column].Stack;
                slots[4 + column] = cards[column].Stack;
            }

            var enemy = new Enemy(name, slots, required) { Layout = layout };
            return enemy.Power > 0 && (shown == 0 || shown == enemy.Power) ? enemy : null;
        }

        private Enemy? ReadEnemy(UiElementBase? controller)
        {
            if (controller is not { IsVisible: true }) return null;
            var panel = controller[0];
            if (panel is not { IsVisible: true }) return null;
            var body = panel[0]?[1]?[0]?[0];
            var cards = this.ReadCards(body?[3]?[0]);
            if (cards == null) return null;

            var name = UiElementBase.ReadLabelText(panel[1]?[2]?.Address ?? 0);
            var required = Number(body?[1]?[2]?[1]?[1]);
            var shown = Number(body?[2]?[0]?[0]?[2]);
            var width = cards.Length / 2;
            var layout = ReadLayout(name, required, width, controller.Address);
            return BuildEnemy(name, cards, required, shown, width, layout);
        }

        private Enemy? ReadAtlasEnemy(UiElementBase popup)
        {
            var panel = popup[1];
            if (panel is not { IsVisible: true }) return null;
            var body = panel[25];
            if (body is not { IsVisible: true } || body[2] is not { IsVisible: true } gridParent) return null;
            var cards = this.ReadCards(gridParent[0]);
            if (cards == null) return null;

            var name = panel[0] is { IsVisible: true } title ? UiElementBase.ReadLabelText(title.Address) : string.Empty;
            var required = Number(body[3]?[2]?[0]?[1]);
            var shown = Number(body[1]?[0]?[0]?[2]);
            var width = cards.Length / 2;
            // PoE2 1.0.0c renders the Siege Weapon requirement row at body[3][1][0] when siege is required.
            var layout = ReadLayout(name, required, width, popup.Address, panel.Address, body.Address);
            if (!layout.RequiresSiege && body[3]?[1] is { IsVisible: true } siege && siege[0]?.IsVisible == true && width >= 3)
                layout = layout with { RequiresSiege = true };
            return BuildEnemy(name, cards, required, shown, width, layout);
        }

        public Battle? Read(ImportantUiElements ui, UiElementBase map, bool pinned)
        {
            var missions = map[15];
            if (missions is not { IsVisible: true }) return null;
            var enemy = this.ReadEnemy(missions[0]);
            // Completed missions only expose the tooltip. Prefer an explicit
            // selection if the mouse happens to cross another map icon.
            // Atlas (Endgame) encounters open in map[20][1] instead of map[15][0].
            if (enemy == null && map[20] is { IsVisible: true } tooltip)
                enemy = this.ReadEnemy(tooltip[2]) ?? this.ReadAtlasEnemy(tooltip);
            if (!Core.Process.TryRead<nint>(ui.Address + ArmyPanelOffset, out var address)) return null;
            var selector = ui.GetPanelAt(address);
            var editing = selector?.IsVisible == true;
            if (!editing && enemy == null && !pinned) return null;
            var panel = selector?[0]?[0]?[1]?[0];
            var army = this.ReadCards(editing ? panel?[0]?[0]?[1]?[1]?[1] : missions[3]?[1]);
            if (army == null) return null;
            if (army.Length != 8)
            {
                var padded = new Card[8];
                Array.Fill(padded, new Card(default, null));
                var width = army.Length / 2;
                Array.Copy(army, 0, padded, 0, width);
                Array.Copy(army, width, padded, 4, width);
                army = padded;
            }

            // After its first opening the selector keeps the reserve list even while hidden.
            var scroll = panel?[1]?[1];
            var reserves = this.ReadReserves(scroll);
            // During a transfer the selector can briefly have an incomplete grid.
            // Don't replace a full recommendation with an army-only calculation.
            if (editing && reserves == null) return null;
            return new Battle(enemy, army, reserves ?? [], editing && scroll != null ? Rect.Of(scroll) : null,
                editing, reserves != null && panel?[0]?[0]?[1]?[1]?[1]?.TotalChildrens is 4 or 6 or 8);
        }
    }
}
