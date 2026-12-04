namespace VRCKatamari.Versus
{
    /// <summary>
    /// Which ball object belongs to whom and who shows what (VERSUS_MODE section 2.0): eight ball objects are
    /// built in the scene, the object of index k belongs to roster cell k of the round, and the local
    /// player writes only the object of their own cell. Pure functions over the arbiter's roster.
    /// </summary>
    /// <remarks>
    /// The roster cells are fixed from the lock (Preparing) to the end of the round, so a cell is a stable
    /// object index for the whole round; before the lock the cells shift when somebody leaves, so no cell
    /// is handed out then. A negative id is a player who left a locked roster: that object shows nothing
    /// and nobody writes it. The local flow enters the round at the same moment on every client
    /// (<see cref="VersusMatchMath.ShouldBeInRound"/>), which is when the owner of the cell's object claims
    /// it.
    /// </remarks>
    public static class VersusBallPoolMath
    {
        /// <summary>A remote ball that has sent nothing for this long is not drawn (a frozen client).</summary>
        public const float DefaultStaleSeconds = 3f;

        /// <summary>
        /// The pool index (= roster cell) of a player for the round that is locked, or -1 when the roster is
        /// not locked or the player is not on it.
        /// </summary>
        public static int PoolIndexOf(int phase, int[] rosterIds, int playerId)
        {
            if (!VersusMatchMath.IsLockedPhase(phase)) return -1;
            return VersusMatchMath.IndexOf(rosterIds, playerId);
        }

        /// <summary>True when the cell holds this very player (present, not left).</summary>
        public static bool IsMine(int cellPlayerId, int localPlayerId)
        {
            return cellPlayerId > 0 && cellPlayerId == localPlayerId;
        }

        /// <summary>The local player has to take over the ball object of its cell: it is theirs and they do not own it yet.</summary>
        public static bool NeedsOwnership(int cellPlayerId, int localPlayerId, bool isOwner, bool inRound)
        {
            return inRound && IsMine(cellPlayerId, localPlayerId) && !isOwner;
        }

        /// <summary>The local player may write this ball object: their cell, their ownership, the round running.</summary>
        public static bool MayWrite(int cellPlayerId, int localPlayerId, bool isOwner, int phase, bool inRound)
        {
            return inRound && isOwner && phase == VersusMatchMath.PhasePlaying
                && IsMine(cellPlayerId, localPlayerId);
        }

        /// <summary>The local client takes part in the picture of the round: it plays in it or watches it (B6).</summary>
        public static bool WatchesRound(bool localInRound, bool localSpectating)
        {
            return localInRound || localSpectating;
        }

        /// <summary>
        /// A remote ball is drawn: another present player's cell, the round playing, the local client in
        /// the round or watching it (<see cref="WatchesRound"/>), something received, the sender says live,
        /// and it was heard from lately.
        /// </summary>
        public static bool ShowsRemote(int cellPlayerId, int localPlayerId, int phase, bool localWatches,
            bool hasSamples, bool live, bool stale)
        {
            if (cellPlayerId <= 0 || cellPlayerId == localPlayerId) return false;
            if (phase != VersusMatchMath.PhasePlaying || !localWatches) return false;
            return hasSamples && live && !stale;
        }

        public static bool IsStale(float now, float lastReceived, float limitSeconds)
        {
            return now - lastReceived > limitSeconds;
        }

        /// <summary>How many other players' balls the local player should see (present ids other than their own).</summary>
        public static int RemoteCount(int[] rosterIds, int localPlayerId)
        {
            if (rosterIds == null) return 0;
            int count = 0;
            for (int i = 0; i < rosterIds.Length; i++)
            {
                if (rosterIds[i] > 0 && rosterIds[i] != localPlayerId) count = count + 1;
            }
            return count;
        }

        /// <summary>+1 for the higher id, -1 for the lower: the two balls of a pair push opposite ways when exactly on top of each other.</summary>
        public static int TieBreak(int ownPlayerId, int otherPlayerId)
        {
            return ownPlayerId > otherPlayerId ? 1 : -1;
        }
    }
}
