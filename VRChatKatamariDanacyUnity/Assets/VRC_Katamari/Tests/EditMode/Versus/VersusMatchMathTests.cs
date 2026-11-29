using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusMatchMathTests
    {
        private static int[] Ids(params int[] values)
        {
            var ids = new int[VersusMatchMath.MaxPlayers];
            for (int i = 0; i < values.Length; i++) ids[i] = values[i];
            return ids;
        }

        private static int[] Zone(params int[] values)
        {
            var ids = new int[VersusMatchMath.ZoneCapacity];
            for (int i = 0; i < values.Length; i++) ids[i] = values[i];
            return ids;
        }

        // ------------------------------------------------------------------ timeline

        [Test]
        public void TimelineFollowsTheOwnerDecisions()
        {
            // 8 s countdown, lock with 3 s left, a 180 s round after it.
            Assert.That(VersusMatchMath.LockAt(100.0), Is.EqualTo(105.0));
            Assert.That(VersusMatchMath.GoAt(100.0), Is.EqualTo(108.0));
            Assert.That(VersusMatchMath.PlayEnd(100.0), Is.EqualTo(288.0));
        }

        [Test]
        public void RemainingNeverGoesNegative()
        {
            Assert.That(VersusMatchMath.Remaining(10.0, 12.5), Is.EqualTo(2.5f).Within(1e-4f));
            Assert.That(VersusMatchMath.Remaining(13.0, 12.5), Is.EqualTo(0f));
        }

        [Test]
        public void ResultStampIsTheEarlierOfNowAndTheClockEnd()
        {
            Assert.That(VersusMatchMath.ResultStamp(150.0, 100.0), Is.EqualTo(150.0));
            Assert.That(VersusMatchMath.ResultStamp(500.0, 100.0), Is.EqualTo(288.0));
        }

        // ------------------------------------------------------------------ id lists

        [Test]
        public void AddAppendsInArrivalOrderAndRefusesDuplicatesAndAFullList()
        {
            int[] ids = Ids();
            Assert.That(VersusMatchMath.TryAdd(ids, 7, 3), Is.True);
            Assert.That(VersusMatchMath.TryAdd(ids, 4, 3), Is.True);
            Assert.That(VersusMatchMath.TryAdd(ids, 7, 3), Is.False, "already listed");
            Assert.That(VersusMatchMath.TryAdd(ids, 9, 3), Is.True);
            Assert.That(VersusMatchMath.TryAdd(ids, 12, 3), Is.False, "cap 3 reached");
            Assert.That(ids, Is.EqualTo(new[] { 7, 4, 9, 0, 0, 0, 0, 0 }));
        }

        [Test]
        public void TheNinthPlayerCannotJoinAnEightPlayerRoster()
        {
            int[] ids = Ids();
            for (int id = 1; id <= 8; id++) Assert.That(VersusMatchMath.TryAdd(ids, id, 8), Is.True);
            Assert.That(VersusMatchMath.TryAdd(ids, 9, VersusMatchMath.MaxPlayers), Is.False);
            Assert.That(VersusMatchMath.IdCount(ids), Is.EqualTo(8));
        }

        [TestCase(0)]
        [TestCase(-3)]
        public void NonPositiveIdsAreNeverAdded(int id)
        {
            int[] ids = Ids();
            Assert.That(VersusMatchMath.TryAdd(ids, id, 8), Is.False);
        }

        [Test]
        public void RemoveClosesTheGap()
        {
            int[] ids = Ids(5, 6, 7, 8);
            Assert.That(VersusMatchMath.RemoveCompact(ids, 6), Is.True);
            Assert.That(ids, Is.EqualTo(new[] { 5, 7, 8, 0, 0, 0, 0, 0 }));
            Assert.That(VersusMatchMath.RemoveCompact(ids, 6), Is.False);
        }

        [Test]
        public void MarkLeftKeepsTheCellAndHidesThePlayerFromLookups()
        {
            int[] ids = Ids(5, 6, 7);
            Assert.That(VersusMatchMath.MarkLeft(ids, 6), Is.True);
            Assert.That(ids, Is.EqualTo(new[] { 5, -6, 7, 0, 0, 0, 0, 0 }));
            Assert.That(VersusMatchMath.IdCount(ids), Is.EqualTo(3));
            Assert.That(VersusMatchMath.ActiveCount(ids), Is.EqualTo(2));
            Assert.That(VersusMatchMath.IndexOf(ids, 6), Is.EqualTo(-1));
            Assert.That(VersusMatchMath.IndexOf(ids, 7), Is.EqualTo(2), "the cell index does not move");
        }

        // ------------------------------------------------------------------ roster while open

        [Test]
        public void ReconcileAddsZoneMembersInZoneOrder()
        {
            int[] roster = Ids();
            bool changed = VersusMatchMath.ReconcileRoster(roster, Zone(11, 4, 9), 8);
            Assert.That(changed, Is.True);
            Assert.That(roster, Is.EqualTo(new[] { 11, 4, 9, 0, 0, 0, 0, 0 }));
            Assert.That(VersusMatchMath.ReconcileRoster(roster, Zone(11, 4, 9), 8), Is.False, "second pass is quiet");
        }

        [Test]
        public void ReconcileRemovesWhoLeftTheZoneBeforeTheLock()
        {
            int[] roster = Ids(11, 4, 9);
            VersusMatchMath.ReconcileRoster(roster, Zone(11, 9), 8);
            Assert.That(roster, Is.EqualTo(new[] { 11, 9, 0, 0, 0, 0, 0, 0 }));
        }

        [Test]
        public void ReconcileKeepsTheEarlyArrivalsWhenTheZoneIsOverCap()
        {
            // Nine standing in the zone, the map takes eight: the first eight stay, the ninth is out.
            var zone = Zone(1, 2, 3, 4, 5, 6, 7, 8, 9);
            int[] roster = Ids();
            VersusMatchMath.ReconcileRoster(roster, zone, 8);
            Assert.That(roster, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
            // The first one walks out: the ninth moves up into the freed cell.
            var after = Zone(2, 3, 4, 5, 6, 7, 8, 9);
            VersusMatchMath.ReconcileRoster(roster, after, 8);
            Assert.That(roster, Is.EqualTo(new[] { 2, 3, 4, 5, 6, 7, 8, 9 }));
        }

        [Test]
        public void ARecommendedMaxOfFourStopsTheFifthPlayer()
        {
            int cap = VersusMatchMath.CapFor(4);
            Assert.That(cap, Is.EqualTo(4));
            int[] roster = Ids();
            VersusMatchMath.ReconcileRoster(roster, Zone(1, 2, 3, 4, 5), cap);
            Assert.That(VersusMatchMath.IdCount(roster), Is.EqualTo(4));
            Assert.That(VersusMatchMath.Contains(roster, 5), Is.False);
        }

        [Test]
        public void ASmallerMapCutsTheRosterFromTheEnd()
        {
            int[] roster = Ids(1, 2, 3, 4, 5, 6);
            VersusMatchMath.ReconcileRoster(roster, Zone(1, 2, 3, 4, 5, 6), 4);
            Assert.That(roster, Is.EqualTo(new[] { 1, 2, 3, 4, 0, 0, 0, 0 }));
        }

        [TestCase(0, 8)]
        [TestCase(-1, 8)]
        [TestCase(2, 2)]
        [TestCase(4, 4)]
        [TestCase(8, 8)]
        [TestCase(12, 8)]
        public void CapIsTheRecommendedMaxLimitedToEight(int recommended, int cap)
        {
            Assert.That(VersusMatchMath.CapFor(recommended), Is.EqualTo(cap));
        }

        [Test]
        public void PruneDropsAnOpenRosterMemberWhoLeftTheInstance()
        {
            int[] roster = Ids(5, 6, 7);
            bool changed = VersusMatchMath.PruneAbsent(roster, Zone(5, 7), false);
            Assert.That(changed, Is.True);
            Assert.That(roster, Is.EqualTo(new[] { 5, 7, 0, 0, 0, 0, 0, 0 }));
        }

        [Test]
        public void PruneFlagsALockedRosterMemberWhoLeftSoTheCellsStay()
        {
            int[] roster = Ids(5, 6, 7);
            VersusMatchMath.PruneAbsent(roster, Zone(5, 7), true);
            Assert.That(roster, Is.EqualTo(new[] { 5, -6, 7, 0, 0, 0, 0, 0 }));
            Assert.That(VersusMatchMath.PruneAbsent(roster, Zone(5, 7), true), Is.False, "a flagged cell is not flagged twice");
        }

        // ------------------------------------------------------------------ phases

        [Test]
        public void LobbyStartsTheCountdownAtTwoPlayers()
        {
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseLobby, 0, 0, 0, 1, 1, true),
                Is.EqualTo(VersusMatchMath.PhaseLobby));
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseLobby, 0, 0, 0, 2, 2, true),
                Is.EqualTo(VersusMatchMath.PhaseReady));
        }

        [Test]
        public void ALobbyWithAnUnplayableMapNeverStartsACountdown()
        {
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseLobby, 0, 0, 0, 4, 4, false),
                Is.EqualTo(VersusMatchMath.PhaseLobby));
        }

        [Test]
        public void ReadyCancelsBelowTwoAndLocksThreeSecondsBeforeTheEnd()
        {
            double start = 50.0;
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseReady, 52.0, start, 0, 1, 1, true),
                Is.EqualTo(VersusMatchMath.PhaseLobby), "one left before the lock");
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseReady, 54.9, start, 0, 3, 3, true),
                Is.EqualTo(VersusMatchMath.PhaseReady));
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseReady, 55.0, start, 0, 3, 3, true),
                Is.EqualTo(VersusMatchMath.PhasePreparing), "3 s remain of the 8 s");
        }

        [Test]
        public void PreparingIgnoresLeaversUntilFewerThanTwoRemain()
        {
            double start = 50.0;
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhasePreparing, 56.0, start, 0, 4, 3, true),
                Is.EqualTo(VersusMatchMath.PhasePreparing));
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhasePreparing, 56.0, start, 0, 4, 1, true),
                Is.EqualTo(VersusMatchMath.PhaseLobby), "cancelled");
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhasePreparing, 58.0, start, 0, 4, 3, true),
                Is.EqualTo(VersusMatchMath.PhasePlaying));
        }

        [Test]
        public void PlayingEndsOnTheClockOrWhenOnlyOneIsLeft()
        {
            double start = 50.0;
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhasePlaying, 100.0, start, 0, 3, 3, true),
                Is.EqualTo(VersusMatchMath.PhasePlaying));
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhasePlaying, 100.0, start, 0, 3, 1, true),
                Is.EqualTo(VersusMatchMath.PhaseResults));
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhasePlaying, VersusMatchMath.PlayEnd(start), start, 0, 3, 3, true),
                Is.EqualTo(VersusMatchMath.PhaseResults));
        }

        [Test]
        public void ResultsHoldThenReturnToTheLobby()
        {
            double stamp = 238.0;
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseResults, stamp + 3.9, 50.0, stamp, 3, 3, true),
                Is.EqualTo(VersusMatchMath.PhaseResults));
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseResults, stamp + 4.0, 50.0, stamp, 3, 3, true),
                Is.EqualTo(VersusMatchMath.PhaseLobby));
        }

        [Test]
        public void AnUnknownPhaseFallsBackToTheLobby()
        {
            Assert.That(VersusMatchMath.NextPhase(99, 0, 0, 0, 5, 5, true), Is.EqualTo(VersusMatchMath.PhaseLobby));
            Assert.That(VersusMatchMath.IsValidPhase(4), Is.False, "4 is reserved for the settling step");
        }

        // ------------------------------------------------------------------ owner migration

        // The new owner reads (phase, start, roster) and the clock only. Walking it until the phase
        // stops moving must give the same phase an owner that never left would have reached.
        private static int Settle(int phase, double now, double start, double stamp, int[] roster)
        {
            for (int step = 0; step < 8; step++)
            {
                int next = VersusMatchMath.NextPhase(phase, now, start, stamp,
                    VersusMatchMath.IdCount(roster), VersusMatchMath.ActiveCount(roster), true);
                if (next == phase) break;
                // What the owner does on entering the lobby from a locked phase.
                if (next == VersusMatchMath.PhaseLobby && VersusMatchMath.IsLockedPhase(phase)) VersusMatchMath.Clear(roster);
                phase = next;
            }
            return phase;
        }

        [TestCase(51.0, VersusMatchMath.PhaseReady)]
        [TestCase(56.0, VersusMatchMath.PhasePreparing)]
        [TestCase(58.5, VersusMatchMath.PhasePlaying)]
        [TestCase(200.0, VersusMatchMath.PhasePlaying)]
        [TestCase(238.0, VersusMatchMath.PhaseResults)]
        [TestCase(250.0, VersusMatchMath.PhaseLobby)]
        public void ANewOwnerTakingOverReachesThePhaseTheClockCallsFor(double takeoverAt, int expected)
        {
            // The old owner last serialized "Ready since 50 s" with three on the roster and left.
            int[] roster = Ids(3, 5, 8);
            double stamp = takeoverAt >= 238.0 ? 238.0 : 0.0;
            int phase = takeoverAt >= 238.0 ? VersusMatchMath.PhasePlaying : VersusMatchMath.PhaseReady;
            Assert.That(Settle(phase, takeoverAt, 50.0, stamp, roster), Is.EqualTo(expected));
        }

        [Test]
        public void TheOwnerLeavingIsJustAnotherLeaverForTheNewOwner()
        {
            // Four locked, the owner (id 3) leaves: the new owner flags the cell, the round goes on.
            int[] roster = Ids(3, 5, 8, 9);
            VersusMatchMath.PruneAbsent(roster, Zone(5, 8, 9), true);
            Assert.That(roster[0], Is.EqualTo(-3));
            Assert.That(Settle(VersusMatchMath.PhasePlaying, 100.0, 50.0, 0.0, roster),
                Is.EqualTo(VersusMatchMath.PhasePlaying));
            // Two more leave: fewer than two remain, the round ends.
            VersusMatchMath.PruneAbsent(roster, Zone(9), true);
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhasePlaying, 101.0, 50.0, 0.0,
                VersusMatchMath.IdCount(roster), VersusMatchMath.ActiveCount(roster), true),
                Is.EqualTo(VersusMatchMath.PhaseResults));
        }

        // ------------------------------------------------------------------ entering and returning

        [Test]
        public void ARosterMemberEntersFromTheGoTimeUntilTheClockEnd()
        {
            double start = 100.0;
            Assert.That(VersusMatchMath.ShouldBeInRound(VersusMatchMath.PhasePreparing, 107.9, start), Is.False);
            Assert.That(VersusMatchMath.ShouldBeInRound(VersusMatchMath.PhasePreparing, 108.0, start), Is.True,
                "a client that has not yet seen Playing still goes at the go time");
            Assert.That(VersusMatchMath.ShouldBeInRound(VersusMatchMath.PhasePlaying, 200.0, start), Is.True);
            Assert.That(VersusMatchMath.ShouldBeInRound(VersusMatchMath.PhasePlaying, 288.0, start), Is.False);
            Assert.That(VersusMatchMath.ShouldBeInRound(VersusMatchMath.PhaseReady, 120.0, start), Is.False);
            Assert.That(VersusMatchMath.ShouldBeInRound(VersusMatchMath.PhaseLobby, 120.0, start), Is.False);
        }

        [Test]
        public void ARosterMemberReturnsWhenTheRoundIsOverOrGone()
        {
            double start = 100.0;
            Assert.That(VersusMatchMath.ShouldReturn(VersusMatchMath.PhasePlaying, 150.0, start, start), Is.False);
            Assert.That(VersusMatchMath.ShouldReturn(VersusMatchMath.PhasePlaying, 288.0, start, start), Is.True, "clock end");
            Assert.That(VersusMatchMath.ShouldReturn(VersusMatchMath.PhaseResults, 150.0, start, start), Is.True, "ended early");
            Assert.That(VersusMatchMath.ShouldReturn(VersusMatchMath.PhaseLobby, 150.0, start, start), Is.True);
            Assert.That(VersusMatchMath.ShouldReturn(VersusMatchMath.PhaseReady, 150.0, start, 140.0), Is.True, "a new round started");
        }

        // ------------------------------------------------------------------ slots

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(-1, 1)]
        [TestCase(5, 1)]
        [TestCase(-7, 3)]
        [TestCase(int.MinValue, 0)]
        [TestCase(int.MaxValue, 3)]
        public void TheGroupDrawAlwaysLandsOnAGroup(int seed, int group)
        {
            Assert.That(VersusMatchMath.DrawFirstGroup(seed), Is.EqualTo(group));
        }

        [TestCase(2)]
        [TestCase(3)]
        [TestCase(5)]
        [TestCase(8)]
        public void EveryDrawGivesDistinctSlotsAndWholeGroups(int players)
        {
            for (int group = 0; group < VersusSpawnMath.GroupCount; group++)
            {
                var slots = new int[VersusMatchMath.MaxPlayers];
                VersusMatchMath.AssignSlots(slots, players, group);
                var seen = new bool[VersusSpawnMath.SlotCount];
                for (int i = 0; i < players; i++)
                {
                    Assert.That(slots[i], Is.InRange(0, VersusSpawnMath.SlotCount - 1));
                    Assert.That(seen[slots[i]], Is.False, "slot " + slots[i] + " used twice (first group " + group + ")");
                    seen[slots[i]] = true;
                }
                for (int i = players; i < slots.Length; i++) Assert.That(slots[i], Is.EqualTo(-1));
                // Whole groups: the groups used are consecutive from the drawn one and only the last may be half.
                int groupsUsed = VersusSpawnMath.GroupsNeeded(players);
                for (int g = 0; g < groupsUsed; g++)
                {
                    int expected = (group + g) % VersusSpawnMath.GroupCount;
                    Assert.That(VersusSpawnMath.GroupOfSlot(slots[g * 2]), Is.EqualTo(expected));
                }
            }
        }

        [Test]
        public void TwoPlayersShareOneGroupAndFaceEachOther()
        {
            var slots = new int[VersusMatchMath.MaxPlayers];
            VersusMatchMath.AssignSlots(slots, 2, 2);
            Assert.That(slots[0], Is.EqualTo(4));
            Assert.That(slots[1], Is.EqualTo(5));
            Assert.That(VersusSpawnMath.PartnerSlot(slots[0]), Is.EqualTo(slots[1]));
        }

        [Test]
        public void EightPlayersTakeEverySlot()
        {
            var slots = new int[VersusMatchMath.MaxPlayers];
            VersusMatchMath.AssignSlots(slots, 8, 3);
            var seen = new bool[8];
            for (int i = 0; i < 8; i++) seen[slots[i]] = true;
            Assert.That(seen, Is.All.True);
        }

        // ------------------------------------------------------------------ zone box

        [Test]
        public void TheZoneBoxIncludesItsEdgesAndExcludesOutside()
        {
            // Zone centred (1, 1.15, 2), 3.2 m square, 2.5 m high.
            Assert.That(VersusMatchMath.IsInsideBox(1f, 0.1f, 2f, 1f, 1.15f, 2f, 1.6f, 1.25f, 1.6f), Is.True);
            Assert.That(VersusMatchMath.IsInsideBox(2.6f, 0.1f, 2f, 1f, 1.15f, 2f, 1.6f, 1.25f, 1.6f), Is.True, "on the edge");
            Assert.That(VersusMatchMath.IsInsideBox(2.61f, 0.1f, 2f, 1f, 1.15f, 2f, 1.6f, 1.25f, 1.6f), Is.False);
            Assert.That(VersusMatchMath.IsInsideBox(1f, 3.7f, 2f, 1f, 1.15f, 2f, 1.6f, 1.25f, 1.6f), Is.False, "above the box");
        }
    }
}
