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

        private static byte[] Votes(params byte[] values)
        {
            var votes = new byte[VersusMatchMath.MaxPlayers];
            for (int i = 0; i < values.Length; i++) votes[i] = values[i];
            return votes;
        }

        private static readonly int[] Rec2 = { 8, 4 };
        private static readonly bool[] Both = { true, true };
        private static readonly bool[] OnlyFirst = { true, false };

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

        // ------------------------------------------------------------------ roster

        [Test]
        public void JoinAppendsInOrderAndRefusesDuplicatesAndAFullList()
        {
            int[] ids = Ids();
            byte[] votes = Votes();
            Assert.That(VersusMatchMath.TryJoin(ids, votes, 7, 3), Is.True);
            Assert.That(VersusMatchMath.TryJoin(ids, votes, 4, 3), Is.True);
            Assert.That(VersusMatchMath.TryJoin(ids, votes, 7, 3), Is.False, "already listed");
            Assert.That(VersusMatchMath.TryJoin(ids, votes, 9, 3), Is.True);
            Assert.That(VersusMatchMath.TryJoin(ids, votes, 12, 3), Is.False, "cap 3 reached");
            Assert.That(ids, Is.EqualTo(new[] { 7, 4, 9, 0, 0, 0, 0, 0 }));
        }

        [Test]
        public void TheNinthPlayerCannotJoinAnEightPlayerRoster()
        {
            int[] ids = Ids();
            byte[] votes = Votes();
            for (int id = 1; id <= 8; id++) Assert.That(VersusMatchMath.TryJoin(ids, votes, id, 8), Is.True);
            Assert.That(VersusMatchMath.TryJoin(ids, votes, 9, VersusMatchMath.MaxPlayers), Is.False);
            Assert.That(VersusMatchMath.IdCount(ids), Is.EqualTo(8));
        }

        [TestCase(0)]
        [TestCase(-3)]
        public void NonPositiveIdsNeverJoin(int id)
        {
            Assert.That(VersusMatchMath.TryJoin(Ids(), Votes(), id, 8), Is.False);
        }

        [Test]
        public void ANewMemberStartsWithoutAVoteEvenInACellAVoteLeftBehind()
        {
            int[] ids = Ids(1, 2);
            byte[] votes = Votes(2, 1);
            VersusMatchMath.RemoveCompact(ids, votes, 2);
            VersusMatchMath.TryJoin(ids, votes, 5, 8);
            Assert.That(votes, Is.EqualTo(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0 }));
        }

        [Test]
        public void LeavingClosesTheGapAndTakesTheVoteAlong()
        {
            int[] ids = Ids(5, 6, 7, 8);
            byte[] votes = Votes(1, 2, 2, 1);
            Assert.That(VersusMatchMath.RemoveCompact(ids, votes, 6), Is.True);
            Assert.That(ids, Is.EqualTo(new[] { 5, 7, 8, 0, 0, 0, 0, 0 }));
            Assert.That(votes, Is.EqualTo(new byte[] { 1, 2, 1, 0, 0, 0, 0, 0 }));
            Assert.That(VersusMatchMath.RemoveCompact(ids, votes, 6), Is.False);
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

        [Test]
        public void PruneClosesAnOpenRosterOverALeaverAndFlagsALockedOne()
        {
            int[] open = Ids(5, 6, 7);
            byte[] openVotes = Votes(1, 2, 1);
            Assert.That(VersusMatchMath.PruneAbsent(open, openVotes, new[] { 5, 7 }, false), Is.True);
            Assert.That(open, Is.EqualTo(new[] { 5, 7, 0, 0, 0, 0, 0, 0 }));
            Assert.That(openVotes, Is.EqualTo(new byte[] { 1, 1, 0, 0, 0, 0, 0, 0 }));

            int[] locked = Ids(5, 6, 7);
            byte[] lockedVotes = Votes(1, 2, 1);
            VersusMatchMath.PruneAbsent(locked, lockedVotes, new[] { 5, 7 }, true);
            Assert.That(locked, Is.EqualTo(new[] { 5, -6, 7, 0, 0, 0, 0, 0 }));
            Assert.That(VersusMatchMath.PruneAbsent(locked, lockedVotes, new[] { 5, 7 }, true), Is.False,
                "a flagged cell is not flagged twice");
        }

        // ------------------------------------------------------------------ persistent roster

        [Test]
        public void AFinishedRoundKeepsTheRosterClosesOverLeaversAndClearsTheVotes()
        {
            int[] ids = Ids(3, -5, 8, 9);
            byte[] votes = Votes(1, 2, 2, 1);
            VersusMatchMath.ResetForNextRound(ids, votes);
            Assert.That(ids, Is.EqualTo(new[] { 3, 8, 9, 0, 0, 0, 0, 0 }));
            Assert.That(votes, Is.EqualTo(new byte[8]));
        }

        [Test]
        public void ARosterWithNoLeaversIsUntouchedByTheResetExceptTheVotes()
        {
            int[] ids = Ids(3, 8);
            byte[] votes = Votes(2, 2);
            VersusMatchMath.ResetForNextRound(ids, votes);
            Assert.That(ids, Is.EqualTo(new[] { 3, 8, 0, 0, 0, 0, 0, 0 }));
            Assert.That(votes, Is.EqualTo(new byte[8]));
        }

        [Test]
        public void TwoSurvivorsOfARoundWaitInTheLobbyUntilSomebodyStarts()
        {
            // Results -> Lobby (roster kept); the lobby does not start a countdown by itself.
            int[] ids = Ids(3, 8);
            double stamp = 238.0;
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseResults, stamp + VersusMatchMath.ResultsSeconds,
                50.0, stamp, 2, 2, true), Is.EqualTo(VersusMatchMath.PhaseLobby));
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseLobby, stamp + 500.0, 50.0, stamp,
                VersusMatchMath.IdCount(ids), VersusMatchMath.ActiveCount(ids), true),
                Is.EqualTo(VersusMatchMath.PhaseLobby));
            Assert.That(VersusMatchMath.CanStartRound(VersusMatchMath.PhaseLobby, ids, 3, true), Is.True);
        }

        // ------------------------------------------------------------------ requests

        [Test]
        public void AJoinRequestIsIdempotent()
        {
            int[] ids = Ids();
            byte[] votes = Votes();
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhaseLobby, ids, votes, 4,
                VersusMatchMath.RequestJoin, 0, 8, Rec2, Both, true), Is.True);
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhaseLobby, ids, votes, 4,
                VersusMatchMath.RequestJoin, 0, 8, Rec2, Both, true), Is.False, "already on the roster");
            Assert.That(VersusMatchMath.IdCount(ids), Is.EqualTo(1));
        }

        [Test]
        public void ALeaveRequestIsIdempotent()
        {
            int[] ids = Ids(4, 6);
            byte[] votes = Votes(1, 1);
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhaseReady, ids, votes, 4,
                VersusMatchMath.RequestLeave, 0, 8, Rec2, Both, true), Is.True);
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhaseReady, ids, votes, 4,
                VersusMatchMath.RequestLeave, 0, 8, Rec2, Both, true), Is.False, "not on the roster any more");
            Assert.That(ids, Is.EqualTo(new[] { 6, 0, 0, 0, 0, 0, 0, 0 }));
        }

        [TestCase(VersusMatchMath.PhasePreparing)]
        [TestCase(VersusMatchMath.PhasePlaying)]
        [TestCase(VersusMatchMath.PhaseResults)]
        public void NobodyVotesAfterTheLockAndNobodyJoinsTheRoundThatIsRunning(int phase)
        {
            int[] ids = Ids(4, 6);
            byte[] votes = Votes();
            Assert.That(VersusMatchMath.ApplyRequest(phase, ids, votes, 4, VersusMatchMath.RequestVote, 1, 8, Rec2, Both, true), Is.False);
            if (phase != VersusMatchMath.PhaseResults)
            {
                Assert.That(VersusMatchMath.ApplyRequest(phase, ids, votes, 9, VersusMatchMath.RequestJoin, 0, 8, Rec2, Both, true), Is.False);
                Assert.That(ids, Is.EqualTo(new[] { 4, 6, 0, 0, 0, 0, 0, 0 }));
            }
        }

        [Test]
        public void DuringTheResultsAJoinIsAcceptedAndTakesAFreeCellForTheNextRound()
        {
            // 4 and 8 played; 6 gave up (flagged cell). Joiner 9 takes the free cell, not 6's.
            int[] ids = Ids(4, -6, 8);
            byte[] votes = Votes();
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhaseResults, ids, votes, 9,
                VersusMatchMath.RequestJoin, 0, 8, Rec2, Both, true), Is.True);
            Assert.That(ids, Is.EqualTo(new[] { 4, -6, 8, 9, 0, 0, 0, 0 }));
            // And the lobby that follows keeps 9 and closes over the flagged cell.
            VersusMatchMath.ResetForNextRound(ids, votes);
            Assert.That(ids, Is.EqualTo(new[] { 4, 8, 9, 0, 0, 0, 0, 0 }));
        }

        [Test]
        public void AResultsJoinIsRefusedWhenEveryCellIsStillTaken()
        {
            // Eight cells, two of them flagged leavers: a joiner has no cell until the lobby closes them up.
            int[] ids = Ids(1, 2, 3, 4, 5, 6, -7, -8);
            Assert.That(VersusMatchMath.CanJoinNow(VersusMatchMath.PhaseResults, ids, 9, 8), Is.False);
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhaseResults, ids, Votes(), 9,
                VersusMatchMath.RequestJoin, 0, 8, Rec2, Both, true), Is.False);
        }

        [Test]
        public void JoinIsOpenInTheLobbyTheCountdownAndTheResultsOnly()
        {
            int[] ids = Ids(1);
            Assert.That(VersusMatchMath.CanJoinNow(VersusMatchMath.PhaseLobby, ids, 9, 8), Is.True);
            Assert.That(VersusMatchMath.CanJoinNow(VersusMatchMath.PhaseReady, ids, 9, 8), Is.True);
            Assert.That(VersusMatchMath.CanJoinNow(VersusMatchMath.PhaseResults, ids, 9, 8), Is.True);
            Assert.That(VersusMatchMath.CanJoinNow(VersusMatchMath.PhasePreparing, ids, 9, 8), Is.False);
            Assert.That(VersusMatchMath.CanJoinNow(VersusMatchMath.PhasePlaying, ids, 9, 8), Is.False);
            Assert.That(VersusMatchMath.CanJoinNow(VersusMatchMath.PhaseLobby, ids, 1, 8), Is.False, "already on the roster");
        }

        [Test]
        public void AJoinThatOutgrowsAMapVoidsTheVotesForIt()
        {
            // Map 1 takes 4. Four are on the roster and two voted for it; the fifth joins: those votes are void.
            int[] ids = Ids(1, 2, 3, 4);
            byte[] votes = Votes(2, 2, 1, 0);
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhaseLobby, ids, votes, 5,
                VersusMatchMath.RequestJoin, 0, 8, Rec2, Both, true), Is.True);
            Assert.That(votes, Is.EqualTo(new byte[] { 0, 0, 1, 0, 0, 0, 0, 0 }));
            Assert.That(VersusMatchMath.VoteOf(ids, votes, 1), Is.EqualTo(-1), "may vote again");
            Assert.That(VersusMatchMath.VotesFor(ids, votes, 1), Is.EqualTo(0));
        }

        [Test]
        public void AVoteForAMapTheRosterOutgrewIsRefusedAndAnEligibleOneStillCounts()
        {
            int[] ids = Ids(1, 2, 3, 4, 5);
            byte[] votes = Votes();
            Assert.That(VersusMatchMath.TrySetVote(ids, votes, 1, 1, Rec2, Both), Is.False, "map 1 takes 4, five are here");
            Assert.That(VersusMatchMath.TrySetVote(ids, votes, 1, 0, Rec2, Both), Is.True);
            Assert.That(VersusMatchMath.VoidIneligibleVotes(ids, votes, Rec2, Both), Is.False, "nothing to void");
        }

        [Test]
        public void GivingUpAfterTheLockFlagsTheCellInsteadOfClosingIt()
        {
            int[] ids = Ids(4, 6, 8);
            byte[] votes = Votes();
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhasePlaying, ids, votes, 6,
                VersusMatchMath.RequestLeave, 0, 8, Rec2, Both, true), Is.True);
            Assert.That(ids, Is.EqualTo(new[] { 4, -6, 8, 0, 0, 0, 0, 0 }));
        }

        [Test]
        public void ARequestFromSomeoneWhoIsNotInTheInstanceIsIgnored()
        {
            int[] ids = Ids();
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhaseLobby, ids, Votes(), 4,
                VersusMatchMath.RequestJoin, 0, 8, Rec2, Both, false), Is.False);
            Assert.That(VersusMatchMath.IdCount(ids), Is.EqualTo(0));
        }

        [Test]
        public void AnUnknownRequestKindChangesNothing()
        {
            Assert.That(VersusMatchMath.ApplyRequest(VersusMatchMath.PhaseLobby, Ids(4), Votes(), 4, 9, 0, 8, Rec2, Both, true), Is.False);
        }

        // ------------------------------------------------------------------ voting

        [Test]
        public void AVoteCanBeChangedBeforeTheLockAndOnlyByAMember()
        {
            int[] ids = Ids(4, 6);
            byte[] votes = Votes();
            Assert.That(VersusMatchMath.TrySetVote(ids, votes, 4, 0, Rec2, Both), Is.True);
            Assert.That(VersusMatchMath.TrySetVote(ids, votes, 4, 0, Rec2, Both), Is.False, "same vote again");
            Assert.That(VersusMatchMath.TrySetVote(ids, votes, 4, 1, Rec2, Both), Is.True, "changed");
            Assert.That(VersusMatchMath.VoteOf(ids, votes, 4), Is.EqualTo(1));
            Assert.That(VersusMatchMath.TrySetVote(ids, votes, 99, 0, Rec2, Both), Is.False, "not on the roster");
            Assert.That(VersusMatchMath.VoteOf(ids, votes, 6), Is.EqualTo(-1));
        }

        [TestCase(-1)]
        [TestCase(2)]
        [TestCase(300)]
        public void AVoteForAMapThatDoesNotExistIsRefused(int map)
        {
            Assert.That(VersusMatchMath.TrySetVote(Ids(4), Votes(), 4, map, Rec2, Both), Is.False);
        }

        [Test]
        public void AVoteForAMapThatCannotBePlayedIsRefused()
        {
            Assert.That(VersusMatchMath.TrySetVote(Ids(4), Votes(), 4, 1, Rec2, OnlyFirst), Is.False);
        }

        [Test]
        public void VotesAreCountedPerMapFromPlayersStillThere()
        {
            int[] ids = Ids(4, -6, 8, 9);
            byte[] votes = Votes(1, 1, 2, 1);
            Assert.That(VersusMatchMath.VotesFor(ids, votes, 0), Is.EqualTo(2), "the flagged cell does not count");
            Assert.That(VersusMatchMath.VotesFor(ids, votes, 1), Is.EqualTo(1));
            Assert.That(VersusMatchMath.VotesFor(ids, votes, 5), Is.EqualTo(0));
        }

        [Test]
        public void TheMapWithTheMostVotesWins()
        {
            int[] ids = Ids(1, 2, 3);
            byte[] votes = Votes(2, 2, 1);
            Assert.That(VersusMatchMath.ChooseMap(ids, votes, new[] { 8, 8 }, Both, 0, 12345), Is.EqualTo(1));
        }

        [Test]
        public void ATieIsDrawnWithTheSeedAndBothMapsCanWin()
        {
            int[] ids = Ids(1, 2);
            byte[] votes = Votes(1, 2);
            var winners = new bool[2];
            for (int seed = 0; seed < 8; seed++)
            {
                int winner = VersusMatchMath.ChooseMap(ids, votes, new[] { 8, 8 }, Both, 0, seed);
                Assert.That(winner, Is.InRange(0, 1));
                winners[winner] = true;
            }
            Assert.That(winners, Is.All.True, "an even seed and an odd seed pick different maps");
        }

        [Test]
        public void ATieDrawNeverPicksAMapOutsideTheTie()
        {
            int[] ids = Ids(1, 2, 3, 4);
            byte[] votes = Votes(1, 1, 3, 3);
            var rec = new[] { 8, 8, 8 };
            var all = new[] { true, true, true };
            for (int seed = -5; seed < 6; seed++)
            {
                Assert.That(VersusMatchMath.ChooseMap(ids, votes, rec, all, 1, seed), Is.EqualTo(0).Or.EqualTo(2));
            }
        }

        [Test]
        public void WithoutVotesTheLastMapStaysWhenItCanHoldTheRoster()
        {
            Assert.That(VersusMatchMath.ChooseMap(Ids(1, 2), Votes(), Rec2, Both, 1, 77), Is.EqualTo(1));
        }

        [Test]
        public void WithoutVotesTheFirstEligibleMapIsTheDefault()
        {
            // The last map (1) takes 4 at most, the roster has 6: it is not eligible, so map 0 is used.
            int[] ids = Ids(1, 2, 3, 4, 5, 6);
            Assert.That(VersusMatchMath.ChooseMap(ids, Votes(), Rec2, Both, 1, 77), Is.EqualTo(0));
            Assert.That(VersusMatchMath.ChooseMap(ids, Votes(), Rec2, Both, -1, 77), Is.EqualTo(0));
        }

        [Test]
        public void AMapThatCannotHoldTheRosterNeverWinsEvenWithAllTheVotes()
        {
            // Everybody voted for map 1 (recommended 4) but six are on the roster: map 0 wins.
            int[] ids = Ids(1, 2, 3, 4, 5, 6);
            byte[] votes = Votes(2, 2, 2, 2, 2, 2);
            Assert.That(VersusMatchMath.ChooseMap(ids, votes, Rec2, Both, 1, 5), Is.EqualTo(0));
        }

        [Test]
        public void ASmallRosterCanPickTheSmallMap()
        {
            int[] ids = Ids(1, 2, 3, 4);
            byte[] votes = Votes(2, 2, 2, 1);
            Assert.That(VersusMatchMath.ChooseMap(ids, votes, Rec2, Both, 0, 5), Is.EqualTo(1));
        }

        private static int Note(int[] ids, byte[] votes, int[] rec, bool[] playable, int last, int seed, out int map)
        {
            int note = -1;
            map = VersusMatchMath.ChooseMapWithNote(ids, votes, rec, playable, last, seed, out note);
            return note;
        }

        [Test]
        public void TheLockNoteSaysHowTheMapCameAbout()
        {
            int map;
            Assert.That(Note(Ids(1, 2, 3), Votes(2, 2, 1), new[] { 8, 8 }, Both, 0, 3, out map), Is.EqualTo(VersusMatchMath.LockNoteVote));
            Assert.That(map, Is.EqualTo(1));
            Assert.That(Note(Ids(1, 2), Votes(1, 2), new[] { 8, 8 }, Both, 0, 3, out map), Is.EqualTo(VersusMatchMath.LockNoteTie));
            Assert.That(Note(Ids(1, 2), Votes(), Rec2, Both, 1, 3, out map), Is.EqualTo(VersusMatchMath.LockNoteNoVoteLast));
            Assert.That(map, Is.EqualTo(1));
            // The last map cannot hold six, nobody voted: the first eligible map.
            Assert.That(Note(Ids(1, 2, 3, 4, 5, 6), Votes(), Rec2, Both, 1, 3, out map), Is.EqualTo(VersusMatchMath.LockNoteNoVoteFirst));
            Assert.That(map, Is.EqualTo(0));
        }

        [Test]
        public void ADrawnTieIsNotNotedWhenOnlyOneMapHasTheMostVotes()
        {
            int map;
            Assert.That(Note(Ids(1, 2, 3, 4), Votes(1, 1, 1, 2), new[] { 8, 8 }, Both, 1, 3, out map), Is.EqualTo(VersusMatchMath.LockNoteVote));
            Assert.That(map, Is.EqualTo(0));
        }

        [Test]
        public void TheCancelledNoteIsADistinctValueAfterTheMapNotes()
        {
            Assert.That(VersusMatchMath.LockNoteCancelled, Is.EqualTo(4));
            Assert.That(new[] { VersusMatchMath.LockNoteVote, VersusMatchMath.LockNoteTie,
                VersusMatchMath.LockNoteNoVoteLast, VersusMatchMath.LockNoteNoVoteFirst }, Has.None.EqualTo(4));
        }

        [Test]
        public void NoEligibleMapGivesMinusOne()
        {
            Assert.That(VersusMatchMath.ChooseMap(Ids(1, 2), Votes(), Rec2, new[] { false, false }, 0, 5), Is.EqualTo(-1));
            Assert.That(VersusMatchMath.ChooseMap(Ids(1, 2), Votes(), Rec2, null, 0, 5), Is.EqualTo(-1));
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
        public void TheJoinCapIsTheLargestCapOfThePlayableMaps()
        {
            Assert.That(VersusMatchMath.JoinCap(Rec2, Both), Is.EqualTo(8));
            Assert.That(VersusMatchMath.JoinCap(Rec2, new[] { false, true }), Is.EqualTo(4), "only the 4-player map is playable");
            Assert.That(VersusMatchMath.JoinCap(Rec2, new[] { false, false }), Is.EqualTo(0));
            Assert.That(VersusMatchMath.JoinCap(Rec2, null), Is.EqualTo(0));
        }

        [Test]
        public void ARecommendedMaxOfFourStopsTheFifthPlayerWhenItIsTheOnlyPlayableMap()
        {
            int cap = VersusMatchMath.JoinCap(Rec2, new[] { false, true });
            int[] ids = Ids();
            byte[] votes = Votes();
            for (int id = 1; id <= 5; id++) VersusMatchMath.TryJoin(ids, votes, id, cap);
            Assert.That(VersusMatchMath.IdCount(ids), Is.EqualTo(4));
            Assert.That(VersusMatchMath.Contains(ids, 5), Is.False);
        }

        [Test]
        public void EligibilityFollowsPlayabilityAndTheRosterSize()
        {
            Assert.That(VersusMatchMath.IsEligible(0, 8, Rec2, Both), Is.True);
            Assert.That(VersusMatchMath.IsEligible(1, 4, Rec2, Both), Is.True);
            Assert.That(VersusMatchMath.IsEligible(1, 5, Rec2, Both), Is.False);
            Assert.That(VersusMatchMath.IsEligible(1, 2, Rec2, OnlyFirst), Is.False);
            Assert.That(VersusMatchMath.IsEligible(-1, 2, Rec2, Both), Is.False);
            Assert.That(VersusMatchMath.IsEligible(2, 2, Rec2, Both), Is.False);
        }

        // ------------------------------------------------------------------ phases

        [Test]
        public void TheLobbyNeverLeavesByItselfHoweverManyAreOnTheRoster()
        {
            foreach (int players in new[] { 0, 1, 2, 5, 8 })
            {
                Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseLobby, 1000.0, 0, 0, players, players, true),
                    Is.EqualTo(VersusMatchMath.PhaseLobby), players + " on the roster");
            }
        }

        [Test]
        public void StartNeedsTheLobbyARosterMemberTwoPlayersAndAMap()
        {
            int[] two = Ids(4, 6);
            Assert.That(VersusMatchMath.CanStartRound(VersusMatchMath.PhaseLobby, two, 4, true), Is.True);
            Assert.That(VersusMatchMath.CanStartRound(VersusMatchMath.PhaseLobby, two, 6, true), Is.True, "anyone on the roster");
            Assert.That(VersusMatchMath.CanStartRound(VersusMatchMath.PhaseLobby, two, 9, true), Is.False, "not on the roster");
            Assert.That(VersusMatchMath.CanStartRound(VersusMatchMath.PhaseLobby, Ids(4), 4, true), Is.False, "one player");
            Assert.That(VersusMatchMath.CanStartRound(VersusMatchMath.PhaseLobby, Ids(4, -6), 4, true), Is.False, "a flagged cell is not a player");
            Assert.That(VersusMatchMath.CanStartRound(VersusMatchMath.PhaseLobby, two, 4, false), Is.False, "no playable map");
        }

        [TestCase(VersusMatchMath.PhaseReady)]
        [TestCase(VersusMatchMath.PhasePreparing)]
        [TestCase(VersusMatchMath.PhasePlaying)]
        [TestCase(VersusMatchMath.PhaseResults)]
        public void AStartRequestIsIdempotentOnceTheRoundIsRunning(int phase)
        {
            Assert.That(VersusMatchMath.CanStartRound(phase, Ids(4, 6), 4, true), Is.False);
        }

        [Test]
        public void ARosterThatFellBelowTwoCancelsTheCountdownAndStaysInTheLobby()
        {
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseReady, 52.0, 50.0, 0, 1, 1, true),
                Is.EqualTo(VersusMatchMath.PhaseLobby));
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseLobby, 53.0, 50.0, 0, 1, 1, true),
                Is.EqualTo(VersusMatchMath.PhaseLobby));
        }

        [Test]
        public void ALockedCountdownThatLostItsPlayersIsCancelledToo()
        {
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhasePreparing, 56.0, 50.0, 0, 3, 1, true),
                Is.EqualTo(VersusMatchMath.PhaseLobby));
        }

        [Test]
        public void AUnplayableMapStopsTheCountdown()
        {
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseReady, 52.0, 50.0, 0, 4, 4, false),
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
        public void TheResultsLastTheEighteenSecondShowThenTheLobby()
        {
            Assert.That(VersusMatchMath.ResultsSeconds, Is.EqualTo(18.0));
            double stamp = 238.0;
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseResults, stamp + 17.9, 50.0, stamp, 3, 3, true),
                Is.EqualTo(VersusMatchMath.PhaseResults));
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseResults, stamp + 18.0, 50.0, stamp, 3, 3, true),
                Is.EqualTo(VersusMatchMath.PhaseLobby));
        }

        [Test]
        public void ThePillarTailIsLocalAndOutsideThePhases()
        {
            // 10 s hold + 1 s sink after the show; the lobby does not wait for them.
            Assert.That(VersusMatchMath.ShowHoldSeconds, Is.EqualTo(10.0));
            Assert.That(VersusMatchMath.ShowSinkSeconds, Is.EqualTo(1.0));
            Assert.That(VersusMatchMath.ShowTotalSeconds, Is.EqualTo(29.0));
            double stamp = 238.0;
            Assert.That(VersusMatchMath.NextPhase(VersusMatchMath.PhaseResults, stamp + VersusMatchMath.ResultsSeconds,
                50.0, stamp, 2, 2, true), Is.EqualTo(VersusMatchMath.PhaseLobby));
            // A start in the lobby while the pillars still stand is accepted.
            Assert.That(VersusMatchMath.CanStartRound(VersusMatchMath.PhaseLobby, new[] { 4, 6, 0, 0, 0, 0, 0, 0 }, 4, true), Is.True);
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
                if (next == VersusMatchMath.PhaseLobby && VersusMatchMath.IsLockedPhase(phase))
                    VersusMatchMath.ResetForNextRound(roster, new byte[VersusMatchMath.MaxPlayers]);
                // What the owner does on entering a countdown: it starts now.
                if (next == VersusMatchMath.PhaseReady) start = now;
                phase = next;
            }
            return phase;
        }

        [TestCase(51.0, VersusMatchMath.PhaseReady)]
        [TestCase(56.0, VersusMatchMath.PhasePreparing)]
        [TestCase(58.5, VersusMatchMath.PhasePlaying)]
        [TestCase(200.0, VersusMatchMath.PhasePlaying)]
        [TestCase(238.0, VersusMatchMath.PhaseResults)]
        [TestCase(250.0, VersusMatchMath.PhaseResults)]   // still inside the 18 s of the show
        [TestCase(270.0, VersusMatchMath.PhaseLobby)]     // the roster stays; nobody has pressed start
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
            VersusMatchMath.PruneAbsent(roster, Votes(), new[] { 5, 8, 9 }, true);
            Assert.That(roster[0], Is.EqualTo(-3));
            Assert.That(Settle(VersusMatchMath.PhasePlaying, 100.0, 50.0, 0.0, roster),
                Is.EqualTo(VersusMatchMath.PhasePlaying));
            // Two more leave: fewer than two remain, the round ends.
            VersusMatchMath.PruneAbsent(roster, Votes(), new[] { 9 }, true);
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
    }
}
