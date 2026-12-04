using NUnit.Framework;
using VRCKatamari.BallLayers;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    /// <summary>
    /// The shared ledger end to end on its pure parts: a stand-in owner that applies the same rules
    /// (<see cref="VersusLedgerMath"/>, <see cref="VersusBankMath.DecideHop"/>) the arbiter behaviour applies, and
    /// stand-in clients that predict, send, settle and resend with <see cref="VersusPredictMath"/>. These are the
    /// acceptance cases of VERSUS_MODE B4 that need no network.
    /// </summary>
    public class VersusLedgerScenarioTests
    {
        private const int Rows = 798;
        private const double Go = 500.0;
        private const float D0 = 1.5f;
        private const float MaxDiameter = 400f;

        private sealed class Owner
        {
            public byte[] Table = new byte[VersusLedgerMath.MaxRows];
            public ushort[] DeltaRows = new ushort[VersusLedgerMath.DeltaCapacity];
            public byte[] DeltaCells = new byte[VersusLedgerMath.DeltaCapacity];
            public int CommitSeq;
            public long[] Growth = new long[8];
            public int[] Score = new int[8];
            public int[] HopDecided = new int[8];
            public double[] LastHop = { -1, -1, -1, -1, -1, -1, -1, -1 };
            public int[] Absorbed = new int[8];
            public int[] Dashes = new int[8];
            public long[] RowGain = new long[Rows];
            public int Generation = VersusLedgerMath.GenerationOf(Go - 8.0);
            public bool Open = true;
            public long StartVolume;
            public int FirstAnchor = 1;
            public int AnchorCount = 4;

            public Owner()
            {
                for (int row = 0; row < Rows; row++) RowGain[row] = 2000000L + row * 1000L;
                VersusBankMath.TryStartVolumeMm3(D0, 1f, out StartVolume);
            }

            public int Absorb(int cell, int[] batch, int count, int dashes = 0)
            {
                int accepted = 0;
                bool confirmed = false;
                for (int i = 0; i < count; i++)
                {
                    int result = VersusLedgerMath.ResolveClaim(Table, Rows, cell, true, Open, Generation, batch[i]);
                    if (result == VersusLedgerMath.ClaimAlreadyMine) confirmed = true;
                    if (result != VersusLedgerMath.ClaimAccepted) continue;
                    confirmed = true;
                    int row = VersusLedgerMath.ClaimRow(batch[i]);
                    Growth[cell] += RowGain[row];
                    Absorbed[cell]++;
                    VersusLedgerMath.AppendDelta(DeltaRows, DeltaCells, ref CommitSeq, row, cell);
                    accepted++;
                }
                if (Open) Dashes[cell] = VersusLedgerMath.MergeDashes(Dashes[cell], dashes, confirmed);
                return accepted;
            }

            public int Hop(int cell, int seq, int anchor, double now)
            {
                long next;
                float before;
                float after;
                int verdict = VersusBankMath.DecideHop(Open, true, HopDecided[cell], seq, anchor, now, Go, FirstAnchor,
                    AnchorCount, 0.5, LastHop[cell], 0.1, StartVolume, Growth[cell], D0, MaxDiameter, 1f, 1f,
                    out next, out before, out after);
                if (verdict == VersusBankMath.DecisionClosed || verdict == VersusBankMath.DecisionBadCell
                    || verdict == VersusBankMath.DecisionDuplicate) return verdict;
                HopDecided[cell] = seq;
                if (verdict != VersusBankMath.DecisionAccepted) return verdict;
                Growth[cell] = next;
                Score[cell] += VersusBankMath.HopPoints;
                LastHop[cell] = now;
                return verdict;
            }

            public float Diameter(int cell)
            {
                return VersusBankMath.DiameterOf(StartVolume, Growth[cell], MaxDiameter, 1f, 1f);
            }
        }

        private static int Claim(Owner owner, int row) { return VersusLedgerMath.PackClaim(row, owner.Generation); }

        // ---- absorbing ---------------------------------------------------------------

        [Test]
        public void TwoPlayersReachingTheSamePropAtOnceOnlyTheFirstClaimGetsItAndTheOtherIsRefused()
        {
            var owner = new Owner();
            var a = new int[] { Claim(owner, 40) };
            var b = new int[] { Claim(owner, 40) };
            Assert.That(owner.Absorb(0, a, 1), Is.EqualTo(1));
            Assert.That(owner.Absorb(1, b, 1), Is.EqualTo(0));
            Assert.That(owner.Growth[0], Is.EqualTo(owner.RowGain[40]));
            Assert.That(owner.Growth[1], Is.EqualTo(0));

            // Player B had predicted it: its pending list settles to "refused" against the owner's table.
            var claims = new int[16];
            var gains = new long[16];
            var sentAt = new float[16];
            int count = 0;
            VersusPredictMath.Add(claims, gains, sentAt, ref count, b[0], owner.RowGain[40]);
            var refusedRows = new int[8];
            int confirmed;
            int refused;
            int stale;
            VersusPredictMath.Settle(claims, gains, sentAt, ref count, owner.Table, Rows, 1, owner.Generation,
                refusedRows, out confirmed, out refused, out stale);
            Assert.That(refused, Is.EqualTo(1));
            Assert.That(refusedRows[0], Is.EqualTo(40));
            Assert.That(VersusPredictMath.TargetGrowth(owner.Growth[1], VersusPredictMath.PendingGainSum(gains, count)),
                Is.EqualTo(0), "the refused gain is taken off the ball again");
        }

        [Test]
        public void TheDashesOfARefusedBatchAreNotCountedButTheNextConfirmedBatchCarriesTheSameTotal()
        {
            var owner = new Owner();
            owner.Absorb(1, new[] { Claim(owner, 5), Claim(owner, 6) }, 2, 3);
            Assert.That(owner.Dashes[1], Is.EqualTo(3));
            // P3 asks for the same two props and reports 3 dashes: every claim is refused, so the dashes are not taken.
            owner.Absorb(2, new[] { Claim(owner, 5), Claim(owner, 6) }, 2, 3);
            Assert.That(owner.Dashes[2], Is.EqualTo(0));
            // P3's next batch takes a free prop and carries the running total (still 3, now 4): both count then.
            owner.Absorb(2, new[] { Claim(owner, 22) }, 1, 4);
            Assert.That(owner.Dashes[2], Is.EqualTo(4));
            // A repeat of a batch of its own that was confirmed is a confirmed request too.
            owner.Absorb(2, new[] { Claim(owner, 22) }, 1, 6);
            Assert.That(owner.Dashes[2], Is.EqualTo(6));
        }

        [Test]
        public void AResentBatchNeverCountsTwice()
        {
            var owner = new Owner();
            var batch = new int[] { Claim(owner, 1), Claim(owner, 2), Claim(owner, 3) };
            owner.Absorb(4, batch, 3);
            long once = owner.Growth[4];
            owner.Absorb(4, batch, 3);
            owner.Absorb(4, batch, 3);
            Assert.That(owner.Growth[4], Is.EqualTo(once));
            Assert.That(owner.Absorbed[4], Is.EqualTo(3));
            Assert.That(owner.CommitSeq, Is.EqualTo(3));
        }

        [Test]
        public void AClaimAfterTheDeadlineChangesNothing()
        {
            var owner = new Owner();
            owner.Open = false;
            Assert.That(owner.Absorb(0, new[] { Claim(owner, 9) }, 1), Is.EqualTo(0));
            Assert.That(owner.Growth[0], Is.EqualTo(0));
            Assert.That(owner.Hop(0, 1, 1, Go + 5.0), Is.EqualTo(VersusBankMath.DecisionClosed));
            Assert.That(owner.Score[0], Is.EqualTo(0));
        }

        [Test]
        public void EightPlayersAbsorbingTheSameAreaEndWithEveryClientsTableEqualToTheOwnersAndNoGainTwice()
        {
            var owner = new Owner();
            var views = new byte[8][];
            var applied = new int[8];
            for (int c = 0; c < 8; c++) views[c] = new byte[VersusLedgerMath.MaxRows];
            int state = 99;
            long totalGain = 0;
            for (int round = 0; round < 120; round++)
            {
                for (int cell = 0; cell < 8; cell++)
                {
                    // Each player sends a batch of 5 random props out of the same 60.
                    var batch = new int[5];
                    for (int i = 0; i < 5; i++)
                    {
                        state = state * 1664525 + 1013904223;
                        batch[i] = Claim(owner, ((state >> 8) & 0x7FFFFF) % 60);
                    }
                    owner.Absorb(cell, batch, 5);
                    // The owner serialises often enough that a ring of 32 is never overrun by what one batch adds
                    // (the real owner serialises at 5 Hz and publishes a snapshot every 24 commits); every client hears it.
                    for (int c = 0; c < 8; c++)
                    {
                        int r = VersusLedgerMath.Reconcile(views[c], Rows, ref applied[c], owner.DeltaRows,
                            owner.DeltaCells, owner.CommitSeq, null, 0, false);
                        Assert.That(r, Is.Not.EqualTo(VersusLedgerMath.MergeGap));
                    }
                }
            }
            for (int c = 0; c < 8; c++) Assert.That(views[c], Is.EqualTo(owner.Table));
            for (int c = 0; c < 8; c++) totalGain += owner.Growth[c];
            long expected = 0;
            for (int row = 0; row < 60; row++) expected += owner.RowGain[row];
            Assert.That(totalGain, Is.EqualTo(expected), "60 props, each counted for exactly one player");
        }

        // ---- the owner leaves --------------------------------------------------------

        [Test]
        public void WhenTheOldOwnerPublishedTheConfirmationTheResendIsAlreadyMineAndNothingIsLost()
        {
            var oldOwner = new Owner();
            var batch = new int[] { Claim(oldOwner, 10), Claim(oldOwner, 11) };
            oldOwner.Absorb(2, batch, 2);

            // The new owner is a client that heard the synced state: same table, same growth.
            var newOwner = new Owner();
            newOwner.Table = (byte[])oldOwner.Table.Clone();
            newOwner.Growth = (long[])oldOwner.Growth.Clone();
            newOwner.Absorbed = (int[])oldOwner.Absorbed.Clone();
            newOwner.CommitSeq = oldOwner.CommitSeq;

            long before = newOwner.Growth[2];
            Assert.That(newOwner.Absorb(2, batch, 2), Is.EqualTo(0));
            Assert.That(newOwner.Growth[2], Is.EqualTo(before));
        }

        [Test]
        public void WhenTheOldOwnerDiedBeforePublishingTheResendIsAppliedOnceByTheNewOwner()
        {
            var oldOwner = new Owner();
            var batch = new int[] { Claim(oldOwner, 20), Claim(oldOwner, 21) };
            oldOwner.Absorb(3, batch, 2);        // never reached anybody

            var newOwner = new Owner();          // synced state of the round so far: nothing
            Assert.That(newOwner.Absorb(3, batch, 2), Is.EqualTo(2));
            Assert.That(newOwner.Absorb(3, batch, 2), Is.EqualTo(0), "and a second resend is a repeat");
            Assert.That(newOwner.Growth[3], Is.EqualTo(newOwner.RowGain[20] + newOwner.RowGain[21]));
        }

        [Test]
        public void ARivalWhoWonOnTheOldOwnerButWasLostWithItDoesNotKeepBothProps()
        {
            // Old owner gave prop 30 to cell 1 and then died before publishing; cell 0 and cell 1 both resend.
            var newOwner = new Owner();
            Assert.That(newOwner.Absorb(1, new[] { Claim(newOwner, 30) }, 1), Is.EqualTo(1));
            Assert.That(newOwner.Absorb(0, new[] { Claim(newOwner, 30) }, 1), Is.EqualTo(0));
            Assert.That(VersusLedgerMath.CountOwned(newOwner.Table, Rows, 0) + VersusLedgerMath.CountOwned(newOwner.Table, Rows, 1),
                Is.EqualTo(1), "exactly one holder");
        }

        // ---- the bank zone ----------------------------------------------------------

        private static void GrowTo(Owner owner, int cell, float diameter)
        {
            long growth;
            Assert.That(SizeModelMath.TryConfirmedVolumeMm3ForSemanticDiameter(diameter, owner.StartVolume, 1f, out growth), Is.True);
            owner.Growth[cell] = growth;
        }

        [Test]
        public void HopsInTheLitZoneTakeTenPercentOfTheStartingDiameterEachAndGiveTenPointsUntilLessThanOneIsLeft()
        {
            var owner = new Owner();
            GrowTo(owner, 0, 2.4f);              // 6 hops above 1.5 m
            double now = Go + 2.0;               // zone 1 (the first) is lit
            int hops = 0;
            float previous = owner.Diameter(0);
            for (int seq = 1; seq < 40; seq++)
            {
                int verdict = owner.Hop(0, seq, 1, now);
                if (verdict == VersusBankMath.DecisionTooSmall) break;
                Assert.That(verdict, Is.EqualTo(VersusBankMath.DecisionAccepted));
                float current = owner.Diameter(0);
                Assert.That(previous - current, Is.EqualTo(0.15f).Within(0.002f), "10% of D0 = 0.15 m");
                previous = current;
                hops++;
                now += 0.5;
            }
            Assert.That(hops, Is.EqualTo(6));
            Assert.That(owner.Score[0], Is.EqualTo(60));
            Assert.That(owner.Diameter(0), Is.GreaterThanOrEqualTo(D0 - 0.001f));
        }

        [Test]
        public void AHopInAnUnlitZoneIsRefusedAndScoresNothing()
        {
            var owner = new Owner();
            GrowTo(owner, 0, 2.4f);
            long before = owner.Growth[0];
            Assert.That(owner.Hop(0, 1, 0, Go + 2.0), Is.EqualTo(VersusBankMath.DecisionWrongZone));
            Assert.That(owner.Hop(0, 2, 3, Go + 2.0), Is.EqualTo(VersusBankMath.DecisionWrongZone));
            Assert.That(owner.Score[0], Is.EqualTo(0));
            Assert.That(owner.Growth[0], Is.EqualTo(before));
        }

        [Test]
        public void ARepeatedHopRequestIsNotCountedTwiceEvenWhenItArrivesAgainLater()
        {
            var owner = new Owner();
            GrowTo(owner, 0, 2.4f);
            Assert.That(owner.Hop(0, 1, 1, Go + 2.0), Is.EqualTo(VersusBankMath.DecisionAccepted));
            long after = owner.Growth[0];
            Assert.That(owner.Hop(0, 1, 1, Go + 2.6), Is.EqualTo(VersusBankMath.DecisionDuplicate));
            Assert.That(owner.Hop(0, 1, 1, Go + 9.0), Is.EqualTo(VersusBankMath.DecisionDuplicate));
            Assert.That(owner.Score[0], Is.EqualTo(10));
            Assert.That(owner.Growth[0], Is.EqualTo(after));
        }

        [Test]
        public void ATooEagerClientIsHeldToOneHopEveryHalfSecond()
        {
            var owner = new Owner();
            GrowTo(owner, 0, 2.4f);
            Assert.That(owner.Hop(0, 1, 1, Go + 2.0), Is.EqualTo(VersusBankMath.DecisionAccepted));
            Assert.That(owner.Hop(0, 2, 1, Go + 2.2), Is.EqualTo(VersusBankMath.DecisionTooSoon));
            Assert.That(owner.Score[0], Is.EqualTo(10));
            Assert.That(owner.Hop(0, 3, 1, Go + 2.6), Is.EqualTo(VersusBankMath.DecisionAccepted));
            Assert.That(owner.Score[0], Is.EqualTo(20));
        }

        [Test]
        public void AHopResentToANewOwnerAfterTheOldOneDiedBeforePublishingCountsOnce()
        {
            // The old owner accepted hop 1 but its state never left; the new owner decided nothing for this cell.
            var newOwner = new Owner();
            GrowTo(newOwner, 0, 2.4f);
            Assert.That(newOwner.Hop(0, 1, 1, Go + 3.0), Is.EqualTo(VersusBankMath.DecisionAccepted));
            Assert.That(newOwner.Hop(0, 1, 1, Go + 3.4), Is.EqualTo(VersusBankMath.DecisionDuplicate));
            Assert.That(newOwner.Score[0], Is.EqualTo(10));
        }

        [Test]
        public void ScoresAreOnlyWhatTheOwnerConfirmedSoAPlayerWhoNeverAsksStaysAtZero()
        {
            var owner = new Owner();
            GrowTo(owner, 0, 2.4f);
            Assert.That(owner.Score[0], Is.EqualTo(0));
            Assert.That(owner.Hop(0, 1, 1, Go + 2.0), Is.EqualTo(VersusBankMath.DecisionAccepted));
            Assert.That(owner.Score[1], Is.EqualTo(0), "somebody who sent no request has no score");
        }
    }
}
