using NUnit.Framework;
using VRCKatamari.Economy;
using VRCKatamari.Pickup;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// The single local ledger must keep absorbing past its commit-table capacity. The
    /// stores here have the motor's own sizes (256 commits, 8 claims, 8 bank requests,
    /// no predictions) and are driven through the same entry point the motor uses.
    /// </summary>
    public class GrowthLedgerCommitRetentionTests
    {
        private const int MotorCommitCapacity = 256;
        private const int MotorClaimCapacity = 8;
        private const int MotorBankRequestCapacity = 8;
        private const string Round = "round";
        private const string Player = "player";

        private int[] roundState;
        private bool[] roundFlags;
        private float[] roundClock;
        private string[] players;
        private long[] confirmed;
        private long[] banked;
        private int[] life;
        private bool[] respawnSet;
        private float[] respawnAt;
        private int[] playerGenerations;
        private string[] commitIds;
        private int[] commitGenerations;
        private string[] commitWinners;
        private int[] commitSequences;
        private long[] commitGains;
        private int commitCount;
        private string[] claimIds;
        private int[] claimGenerations;
        private string[] claimPlayers;
        private int[] claimFrames;
        private int[] claimRequests;
        private int claimCount;
        private string[] predictedPlayers;
        private string[] predictedIds;
        private int[] predictedGenerations;
        private long[] predictedGains;
        private int predictedCount;
        private string[] bankPlayers;
        private string[] bankIds;
        private int bankCount;
        private string[] awardedKeys;
        private int[] awardedPoints;
        private int awardedCount;
        private int requestSequence;
        private long unbanked;
        private long bankedMirror;
        private int absorbedCount;
        private bool[] committed;
        private long[] gains;
        private bool[] logFailures;
        private int[] claimFailures;
        private int[] resolveFailures;
        private int[] claimCountsAtFailure;

        [SetUp]
        public void SetUp()
        {
            roundState = new int[GrowthLedgerMath.RoundStateCount];
            roundFlags = new bool[GrowthLedgerMath.RoundFlagCount];
            roundClock = new float[GrowthLedgerMath.RoundClockCount];
            roundState[GrowthLedgerMath.RoundPhaseState] = (int)LedgerPhase.Playing;
            players = new[] { Player };
            confirmed = new long[1];
            banked = new long[1];
            life = new[] { (int)PlayerLifecycle.Active };
            respawnSet = new bool[1];
            respawnAt = new float[1];
            playerGenerations = new int[1];
            commitIds = new string[MotorCommitCapacity];
            commitGenerations = new int[MotorCommitCapacity];
            commitWinners = new string[MotorCommitCapacity];
            commitSequences = new int[MotorCommitCapacity];
            commitGains = new long[MotorCommitCapacity];
            claimIds = new string[MotorClaimCapacity];
            claimGenerations = new int[MotorClaimCapacity];
            claimPlayers = new string[MotorClaimCapacity];
            claimFrames = new int[MotorClaimCapacity];
            claimRequests = new int[MotorClaimCapacity];
            predictedPlayers = new string[0];
            predictedIds = new string[0];
            predictedGenerations = new int[0];
            predictedGains = new long[0];
            bankPlayers = new string[MotorBankRequestCapacity];
            bankIds = new string[MotorBankRequestCapacity];
            awardedKeys = new string[4];
            awardedPoints = new int[4];
            committed = new bool[1];
            gains = new long[1];
            logFailures = new bool[1];
            claimFailures = new int[1];
            resolveFailures = new int[1];
            claimCountsAtFailure = new int[1];
            commitCount = claimCount = predictedCount = bankCount = awardedCount = 0;
            requestSequence = absorbedCount = 0;
            unbanked = bankedMirror = 0L;
        }

        private static string Item(int number)
        {
            return "item-" + number;
        }

        /// <summary>One accepted candidate through the motor's commit entry point.</summary>
        private bool Absorb(string itemId, long gain)
        {
            Assert.IsTrue(PickupAbsorbStepMath.CommitAcceptedAbsorbs(true, new[] { true },
                new[] { itemId }, new int[1], new[] { gain }, 1, roundState, players,
                confirmed, banked, life, respawnSet, respawnAt, playerGenerations, 1,
                commitIds, commitGenerations, commitWinners, commitSequences, commitGains,
                ref commitCount, claimIds, claimGenerations, claimPlayers, claimFrames,
                claimRequests, ref claimCount, predictedPlayers, predictedIds,
                predictedGenerations, predictedGains, ref predictedCount, Round, Player, 0,
                12, ref requestSequence, ref unbanked, ref bankedMirror, ref absorbedCount,
                committed, gains, logFailures, claimFailures, resolveFailures,
                claimCountsAtFailure));
            return committed[0];
        }

        private bool Reset(out int failureCode)
        {
            return GrowthLedgerMath.TryResetRowForNewRound(roundState, roundFlags, roundClock,
                players, confirmed, banked, life, respawnSet, respawnAt, playerGenerations, 1,
                commitIds, commitGenerations, commitWinners, commitSequences, commitGains,
                ref commitCount, claimIds, claimGenerations, claimPlayers, claimFrames,
                claimRequests, ref claimCount, predictedPlayers, predictedIds,
                predictedGenerations, predictedGains, ref predictedCount, bankPlayers, bankIds,
                ref bankCount, awardedKeys, awardedPoints, ref awardedCount, "round-2", Player,
                out failureCode);
        }

        [Test]
        public void SixHundredAbsorbsAreNeverRefusedForALedgerReason()
        {
            long expected = 0L;
            for (int i = 0; i < 600; i++)
            {
                long gain = 1000L + i;
                Assert.IsTrue(Absorb(Item(i), gain), "absorb " + i + " was refused (claim="
                    + claimFailures[0] + ", resolve=" + resolveFailures[0] + ")");
                expected = expected + gain;
            }
            Assert.AreEqual(600, absorbedCount);
            Assert.AreEqual(expected, confirmed[0]);
            Assert.AreEqual(expected, unbanked);
            Assert.AreEqual(600, roundState[GrowthLedgerMath.RoundCommitSequenceState]);
            Assert.AreEqual(0, claimCount, "a committed absorb leaves no claim behind");
            Assert.LessOrEqual(commitCount, MotorCommitCapacity);
            Assert.AreEqual(600, requestSequence);
        }

        [Test]
        public void RetirementDoesNotChangeTotalsSequenceOrCounts()
        {
            for (int i = 0; i < MotorCommitCapacity; i++) Assert.IsTrue(Absorb(Item(i), 10L));
            Assert.AreEqual(MotorCommitCapacity, commitCount, "the table is exactly full");

            long confirmedBefore = confirmed[0];
            long bankedBefore = banked[0];
            long unbankedBefore = unbanked;
            int absorbedBefore = absorbedCount;
            int sequenceBefore = roundState[GrowthLedgerMath.RoundCommitSequenceState];

            // The retirement itself, on its own: nothing but the commit rows may move.
            int revisionBefore = roundState[GrowthLedgerMath.RoundRevisionState];
            Assert.IsTrue(GrowthLedgerMath.TryMakeCommitRoom(commitIds, commitGenerations,
                commitWinners, commitSequences, commitGains, ref commitCount));
            Assert.Less(commitCount, MotorCommitCapacity);
            Assert.AreEqual(confirmedBefore, confirmed[0]);
            Assert.AreEqual(bankedBefore, banked[0]);
            Assert.AreEqual(unbankedBefore, unbanked);
            Assert.AreEqual(absorbedBefore, absorbedCount);
            Assert.AreEqual(sequenceBefore, roundState[GrowthLedgerMath.RoundCommitSequenceState]);
            Assert.AreEqual(revisionBefore, roundState[GrowthLedgerMath.RoundRevisionState]);

            // The next absorb then adds exactly its own gain and one sequence step.
            Assert.IsTrue(Absorb(Item(MotorCommitCapacity), 25L));
            Assert.AreEqual(confirmedBefore + 25L, confirmed[0]);
            Assert.AreEqual(bankedBefore, banked[0]);
            Assert.AreEqual(absorbedBefore + 1, absorbedCount);
            Assert.AreEqual(sequenceBefore + 1, roundState[GrowthLedgerMath.RoundCommitSequenceState]);
        }

        [Test]
        public void RetiredRowsAreTheOldestAndTheNewestSurviveInOrder()
        {
            for (int i = 0; i < MotorCommitCapacity; i++) Assert.IsTrue(Absorb(Item(i), 10L));
            Assert.IsTrue(Absorb(Item(MotorCommitCapacity), 10L));

            int retired = MotorCommitCapacity / 4;
            Assert.AreEqual(MotorCommitCapacity - retired + 1, commitCount);
            Assert.AreEqual(Item(retired), commitIds[0], "the oldest quarter is gone");
            Assert.AreEqual(Item(MotorCommitCapacity), commitIds[commitCount - 1]);
            for (int row = 1; row < commitCount; row++)
                Assert.Greater(commitSequences[row], commitSequences[row - 1]);
            // Slots past the count are cleared so a stale id cannot be read back.
            for (int row = commitCount; row < MotorCommitCapacity; row++)
                Assert.IsNull(commitIds[row]);
        }

        [Test]
        public void RecentItemsStayIdempotentAfterRetirement()
        {
            for (int i = 0; i < 600; i++) Assert.IsTrue(Absorb(Item(i), 10L));
            long before = confirmed[0];
            int sequenceBefore = roundState[GrowthLedgerMath.RoundCommitSequenceState];
            int absorbedBefore = absorbedCount;

            // The last 192 commits are always kept (three quarters of 256).
            for (int i = 600 - 192; i < 600; i++)
            {
                Assert.IsFalse(Absorb(Item(i), 10L), "replay of " + Item(i) + " committed twice");
                Assert.AreEqual(10, claimFailures[0], "a replay is refused as already committed");
            }
            Assert.AreEqual(before, confirmed[0]);
            Assert.AreEqual(sequenceBefore, roundState[GrowthLedgerMath.RoundCommitSequenceState]);
            Assert.AreEqual(absorbedBefore, absorbedCount);
        }

        [Test]
        public void OldRetiredKeyIsTreatedAsNewBecauseTheLocalHostNeverReplaysIt()
        {
            // The documented limit of retirement, pinned so a change is noticed: a key
            // older than the retained window is no longer remembered. The local pickup
            // host cannot submit it again (it only submits props that are still free, and
            // attaches a committed prop within a few frames, long before 192 more commits).
            for (int i = 0; i < 600; i++) Assert.IsTrue(Absorb(Item(i), 10L));
            Assert.IsTrue(Absorb(Item(0), 10L));
        }

        [Test]
        public void SharedResolveAndReplayPathsStillRejectAFullStore()
        {
            LedgerTestHost host = new LedgerTestHost();
            Assert.IsTrue(host.Join("a"));
            Assert.IsTrue(host.Transition(LedgerPhase.Ready, 0f));
            Assert.IsTrue(host.Transition(LedgerPhase.Preparing, 1f));
            Assert.IsTrue(host.Transition(LedgerPhase.Playing, 2f));
            int capacity = host.CommitItemIds.Length;
            for (int i = 0; i < capacity; i++)
            {
                Assert.IsTrue(host.SubmitClaim(Item(i), 0, "a", i, i + 1));
                host.Resolve(Item(i), 0, 5L);
            }
            Assert.AreEqual(capacity, host.CommitCount);
            Assert.IsTrue(host.SubmitClaim("extra", 0, "a", 99, 99));
            int row;
            Assert.IsFalse(host.TryResolve("extra", 0, 5L, out row));
            bool applied;
            Assert.IsFalse(host.TryApplyCommit("replica", 0, "a", capacity + 1, 5L, out applied));
            Assert.AreEqual(capacity, host.CommitCount);
        }

        [Test]
        public void MakeCommitRoomLeavesANonFullStoreAloneAndRejectsBadColumns()
        {
            Assert.IsTrue(Absorb("only", 7L));
            Assert.IsTrue(GrowthLedgerMath.TryMakeCommitRoom(commitIds, commitGenerations,
                commitWinners, commitSequences, commitGains, ref commitCount));
            Assert.AreEqual(1, commitCount);
            Assert.AreEqual("only", commitIds[0]);

            int none = 0;
            Assert.IsFalse(GrowthLedgerMath.TryMakeCommitRoom(new string[0], new int[0],
                new string[0], new int[0], new long[0], ref none), "zero capacity has no room");
            Assert.IsFalse(GrowthLedgerMath.TryMakeCommitRoom(commitIds, new int[3],
                commitWinners, commitSequences, commitGains, ref commitCount));
            Assert.IsFalse(GrowthLedgerMath.TryMakeCommitRoom(null, commitGenerations,
                commitWinners, commitSequences, commitGains, ref commitCount));
            Assert.AreEqual(1, commitCount);
        }

        [Test]
        public void ResetAfterManyAbsorbsEmptiesTheStoresAndTheItemsCanBeAbsorbedAgain()
        {
            for (int i = 0; i < 600; i++) Assert.IsTrue(Absorb(Item(i), 10L));
            int failureCode;
            Assert.IsTrue(Reset(out failureCode), "reset refused with code " + failureCode);
            Assert.AreEqual(0, commitCount);
            Assert.AreEqual(0, claimCount);
            Assert.AreEqual(0L, confirmed[0]);
            Assert.AreEqual(0L, banked[0]);
            Assert.AreEqual(0, roundState[GrowthLedgerMath.RoundCommitSequenceState]);
            for (int row = 0; row < MotorCommitCapacity; row++)
            {
                Assert.IsNull(commitIds[row]);
                Assert.IsNull(commitWinners[row]);
            }

            // A reset returns the round to Lobby; put it back into Playing as the motor's
            // begin-playing walk would.
            roundState[GrowthLedgerMath.RoundPhaseState] = (int)LedgerPhase.Playing;
            Assert.IsTrue(Absorb(Item(0), 10L), "the first item of the new round is accepted");
            Assert.IsFalse(Absorb(Item(0), 10L), "and is idempotent again");
            Assert.AreEqual(10, claimFailures[0]);
            Assert.AreEqual(10L, confirmed[0]);
        }
    }
}
