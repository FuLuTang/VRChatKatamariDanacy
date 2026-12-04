namespace VRCKatamari.Versus
{
    /// <summary>
    /// The three result bonuses of a round (VERSUS_MODE section 2.5, owner 2026-12-04) as pure
    /// functions: which three items of the pool are judged, and who wins each. Nothing here knows the
    /// show; it only turns per-player numbers into who gets the bonus.
    /// </summary>
    /// <remarks>
    /// Rules. Each of the three bonuses ("ドキドキ", "ワクワク", "ハラハラ", in this order) judges one item,
    /// and each item is judged at most once per round. The player with the highest value gets
    /// <see cref="BonusPoints"/>; players tied for the highest all get it. When nobody has more than 0 on an
    /// item, nobody gets that bonus (the original shows no such case; owner 2026-12-04). Players who left
    /// the round are not judged (their banked score stays, they take no part in the ranking).
    /// Values are floats so the one non-integer item (the largest diameter) fits; integer items convert
    /// exactly, and a tie is exact equality.
    /// </remarks>
    public static class VersusAwardMath
    {
        /// <summary>The bonuses of a round: one per tier.</summary>
        public const int TierCount = 3;

        /// <summary>The items the first version judges.</summary>
        // The numbering is the board's (panel-design 1204-7 C3, awardMetric).
        public const int ItemObjects = 0;
        public const int ItemDiameter = 1;
        public const int ItemDashes = 2;
        /// <summary>Opponents rolled up ("卷入塊次数"): the times this player swallowed another.</summary>
        public const int ItemClumps = 3;
        public const int PoolSize = 4;

        public const int BonusPoints = 50;

        /// <summary>
        /// Draws the three items of the round: distinct, in tier order, from the pool, by a shuffle driven
        /// by the seed (the server clock). Fills <paramref name="items"/> (length at least
        /// <see cref="TierCount"/>); false for a short array.
        /// </summary>
        public static bool DrawItems(int seed, int[] items)
        {
            if (items == null || items.Length < TierCount) return false;
            int[] pool = new int[PoolSize];
            for (int i = 0; i < PoolSize; i++) pool[i] = i;
            int state = seed;
            for (int i = PoolSize - 1; i > 0; i--)
            {
                // A small linear generator; int arithmetic wraps, which is all the shuffle needs.
                state = state * 1664525 + 1013904223;
                int j = VersusMatchMath.DrawIndex(state / 256, i + 1);
                int swap = pool[i];
                pool[i] = pool[j];
                pool[j] = swap;
            }
            for (int t = 0; t < TierCount; t++) items[t] = pool[t];
            return true;
        }

        /// <summary>
        /// Marks the winners of one item: the eligible players with the highest value, when that value is
        /// above 0. Returns how many won.
        /// </summary>
        /// <param name="values">One value per player (index = roster cell).</param>
        /// <param name="eligible">Which players are judged (still in the round); null judges everybody.</param>
        /// <param name="winners">Written: true for each winner, false for everyone else.</param>
        public static int Winners(float[] values, bool[] eligible, int playerCount, bool[] winners)
        {
            if (values == null || winners == null) return 0;
            int n = playerCount;
            if (n > values.Length) n = values.Length;
            if (n > winners.Length) n = winners.Length;
            for (int i = 0; i < winners.Length; i++) winners[i] = false;

            float best = 0f;
            for (int i = 0; i < n; i++)
            {
                if (!IsJudged(eligible, i)) continue;
                if (values[i] > best) best = values[i];
            }
            if (!(best > 0f)) return 0;

            int count = 0;
            for (int i = 0; i < n; i++)
            {
                if (!IsJudged(eligible, i)) continue;
                if (values[i] == best)
                {
                    winners[i] = true;
                    count = count + 1;
                }
            }
            return count;
        }

        /// <summary>
        /// The points the bonuses give each player: <see cref="BonusPoints"/> for every tier the player
        /// won. <paramref name="values"/> holds the tiers one after another (tier * playerCount + player).
        /// Fills <paramref name="points"/> (one per player).
        /// </summary>
        public static void Bonuses(float[] values, bool[] eligible, int playerCount, int tiers, int[] points)
        {
            if (points == null) return;
            for (int i = 0; i < points.Length; i++) points[i] = 0;
            if (values == null || playerCount <= 0 || tiers <= 0) return;
            bool[] winners = new bool[playerCount];
            float[] tier = new float[playerCount];
            for (int t = 0; t < tiers; t++)
            {
                for (int i = 0; i < playerCount; i++)
                {
                    int at = t * playerCount + i;
                    tier[i] = at < values.Length ? values[at] : 0f;
                }
                Winners(tier, eligible, playerCount, winners);
                for (int i = 0; i < playerCount && i < points.Length; i++)
                {
                    if (winners[i]) points[i] = points[i] + BonusPoints;
                }
            }
        }

        private static bool IsJudged(bool[] eligible, int index)
        {
            if (eligible == null) return true;
            return index < eligible.Length && eligible[index];
        }
    }
}
