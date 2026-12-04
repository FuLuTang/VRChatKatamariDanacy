using UnityEngine;

namespace VRCKatamari.Editor.LevelBuild
{
    /// <summary>
    /// The numbers behind the screen-size culling of scene props (<see cref="PropScreenCull"/>):
    /// which props get a one-level <c>LODGroup</c>, and the screen-relative height below which
    /// Unity stops drawing them. No scene, no component.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A <c>LODGroup</c> with one level and no level after it is "draw while the object's
    /// bounding size covers at least this share of the screen height, cull below it". The share
    /// already scales with distance and size (it is the object's size divided by what the camera
    /// sees at that distance), so a tiny prop disappears close up and a big one far away; this
    /// class only picks the share. A small prop is cut at 1 % of the screen height (about one
    /// degree in a headset), a prop of <see cref="MaxCullableSizeM"/> at half of that. Larger
    /// props get no group at all: they are cheap to keep and a missing building reads as a bug.
    /// </para>
    /// </remarks>
    public static class PropScreenCullMath
    {
        /// <summary>Screen-relative height below which a prop of <see cref="SmallSizeM"/> or less is culled.</summary>
        public const float SmallPropCullHeight = 0.01f;

        /// <summary>The same for a prop of <see cref="MaxCullableSizeM"/>; sizes in between interpolate.</summary>
        public const float LargestCullablePropCullHeight = 0.005f;

        /// <summary>Largest edge, metres, up to which the full <see cref="SmallPropCullHeight"/> applies.</summary>
        public const float SmallSizeM = 0.5f;

        /// <summary>A prop with a larger edge than this (metres) gets no LODGroup.</summary>
        public const float MaxCullableSizeM = 2f;

        /// <summary>Two heights closer than this are the same setting (no rewrite on re-import).</summary>
        public const float HeightTolerance = 1e-4f;

        /// <summary>
        /// The culling height for a prop whose largest bounding edge is <paramref name="largestEdgeM"/>,
        /// or false when the prop gets no LODGroup (no usable size, or bigger than
        /// <see cref="MaxCullableSizeM"/>).
        /// </summary>
        public static bool TryCullHeight(float largestEdgeM, out float height)
        {
            height = 0f;
            if (float.IsNaN(largestEdgeM) || float.IsInfinity(largestEdgeM) || largestEdgeM <= 0f) return false;
            if (largestEdgeM > MaxCullableSizeM) return false;
            if (largestEdgeM <= SmallSizeM)
            {
                height = SmallPropCullHeight;
                return true;
            }
            float t = (largestEdgeM - SmallSizeM) / (MaxCullableSizeM - SmallSizeM);
            height = SmallPropCullHeight + (LargestCullablePropCullHeight - SmallPropCullHeight) * t;
            return true;
        }

        /// <summary>
        /// Whether an existing group is the one this pass would write: a single level whose height
        /// matches and whose renderer set is exactly <paramref name="wantedCount"/> renderers it
        /// already holds (<paramref name="sameRenderers"/>).
        /// </summary>
        public static bool IsUpToDate(int levelCount, float currentHeight, float wantedHeight, bool sameRenderers)
        {
            return levelCount == 1 && sameRenderers
                && Mathf.Abs(currentHeight - wantedHeight) <= HeightTolerance;
        }

        /// <summary>A group with two or more levels was authored by hand: this pass never touches it.</summary>
        public static bool IsOwnGroup(int levelCount)
        {
            return levelCount <= 1;
        }
    }
}
