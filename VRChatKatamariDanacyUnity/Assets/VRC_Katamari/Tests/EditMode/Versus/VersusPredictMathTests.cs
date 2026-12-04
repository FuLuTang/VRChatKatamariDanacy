using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusPredictMathTests
    {
        private const int Rows = 798;
        private const int Round = 4242;

        private int[] claims;
        private long[] gains;
        private float[] sentAt;
        private int count;

        [SetUp]
        public void SetUp()
        {
            claims = new int[VersusPredictMath.PendingCapacity];
            gains = new long[VersusPredictMath.PendingCapacity];
            sentAt = new float[VersusPredictMath.PendingCapacity];
            count = 0;
        }

        private static int Claim(int row) { return VersusLedgerMath.PackClaim(row, Round); }

        private void AddRow(int row, long gain)
        {
            Assert.That(VersusPredictMath.Add(claims, gains, sentAt, ref count, Claim(row), gain), Is.True);
        }

        // ---- the pending list ---------------------------------------------------

        [Test]
        public void AClaimIsListedOnceAndTheListHasACapacity()
        {
            AddRow(5, 100);
            Assert.That(VersusPredictMath.Add(claims, gains, sentAt, ref count, Claim(5), 100), Is.False);
            Assert.That(count, Is.EqualTo(1));
            for (int row = 100; row < 100 + VersusPredictMath.PendingCapacity - 1; row++) AddRow(row, 1);
            Assert.That(count, Is.EqualTo(VersusPredictMath.PendingCapacity));
            Assert.That(VersusPredictMath.Add(claims, gains, sentAt, ref count, Claim(700), 1), Is.False);
        }

        [Test]
        public void ThePendingGainsAddUpAndSaturate()
        {
            AddRow(1, 100);
            AddRow(2, 250);
            Assert.That(VersusPredictMath.PendingGainSum(gains, count), Is.EqualTo(350));
            gains[0] = long.MaxValue - 10;
            Assert.That(VersusPredictMath.PendingGainSum(gains, count), Is.EqualTo(long.MaxValue));
        }

        [Test]
        public void SettleConfirmsWhatTheTableGivesMeRefusesWhatItGivesAnotherAndKeepsTheRest()
        {
            AddRow(10, 1); AddRow(11, 2); AddRow(12, 3); AddRow(13, 4);
            var view = new byte[VersusLedgerMath.MaxRows];
            view[10] = 3;   // mine (cell 2)
            view[11] = 6;   // another player's
            // 12 still free; 13 mine
            view[13] = 3;
            var refusedRows = new int[8];
            int confirmed;
            int refused;
            int stale;
            VersusPredictMath.Settle(claims, gains, sentAt, ref count, view, Rows, 2, Round, refusedRows,
                out confirmed, out refused, out stale);
            Assert.That(confirmed, Is.EqualTo(2));
            Assert.That(refused, Is.EqualTo(1));
            Assert.That(refusedRows[0], Is.EqualTo(11));
            Assert.That(stale, Is.EqualTo(0));
            Assert.That(count, Is.EqualTo(1));
            Assert.That(VersusLedgerMath.ClaimRow(claims[0]), Is.EqualTo(12));
            Assert.That(gains[0], Is.EqualTo(3));
        }

        [Test]
        public void AClaimOfAnEarlierRoundLeavesTheListWithoutBeingCountedAsRefused()
        {
            Assert.That(VersusPredictMath.Add(claims, gains, sentAt, ref count,
                VersusLedgerMath.PackClaim(9, Round - 1), 50), Is.True);
            AddRow(9, 50);
            var view = new byte[VersusLedgerMath.MaxRows];
            int confirmed;
            int refused;
            int stale;
            VersusPredictMath.Settle(claims, gains, sentAt, ref count, view, Rows, 0, Round, null,
                out confirmed, out refused, out stale);
            Assert.That(stale, Is.EqualTo(1));
            Assert.That(refused, Is.EqualTo(0));
            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void ANewClaimGoesOutAtOnceAndAgainOnlyAfterTheResendTime()
        {
            AddRow(1, 1); AddRow(2, 1);
            var batch = new int[8];
            Assert.That(VersusPredictMath.CollectDue(claims, sentAt, count, 10f, 1f, batch), Is.EqualTo(2));
            Assert.That(VersusPredictMath.CollectDue(claims, sentAt, count, 10.5f, 1f, batch), Is.EqualTo(0));
            Assert.That(VersusPredictMath.CollectDue(claims, sentAt, count, 11.01f, 1f, batch), Is.EqualTo(2));
        }

        [Test]
        public void ABatchIsAtMostAsLongAsItsArray()
        {
            for (int row = 0; row < 20; row++) AddRow(row, 1);
            var batch = new int[VersusLedgerMath.ClaimBatchMax];
            Assert.That(VersusPredictMath.CollectDue(claims, sentAt, count, 1f, 1f, batch), Is.EqualTo(8));
            Assert.That(VersusPredictMath.CollectDue(claims, sentAt, count, 1.1f, 1f, batch), Is.EqualTo(8));
            Assert.That(VersusPredictMath.CollectDue(claims, sentAt, count, 1.2f, 1f, batch), Is.EqualTo(4));
            Assert.That(VersusPredictMath.CollectDue(claims, sentAt, count, 1.3f, 1f, batch), Is.EqualTo(0));
        }

        [Test]
        public void WhenTheOwnerChangesEveryPendingClaimGoesOutAgainAtOnce()
        {
            AddRow(1, 1); AddRow(2, 1);
            var batch = new int[8];
            VersusPredictMath.CollectDue(claims, sentAt, count, 5f, 10f, batch);
            Assert.That(VersusPredictMath.CollectDue(claims, sentAt, count, 5.1f, 10f, batch), Is.EqualTo(0));
            VersusPredictMath.MarkAllUnsent(sentAt, count);
            Assert.That(VersusPredictMath.CollectDue(claims, sentAt, count, 5.2f, 10f, batch), Is.EqualTo(2));
        }

        [Test]
        public void TheBallShowsConfirmedGrowthPlusWhatIsPending()
        {
            Assert.That(VersusPredictMath.TargetGrowth(1000, 250), Is.EqualTo(1250));
            Assert.That(VersusPredictMath.TargetGrowth(-5, 250), Is.EqualTo(250));
            Assert.That(VersusPredictMath.TargetGrowth(long.MaxValue, 1), Is.EqualTo(long.MaxValue));
        }

        // ---- hop requests -----------------------------------------------------------

        [Test]
        public void AHopInFlightIsWaitedForThenSentAgainAndNothingNewGoesOutMeanwhile()
        {
            // Sequence 4 is in flight, the owner decided 3.
            Assert.That(VersusPredictMath.HopAction(4, 3, 10.2f, 10f, 0f, 1f, true), Is.EqualTo(VersusPredictMath.HopActionNone));
            Assert.That(VersusPredictMath.HopAction(4, 3, 11.1f, 10f, 0f, 1f, true), Is.EqualTo(VersusPredictMath.HopActionResend));
            // Decided: a new hop may go once the interval has passed and the ball wants one.
            Assert.That(VersusPredictMath.HopAction(4, 4, 10.3f, 10f, 10.5f, 1f, true), Is.EqualTo(VersusPredictMath.HopActionNone));
            Assert.That(VersusPredictMath.HopAction(4, 4, 10.6f, 10f, 10.5f, 1f, true), Is.EqualTo(VersusPredictMath.HopActionSendNew));
            Assert.That(VersusPredictMath.HopAction(4, 4, 10.6f, 10f, 10.5f, 1f, false), Is.EqualTo(VersusPredictMath.HopActionNone));
        }

        [Test]
        public void TheNextHopSequenceIsAboveBothTheDecidedAndTheLastUsedOne()
        {
            Assert.That(VersusPredictMath.NextSequence(0, 0), Is.EqualTo(1));
            Assert.That(VersusPredictMath.NextSequence(7, 5), Is.EqualTo(8));
            Assert.That(VersusPredictMath.NextSequence(3, 9), Is.EqualTo(10));
        }
    }
}
