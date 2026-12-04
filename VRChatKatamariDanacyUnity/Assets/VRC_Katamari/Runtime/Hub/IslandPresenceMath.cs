using UnityEngine;
using VRCKatamari.Core;

namespace VRCKatamari.Hub
{
    /// <summary>
    /// Which level island a point is in. The point is the local player's position, or the
    /// ball's centre while they ride it; the islands are axis-aligned boxes of each level's
    /// playable area (written by the assembler from the island's renderers and colliders,
    /// without the drawn backdrop).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two margins make the answer stable. A point enters an island when it is inside the box
    /// grown by the <em>enter</em> margin, and leaves it only when it is outside the box grown
    /// by the larger <em>stay</em> margin, so a player (or a ball bouncing on the edge) cannot
    /// flicker an island on and off at the boundary. The vertical margin is one generous
    /// value: a ball that falls off the island must not read as "left" before the round's own
    /// kill plane or the world's respawn height deals with it.
    /// </para>
    /// <para>
    /// A teleport is the usual way across islands (they are 1000 m or more apart). A jump
    /// larger than <see cref="DefaultJumpMeters"/> between two reads ignores the previous
    /// answer, so the destination is classified fresh with the enter margin and no stay band
    /// can hold the old island open. Pure functions, no scene access.
    /// </para>
    /// </remarks>
    public static class IslandPresenceMath
    {
        public const int None = -1;
        public const float DefaultEnterMarginM = 25f;
        public const float DefaultStayMarginM = 100f;
        public const float DefaultVerticalMarginM = 200f;
        public const float DefaultJumpMeters = 50f;

        /// <summary>
        /// Whether <paramref name="point"/> is inside the box (centre, half extents) grown by
        /// <paramref name="marginXzM"/> on X and Z and <paramref name="marginYM"/> on Y.
        /// Non-finite input is never inside.
        /// </summary>
        public static bool Contains(Vector3 point, Vector3 center, Vector3 halfExtents,
            float marginXzM, float marginYM)
        {
            if (!KatamariMath.IsFiniteVector(point)) return false;
            if (!KatamariMath.IsFiniteVector(center)) return false;
            if (!KatamariMath.IsFiniteVector(halfExtents)) return false;
            float mx = marginXzM > 0f ? marginXzM : 0f;
            float my = marginYM > 0f ? marginYM : 0f;
            float hx = halfExtents.x > 0f ? halfExtents.x : 0f;
            float hy = halfExtents.y > 0f ? halfExtents.y : 0f;
            float hz = halfExtents.z > 0f ? halfExtents.z : 0f;
            if (Abs(point.x - center.x) > hx + mx) return false;
            if (Abs(point.z - center.z) > hz + mx) return false;
            return Abs(point.y - center.y) <= hy + my;
        }

        /// <summary>
        /// The island index the point is in, or <see cref="None"/>. <paramref name="current"/>
        /// is the answer the last read gave (-1 for none): it is kept while the point stays
        /// inside its stay band. Otherwise the island whose enter box holds the point wins,
        /// the one with the nearest centre when boxes overlap.
        /// </summary>
        public static int Resolve(Vector3 point, Vector3[] centers, Vector3[] halfExtents,
            int count, int current, float enterMarginM, float stayMarginM, float verticalMarginM)
        {
            if (centers == null || halfExtents == null) return None;
            int n = count;
            if (n > centers.Length) n = centers.Length;
            if (n > halfExtents.Length) n = halfExtents.Length;
            if (n <= 0) return None;

            float stay = stayMarginM;
            if (stay < enterMarginM) stay = enterMarginM;
            if (current >= 0 && current < n
                && Contains(point, centers[current], halfExtents[current], stay, verticalMarginM))
            {
                return current;
            }

            int best = None;
            float bestDistance = 0f;
            for (int i = 0; i < n; i++)
            {
                if (!Contains(point, centers[i], halfExtents[i], enterMarginM, verticalMarginM))
                {
                    continue;
                }
                float dx = point.x - centers[i].x;
                float dz = point.z - centers[i].z;
                float d = dx * dx + dz * dz;
                if (best < 0 || d < bestDistance)
                {
                    best = i;
                    bestDistance = d;
                }
            }
            return best;
        }

        /// <summary>
        /// The probe point: the ball's centre while the player rides it (the station can
        /// report the player's position somewhere else, see HubLevelLauncher.UpdateHoldInLevel),
        /// the player's own position otherwise. A non-finite ball centre falls back to the player.
        /// </summary>
        public static Vector3 ProbePoint(bool seated, Vector3 ballCenter, Vector3 playerPosition)
        {
            if (seated && KatamariMath.IsFiniteVector(ballCenter)) return ballCenter;
            return playerPosition;
        }

        /// <summary>
        /// Whether the move from <paramref name="previous"/> to <paramref name="now"/> is a
        /// teleport (farther than <paramref name="jumpMeters"/>, or not measurable).
        /// </summary>
        public static bool IsJump(Vector3 previous, Vector3 now, float jumpMeters)
        {
            if (!KatamariMath.IsFiniteVector(previous)) return true;
            if (!KatamariMath.IsFiniteVector(now)) return true;
            float dx = now.x - previous.x;
            float dy = now.y - previous.y;
            float dz = now.z - previous.z;
            return dx * dx + dy * dy + dz * dz > jumpMeters * jumpMeters;
        }

        /// <summary>
        /// The "current island" to hand to <see cref="Resolve"/>: the last answer, or
        /// <see cref="None"/> when there is no previous read or the point jumped, so the stay
        /// band never carries an island across a teleport.
        /// </summary>
        public static int CurrentForResolve(int lastPresence, bool hasPrevious, Vector3 previous,
            Vector3 now, float jumpMeters)
        {
            if (!hasPrevious) return None;
            if (IsJump(previous, now, jumpMeters)) return None;
            return lastPresence;
        }

        /// <summary>
        /// Whether the margins fit between two islands the assembler placed
        /// <paramref name="gapM"/> apart: the stay bands of neighbours must not touch, or one
        /// island's band could hold it open while the player is inside the other.
        /// </summary>
        public static bool MarginsFitGap(float gapM, float stayMarginM)
        {
            return gapM > 2f * stayMarginM;
        }

        private static float Abs(float v)
        {
            return v < 0f ? -v : v;
        }
    }
}
