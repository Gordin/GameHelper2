// <copyright file="AbyssScatter.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Radar
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Linq;
    using System.Numerics;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.RemoteObjects.States.InGameStateObjects;

    /// <summary>Collects static Abyss placements across awake and sleeping scans of one area.</summary>
    internal sealed class AbyssScatter
    {
        internal const string EntityPath = "Metadata/MiscellaneousObjects/DoodadNoBlocking";
        private const string Folder = "Metadata/Terrain/Doodads/Leagues/AbyssNew/Scatter/";
        private static readonly HashSet<string> Models = Enumerable.Range(1, 12)
            .Select(i => $"{Folder}scatter{i:00}.ao")
            .Append(Folder + "DecalScatter01.ao")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentDictionary<uint, Vector2> points = new();

        // Use the same spacing when a confirmed pit replaces a terrain estimate.
        // In Crypt the estimated center can be a full tile off on one axis and half on the other.
        internal static bool IsSamePit(Vector2 a, Vector2 b) => Vector2.DistanceSquared(a, b) < 33 * 33;

        internal void Observe(Entity entity, float[][] heights)
        {
            if (this.points.ContainsKey(entity.Id) ||
                !entity.TryGetComponent<Animated>(out var animated) || !Models.Contains(animated.ModelPath) ||
                !entity.TryGetComponent<Positioned>(out var positioned) || !positioned.TryReadGridPosition(out var grid) ||
                grid.Y <= 0 || grid.Y >= heights.Length || grid.X <= 0 || grid.X >= heights[grid.Y].Length)
            {
                return;
            }

            this.points.TryAdd(entity.Id, new Vector2(grid.X, grid.Y));
        }

        // Pits lie on half-tile intersections. In Canyon, scatter leaves an empty
        // center with a ring of props 33-43 grid units away. These are estimates
        // until the server supplies an AbyssFinalNodeBase at the location.
        internal List<Vector2> Targets(byte[] walkable, int bytesPerRow)
        {
            const float step = 11.5f;
            var candidates = new Dictionary<Vector2, List<Vector2>>();
            var blocked = new HashSet<Vector2>();
            foreach (var point in this.points.Values)
            {
                var origin = Vector2.Round(point / step);
                for (var y = -4; y <= 4; y++)
                {
                    for (var x = -4; x <= 4; x++)
                    {
                        var center = (origin + new Vector2(x, y)) * step;
                        var offset = point - center;
                        var distance = offset.LengthSquared();
                        if (distance < 33 * 33)
                        {
                            blocked.Add(center);
                        }
                        else if (distance <= 43 * 43 && !blocked.Contains(center))
                        {
                            if (!candidates.TryGetValue(center, out var ring))
                            {
                                candidates[center] = ring = new();
                            }

                            ring.Add(offset);
                        }
                    }
                }
            }

            var result = new List<Vector2>();
            foreach (var (center, ring) in candidates.OrderByDescending(c => c.Value.Count)
                         .ThenBy(c => c.Key.X).ThenBy(c => c.Key.Y))
            {
                if (center.X <= 0 || center.Y <= 0 || blocked.Contains(center) || ring.Count < 4 ||
                    !LineWalker.IsWalkable(walkable, bytesPerRow, (int)center.X, (int)center.Y) ||
                    result.Any(other => IsSamePit(center, other)))
                {
                    continue;
                }

                // Reject dense lines of scatter along a crack and one-sided clusters.
                var directions = ring.Select(Vector2.Normalize).ToArray();
                if (HasThreeDirections(directions))
                {
                    result.Add(center);
                }
            }

            return result;
        }

        private static bool HasThreeDirections(Vector2[] directions)
        {
            // Require three props separated pairwise by at least 45 degrees.
            const float maxDot = 0.707107f;
            for (var i = 0; i < directions.Length; i++)
            {
                for (var j = 0; j < i; j++)
                {
                    if (Vector2.Dot(directions[i], directions[j]) > maxDot)
                    {
                        continue;
                    }

                    for (var k = 0; k < j; k++)
                    {
                        if (Vector2.Dot(directions[i], directions[k]) <= maxDot &&
                            Vector2.Dot(directions[j], directions[k]) <= maxDot)
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }
    }
}
