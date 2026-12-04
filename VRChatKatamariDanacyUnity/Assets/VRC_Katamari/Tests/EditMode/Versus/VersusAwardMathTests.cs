using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusAwardMathTests
    {
        private static bool[] Flags(int count) { return new bool[count]; }

        [Test]
        public void TheHighestValueWinsTheBonus()
        {
            var winners = Flags(4);
            int count = VersusAwardMath.Winners(new float[] { 3f, 9f, 5f, 1f }, null, 4, winners);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(winners, Is.EqualTo(new[] { false, true, false, false }));
        }

        [Test]
        public void PlayersTiedForTheHighestAllWin()
        {
            var winners = Flags(5);
            int count = VersusAwardMath.Winners(new float[] { 7f, 2f, 7f, 7f, 0f }, null, 5, winners);
            Assert.That(count, Is.EqualTo(3));
            Assert.That(winners, Is.EqualTo(new[] { true, false, true, true, false }));
        }

        [Test]
        public void WhenEveryoneIsZeroNobodyWins()
        {
            var winners = Flags(4);
            Assert.That(VersusAwardMath.Winners(new float[] { 0f, 0f, 0f, 0f }, null, 4, winners), Is.EqualTo(0));
            Assert.That(winners, Is.All.False);
        }

        [Test]
        public void ZeroIsNotAWinnerEvenWhenItIsTheMaximumAndSoIsNegativeOrNotANumber()
        {
            var winners = Flags(3);
            Assert.That(VersusAwardMath.Winners(new float[] { 0f, -1f, float.NaN }, null, 3, winners), Is.EqualTo(0));
            Assert.That(winners, Is.All.False);
        }

        [Test]
        public void AValueOfAlmostNothingStillWinsWhenItIsTheOnlyOne()
        {
            var winners = Flags(3);
            Assert.That(VersusAwardMath.Winners(new float[] { 0f, 0.0001f, 0f }, null, 3, winners), Is.EqualTo(1));
            Assert.That(winners[1], Is.True);
        }

        [Test]
        public void ThePlayerWhoLeftTheRoundIsNotJudgedEvenWithTheHighestValue()
        {
            var winners = Flags(3);
            int count = VersusAwardMath.Winners(new float[] { 4f, 9f, 6f }, new[] { true, false, true }, 3, winners);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(winners, Is.EqualTo(new[] { false, false, true }));
        }

        [Test]
        public void WhenOnlyTheLeaverHasAnyValueNobodyWins()
        {
            var winners = Flags(3);
            Assert.That(VersusAwardMath.Winners(new float[] { 0f, 5f, 0f }, new[] { true, false, true }, 3, winners), Is.EqualTo(0));
        }

        [Test]
        public void ThePlayerCountLimitsWhoIsLookedAt()
        {
            var winners = Flags(4);
            // The fourth cell holds stale data past the three players.
            Assert.That(VersusAwardMath.Winners(new float[] { 1f, 2f, 3f, 99f }, null, 3, winners), Is.EqualTo(1));
            Assert.That(winners, Is.EqualTo(new[] { false, false, true, false }));
        }

        [Test]
        public void TheWinnersArrayIsClearedFirst()
        {
            var winners = new[] { true, true, true };
            VersusAwardMath.Winners(new float[] { 0f, 0f, 0f }, null, 3, winners);
            Assert.That(winners, Is.All.False);
        }

        [Test]
        public void EachTierGivesFiftyAndTiesAllGetIt()
        {
            // 4 players, 3 tiers laid out tier after tier.
            var values = new float[]
            {
                5f, 5f, 1f, 0f,     // tier 0: 0 and 1 tie
                0f, 0f, 0f, 0f,     // tier 1: nobody did anything
                1.5f, 2.5f, 0f, 2f, // tier 2: player 1 (a diameter)
            };
            var points = new int[4];
            VersusAwardMath.Bonuses(values, null, 4, 3, points);
            Assert.That(points, Is.EqualTo(new[] { 50, 100, 0, 0 }));
        }

        [Test]
        public void ThreeWinsAreOneHundredFifty()
        {
            var values = new float[] { 9f, 1f, 9f, 1f, 9f, 1f };
            var points = new int[2];
            VersusAwardMath.Bonuses(values, null, 2, 3, points);
            Assert.That(points, Is.EqualTo(new[] { 150, 0 }));
        }

        [Test]
        public void ALeaverGetsNoBonusAndTheNextBestOneDoes()
        {
            var values = new float[] { 8f, 3f, 5f };   // one tier
            var points = new int[3];
            VersusAwardMath.Bonuses(values, new[] { false, true, true }, 3, 1, points);
            Assert.That(points, Is.EqualTo(new[] { 0, 0, 50 }));
        }

        [Test]
        public void ShortValueArraysAndNoTiersGiveNothingInsteadOfThrowing()
        {
            var points = new[] { 9, 9 };
            VersusAwardMath.Bonuses(new float[] { 1f }, null, 2, 3, points);
            Assert.That(points, Is.EqualTo(new[] { 50, 0 }), "the missing values count as 0");
            VersusAwardMath.Bonuses(null, null, 2, 3, points);
            Assert.That(points, Is.EqualTo(new[] { 0, 0 }));
            VersusAwardMath.Bonuses(new float[] { 1f, 2f }, null, 2, 0, points);
            Assert.That(points, Is.EqualTo(new[] { 0, 0 }));
        }

        [Test]
        public void TheDrawGivesThreeDistinctItemsOfThePool()
        {
            var items = new int[VersusAwardMath.TierCount];
            for (int seed = -50; seed < 200; seed++)
            {
                Assert.That(VersusAwardMath.DrawItems(seed, items), Is.True);
                for (int a = 0; a < items.Length; a++)
                {
                    Assert.That(items[a], Is.InRange(0, VersusAwardMath.PoolSize - 1), "seed " + seed);
                    for (int b = a + 1; b < items.Length; b++) Assert.That(items[a], Is.Not.EqualTo(items[b]), "seed " + seed);
                }
            }
        }

        [Test]
        public void TheDrawIsDeterministicAndVaries()
        {
            var first = new int[3];
            var again = new int[3];
            VersusAwardMath.DrawItems(12345, first);
            VersusAwardMath.DrawItems(12345, again);
            Assert.That(again, Is.EqualTo(first));

            var missing = new bool[VersusAwardMath.PoolSize];   // the item left out of the three
            var orders = new System.Collections.Generic.HashSet<string>();
            var items = new int[3];
            for (int seed = 0; seed < 400; seed++)
            {
                VersusAwardMath.DrawItems(seed * 7919, items);
                orders.Add(items[0] + "," + items[1] + "," + items[2]);
                int left = 6 - items[0] - items[1] - items[2];
                missing[left] = true;
            }
            Assert.That(missing, Is.All.True, "every item gets left out sometimes");
            Assert.That(orders.Count, Is.GreaterThan(6), "the tier order varies too");
        }

        [Test]
        public void AShortItemsArrayIsRefused()
        {
            Assert.That(VersusAwardMath.DrawItems(1, new int[2]), Is.False);
            Assert.That(VersusAwardMath.DrawItems(1, null), Is.False);
        }

        [Test]
        public void ForfeitingAfterTheLockEndsTheRoundWhenFewerThanTwoRemain()
        {
            // The owner's choice (2026-12-04): giving up after the lock is a forfeit, not a greyed button.
            int[] ids = { 4, 6, 0, 0, 0, 0, 0, 0 };
            byte[] votes = new byte[8];
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhasePlaying, ids, votes, 6,
                VersusMatchMath.RequestLeave, 0, 8, new[] { 8 }, new[] { true }, true), Is.True);
            Assert.That(ids, Is.EqualTo(new[] { 4, -6, 0, 0, 0, 0, 0, 0 }));
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhasePlaying, 100.0, 50.0, 0.0,
                VersusMatchMath.IdCount(ids), VersusMatchMath.ActiveCount(ids), true),
                Is.EqualTo(VersusMatchMath.PhaseResults));
        }
    }
}
