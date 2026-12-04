namespace VRCKatamari.Versus
{
    /// <summary>
    /// The local player's side of the shared ledger (VERSUS_MODE B4) as pure functions over caller-owned arrays:
    /// the list of absorptions that were shown at once but are not confirmed yet, the batches that go to the
    /// owner (and go again when nothing came back), how the owner's table settles each of them, and the hop
    /// requests of the bank zones.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nothing comes back as a reply. The owner changes the synced table and rows and the client reads the
    /// answer from them: a claimed row that now belongs to this cell is confirmed, one that belongs to another cell
    /// is refused (the attached prop comes off the ball), one that is still free is not answered yet (it is sent
    /// again after <c>resendAfter</c> seconds, and at once when the owner changed; the owner takes a repeated claim
    /// of the same row as already decided, so the repeat cannot count twice).
    /// </para>
    /// <para>
    /// The ball's volume the client shows is the confirmed growth plus the gains of the claims still pending, so a
    /// refused claim takes its gain away again and a confirmed one changes nothing (its gain moved from pending to
    /// confirmed).
    /// </para>
    /// </remarks>
    public static class VersusPredictMath
    {
        public const int PendingCapacity = 128;

        public const int HopActionNone = 0;
        public const int HopActionSendNew = 1;
        public const int HopActionResend = 2;

        /// <summary>Adds one claim to the pending list (never sent yet). False when it is already there or the list is full.</summary>
        public static bool Add(int[] claims, long[] gains, float[] sentAt, ref int count, int claim, long gain)
        {
            if (claims == null || gains == null || sentAt == null) return false;
            if (count >= claims.Length || count >= gains.Length || count >= sentAt.Length) return false;
            for (int i = 0; i < count; i++)
            {
                if (claims[i] == claim) return false;
            }
            claims[count] = claim;
            gains[count] = gain;
            sentAt[count] = -1f;
            count = count + 1;
            return true;
        }

        /// <summary>The gains of every claim still pending, summed (saturating at long.MaxValue).</summary>
        public static long PendingGainSum(long[] gains, int count)
        {
            long sum = 0L;
            for (int i = 0; i < count && gains != null && i < gains.Length; i++)
            {
                if (gains[i] > 0L && sum > long.MaxValue - gains[i]) return long.MaxValue;
                sum = sum + gains[i];
            }
            return sum;
        }

        /// <summary>
        /// Settles the pending claims against the table. Confirmed and refused ones leave the list (in place, order
        /// kept); a claim of another round leaves it too and counts as <paramref name="stale"/>. The rows of the
        /// refused ones are written to <paramref name="refusedRows"/> (as many as fit).
        /// </summary>
        public static void Settle(int[] claims, long[] gains, float[] sentAt, ref int count, byte[] view, int rowCount,
            int myCell, int currentGeneration, int[] refusedRows, out int confirmed, out int refused, out int stale)
        {
            confirmed = 0;
            refused = 0;
            stale = 0;
            int write = 0;
            for (int read = 0; read < count; read++)
            {
                int claim = claims[read];
                int row = VersusLedgerMath.ClaimRow(claim);
                if (VersusLedgerMath.ClaimGeneration(claim) != (currentGeneration & 0xFFFF))
                {
                    stale = stale + 1;
                    continue;
                }
                int taker = view != null && row < rowCount && row < view.Length ? view[row] : 0;
                if (taker == myCell + 1)
                {
                    confirmed = confirmed + 1;
                    continue;
                }
                if (taker != 0)
                {
                    if (refusedRows != null && refused < refusedRows.Length) refusedRows[refused] = row;
                    refused = refused + 1;
                    continue;
                }
                if (write != read)
                {
                    claims[write] = claims[read];
                    gains[write] = gains[read];
                    sentAt[write] = sentAt[read];
                }
                write = write + 1;
            }
            count = write;
        }

        /// <summary>
        /// Picks the claims to send now (never sent, or sent <paramref name="resendAfter"/> seconds ago or more),
        /// at most <paramref name="batch"/>.Length of them, and stamps them as sent. Returns how many.
        /// </summary>
        public static int CollectDue(int[] claims, float[] sentAt, int count, float now, float resendAfter, int[] batch)
        {
            if (batch == null) return 0;
            int taken = 0;
            for (int i = 0; i < count && taken < batch.Length; i++)
            {
                bool due = sentAt[i] < 0f || now - sentAt[i] >= resendAfter;
                if (!due) continue;
                batch[taken] = claims[i];
                sentAt[i] = now;
                taken = taken + 1;
            }
            return taken;
        }

        /// <summary>The owner changed: every pending claim goes out again at the next collection.</summary>
        public static void MarkAllUnsent(float[] sentAt, int count)
        {
            for (int i = 0; i < count && sentAt != null && i < sentAt.Length; i++) sentAt[i] = -1f;
        }

        /// <summary>The ball's volume to show: confirmed growth plus what is pending.</summary>
        public static long TargetGrowth(long confirmedGrowth, long pendingGain)
        {
            if (confirmedGrowth < 0L) confirmedGrowth = 0L;
            if (pendingGain > 0L && confirmedGrowth > long.MaxValue - pendingGain) return long.MaxValue;
            return confirmedGrowth + pendingGain;
        }

        // ------------------------------------------------------------------ hop requests

        /// <summary>
        /// What to do about hops now. A hop in flight (its sequence is above the owner's decided one) is waited
        /// for and sent again after <paramref name="resendAfter"/>; with nothing in flight a new one goes out when the
        /// ball wants to bank (inside the lit zone with a hop left) and the interval since the last one has passed.
        /// </summary>
        public static int HopAction(int inFlightSequence, int decidedSequence, float now, float lastSentAt,
            float nextAllowedAt, float resendAfter, bool wantsHop)
        {
            if (inFlightSequence > decidedSequence)
            {
                return now - lastSentAt >= resendAfter ? HopActionResend : HopActionNone;
            }
            if (!wantsHop || now < nextAllowedAt) return HopActionNone;
            return HopActionSendNew;
        }

        /// <summary>The sequence number of the next new hop: above both the owner's decided number and the last one used.</summary>
        public static int NextSequence(int decidedSequence, int lastUsedSequence)
        {
            int highest = decidedSequence > lastUsedSequence ? decidedSequence : lastUsedSequence;
            return highest + 1;
        }
    }
}
