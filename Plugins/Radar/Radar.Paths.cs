// <copyright file="Radar.Paths.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace Radar
{
    using System;
    using System.Collections.Generic;
    using System.Numerics;
    using ImGuiNET;

    public sealed partial class Radar
    {
        private enum PathKind { Poi, Entity, Tile }

        private readonly record struct PathRow(string Key, string Name, Vector2 Position, PathKind Kind, uint EntityId);

        private readonly List<PathRow> pathRows = new();
        private readonly Dictionary<IconPicker, string> pathIconNames = new();

        private const string AlcoveEntrance = "landmark:GnawingAlcoveEntrance";
        private const string AlcovePathPrefix = "area|" + AlcoveEntrance + "|";

        // Share the first entrance's visit while keeping routes and manual overrides independent.
        private static string VisitKey(string key) =>
            key.StartsWith(AlcovePathPrefix, StringComparison.Ordinal) ? AlcovePathPrefix + "0" : key;

        private bool IsPathHidden(string key)
        {
            // A manual choice takes precedence even while standing at the POI.
            if (this.areaPaths.Overrides.TryGetValue(key, out var visible))
            {
                return !visible;
            }

            // Abyss cracks and pit estimates retire on proximity independently of HideReachedPaths.
            return this.areaPaths.Reached.Contains(VisitKey(key)) &&
                (this.Settings.HideReachedPaths || key.StartsWith("abyss|", StringComparison.Ordinal));
        }

        private void TogglePath(string key)
        {
            this.areaPaths.Overrides[key] = this.IsPathHidden(key);
            this.SavePathHistory();
            this.RequestPathRefresh();
        }

        private void RequestPathRefresh()
        {
            this.nextPoiRecomputeTime = 0;
            this.nextEntityRecomputeTime = 0;
        }

        private void IndexPathIcons()
        {
            this.pathIconNames.Clear();
            var settings = this.Settings;
            foreach (var group in new[]
            {
                settings.BaseIcons, settings.DeliriumIcons, settings.BreachIcons, settings.ExpeditionIcons,
                settings.ExpeditionMarkerIcons, settings.ExpeditionModelIcons, settings.ExpeditionRemnantIcons,
                settings.RunestoneIcons, settings.RitualIcons, settings.SekhemasIcons, settings.TempleIcons,
                settings.BossIcons, settings.EssenceIcons,
            })
            {
                foreach (var (name, icon) in group)
                {
                    this.pathIconNames[icon] = name;
                }
            }
        }

        private void AddPathRow(string key, string name, Vector2 position, PathKind kind, uint entityId = 0)
        {
            if (this.Settings.ShowPathWindow)
            {
                this.pathRows.Add(new(key, name, position, kind, entityId));
            }
        }

        private bool HasRoute(PathRow row) => row.Kind switch
        {
            PathKind.Poi => this.Settings.ShowStraightLine || this.poiPathCache.GetValueOrDefault(row.Key) is { Count: > 1 },
            PathKind.Entity => this.entityPathCache.GetValueOrDefault(row.EntityId) is { Count: > 1 },
            _ => this.tileIconPathCache.GetValueOrDefault(row.Key) is { Count: > 1 },
        };

        private void DrawPathWindow()
        {
            var rows = this.pathRows;
            if (rows.Count == 0)
            {
                return;
            }

            var line = ImGui.GetTextLineHeightWithSpacing();
            var screen = ImGui.GetIO().DisplaySize;
            ImGui.SetNextWindowPos(new Vector2(line, screen.Y * 0.35f), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSizeConstraints(new Vector2(9 * line, 0), new Vector2(20 * line, 12 * line));
            if (ImGui.Begin(this.PluginText.Title("paths.title", "POI paths", "RadarPathWindow"),
                ref this.Settings.ShowPathWindow, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing))
            {
                // Stable order even when entity and tracked-node enumeration order changes.
                rows.Sort(static (a, b) =>
                {
                    var order = string.CompareOrdinal(a.Name, b.Name);
                    return order != 0 ? order : string.CompareOrdinal(a.Key, b.Key);
                });
                for (var i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    var hidden = this.IsPathHidden(row.Key);
                    var dim = hidden || !this.HasRoute(row);
                    var duplicate = (i > 0 && rows[i - 1].Name == row.Name) ||
                        (i + 1 < rows.Count && rows[i + 1].Name == row.Name);
                    var label = duplicate ? $"{row.Name} ({row.Position.X:0}, {row.Position.Y:0})" : row.Name;
                    ImGui.PushID(row.Key);
                    if (dim)
                    {
                        ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
                    }

                    if (ImGui.Selectable($"{label}###path"))
                    {
                        this.TogglePath(row.Key);
                    }

                    if (dim)
                    {
                        ImGui.PopStyleColor();
                    }

                    if (ImGui.IsItemHovered())
                    {
                        ImGui.BeginTooltip();
                        ImGui.TextUnformatted(label);
                        if (dim && !hidden)
                        {
                            ImGui.TextUnformatted(this.PluginText.T("paths.unavailable", "No route available"));
                        }

                        ImGui.TextUnformatted(hidden ? this.PluginText.T("paths.show", "Click to show this path")
                            : this.PluginText.T("paths.hide", "Click to hide this path"));
                        ImGui.EndTooltip();
                    }

                    ImGui.PopID();
                }
            }

            ImGui.End();
        }
    }
}
