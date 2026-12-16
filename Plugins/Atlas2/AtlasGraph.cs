namespace Atlas2
{
    using GameOffsets.Natives;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Numerics;

    // Placement of the atlas graph lines.
    public sealed partial class Atlas2
    {
        private const int GraphZoomSamples = 500;
        private readonly List<float> graphZoomRatios = new();

        // Pixels per step on the atlas grid; 0 until connected maps have been seen.
        private float graphZoom;

        // The distance between connected maps on screen follows the zoom of the atlas.
        private void UpdateGraphZoom(IReadOnlyDictionary<StdTuple2D<int>, Vector2> centers)
        {
            graphZoomRatios.Clear();
            foreach (var node in nodeCache)
            {
                if (graphZoomRatios.Count >= GraphZoomSamples)
                    break;
                if (!centers.TryGetValue(node.GridPosition, out var from))
                    continue;

                foreach (var target in node.ConnectedGridPositions)
                {
                    if (!centers.TryGetValue(target, out var to))
                        continue;

                    float steps = new Vector2(node.GridPosition.X - target.X, node.GridPosition.Y - target.Y).Length();
                    float ratio = steps > 0f ? Vector2.Distance(from, to) / steps : 0f;
                    if (ratio > 0f && float.IsFinite(ratio))
                        graphZoomRatios.Add(ratio);
                }
            }

            if (graphZoomRatios.Count == 0)
                return;

            graphZoomRatios.Sort();
            graphZoom = graphZoomRatios[graphZoomRatios.Count / 2];
        }

        // The configured offset is in pixels, so it only fits the zoom level it was set at.
        private Vector2 CurrentGraphOffset()
        {
            var offset = new Vector2(Settings.AtlasGraphOffsetX, Settings.AtlasGraphOffsetY);
            if (graphZoom <= 0f)
                return offset;

            if (Settings.AtlasGraphOffsetZoom <= 0f)
                Settings.AtlasGraphOffsetZoom = graphZoom;

            return offset * (graphZoom / Settings.AtlasGraphOffsetZoom);
        }

        // Re-expresses the offset at the current zoom, so the sliders edit what is on screen.
        private void RebaseGraphOffset()
        {
            if (graphZoom <= 0f)
                return;

            var offset = CurrentGraphOffset();
            Settings.AtlasGraphOffsetX = offset.X;
            Settings.AtlasGraphOffsetY = offset.Y;
            Settings.AtlasGraphOffsetZoom = graphZoom;
        }

        // Whether any part of the segment lies within the bounds.
        private static bool SegmentCrosses(RectangleF bounds, Vector2 a, Vector2 b)
        {
            float start = 0f, end = 1f;
            var along = b - a;
            return Clip(-along.X, a.X - bounds.Left) && Clip(along.X, bounds.Right - a.X)
                && Clip(-along.Y, a.Y - bounds.Top) && Clip(along.Y, bounds.Bottom - a.Y);

            bool Clip(float direction, float distance)
            {
                if (direction == 0f)
                    return distance >= 0f;

                float at = distance / direction;
                if (direction < 0f)
                    start = MathF.Max(start, at);
                else
                    end = MathF.Min(end, at);

                return start <= end;
            }
        }
    }
}
