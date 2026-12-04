using NUnit.Framework;
using VRCKatamari.Pickup;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// EditMode tests for <see cref="MotionHostMath.ReselectAwake"/>: at most <c>budget</c>
    /// Animators run (the first game's animPlayMap = 16), the nearest ones, with rank hysteresis.
    /// Pure arrays, no scene.
    /// </summary>
    public class AnimatorBudgetTests
    {
        private static float[] Distances(params float[] metres)
        {
            float[] squared = new float[metres.Length];
            for (int i = 0; i < metres.Length; i++) squared[i] = metres[i] * metres[i];
            return squared;
        }

        private static bool[] All(int n, bool value)
        {
            bool[] flags = new bool[n];
            for (int i = 0; i < n; i++) flags[i] = value;
            return flags;
        }

        private static int Count(bool[] flags)
        {
            int count = 0;
            for (int i = 0; i < flags.Length; i++)
            {
                if (flags[i]) count = count + 1;
            }
            return count;
        }

        [Test]
        public void OnlyTheNearestBudgetRowsRun()
        {
            float[] dist = Distances(9f, 1f, 5f, 3f, 7f, 2f);
            bool[] awake = new bool[6];
            MotionHostMath.ReselectAwake(dist, All(6, true), awake, 6, 3, 0);
            Assert.AreEqual(3, Count(awake));
            Assert.IsTrue(awake[1]);   // 1 m
            Assert.IsTrue(awake[5]);   // 2 m
            Assert.IsTrue(awake[3]);   // 3 m
        }

        [Test]
        public void FewerEligibleRowsThanBudgetAllRun()
        {
            float[] dist = Distances(4f, 8f, 2f);
            bool[] awake = new bool[3];
            MotionHostMath.ReselectAwake(dist, All(3, true), awake, 3, 16, 4);
            Assert.AreEqual(3, Count(awake));
        }

        [Test]
        public void BudgetOfZeroOrLessMeansNoCap()
        {
            float[] dist = Distances(1f, 2f, 3f, 4f, 5f);
            bool[] awake = new bool[5];
            Assert.AreEqual(5, MotionHostMath.ReselectAwake(dist, All(5, true), awake, 5, 0, 4));
            Assert.AreEqual(5, Count(awake));
            bool[] negative = new bool[5];
            MotionHostMath.ReselectAwake(dist, All(5, true), negative, 5, -1, 4);
            Assert.AreEqual(5, Count(negative));
        }

        [Test]
        public void IneligibleRowsNeverRunAndFreeTheirSlot()
        {
            // The three nearest rows are culled by the distance rule; the budget goes to the next ones.
            float[] dist = Distances(1f, 2f, 3f, 4f, 5f, 6f);
            bool[] eligible = { false, false, false, true, true, true };
            bool[] awake = { true, true, true, false, false, false };
            MotionHostMath.ReselectAwake(dist, eligible, awake, 6, 2, 0);
            Assert.IsFalse(awake[0]);
            Assert.IsFalse(awake[1]);
            Assert.IsFalse(awake[2]);
            Assert.IsTrue(awake[3]);
            Assert.IsTrue(awake[4]);
            Assert.IsFalse(awake[5]);
        }

        [Test]
        public void NonFiniteOrNegativeDistancesAreNotRanked()
        {
            float[] dist = { float.NaN, 4f, float.PositiveInfinity, -1f, 9f };
            bool[] awake = { true, false, true, true, false };
            MotionHostMath.ReselectAwake(dist, All(5, true), awake, 5, 4, 0);
            Assert.IsFalse(awake[0]);
            Assert.IsTrue(awake[1]);
            Assert.IsFalse(awake[2]);
            Assert.IsFalse(awake[3]);
            Assert.IsTrue(awake[4]);
        }

        [Test]
        public void LoweringTheBudgetDropsTheFarthestRunners()
        {
            float[] dist = Distances(1f, 2f, 3f, 4f);
            bool[] awake = All(4, true);
            MotionHostMath.ReselectAwake(dist, All(4, true), awake, 4, 2, 0);
            Assert.IsTrue(awake[0]);
            Assert.IsTrue(awake[1]);
            Assert.IsFalse(awake[2]);
            Assert.IsFalse(awake[3]);
        }

        [Test]
        public void RowsAroundTheCapDoNotTradePlaces()
        {
            // 20 rows at 1..20 m, cap 16, slack 4. Rows 15 and 16 (0-based) swap distances every pass,
            // as when two crabs are equally far: the running set must not flicker.
            int n = 20;
            float[] dist = new float[n];
            for (int i = 0; i < n; i++) dist[i] = (i + 1f) * (i + 1f);
            bool[] awake = new bool[n];
            MotionHostMath.ReselectAwake(dist, All(n, true), awake, n, 16, 4);
            for (int pass = 0; pass < 10; pass++)
            {
                float t = dist[15];
                dist[15] = dist[16];
                dist[16] = t;
                Assert.AreEqual(0, MotionHostMath.ReselectAwake(dist, All(n, true), awake, n, 16, 4), "pass " + pass);
            }
            Assert.AreEqual(16, Count(awake));
        }

        [Test]
        public void ARowFarBetterThanARunnerTakesItsSlot()
        {
            int n = 20;
            float[] dist = new float[n];
            for (int i = 0; i < n; i++) dist[i] = (i + 1f) * (i + 1f);
            bool[] awake = new bool[n];
            MotionHostMath.ReselectAwake(dist, All(n, true), awake, n, 16, 4);
            // The ball walks to the far end: row 19 is now the nearest, the old nearest row 0 the farthest.
            for (int i = 0; i < n; i++) dist[i] = (n - i) * (float)(n - i);
            MotionHostMath.ReselectAwake(dist, All(n, true), awake, n, 16, 4);
            Assert.AreEqual(16, Count(awake));
            Assert.IsTrue(awake[19], "the new nearest row runs");
            Assert.IsFalse(awake[0], "the new farthest row stopped");
        }

        [Test]
        public void SlackKeepsASmallRankGapButNotALargeOne()
        {
            // 8 rows, cap 4, slack 2: a sleeper must be MORE than 2 ranks nearer than the farthest runner.
            float[] dist = Distances(1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f);
            bool[] awake = { true, true, true, true, false, false, false, false };
            // Sleeper 4 at 2.5 m ranks 2; the farthest runner (4 m) ranks 4 -> gap 2, not more than the slack: kept.
            dist[4] = 2.5f * 2.5f;
            MotionHostMath.ReselectAwake(dist, All(8, true), awake, 8, 4, 2);
            Assert.IsTrue(awake[3]);
            Assert.IsFalse(awake[4]);
            // Sleeper 4 at 0.5 m ranks 0; the farthest runner (4 m) is rank 4 -> gap 4 > 2: swap.
            dist[4] = 0.25f;
            MotionHostMath.ReselectAwake(dist, All(8, true), awake, 8, 4, 2);
            Assert.IsTrue(awake[4]);
            Assert.IsFalse(awake[3]);
        }

        [Test]
        public void WalkingPastACrowdNeverExceedsTheCapAndSettlesFast()
        {
            // 152 crabs (the Cancer count) on a line; the ball walks the line in 1 m steps and a
            // pass runs after each step: never above 16 running, and the nearest few always run.
            const int n = 152;
            const int budget = 16;
            float[] dist = new float[n];
            bool[] awake = All(n, true);
            bool[] eligible = new bool[n];
            int worstChanges = 0;
            for (int ball = 0; ball < n; ball++)
            {
                for (int i = 0; i < n; i++)
                {
                    float metres = i - ball;
                    dist[i] = metres * metres;
                    // The 12 m wake rule: rows further than 12 m are not eligible at all.
                    eligible[i] = metres * metres <= 144f;
                }
                int changed = MotionHostMath.ReselectAwake(dist, eligible, awake, n, budget, 4);
                Assert.LessOrEqual(Count(awake), budget, "ball " + ball);
                Assert.IsTrue(awake[ball], "the row under the ball runs, ball " + ball);
                for (int i = 0; i < n; i++)
                {
                    if (awake[i]) Assert.IsTrue(eligible[i], "row " + i + " runs while frozen by the wake rule");
                }
                if (ball > 0 && changed > worstChanges) worstChanges = changed;
            }
            // One step moves the window by one row: a handful of switches per pass, not a reshuffle.
            Assert.LessOrEqual(worstChanges, 6);
        }

        [Test]
        public void ShortArraysAndEmptyInputAreHarmless()
        {
            Assert.AreEqual(0, MotionHostMath.ReselectAwake(null, null, null, 3, 16, 4));
            Assert.AreEqual(0, MotionHostMath.ReselectAwake(new float[0], new bool[0], new bool[0], 0, 16, 4));
            float[] dist = Distances(1f, 2f, 3f);
            bool[] awake = new bool[2];
            MotionHostMath.ReselectAwake(dist, All(3, true), awake, 3, 16, 4);
            Assert.AreEqual(2, Count(awake), "slotCount clamps to the shortest array");
        }

        [Test]
        public void ADefaultBudgetOfSixteenIsTheFirstGamesAnimPlayMap()
        {
            Assert.AreEqual(16, MotionHostMath.DefaultAnimatorBudget);
            Assert.AreEqual(4, MotionHostMath.DefaultAnimatorRankSlack);
        }
    }
}
