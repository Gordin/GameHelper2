// <copyright file="EntityPois.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Radar
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Numerics;
    using System.Threading;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.RemoteObjects.States.InGameStateObjects;

    /// <summary>
    /// Resolves landmarks placed on generic terrain. Each area instance owns its own
    /// snapshot so a late sleeping-entity scan cannot populate the next area's POIs.
    /// </summary>
    internal sealed class EntityPois
    {
        private readonly Dictionary<string, string> paths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> icons = new(StringComparer.Ordinal);
        private int missing;

        internal EntityPois(Dictionary<string, string>? entries)
        {
            if (entries == null)
            {
                return;
            }

            foreach (var key in entries.Keys)
            {
                if (key.StartsWith("entity:", StringComparison.Ordinal))
                {
                    // A room may contain both a stationary marker and an encounter NPC.
                    foreach (var path in key["entity:".Length..].Split('|'))
                    {
                        this.paths[path] = key;
                    }

                    this.missing++;
                }
                else if (key.StartsWith("minimap:", StringComparison.Ordinal))
                {
                    var name = key["minimap:".Length..];
                    this.icons[name + "Active"] = key;
                    this.icons[name + "Inactive"] = key;
                    this.missing++;
                }
            }
        }

        internal ConcurrentDictionary<string, List<Vector2>> Locations { get; } = new();

        internal bool HasMissing => Volatile.Read(ref this.missing) > 0;

        internal bool MayMatch(string path) =>
            this.HasMissing && (this.icons.Count > 0 || this.paths.ContainsKey(path));

        internal void Observe(Entity entity)
        {
            if (!this.HasMissing)
            {
                return;
            }

            if (!this.paths.TryGetValue(entity.Path, out var key) &&
                (this.icons.Count == 0 || !entity.TryGetComponent<MinimapIcon>(out var icon) ||
                 icon.IconName == null || !this.icons.TryGetValue(icon.IconName, out key)))
            {
                return;
            }

            if (!entity.TryGetComponent<Render>(out var render))
            {
                return;
            }

            var pos = render.GridPosition;
            if (pos.X > 0 && pos.Y > 0 && float.IsFinite(pos.X) && float.IsFinite(pos.Y) &&
                this.Locations.TryAdd(key, [new Vector2(pos.X, pos.Y)]))
            {
                Interlocked.Decrement(ref this.missing);
            }
        }
    }
}
