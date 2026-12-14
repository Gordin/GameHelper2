// <copyright file="CombatModel.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Conquerors
{
    using System.Numerics;
    using static Conquerors.Trait;

    // Names match the IDs in the tag, resistance and property tables.
    [Flags]
    internal enum Trait : ulong
    {
        Ranged = 1UL << 0,
        Melee = 1UL << 1,
        Beast = 1UL << 2,
        Undead = 1UL << 3,
        Human = 1UL << 4,
        Lightweight = 1UL << 5,
        Gargantuan = 1UL << 6,
        EffectiveBeasts = 1UL << 7,
        EffectiveUndead = 1UL << 8,
        EffectiveHumans = 1UL << 9,
        EffectiveLightweight = 1UL << 10,
        EffectiveGargantuan = 1UL << 11,
        DamageFire = 1UL << 12,
        DamageCold = 1UL << 13,
        DamageLightning = 1UL << 14,
        FireVulnerable = 1UL << 15,
        ColdVulnerable = 1UL << 16,
        LightningVulnerable = 1UL << 17,
        FireResistant = 1UL << 18,
        ColdResistant = 1UL << 19,
        LightningResistant = 1UL << 20,
        PhysicalResistant = 1UL << 21,
        PhysicalVulnerable = 1UL << 22,
        Intangible = 1UL << 23,
        Sturdy = 1UL << 24,
        UnholyMagic = 1UL << 25,
        ImmunityUndeadMagic = 1UL << 26,
        BlocksRanged = 1UL << 27,
        ArmourBreaking = 1UL << 28,
        Grounded = 1UL << 29,
        ThrownWeapon = 1UL << 30,
        TargetsBackLine = 1UL << 31,
        Unstoppable = 1UL << 32,
        DazeRanged = 1UL << 33,
        DazesFrontline = 1UL << 34,
        BuffsAllies = 1UL << 35,
        AlliesIntangible = 1UL << 36,
        EmpowersMeleeWithFire = 1UL << 37,
        EmpowersWithLightning = 1UL << 38,
        Motivating = 1UL << 39,
        MotivatingPercent = 1UL << 40,
        HitsTwice = 1UL << 41,
        ExplodesCorpse = 1UL << 42,
        SummonsFromCorpse = 1UL << 43,
        Consecrates = 1UL << 44,
        Rebirth = 1UL << 45,
        Healing = 1UL << 46,
        Lifesteal = 1UL << 47,
        PreventsHealing = 1UL << 48,
        SiphoningShot = 1UL << 49,
        BuffAlliedLife = 1UL << 50,
        Vampiric = 1UL << 51,
        Unleashed = 1UL << 52,
    }

    /// <summary>One placement. Attack and health are relative to a typical unit of the same power and role.</summary>
    internal struct Unit
    {
        public Trait Traits;
        public int Count;
        public int Power;
        public double Damage;
        public double Attack;
        public double Health;

        public readonly bool Has(Trait any) => (this.Traits & any) != 0;

        public static Unit From(Stack? stack)
        {
            if (stack == null) return default;
            var troop = stack.Type;
            Trait traits = 0;
            foreach (var name in troop.Traits)
            {
                if (Enum.TryParse<Trait>(name, out var trait)) traits |= trait;
            }

            // Rounded medians per point of power in the 1.0 tables. Blend halfway
            // towards base stats in log space since power already reflects them.
            var thrown = troop.Has("ThrownWeapon");
            var typicalLife = troop.Power * (thrown ? 68.0 : troop.BackLine ? 22.0 : 115.0);
            var typicalDamage = troop.Power * (thrown ? 4.3 : troop.BackLine ? 2.7 : 5.7);
            return new Unit
            {
                Traits = traits,
                Power = stack.Power,
                Count = stack.Count,
                Damage = troop.Damage > 0 ? troop.Damage : typicalDamage,
                Attack = troop.Damage > 0 ? Math.Sqrt(Math.Clamp(
                    troop.Damage / typicalDamage * 1500 / troop.AttackTimeMs, 0.25, 4)) : 1,
                Health = troop.Life > 0 ? Math.Sqrt(Math.Clamp(troop.Life / typicalLife, 0.25, 4)) : 1,
            };
        }
    }

    /// <summary>Scores the opening formation, with estimates for movement and effect uptime.</summary>
    internal static class CombatModel
    {
        private const Trait Elements = DamageFire | DamageCold | DamageLightning;
        internal static double DamageFactor(in Unit attacker, in Unit defender)
        {
            if (attacker.Has(UnholyMagic) && defender.Has(ImmunityUndeadMagic)) return 0;
            var factor = 1.0;
            if (attacker.Has(EffectiveBeasts) && defender.Has(Beast)) factor *= 2;
            if (attacker.Has(EffectiveUndead) && defender.Has(Undead)) factor *= 2;
            if (attacker.Has(EffectiveHumans) && defender.Has(Human)) factor *= 2;
            if (attacker.Has(EffectiveLightweight) && defender.Has(Lightweight)) factor *= 2;
            if (attacker.Has(EffectiveGargantuan) && defender.Has(Gargantuan)) factor *= 2;
            if (attacker.Has(Elements))
            {
                // A native attack and an aura can supply different elements. Split
                // the hit between them rather than multiplying unrelated weaknesses.
                double total = 0;
                if (attacker.Has(DamageFire))
                    total += defender.Has(FireResistant) ? 0.5 : defender.Has(FireVulnerable) ? 2 : 1;
                if (attacker.Has(DamageCold))
                    total += defender.Has(ColdResistant) ? 0.5 : defender.Has(ColdVulnerable) ? 2 : 1;
                if (attacker.Has(DamageLightning))
                    total += defender.Has(LightningResistant | Grounded) ? 0.5 : defender.Has(LightningVulnerable) ? 2 : 1;
                factor *= total / BitOperations.PopCount((ulong)(attacker.Traits & Elements));
            }
            else if (!attacker.Has(UnholyMagic))
            {
                if (defender.Has(Intangible)) factor *= 0.1;
                else if (defender.Has(Sturdy | PhysicalResistant)) factor *= 0.5;
                else if (defender.Has(PhysicalVulnerable)) factor *= 2;
            }

            return attacker.Has(Ranged) && defender.Has(BlocksRanged) ? factor * 0.25 : factor;
        }

        // Row I is 0..3, row II is 4..7 on both sides. Read only the original
        // placements so a bonus never propagates recursively through another aura.
        internal static void Prepare(ReadOnlySpan<Unit> allies, ReadOnlySpan<Unit> opponents, Span<Unit> ready)
        {
            int vampires = 0, corpses = 0, consumers = 0;
            Trait army = 0, enemies = 0;
            for (var i = 0; i < 8; i++)
            {
                army |= allies[i].Traits;
                enemies |= opponents[i].Traits;
                if (allies[i].Has(Vampiric)) vampires++;
                if (allies[i].Has(ExplodesCorpse | SummonsFromCorpse)) consumers += allies[i].Count;
                corpses += opponents[i].Count;
            }

            // Consecration removes corpses of enemies killed by this army.
            var supply = army.HasFlag(Consecrates) ? 0 : Math.Min(1, (double)corpses / Math.Max(1, consumers));
            allies.CopyTo(ready);
            for (var i = 0; i < 8; i++)
            {
                ref var unit = ref ready[i];
                if (unit.Count == 0) continue;
                var column = i % 4;
                var row = i - column;
                var adjacent = allies[i ^ 4].Traits;
                var isolated = allies[i ^ 4].Count == 0;
                if (column > 0)
                {
                    adjacent |= allies[i - 1].Traits;
                    isolated &= allies[i - 1].Count == 0;
                }

                if (column < 3)
                {
                    adjacent |= allies[i + 1].Traits;
                    isolated &= allies[i + 1].Count == 0;
                }

                var behind = i < 4 ? allies[i + 4].Traits : 0;
                var aligned = allies[i ^ 4].Traits;
                var addedDamage = allies[i ^ 4].Has(Motivating) ? allies[i ^ 4].Damage : 0;
                for (var j = row; j < row + 4; j++)
                {
                    if (i == j) continue;
                    aligned |= allies[j].Traits;
                    if (allies[j].Has(Motivating)) addedDamage += allies[j].Damage;
                }

                var facing = opponents[column].Traits | opponents[column + 4].Traits;
                if (i < 4 && opponents[i].Has(ArmourBreaking)) unit.Traits &= ~BlocksRanged;
                if ((behind & AlliesIntangible) != 0) unit.Traits |= Intangible;
                if (unit.Has(Melee))
                {
                    if ((adjacent & EmpowersMeleeWithFire) != 0) unit.Traits |= DamageFire;
                    if ((adjacent & EmpowersWithLightning) != 0) unit.Traits |= DamageLightning;
                }

                var both = unit.Has(Vampiric) ? 1 + 0.2 * (vampires - 1) : 1;
                if (isolated && unit.Has(Unleashed)) both *= 2;
                unit.Attack *= both * (1 + addedDamage / unit.Damage);
                unit.Health *= both;
                if (unit.Has(HitsTwice)) unit.Attack *= 2;
                if ((behind & BuffsAllies) != 0) unit.Attack *= 2;
                if ((aligned & MotivatingPercent) != 0) unit.Attack *= 1.5;
                if ((adjacent & BuffAlliedLife) != 0) unit.Health *= 1.5;
                if ((facing & SiphoningShot) != 0) unit.Health *= 0.5;

                // The data gives no durations, proc rates or summon stats. Discount
                // conditional effects and model daze spreading outside the facing lane.
                var daze = i < 4 ? DazesFrontline : DazeRanged;
                if (!unit.Has(Unstoppable) && (enemies & daze) != 0)
                    unit.Attack *= (facing & daze) != 0 ? 0.70 : 0.90;
                if ((facing & PreventsHealing) == 0)
                {
                    if ((adjacent & Healing) != 0) unit.Health *= 1.2;
                    if (unit.Has(Lifesteal)) unit.Health *= 1.15;
                }

                if ((adjacent & Rebirth) != 0 && (enemies & Consecrates) == 0) unit.Health *= 1.75;
                if (unit.Has(ExplodesCorpse)) unit.Attack *= 1 + 0.25 * supply;
                if (unit.Has(SummonsFromCorpse))
                {
                    unit.Attack *= 1 + 0.15 * supply;
                    unit.Health *= 1 + 0.15 * supply;
                }
            }
        }

        public static double Score(ReadOnlySpan<Unit> army, ReadOnlySpan<Unit> enemy)
        {
            Span<Unit> ours = stackalloc Unit[8];
            Span<Unit> theirs = stackalloc Unit[8];
            Prepare(army, enemy, ours);
            Prepare(enemy, army, theirs);
            double score = 0;
            for (var i = 0; i < 8; i++)
            {
                ref readonly var unit = ref ours[i];
                if (unit.Count == 0) continue;
                double dealt = 0, taken = 0, targets = 0, threats = 0;
                for (var j = 0; j < 8; j++)
                {
                    ref readonly var other = ref theirs[j];
                    if (other.Count == 0) continue;
                    var lane = other.Power * (i % 4 == j % 4 ? 3.0 : 1.0);
                    var outgoing = lane * ((j >= 4) == unit.Has(TargetsBackLine) ? 1.5 : 1);
                    var incoming = lane * ((i >= 4) == other.Has(TargetsBackLine) ? 1.5 : 1);
                    dealt += outgoing * DamageFactor(unit, other) / other.Health;
                    taken += incoming * DamageFactor(other, unit) * other.Attack;
                    targets += outgoing;
                    threats += incoming;
                }

                var back = unit.Has(Ranged | ThrownWeapon);
                var position = (i >= 4) == back ? 1 : back ? 0.68 : 0.55;
                var attack = targets > 0 ? dealt / targets : 1;
                var incomingDamage = threats > 0 ? taken / threats : 1;
                score += unit.Power * position * Math.Sqrt(unit.Attack * unit.Health * attack / Math.Max(0.1, incomingDamage));
            }

            return score;
        }
    }
}
