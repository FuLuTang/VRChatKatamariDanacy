namespace VRCKatamari.Pickup
{
    /// <summary>
    /// Decides who owns the collision of a pickup prop that is too big to roll up yet:
    /// the prop's own runtime proxy (the oriented box or convex proxy the pickup host bakes
    /// every scan), or the static boxes the level authored for the same item id (its twin).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The reference level's big scenery is one object with two registrations: a pickup row
    /// (it can be rolled up once the ball is big enough) and, when the importer split its
    /// convex hull, several static boxes carrying the same id. Both described the same
    /// geometry, but the prop side is the whole-item box, and that box is far larger than the
    /// split parts: it covers the empty space between a rack's legs (an invisible wall). One
    /// object, one collision owner: while every authored twin box is live in the arena, the
    /// twin owns the collision and the prop row submits no solid. The row still exists for
    /// the absorb gate, so it can be rolled up; rolling it up removes the twin boxes.
    /// </para>
    /// <para>
    /// The twin only counts when it is complete. A twin box that was authored but is not
    /// live (refused at bake, listed as a ramp, already removed, or the arena's table is a
    /// different level's) must not silently take the collision away, so the prop keeps its
    /// own proxy and the caller reports the gap. A mobile prop keeps its own proxy too: the
    /// static twin does not follow it.
    /// </para>
    /// </remarks>
    public static class PropCollisionOwnerMath
    {
        /// <summary>No twin box is authored for this item: the prop's own proxy is the collision.</summary>
        public const int OwnerPropNoTwin = 0;

        /// <summary>Every authored twin box is live: the twin owns the collision, the prop submits none.</summary>
        public const int OwnerTwinSolid = 1;

        /// <summary>
        /// A twin is authored but not completely live: the prop keeps its own proxy so the
        /// item is never left without collision; the caller counts it as a registration gap.
        /// </summary>
        public const int OwnerPropTwinIncomplete = 2;

        /// <summary>The prop moves, the static twin does not: the prop's own proxy is the collision.</summary>
        public const int OwnerPropMobile = 3;

        /// <summary>
        /// Who owns the collision of an absorb-proof prop.
        /// </summary>
        /// <param name="rowMobile">True when the prop's row moves (a static twin cannot follow it).</param>
        /// <param name="authoredTwinCount">Static boxes the level authored with this item id (0 = none).</param>
        /// <param name="liveTwinCount">Of those, boxes registered with the motor and not removed now.</param>
        public static int Decide(bool rowMobile, int authoredTwinCount, int liveTwinCount)
        {
            if (authoredTwinCount <= 0) return OwnerPropNoTwin;
            if (rowMobile) return OwnerPropMobile;
            if (liveTwinCount < 0) return OwnerPropTwinIncomplete;
            if (liveTwinCount < authoredTwinCount) return OwnerPropTwinIncomplete;
            return OwnerTwinSolid;
        }

        /// <summary>True when the prop row may submit its own runtime collision solid for this decision.</summary>
        public static bool PropSubmitsCollision(int owner)
        {
            return owner != OwnerTwinSolid;
        }

        /// <summary>True when the decision is a registration gap the host must report.</summary>
        public static bool IsRegistrationGap(int owner)
        {
            return owner == OwnerPropTwinIncomplete;
        }
    }
}
