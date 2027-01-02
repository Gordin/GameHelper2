// <copyright file="PowerReport.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    /// <summary>One worker answer. Nodes stay empty until every candidate in range was calculated.</summary>
    internal sealed record PowerReport(string Key, string Stat, double Base, int Checked, int Total, PowerNode[]? Nodes, SeedRow[]? Seeds = null, SeedReference? Reference = null,
        SeedRow[]? Steps = null, SeedNotable[]? Notables = null)
    {
        public bool Finished => this.Nodes != null || this.Seeds != null;

        /// <summary>Seed 0 searches every number of the jewel. Otherwise only this one is calculated.</summary>
        public static string Timeless(string stat, int kind, int seed, int points, bool single) =>
            $"timeless:{stat}:{kind}:{seed}:{System.Math.Clamp(points, 0, 20)}:{(single ? 1 : 0)}";

        /// <summary>Worker request. It travels as a JSON string, so sync objects stay separate.</summary>
        public static string Request(string stat, int points, bool small) =>
            $"power:{stat}:{System.Math.Clamp(points, 1, 20)}:{(small ? 1 : 0)}";
    }

    /// <summary>
    ///     Numbers of a Timeless Jewel for one socket. The first Same numbers give exactly this row.
    ///     In the list of single notables the others only agree on that one notable.
    /// </summary>
    internal sealed record SeedRow(int Id, ushort Socket, int[] Seeds, int Count, double Gain, int Keystones,
        int Points, bool NewSocket, SeedStep[] Steps, int Same, SeedJewel? Current = null)
    {
        public int[] SameSeeds => this.Seeds[..System.Math.Min(this.Same, this.Seeds.Length)];
        public int[] OtherSeeds => this.Seeds[System.Math.Min(this.Same, this.Seeds.Length)..];
    }

    /// <summary>The jewel in the socket now. Seed is 0 for a jewel without a number.</summary>
    internal sealed record SeedJewel(string Name, int Seed)
    {
        public override string ToString() => this.Seed > 0 ? $"{this.Name} {this.Seed}" : this.Name;
    }

    /// <summary>
    ///     One change of a row. Kind is socket, owned, new or path. To is the replacement, if any.
    ///     The gains of all steps add up to the gain of the row.
    /// </summary>
    internal sealed record SeedStep(ushort Id, string Kind, string Name, double Gain, string? To = null);

    /// <summary>
    ///     One notable on its own. Before is its value with its own stats, After with the replacement.
    ///     Points is the cost to reach it. Row is the whole tree with the first number.
    /// </summary>
    internal sealed record SeedNotable(ushort Id, string Name, string To, double Before, double After, int Points, bool Taken, SeedRow Row)
    {
        public double Change => this.After - this.Before;
        public double? PerPoint => this.Points > 0 ? this.Change / this.Points : null;
    }

    /// <summary>The best use of the same points without the jewel. Steps holds the gain for 0, 1, 2 and more points.</summary>
    internal sealed record SeedReference(double Gain, int Points, string[] Names, double[] Steps);

    /// <summary>An unallocated node with the gain of its whole path. Path holds the node ids to allocate.</summary>
    internal sealed record PowerNode(ushort Id, string Name, string Kind, int Points, double Gain, ushort[] Path)
    {
        public double PerPoint => this.Gain / System.Math.Max(1, this.Points);

        /// <summary>Percent of the current value, or null when the build has none of this stat.</summary>
        public static double? Percent(double gain, double current) =>
            current > 0 ? gain / current * 100 : null;
    }
}
