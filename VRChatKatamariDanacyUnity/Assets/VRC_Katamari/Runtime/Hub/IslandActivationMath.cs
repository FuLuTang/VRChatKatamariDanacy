using VRCKatamari.Core;

namespace VRCKatamari.Hub
{
    /// <summary>
    /// Which level islands are switched on. The steady-state rule is the local player's
    /// position (<see cref="IslandPresenceMath"/> says which island the player is in); two
    /// short-lived requests can hold an island open on top of it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An island that is not active costs nothing: its renderers are not drawn and none of
    /// its behaviours (pickup field, motion, prop fall, terrain, arena) run Update. The state
    /// is a pure function of three facts, so <see cref="LevelSwitchHost"/> never keeps a
    /// per-island flag that could drift from them.
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>presenceLevel</c>: the island the local player (or the ball they
    /// ride) is inside, -1 in the room or anywhere else.</description></item>
    /// <item><description><c>pinnedLevel</c>: the level the interaction flow has just asked to
    /// start. It keeps that island open from the moment the switch registers its world until
    /// the player is seen inside it (or a timeout), because the player is still in the room
    /// for the frames between the request and the teleport.</description></item>
    /// <item><description><c>forcedLevel</c>: an island held open regardless of where the
    /// player stands (a versus spectator watching the arena from the room).</description></item>
    /// </list>
    /// </remarks>
    public static class IslandActivationMath
    {
        /// <summary>Whether island <paramref name="levelIndex"/> should be switched on.</summary>
        public static bool ShouldBeActive(int levelIndex, int presenceLevel, int pinnedLevel,
            int forcedLevel)
        {
            if (levelIndex < 0) return false;
            if (levelIndex == presenceLevel) return true;
            if (levelIndex == pinnedLevel) return true;
            return levelIndex == forcedLevel;
        }

        /// <summary>
        /// The island lists must have one entry per level; the assembler refuses anything
        /// else, because an index that points at the wrong island would hide the level
        /// the player is standing in.
        /// </summary>
        public static bool RootsMatchLevels(int rootCount, int levelCount)
        {
            return rootCount >= 0 && rootCount == levelCount;
        }

        /// <summary>How many of <paramref name="levelCount"/> islands are on for the given state.</summary>
        public static int ActiveCount(int levelCount, int presenceLevel, int pinnedLevel,
            int forcedLevel)
        {
            int n = 0;
            for (int i = 0; i < levelCount; i++)
            {
                if (ShouldBeActive(i, presenceLevel, pinnedLevel, forcedLevel)) n++;
            }
            return n;
        }

        /// <summary>
        /// Whether the pin on an island has run out: the player never showed up inside it
        /// (a teleport that did not land). A non-finite clock counts as expired.
        /// </summary>
        public static bool PinExpired(float nowSeconds, float pinUntilSeconds)
        {
            if (!KatamariMath.IsFiniteFloat(nowSeconds) || !KatamariMath.IsFiniteFloat(pinUntilSeconds)) return true;
            return nowSeconds >= pinUntilSeconds;
        }

        /// <summary>
        /// Whether the pin should be dropped now: the player is inside the pinned island
        /// (the position rule takes over), or the pin timed out. Without island bounds
        /// (<paramref name="presenceKnown"/> false) nothing can show the player arrived, so the
        /// pin stays until the switch host drops it explicitly.
        /// </summary>
        public static bool ShouldDropPin(int pinnedLevel, int presenceLevel, bool presenceKnown,
            float nowSeconds, float pinUntilSeconds)
        {
            if (pinnedLevel < 0) return false;
            if (!presenceKnown) return false;
            if (presenceLevel == pinnedLevel) return true;
            return PinExpired(nowSeconds, pinUntilSeconds);
        }
    }
}
