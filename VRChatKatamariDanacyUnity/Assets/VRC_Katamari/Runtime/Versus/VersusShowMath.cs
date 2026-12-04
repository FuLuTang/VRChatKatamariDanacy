namespace VRCKatamari.Versus
{
    /// <summary>
    /// The result show of a versus round ("替身柱阵", panel-design 1204-5) as pure functions of the show time
    /// and the synced result: which beat is on, how high each pillar stands, what each bubble reads, which light
    /// beams are lit, whether a one-off (the confetti) fires in this frame. Nothing here keeps state: the
    /// player <see cref="VersusResultShow"/> asks again every frame with
    /// <c>t = server time − the round's end</c>, so a late or stalled client lands on the right moment.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The timeline (seconds from the show start, 1204-5 table): 0 the pillars rise to the opening height,
    /// 0.15 s apart; 2 / 6 / 10 an item is announced and every bubble starts at 0 (the diameter at the map's
    /// starting diameter); 2.8–4.6, 6.8–8.6, 10.8–12.6 the numbers roll up together, each stopping at its own
    /// value; 4.6 / 8.6 / 12.6 the winners are revealed (light beam, +50); 14 the final result: bubbles go,
    /// scores are public, the pillars rise to their totals from the lowest to the highest, 0.25 s apart,
    /// 1.2 s each; 16.5 the first place bumps up, confetti; 18 the show (and the Results phase) ends. Each
    /// client then keeps the pillars up 10 s and sinks them in 1 s, locally
    /// (<see cref="VersusMatchMath.ShowHoldSeconds"/>, <see cref="VersusMatchMath.ShowSinkSeconds"/>).
    /// </para>
    /// <para>
    /// Not from the design (our choice, noted where used): the opening rise takes 0.6 s, the winners' +50
    /// rolls in 0.6 s, the first-place bump takes 0.3 s. The heights and spacings are the hub layout's
    /// (<c>versus.show</c>), passed in; the defaults below are the design's numbers.
    /// </para>
    /// <para>
    /// Players who left the round (negative roster id) keep their pillar at the opening height, are not
    /// judged and not ranked (<see cref="VersusAwardMath"/>).
    /// </para>
    /// </remarks>
    public static class VersusShowMath
    {
        // ------------------------------------------------------------------ the timeline (1204-5)

        /// <summary>Gap between two pillars' opening rise.</summary>
        public const float OpeningStaggerSeconds = 0.15f;
        /// <summary>How long one pillar takes to reach the opening height (not in the design).</summary>
        public const float OpeningRiseSeconds = 0.6f;
        /// <summary>The first item is announced here; each item lasts <see cref="ItemSeconds"/>.</summary>
        public const float FirstItemAt = 2f;
        public const float ItemSeconds = 4f;
        /// <summary>Inside an item: the numbers roll from 0.8 s to 2.6 s, the winners are revealed at 2.6 s.</summary>
        public const float RollFromSeconds = 0.8f;
        public const float RollToSeconds = 2.6f;
        /// <summary>The winner's +50 on the name plate rolls in this long after the reveal (not in the design).</summary>
        public const float BonusRollSeconds = 0.6f;
        /// <summary>"最终结果是……": scores public, pillars rise to their totals.</summary>
        public const float FinalAt = 14f;
        public const float FinalStaggerSeconds = 0.25f;
        public const float FinalRiseSeconds = 1.2f;
        /// <summary>"第一名是……": the first place bumps up, confetti.</summary>
        public const float WinnerAt = 16.5f;
        /// <summary>How long the bump takes (not in the design).</summary>
        public const float WinnerBumpSeconds = 0.3f;
        /// <summary>The end of the show and of the Results phase (18 s).</summary>
        public const float ShowEndAt = (float)VersusMatchMath.ResultsSeconds;
        /// <summary>The pillars start sinking (18 + 10 s) and are gone (+ 1 s).</summary>
        public const float SinkAt = (float)(VersusMatchMath.ResultsSeconds + VersusMatchMath.ShowHoldSeconds);
        public const float DoneAt = (float)VersusMatchMath.ShowTotalSeconds;
        /// <summary>A show start slightly in the future (clock jitter) already counts as running.</summary>
        public const float EarlySeconds = 0.5f;

        // ------------------------------------------------------------------ sizes (hub layout defaults)

        // Heights are bounded by what the standing players can see of the blackboard (ClearTopM below): with the
        // best pillar at DefaultMaxHeightM + DefaultWinnerBumpM and the stand-in ball DefaultBallDiameterM on top,
        // the highest thing that stays up (1.45 m) is below the lowest line of the "last round" board's bonus rows
        // for every viewer on the landing spots. (The design's 1.3 m cap showed the winner's ball in front of them.)
        public const float DefaultOpeningHeightM = 0.4f;
        public const float DefaultFinalSpanM = 0.58f;
        public const float DefaultMaxHeightM = 0.98f;
        public const float DefaultWinnerBumpM = 0.15f;
        public const float DefaultBallDiameterM = 0.32f;
        public const float DefaultPitchManyM = 0.5f;
        public const float DefaultPitchFewM = 0.9f;
        public const int DefaultFewMax = 4;

        // ------------------------------------------------------------------ what stands in front of the board

        // Where the viewers and the board are (hub-local metres; the floor is y = 0). Sources: panel-design 1204-5
        // (landing spots 3.5-4.5 m from the pillar row, eye 1.6 m) and 1204-4 (north board centre y 2.3, 2250 mm
        // high, 0.92 m behind the pillar row at z 3.82 against 2.9).
        public const float ViewerEyeM = 1.6f;
        public const float ViewerNearM = 3.5f;
        public const float ViewerFarM = 4.5f;
        public const float BoardGapM = 0.92f;
        public const float BoardTopM = 3.425f;
        /// <summary>The show writes only on the top 1500 mm of the board (1204-4).</summary>
        public const float ShowTextBottomMm = 1500f;
        /// <summary>The last-round board's bonus rows end 1950 mm below its top (3 rows from y 1550 mm, 100 mm each, 50 mm pitch gap).</summary>
        public const float AwardRowsBottomMm = 1950f;

        /// <summary>The world height where the lowest line of text of the show sits.</summary>
        public static float ShowTextLowestM()
        {
            return BoardTopM - ShowTextBottomMm * 0.001f;
        }

        /// <summary>The world height where the bonus rows of the last-round board end.</summary>
        public static float AwardRowsLowestM()
        {
            return BoardTopM - AwardRowsBottomMm * 0.001f;
        }

        /// <summary>
        /// The highest point an object standing in front of the board may reach so that, from an eye at
        /// <paramref name="eyeM"/> at <paramref name="distanceM"/> from it, the line of sight to its top still meets
        /// the board at or below <paramref name="boardLimitM"/>: the sight line rises (or falls) by
        /// (distance + gap) / distance times the object's height difference to the eye.
        /// </summary>
        public static float ClearTopM(float eyeM, float distanceM, float gapM, float boardLimitM)
        {
            if (distanceM <= 0f) return eyeM;
            return eyeM + (boardLimitM - eyeM) * distanceM / (distanceM + gapM);
        }

        /// <summary>The same for every viewer between the near and far landing distance: the tighter of the two ends.</summary>
        public static float ClearTopForViewersM(float boardLimitM)
        {
            float near = ClearTopM(ViewerEyeM, ViewerNearM, BoardGapM, boardLimitM);
            float far = ClearTopM(ViewerEyeM, ViewerFarM, BoardGapM, boardLimitM);
            return near < far ? near : far;
        }

        /// <summary>The top of the tallest standing thing: the best pillar, its bump and the ball on it.</summary>
        public static float TallestTopM(float maxHeightM, float bumpM, float ballDiameterM)
        {
            return maxHeightM + bumpM + ballDiameterM;
        }

        // ------------------------------------------------------------------ beats (what the banner says)

        public const int BeatNone = 0;
        /// <summary>"结果发表！"</summary>
        public const int BeatOpening = 1;
        /// <summary>"第一项〈称号〉是……〈考核项〉！"</summary>
        public const int BeatAnnounce = 2;
        /// <summary>"〈考核项〉最多的是……XX！"</summary>
        public const int BeatReveal = 3;
        /// <summary>"最终结果是……"</summary>
        public const int BeatFinal = 4;
        /// <summary>"第一名是……XX！"</summary>
        public const int BeatFirst = 5;
        /// <summary>The show is over; the pillars hold and sink, the board shows the last round.</summary>
        public const int BeatAfter = 6;

        /// <summary>True while anything of the show is on (−0.5 s .. 29 s).</summary>
        public static bool IsOn(float t)
        {
            return t >= -EarlySeconds && t < DoneAt;
        }

        /// <summary>True while the blackboard shows the show (0 .. 18 s); after it the board is back to the last round.</summary>
        public static bool IsOnBoard(float t)
        {
            return t >= 0f && t < ShowEndAt;
        }

        /// <summary>
        /// The local show is put away when this client is in the next round already: sent into the level, or the
        /// roster is locked with this player on it (owner 2026-12-04: the hold must never get in the way).
        /// </summary>
        public static bool HiddenForNewRound(int phase, bool inRound, bool onRoster)
        {
            if (inRound) return true;
            return onRoster && (phase == VersusMatchMath.PhasePreparing || phase == VersusMatchMath.PhasePlaying);
        }

        public static int Beat(float t)
        {
            if (t < 0f) return BeatNone;
            if (t < FirstItemAt) return BeatOpening;
            if (t < FinalAt)
            {
                int tier = ItemIndex(t);
                return t < RevealAt(tier) ? BeatAnnounce : BeatReveal;
            }
            if (t < WinnerAt) return BeatFinal;
            if (t < ShowEndAt) return BeatFirst;
            if (t < DoneAt) return BeatAfter;
            return BeatNone;
        }

        /// <summary>The item (tier 0-2) being announced or revealed at <paramref name="t"/>, or -1.</summary>
        public static int ItemIndex(float t)
        {
            if (t < FirstItemAt || t >= FinalAt) return -1;
            int tier = (int)((t - FirstItemAt) / ItemSeconds);
            if (tier > VersusAwardMath.TierCount - 1) tier = VersusAwardMath.TierCount - 1;
            return tier;
        }

        public static float ItemStart(int tier)
        {
            return FirstItemAt + ItemSeconds * tier;
        }

        public static float RevealAt(int tier)
        {
            return ItemStart(tier) + RollToSeconds;
        }

        /// <summary>True once the winners of a tier are out (they stay gold until the final result).</summary>
        public static bool Revealed(float t, int tier)
        {
            return t >= RevealAt(tier);
        }

        /// <summary>The value bubbles over the pillars are up from the first announcement until the final result.</summary>
        public static bool BubblesShown(float t)
        {
            return t >= FirstItemAt && t < FinalAt;
        }

        /// <summary>Scores are hidden (except one's own) until the final result.</summary>
        public static bool ScoresPublic(float t)
        {
            return t >= FinalAt;
        }

        /// <summary>A one-off at <paramref name="at"/> fires in the frame whose time first reaches it.</summary>
        public static bool Crossed(float previous, float now, float at)
        {
            return previous < at && now >= at;
        }

        // ------------------------------------------------------------------ the bubbles

        /// <summary>
        /// The number a bubble shows. Every bubble rolls up at the same rate from <paramref name="from"/> (0, or
        /// the map's starting diameter), the rate that brings the largest value <paramref name="top"/> there at
        /// 2.6 s; each stops at its own value (the original: all start from one number and roll together). A
        /// value below the start is shown as it is.
        /// </summary>
        public static float RollValue(float t, int tier, float from, float target, float top)
        {
            if (target <= from) return target;
            float start = ItemStart(tier) + RollFromSeconds;
            if (t <= start) return from;
            float span = top - from;
            if (!(span > 0f)) return target;
            float rate = span / (RollToSeconds - RollFromSeconds);
            float value = from + rate * (t - start);
            return value < target ? value : target;
        }

        /// <summary>The tier whose winners stand in a light beam at <paramref name="t"/> (from its reveal to the next item), or -1.</summary>
        public static int LitTier(float t)
        {
            int tier = ItemIndex(t);
            if (tier < 0) return -1;
            return Revealed(t, tier) ? tier : -1;
        }

        /// <summary>The first place stands in a light beam from "第一名是……" to the end of the show.</summary>
        public static bool FirstLit(float t)
        {
            return t >= WinnerAt && t < ShowEndAt;
        }

        // ------------------------------------------------------------------ the pillars

        /// <summary>Distance between two pillars: wide for a few players, narrow for many (1204-5).</summary>
        public static float Pitch(int count, float pitchMany, float pitchFew, int fewMax)
        {
            return count <= fewMax ? pitchFew : pitchMany;
        }

        /// <summary>The x offset of the <paramref name="index"/>-th of <paramref name="count"/> pillars from the row's centre.</summary>
        public static float PillarOffset(int index, int count, float pitch)
        {
            return (index - (count - 1) * 0.5f) * pitch;
        }

        /// <summary>The final height: the opening height plus the span in proportion to the best total, never above the cap.</summary>
        public static float FinalHeight(int score, int best, float opening, float span, float max)
        {
            float h = opening;
            if (best > 0 && score > 0) h = opening + span * score / best;
            if (h > max) h = max;
            if (h < opening) h = opening;
            return h;
        }

        /// <summary>
        /// A pillar's height at <paramref name="t"/>. <paramref name="slotIndex"/> orders the opening rise (left to
        /// right), <paramref name="riseRank"/> the final rise (0 = lowest total; −1 = a player who left, who stays
        /// at the opening height); <paramref name="bump"/> is added to the first place at 16.5 s (0 for the others).
        /// With low effects every move is a jump at its beat and the first place does not bump (1204-5).
        /// </summary>
        public static float PillarHeight(float t, int slotIndex, int riseRank, float opening, float final,
            float bump, bool lowEffects)
        {
            if (t < 0f || t >= DoneAt) return 0f;
            float h;
            float openAt = OpeningStaggerSeconds * slotIndex;
            if (lowEffects) h = t >= openAt ? opening : 0f;
            else h = opening * Smooth((t - openAt) / OpeningRiseSeconds);

            if (riseRank >= 0)
            {
                float riseAt = FinalAt + FinalStaggerSeconds * riseRank;
                if (lowEffects)
                {
                    if (t >= riseAt) h = final;
                }
                else
                {
                    h = h + (final - opening) * Smooth((t - riseAt) / FinalRiseSeconds);
                    h = h + bump * Smooth((t - WinnerAt) / WinnerBumpSeconds);
                }
            }

            if (t >= SinkAt)
            {
                float left = 1f - (t - SinkAt) / (DoneAt - SinkAt);
                if (left < 0f) left = 0f;
                h = h * left;
            }
            return h;
        }

        /// <summary>The score on a pillar's plate before the final result: the banked score plus each +50 won so far, rolling in.</summary>
        public static float ShownScore(float t, int banked, bool[] tierWinners, int cell)
        {
            float score = banked;
            for (int tier = 0; tier < VersusAwardMath.TierCount; tier++)
            {
                if (!IsTierWinner(tierWinners, tier, cell)) continue;
                float k = (t - RevealAt(tier)) / BonusRollSeconds;
                if (k <= 0f) continue;
                if (k > 1f) k = 1f;
                score = score + VersusAwardMath.BonusPoints * k;
            }
            return score;
        }

        // ------------------------------------------------------------------ the result data (read once per show)

        /// <summary>The players of the round: roster cells with an id (a leaver's is negative).</summary>
        public static int PlayerCount(int[] ids)
        {
            int n = 0;
            for (int i = 0; ids != null && i < ids.Length; i++)
            {
                if (ids[i] != 0) n = n + 1;
            }
            return n;
        }

        /// <summary>The position of a cell among the players (left to right), or −1 for an empty cell.</summary>
        public static int SlotIndex(int[] ids, int cell)
        {
            if (ids == null || cell < 0 || cell >= ids.Length || ids[cell] == 0) return -1;
            int n = 0;
            for (int i = 0; i < cell; i++)
            {
                if (ids[i] != 0) n = n + 1;
            }
            return n;
        }

        /// <summary>
        /// The winners of every tier, flat (tier * 8 + cell), from the per-tier values (same layout): only players
        /// still in the round are judged, and nobody wins an item everybody has 0 on. Fills
        /// <paramref name="counts"/> (one per tier) with how many won.
        /// </summary>
        public static void TierWinners(int[] ids, float[] values, bool[] winners, int[] counts)
        {
            int cells = VersusMatchMath.MaxPlayers;
            bool[] eligible = new bool[cells];
            float[] tierValues = new float[cells];
            bool[] tierWinners = new bool[cells];
            for (int i = 0; i < cells; i++) eligible[i] = ids != null && i < ids.Length && ids[i] > 0;
            for (int tier = 0; tier < VersusAwardMath.TierCount; tier++)
            {
                for (int i = 0; i < cells; i++)
                {
                    int at = tier * cells + i;
                    tierValues[i] = values != null && at < values.Length ? values[at] : 0f;
                }
                int won = VersusAwardMath.Winners(tierValues, eligible, cells, tierWinners);
                if (counts != null && tier < counts.Length) counts[tier] = won;
                for (int i = 0; i < cells; i++)
                {
                    int at = tier * cells + i;
                    if (winners != null && at < winners.Length) winners[at] = tierWinners[i];
                }
            }
        }

        public static bool IsTierWinner(bool[] winners, int tier, int cell)
        {
            int at = tier * VersusMatchMath.MaxPlayers + cell;
            return winners != null && tier >= 0 && cell >= 0 && at < winners.Length && winners[at];
        }

        /// <summary>
        /// Each player's score before the bonuses: the stored final score minus 50 per tier won (nothing new is
        /// synced for the show; the bonuses are re-judged from the same values the owner judged).
        /// </summary>
        public static void BankedScores(int[] finalScores, bool[] winners, int[] banked)
        {
            for (int cell = 0; banked != null && cell < banked.Length; cell++)
            {
                int score = finalScores != null && cell < finalScores.Length ? finalScores[cell] : 0;
                for (int tier = 0; tier < VersusAwardMath.TierCount; tier++)
                {
                    if (IsTierWinner(winners, tier, cell)) score = score - VersusAwardMath.BonusPoints;
                }
                banked[cell] = score;
            }
        }

        /// <summary>
        /// The order of the final rise: <paramref name="riseRank"/>[cell] = 0 for the lowest total of the ranked
        /// players, upward; −1 for cells that are empty or left. Ties rise in cell order (the lower cell later,
        /// like its place in the ranking). Returns the best total (0 when nobody is ranked).
        /// </summary>
        public static int RiseOrder(int[] ids, int[] scores, int[] riseRank)
        {
            int[] order = new int[VersusMatchMath.MaxPlayers];
            int count = VersusBoardMath.RankOrder(ids, scores, order);
            for (int i = 0; riseRank != null && i < riseRank.Length; i++) riseRank[i] = -1;
            for (int r = 0; r < count; r++)
            {
                int cell = order[r];
                if (riseRank != null && cell < riseRank.Length) riseRank[cell] = count - 1 - r;
            }
            if (count == 0) return 0;
            return scores[order[0]];
        }

        /// <summary>Marks the first place (all players tied for the best total). Returns how many.</summary>
        public static int FirstPlaces(int[] ids, int[] scores, bool[] firsts)
        {
            int[] order = new int[VersusMatchMath.MaxPlayers];
            int count = VersusBoardMath.RankOrder(ids, scores, order);
            for (int i = 0; firsts != null && i < firsts.Length; i++) firsts[i] = false;
            int n = 0;
            for (int r = 0; r < count; r++)
            {
                if (scores[order[r]] != scores[order[0]]) break;
                if (firsts != null && order[r] < firsts.Length) firsts[order[r]] = true;
                n = n + 1;
            }
            return n;
        }

        // ------------------------------------------------------------------ helpers

        // 0 before, 1 after, an ease-out in between.
        private static float Smooth(float k)
        {
            if (k <= 0f) return 0f;
            if (k >= 1f) return 1f;
            float inv = 1f - k;
            return 1f - inv * inv;
        }
    }
}
