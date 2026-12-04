using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusLedgerMathTests
    {
        private const int Rows = 798;
        private const int Round = 1234;

        private static byte[] NewTable() { return new byte[VersusLedgerMath.MaxRows]; }

        private static int Claim(int row) { return VersusLedgerMath.PackClaim(row, Round); }

        private static int Resolve(byte[] owners, int cell, int row, bool open = true)
        {
            return VersusLedgerMath.ResolveClaim(owners, Rows, cell, true, open, Round, Claim(row));
        }

        // A deterministic generator, so a failing run can be repeated.
        private static int Next(ref int state, int count)
        {
            state = state * 1664525 + 1013904223;
            int value = (state >> 8) & 0x7FFFFF;
            return value % count;
        }

        // ---- claims -----------------------------------------------------------

        [Test]
        public void AClaimPacksTheRowAndTheRoundGenerationIntoOneInt()
        {
            int claim = VersusLedgerMath.PackClaim(797, 0xABCD);
            Assert.That(VersusLedgerMath.ClaimRow(claim), Is.EqualTo(797));
            Assert.That(VersusLedgerMath.ClaimGeneration(claim), Is.EqualTo(0xABCD));
        }

        [Test]
        public void TheGenerationDiffersBetweenRoundsAndWrapsInto16Bits()
        {
            Assert.That(VersusLedgerMath.GenerationOf(1000.4), Is.EqualTo(1000));
            Assert.That(VersusLedgerMath.GenerationOf(1000.4), Is.Not.EqualTo(VersusLedgerMath.GenerationOf(1230.9)));
            Assert.That(VersusLedgerMath.GenerationOf(65536.0 + 5.2), Is.EqualTo(5));
            Assert.That(VersusLedgerMath.GenerationOf(-3.0), Is.EqualTo(0));
        }

        [Test]
        public void TheFirstClaimTakesThePropAndTheSamePlayerAskingAgainChangesNothing()
        {
            byte[] owners = NewTable();
            Assert.That(Resolve(owners, 2, 40), Is.EqualTo(VersusLedgerMath.ClaimAccepted));
            Assert.That(owners[40], Is.EqualTo(3));
            Assert.That(Resolve(owners, 2, 40), Is.EqualTo(VersusLedgerMath.ClaimAlreadyMine));
            Assert.That(owners[40], Is.EqualTo(3));
        }

        [Test]
        public void ASecondPlayerWhoClaimsATakenPropIsRefused()
        {
            byte[] owners = NewTable();
            Assert.That(Resolve(owners, 0, 7), Is.EqualTo(VersusLedgerMath.ClaimAccepted));
            Assert.That(Resolve(owners, 5, 7), Is.EqualTo(VersusLedgerMath.ClaimTakenByOther));
            Assert.That(owners[7], Is.EqualTo(1), "the first taker keeps it");
        }

        [Test]
        public void AClaimOfAnotherRoundOrOutsideTheOpenWindowOrFromNobodyIsRefusedAndWritesNothing()
        {
            byte[] owners = NewTable();
            Assert.That(VersusLedgerMath.ResolveClaim(owners, Rows, 1, true, true, Round,
                VersusLedgerMath.PackClaim(5, Round + 1)), Is.EqualTo(VersusLedgerMath.ClaimStaleRound));
            Assert.That(Resolve(owners, 1, 5, open: false), Is.EqualTo(VersusLedgerMath.ClaimNotOpen));
            Assert.That(VersusLedgerMath.ResolveClaim(owners, Rows, 1, false, true, Round, Claim(5)),
                Is.EqualTo(VersusLedgerMath.ClaimBadCell));
            Assert.That(VersusLedgerMath.ResolveClaim(owners, Rows, 9, true, true, Round, Claim(5)),
                Is.EqualTo(VersusLedgerMath.ClaimBadCell));
            Assert.That(Resolve(owners, 1, Rows), Is.EqualTo(VersusLedgerMath.ClaimBadRow));
            Assert.That(owners[5], Is.EqualTo(0));
        }

        [Test]
        public void EightPlayersClaimingTheSameDenseAreaEachGetEachPropExactlyOnce()
        {
            byte[] owners = NewTable();
            int state = 7;
            var accepted = new int[8];
            // 8 players each claim 300 random rows out of 100: every row ends with exactly one taker.
            for (int n = 0; n < 2400; n++)
            {
                int cell = n % 8;
                int row = Next(ref state, 100);
                if (Resolve(owners, cell, row) == VersusLedgerMath.ClaimAccepted) accepted[cell]++;
            }
            int total = 0;
            for (int cell = 0; cell < 8; cell++)
            {
                Assert.That(VersusLedgerMath.CountOwned(owners, Rows, cell), Is.EqualTo(accepted[cell]));
                total += accepted[cell];
            }
            Assert.That(total, Is.EqualTo(100), "100 props, each taken by exactly one player");
        }

        // ---- the increment ring and the snapshot ------------------------------

        [Test]
        public void AReceiverThatHearsEveryRingStaysEqualToTheOwner()
        {
            byte[] owner = NewTable();
            byte[] view = NewTable();
            var rows = new ushort[VersusLedgerMath.DeltaCapacity];
            var cells = new byte[VersusLedgerMath.DeltaCapacity];
            int commitSeq = 0;
            int applied = 0;
            int state = 11;
            for (int n = 0; n < 900; n++)
            {
                int cell = Next(ref state, 8);
                int row = Next(ref state, Rows);
                if (Resolve(owner, cell, row) == VersusLedgerMath.ClaimAccepted)
                    VersusLedgerMath.AppendDelta(rows, cells, ref commitSeq, row, cell);
                // The owner serialises every 6 claims at most: the ring (32) is never overrun.
                if (n % 6 == 5)
                {
                    Assert.That(VersusLedgerMath.TryApplyDeltas(view, Rows, rows, cells, commitSeq, ref applied), Is.True);
                    Assert.That(applied, Is.EqualTo(commitSeq));
                }
            }
            VersusLedgerMath.TryApplyDeltas(view, Rows, rows, cells, commitSeq, ref applied);
            Assert.That(view, Is.EqualTo(owner));
        }

        [Test]
        public void ARingThatWasOverrunIsRefusedAndChangesNothing()
        {
            var rows = new ushort[VersusLedgerMath.DeltaCapacity];
            var cells = new byte[VersusLedgerMath.DeltaCapacity];
            int commitSeq = 0;
            for (int i = 0; i < 50; i++) VersusLedgerMath.AppendDelta(rows, cells, ref commitSeq, i, i % 8);
            byte[] view = NewTable();
            int applied = 10;
            Assert.That(VersusLedgerMath.TryApplyDeltas(view, Rows, rows, cells, commitSeq, ref applied), Is.False);
            Assert.That(applied, Is.EqualTo(10));
            Assert.That(VersusLedgerMath.CountOwned(view, Rows, 0), Is.EqualTo(0));
        }

        [Test]
        public void ASnapshotRoundTripsEveryRowIncludingAnOddRowCount()
        {
            int state = 3;
            foreach (int rowCount in new[] { 798, 797, 1, 1024 })
            {
                byte[] owners = NewTable();
                for (int row = 0; row < rowCount; row++) owners[row] = (byte)Next(ref state, 9);
                var packed = new byte[VersusLedgerMath.PackedLength(VersusLedgerMath.MaxRows)];
                VersusLedgerMath.PackOwners(owners, rowCount, packed);
                byte[] back = NewTable();
                VersusLedgerMath.UnpackOwners(packed, rowCount, back);
                Assert.That(back, Is.EqualTo(owners), "rowCount " + rowCount);
            }
            Assert.That(VersusLedgerMath.PackedLength(1024), Is.EqualTo(512));
        }

        [Test]
        public void ALateJoinerInstallsTheSnapshotThenTheRingAfterItAndEndsEqualToTheOwner()
        {
            byte[] owner = NewTable();
            var rows = new ushort[VersusLedgerMath.DeltaCapacity];
            var cells = new byte[VersusLedgerMath.DeltaCapacity];
            var packed = new byte[VersusLedgerMath.PackedLength(VersusLedgerMath.MaxRows)];
            int commitSeq = 0;
            int snapshotSeq = 0;
            int state = 5;
            for (int n = 0; n < 700; n++)
            {
                int cell = Next(ref state, 8);
                int row = Next(ref state, Rows);
                if (Resolve(owner, cell, row) == VersusLedgerMath.ClaimAccepted)
                    VersusLedgerMath.AppendDelta(rows, cells, ref commitSeq, row, cell);
                // The owner publishes a snapshot every 24 commits.
                if (VersusLedgerMath.NeedsSnapshot(commitSeq, snapshotSeq, 0f, 24, 5f))
                {
                    VersusLedgerMath.PackOwners(owner, Rows, packed);
                    snapshotSeq = commitSeq;
                }
            }
            Assert.That(commitSeq - snapshotSeq, Is.LessThan(24));
            byte[] late = NewTable();
            int applied = 0;
            int result = VersusLedgerMath.Reconcile(late, Rows, ref applied, rows, cells, commitSeq, packed, snapshotSeq, true);
            Assert.That(result, Is.EqualTo(VersusLedgerMath.MergeSnapshotInstalled));
            Assert.That(applied, Is.EqualTo(commitSeq));
            // The snapshot is a copy of the table at snapshotSeq; the commits after it come from the ring.
            Assert.That(late, Is.EqualTo(owner));
        }

        [Test]
        public void WithoutASnapshotTheRingAloneCannotCarryALateJoinerAndItWaitsInsteadOfGuessing()
        {
            var rows = new ushort[VersusLedgerMath.DeltaCapacity];
            var cells = new byte[VersusLedgerMath.DeltaCapacity];
            int commitSeq = 0;
            for (int i = 0; i < 100; i++) VersusLedgerMath.AppendDelta(rows, cells, ref commitSeq, i, i % 8);
            byte[] late = NewTable();
            int applied = 0;
            Assert.That(VersusLedgerMath.Reconcile(late, Rows, ref applied, rows, cells, commitSeq, null, 0, false),
                Is.EqualTo(VersusLedgerMath.MergeGap));
            Assert.That(applied, Is.EqualTo(0));
            Assert.That(VersusLedgerMath.CountOwned(late, Rows, 0), Is.EqualTo(0));
        }

        [Test]
        public void ASnapshotOfAnotherRoundOrOneAheadOfTheRingIsNotInstalled()
        {
            var rows = new ushort[VersusLedgerMath.DeltaCapacity];
            var cells = new byte[VersusLedgerMath.DeltaCapacity];
            var packed = new byte[VersusLedgerMath.PackedLength(VersusLedgerMath.MaxRows)];
            for (int i = 0; i < packed.Length; i++) packed[i] = 0x11;
            int commitSeq = 0;
            for (int i = 0; i < 5; i++) VersusLedgerMath.AppendDelta(rows, cells, ref commitSeq, i, 3);
            byte[] view = NewTable();
            int applied = 0;
            VersusLedgerMath.Reconcile(view, Rows, ref applied, rows, cells, commitSeq, packed, 5, false);
            Assert.That(view[10], Is.EqualTo(0), "another round's snapshot");
            applied = 0;
            VersusLedgerMath.ClearTable(view, ref applied);
            VersusLedgerMath.Reconcile(view, Rows, ref applied, rows, cells, commitSeq, packed, 9, true);
            Assert.That(view[10], Is.EqualTo(0), "a snapshot newer than the ring is waited for");
            Assert.That(view[2], Is.EqualTo(4), "the ring was applied meanwhile");
        }

        [Test]
        public void ASnapshotDueAfterEnoughCommitsOrEnoughTimeWithSomethingNew()
        {
            Assert.That(VersusLedgerMath.NeedsSnapshot(24, 0, 0.1f, 24, 5f), Is.True);
            Assert.That(VersusLedgerMath.NeedsSnapshot(23, 0, 0.1f, 24, 5f), Is.False);
            Assert.That(VersusLedgerMath.NeedsSnapshot(3, 0, 5f, 24, 5f), Is.True);
            Assert.That(VersusLedgerMath.NeedsSnapshot(30, 30, 99f, 24, 5f), Is.False, "nothing new, nothing to send");
        }

        // ---- dashes -------------------------------------------------------------

        [Test]
        public void ADashTotalIsTakenFromAConfirmedRequestOnlyAndNeverGoesDown()
        {
            Assert.That(VersusLedgerMath.MergeDashes(0, 3, false), Is.EqualTo(0), "a refused batch counts for nothing");
            Assert.That(VersusLedgerMath.MergeDashes(0, 3, true), Is.EqualTo(3));
            Assert.That(VersusLedgerMath.MergeDashes(5, 3, true), Is.EqualTo(5), "a lower total is a stale one");
            Assert.That(VersusLedgerMath.MergeDashes(5, 9, false), Is.EqualTo(5));
            Assert.That(VersusLedgerMath.MergeDashes(0, int.MaxValue, true), Is.EqualTo(VersusLedgerMath.MaxDashes));
        }

        // ---- the bonuses -------------------------------------------------------

        [Test]
        public void TheAwardValuesFollowTheDrawnItems()
        {
            int[] items = { VersusAwardMath.ItemDashes, VersusAwardMath.ItemObjects, VersusAwardMath.ItemDiameter };
            int[] objects = { 10, 30, 0, 0, 0, 0, 0, 0 };
            int[] diameter = { 1500, 2100, 0, 0, 0, 0, 0, 0 };
            int[] dashes = { 4, 2, 0, 0, 0, 0, 0, 0 };
            var values = new int[24];
            VersusLedgerMath.BuildAwardValues(items, objects, diameter, dashes, null, 2, values);
            Assert.That(values[0], Is.EqualTo(4));
            Assert.That(values[1], Is.EqualTo(2));
            Assert.That(values[8], Is.EqualTo(10));
            Assert.That(values[9], Is.EqualTo(30));
            Assert.That(values[16], Is.EqualTo(1500));
            Assert.That(values[17], Is.EqualTo(2100));
        }

        [Test]
        public void TheFinalScoreIsTheLedgerScorePlusFiftyPerBonusWonAndTiesBothWin()
        {
            int[] items = { VersusAwardMath.ItemObjects, VersusAwardMath.ItemDashes, VersusAwardMath.ItemDiameter };
            var values = new int[24];
            values[0] = 5; values[1] = 9;            // objects: cell 1 wins
            values[8] = 3; values[9] = 3;            // dashes: tie, both win
            values[16] = 0; values[17] = 0;          // diameter: nobody
            int[] ledger = { 100, 80, 0, 0, 0, 0, 0, 0 };
            var judged = new[] { true, true, false, false, false, false, false, false };
            var final = new int[8];
            VersusLedgerMath.FinalScores(ledger, values, judged, 2, 3, final);
            Assert.That(final[0], Is.EqualTo(150));
            Assert.That(final[1], Is.EqualTo(80 + 100));
            Assert.That(final[2], Is.EqualTo(0));
        }

        [Test]
        public void APlayerWhoLeftKeepsTheScoreButWinsNoBonus()
        {
            var values = new int[24];
            values[0] = 99; values[1] = 1;
            int[] ledger = { 40, 40, 0, 0, 0, 0, 0, 0 };
            var judged = new[] { false, true, false, false, false, false, false, false };
            var final = new int[8];
            VersusLedgerMath.FinalScores(ledger, values, judged, 2, 3, final);
            Assert.That(final[0], Is.EqualTo(40));
            Assert.That(final[1], Is.EqualTo(90));
        }
    }
}
