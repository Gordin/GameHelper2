// <copyright file="TreeNodes.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Numerics;
    using GameHelper;
    using GameHelper.Plugin;
    using GameOffsets.Objects.UiElement;
    using static PoBCompare.GearReader;

    /// <summary>Finds the elements of the open character passive tree by skill graph id.</summary>
    internal sealed class TreeNodes
    {
        private const int MaxGroups = 8192;
        private const int MaxNodes = 512;
        private const double FrameBudgetMs = 1.5;

        private readonly Dictionary<ushort, nint> elements = [];
        private nint tree;
        private int group;
        private long retryAt;
        private long wrongSince;
        private long checkedAt;
        private (ushort Id, Vector2 Position, Vector2 Cursor) wrong;

        /// <summary>False while the hovered node is not where its element claims to be.</summary>
        public bool Aligned { get; private set; } = true;

        public int Count => this.elements.Count;

        public void Reset()
        {
            this.elements.Clear();
            this.tree = 0;
            this.group = 0;
            this.retryAt = 0;
            this.wrongSince = 0;
            this.Aligned = true;
        }

        /// <summary>Indexes the tree over several frames. Positions are always read live.</summary>
        public void Update(nint ui)
        {
            if (!HoverReader.TryGetTree(ui, out var root))
            {
                this.Reset();
                return;
            }

            if (root.Self != this.tree)
            {
                this.Reset();
                this.tree = root.Self;
            }

            if (!Count<nint>(root.ChildrensPtr, MaxGroups, out var groups)) return;
            if (this.group >= groups)
            {
                // The game can still be filling the tree right after it opens.
                if (Environment.TickCount64 < this.retryAt) return;
                this.group = 0;
            }

            var started = Stopwatch.GetTimestamp();
            while (this.group < groups && Stopwatch.GetElapsedTime(started).TotalMilliseconds < FrameBudgetMs)
            {
                var index = this.group++;
                if (!ReadAt(root.ChildrensPtr.First + index * IntPtr.Size, out nint address) || address == 0 ||
                    !ReadAt(address, out UiElementBaseOffset parent) || parent.Self != address ||
                    parent.ParentPtr != this.tree || !Count<nint>(parent.ChildrensPtr, MaxNodes, out var nodes)) continue;
                for (var i = 0; i < nodes; i++)
                {
                    if (ReadAt(parent.ChildrensPtr.First + i * IntPtr.Size, out nint node) && node != 0 &&
                        HoverReader.TryGetGraphId(node, out var id)) this.elements[id] = node;
                }
            }

            if (this.group >= groups) this.retryAt = Environment.TickCount64 + 3000;
        }

        /// <summary>The element is checked again on every read because the game can reuse its memory.</summary>
        public bool TryGetRect(ushort id, out Vector2 position, out Vector2 size)
        {
            position = size = default;
            return this.elements.TryGetValue(id, out var node) && ReadAt(node + 8, out nint self) && self == node &&
                HoverReader.TryGetGraphId(node, out var current) && current == id &&
                PluginUiElementReflection.TryGetAbsoluteRect(node, out position, out size);
        }

        /// <summary>
        ///     Compares the node under the cursor with its calculated rectangle. A patch or an
        ///     unknown zoom scale must hide the markers instead of pointing at the wrong node.
        /// </summary>
        public void CheckAlignment(ushort hovered, Vector2 cursor, long now)
        {
            this.checkedAt = now;
            if (!this.TryGetRect(hovered, out var position, out var size)) return;
            if (Covers(position, size, cursor))
            {
                this.wrongSince = 0;
                this.Aligned = true;
            }
            // While the tree is dragged or zoomed the tooltip belongs to an older position.
            // Only a still cursor over a still tree can prove that the markers are wrong.
            else if (this.wrongSince == 0 || this.wrong.Id != hovered ||
                Vector2.DistanceSquared(this.wrong.Position, position) > 1 || Vector2.DistanceSquared(this.wrong.Cursor, cursor) > 1)
            {
                this.wrongSince = now;
                this.wrong = (hovered, position, cursor);
            }
            else if (now - this.wrongSince > 800) this.Aligned = false;
        }

        /// <summary>Shows the markers again after a while. A wrong offset is found again on the next hover.</summary>
        public void Recover(long now)
        {
            if (this.Aligned || now - this.checkedAt < 1500) return;
            this.Aligned = true;
            this.wrongSince = 0;
        }

        internal static bool Covers(Vector2 position, Vector2 size, Vector2 cursor)
        {
            var slack = Vector2.Max(size * 0.25f, new Vector2(6));
            var from = position - slack;
            var to = position + size + slack;
            return cursor.X >= from.X && cursor.Y >= from.Y && cursor.X <= to.X && cursor.Y <= to.Y;
        }
    }
}
