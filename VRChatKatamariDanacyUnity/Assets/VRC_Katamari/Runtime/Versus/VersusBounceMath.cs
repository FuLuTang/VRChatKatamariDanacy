using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The bounce of the local ball off a remote ball (VERSUS_MODE section 5, B3): a push on the local
    /// ball's own velocity, nothing more. The remote ball is a picture of somebody else's ball; the
    /// other player's client does the same for its own ball, so the two push each other apart without
    /// anybody moving a ball they do not own. No swallowing and no score: that is the arbiter's (B5).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The balls touch when the centres are closer than the radii added. The push is along the
    /// horizontal line from the other ball to this one. Its size has two parts. If the balls are moving
    /// into each other, this ball takes its share of a bounce with the given restitution; the share is the
    /// other ball's part of the total volume, so a small ball is thrown away by a big one and a big ball
    /// hardly moves. If the balls overlap, this ball is also pushed out at a speed that grows with the
    /// overlap, so a ball that is parked on another does not stay inside it. The result is applied every
    /// frame the balls touch; it fades by itself when the balls separate faster than the push asks.
    /// </para>
    /// </remarks>
    public static class VersusBounceMath
    {
        public const float DefaultRestitution = 0.6f;
        /// <summary>Metres per second of push per metre of overlap.</summary>
        public const float DefaultSeparationGain = 4f;
        /// <summary>The most one frame may change the velocity by.</summary>
        public const float DefaultMaxDeltaMps = 12f;

        /// <summary>
        /// The velocity change to add to this ball, or false when the balls do not touch or nothing is
        /// needed. <paramref name="tieBreak"/> (+1 or -1, different for the two balls, e.g. from the
        /// order of the player ids) decides which way each goes when the centres are exactly on top of
        /// each other, so they do not both go the same way.
        /// </summary>
        public static bool TryBounce(float ownX, float ownY, float ownZ, float ownVx, float ownVz, float ownRadius,
            float otherX, float otherY, float otherZ, float otherVx, float otherVz, float otherRadius,
            float restitution, float separationGain, float maxDeltaMps, int tieBreak,
            out float deltaVx, out float deltaVz)
        {
            deltaVx = 0f;
            deltaVz = 0f;
            if (ownRadius <= 0f || otherRadius <= 0f) return false;
            float dx = ownX - otherX;
            float dy = ownY - otherY;
            float dz = ownZ - otherZ;
            float distance = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
            float reach = ownRadius + otherRadius;
            if (float.IsNaN(distance) || distance >= reach) return false;

            float flat = Mathf.Sqrt(dx * dx + dz * dz);
            float nx;
            float nz;
            if (flat < 1e-4f)
            {
                nx = tieBreak >= 0 ? 1f : -1f;
                nz = 0f;
            }
            else
            {
                nx = dx / flat;
                nz = dz / flat;
            }

            float own3 = ownRadius * ownRadius * ownRadius;
            float other3 = otherRadius * otherRadius * otherRadius;
            float share = other3 / (own3 + other3);

            // Normal speed of this ball relative to the other: negative = moving into it.
            float relative = (ownVx - otherVx) * nx + (ownVz - otherVz) * nz;
            float push = 0f;
            if (relative < 0f) push = -(1f + restitution) * relative * share;

            float overlap = reach - distance;
            float wanted = overlap * separationGain;
            float afterRelative = relative + push / share;
            if (afterRelative < wanted) push = push + (wanted - afterRelative) * share;

            if (push > maxDeltaMps) push = maxDeltaMps;
            if (push <= 1e-4f) return false;
            deltaVx = nx * push;
            deltaVz = nz * push;
            return true;
        }
    }
}
