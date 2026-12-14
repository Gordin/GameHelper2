// <copyright file="FormationPlanner.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Conquerors
{
    internal sealed record Plan(Stack?[] Slots, Dictionary<Stack, double> Matchups)
    {
        public int Power => this.Slots.Sum(s => s?.Power ?? 0);
    }

    /// <summary>Search whole formations so a support troop gets credit for its effects on other slots.</summary>
    internal sealed class FormationPlanner
    {
        private readonly Stack[] stacks;
        private readonly Unit[] troops;
        private readonly Unit[] enemy;
        private readonly int[] availableSlots;
        private readonly int minimum;

        private FormationPlanner(Stack[] roster, Enemy target)
        {
            this.stacks = roster.OrderByDescending(s => s.Power).ToArray();
            this.troops = this.stacks.Select(Unit.From).ToArray();
            this.enemy = target.Slots.Select(Unit.From).ToArray();
            this.availableSlots = Enumerable.Range(0, 8).Where(target.Layout.CanPlace).ToArray();
            this.minimum = Math.Min(target.RequiredPower, this.stacks.Take(this.availableSlots.Length).Sum(s => s.Power));
        }

        public static Plan Suggest(Stack[] roster, Enemy target)
        {
            var planner = new FormationPlanner(roster, target);
            var order = Enumerable.Range(0, roster.Length).ToArray();
            var best = planner.Search(order, out var score);
            // A lone vampire can be a poor substitution even when several together win.
            if (order.Count(i => planner.troops[i].Has(Trait.Vampiric)) >= 2 &&
                order.Skip(planner.availableSlots.Length).Any(i => planner.troops[i].Has(Trait.Vampiric)))
            {
                var cluster = order.OrderByDescending(i => planner.troops[i].Has(Trait.Vampiric)).ToArray();
                var alternative = planner.Search(cluster, out var otherScore);
                if (otherScore > score) best = alternative;
            }

            var slots = best.Select(i => i < 0 ? null : planner.stacks[i]).ToArray();
            return new Plan(slots, planner.Rate(best));
        }

        private double Score(ReadOnlySpan<int> slots, bool requirePower = true)
        {
            Span<Unit> army = stackalloc Unit[8];
            var power = 0;
            for (var i = 0; i < 8; i++)
            {
                army[i] = slots[i] < 0 ? default : this.troops[slots[i]];
                power += army[i].Power;
            }

            return requirePower && power < this.minimum ? double.NegativeInfinity : CombatModel.Score(army, this.enemy);
        }

        private int[] Search(int[] order, out double score)
        {
            var slots = new int[8];
            Array.Fill(slots, -1);
            foreach (var id in order.Take(this.availableSlots.Length))
            {
                var back = this.stacks[id].Type.BackLine;
                var slot = this.availableSlots.FirstOrDefault(i => slots[i] < 0 && (i >= 4) == back, -1);
                slots[slot >= 0 ? slot : this.availableSlots.First(i => slots[i] < 0)] = id;
            }

            score = this.Score(slots);
            if (double.IsNegativeInfinity(score)) return slots;
            Span<int> best = stackalloc int[8];
            // Bounded best-improvement search. Swaps also cover moving to an empty slot.
            for (var pass = 0; pass < 12; pass++)
            {
                var before = score;
                foreach (var i in this.availableSlots)
                {
                    var previous = slots[i];
                    foreach (var j in this.availableSlots)
                    {
                        if (j <= i) continue;
                        (slots[i], slots[j]) = (slots[j], slots[i]);
                        this.Consider(slots, best, ref score);
                        this.TryIsolation(slots, i, best, ref score);
                        this.TryIsolation(slots, j, best, ref score);
                        (slots[i], slots[j]) = (slots[j], slots[i]);
                    }

                    for (var id = 0; id < order.Length; id++)
                    {
                        if (Array.IndexOf(slots, id) >= 0) continue;
                        slots[i] = id;
                        this.Consider(slots, best, ref score);
                        this.TryIsolation(slots, i, best, ref score);
                        slots[i] = previous;
                    }

                    this.TryIsolation(slots, i, best, ref score);
                }

                if (score == before) break;
                best.CopyTo(slots);
            }

            return slots;
        }

        // Test the placement and the gaps together. Moving an Unleashed troop
        // by itself may be a downgrade even if isolating it in a corner wins.
        private void TryIsolation(ReadOnlySpan<int> slots, int i, Span<int> best, ref double score)
        {
            if (slots[i] < 0 || !this.troops[slots[i]].Has(Trait.Unleashed)) return;
            Span<int> isolated = stackalloc int[8];
            slots.CopyTo(isolated);
            isolated[i ^ 4] = -1;
            if (i % 4 > 0) isolated[i - 1] = -1;
            if (i % 4 < 3) isolated[i + 1] = -1;
            this.Consider(isolated, best, ref score);
        }

        private void Consider(ReadOnlySpan<int> slots, Span<int> best, ref double score)
        {
            var value = this.Score(slots);
            if (value <= score + 0.0001) return;
            score = value;
            slots.CopyTo(best);
        }

        // Marginal contribution per point of raw stack power. A reserve is evaluated
        // as a substitute, never alongside a second copy of itself.
        private Dictionary<Stack, double> Rate(int[] slots)
        {
            var ratings = new Dictionary<Stack, double>();
            Span<double> without = stackalloc double[8];
            foreach (var i in this.availableSlots)
            {
                var current = slots[i];
                slots[i] = -1;
                without[i] = this.Score(slots, requirePower: false);
                slots[i] = current;
            }

            for (var id = 0; id < this.stacks.Length; id++)
            {
                var placement = Array.IndexOf(slots, id);
                double value = 0;
                foreach (var i in this.availableSlots)
                {
                    if (placement >= 0 && placement != i) continue;
                    var current = slots[i];
                    slots[i] = id;
                    value = Math.Max(value, this.Score(slots, requirePower: false) - without[i]);
                    slots[i] = current;
                }

                ratings[this.stacks[id]] = value / this.stacks[id].Power;
            }

            return ratings;
        }
    }
}
