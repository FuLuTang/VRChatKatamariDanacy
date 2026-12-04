using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusBoardMathTests
    {
        private const int Lobby = VersusMatchMath.PhaseLobby;
        private const int Ready = VersusMatchMath.PhaseReady;
        private const int Locked = VersusMatchMath.PhasePreparing;
        private const int Playing = VersusMatchMath.PhasePlaying;
        private const int Results = VersusMatchMath.PhaseResults;

        // ------------------------------------------------------------------ map rows

        [Test]
        public void AMapWithoutALevelIsComingSoonWhateverElseIsTrue()
        {
            Assert.That(VersusBoardMath.RowState(Lobby, 2, 1, 0, 1, 8, false), Is.EqualTo(VersusBoardMath.RowSoon));
            Assert.That(VersusBoardMath.RowState(Playing, 2, 1, 1, 1, 8, false), Is.EqualTo(VersusBoardMath.RowSoon));
            Assert.That(VersusBoardMath.RowTag(VersusBoardMath.RowSoon), Is.EqualTo(3));
            Assert.That(VersusBoardMath.RowDimmed(VersusBoardMath.RowSoon), Is.True);
            Assert.That(VersusBoardMath.RowShowsVotes(VersusBoardMath.RowSoon), Is.False);
        }

        [Test]
        public void BeforeTheLockAVotedRowIsMineAndAnotherIsNormal()
        {
            Assert.That(VersusBoardMath.RowState(Ready, 3, 0, 0, 0, 8, true), Is.EqualTo(VersusBoardMath.RowMine));
            Assert.That(VersusBoardMath.RowState(Ready, 3, 1, 0, 0, 8, true), Is.EqualTo(VersusBoardMath.RowNormal));
            Assert.That(VersusBoardMath.RowState(Lobby, 3, 1, 0, -1, 8, true), Is.EqualTo(VersusBoardMath.RowNormal), "no vote");
            Assert.That(VersusBoardMath.RowFramed(VersusBoardMath.RowMine), Is.True);
            Assert.That(VersusBoardMath.RowFramed(VersusBoardMath.RowNormal), Is.False);
            Assert.That(VersusBoardMath.RowTag(VersusBoardMath.RowMine), Is.EqualTo(1));
            Assert.That(VersusBoardMath.RowTag(VersusBoardMath.RowNormal), Is.EqualTo(0));
        }

        [Test]
        public void ARowTheRosterOutgrewIsGreyWithItsVotesVoid()
        {
            // Four recommended, five on the roster: grey even if it is the local player's old vote.
            int state = VersusBoardMath.RowState(Lobby, 5, 2, 0, 2, 4, true);
            Assert.That(state, Is.EqualTo(VersusBoardMath.RowOverCap));
            Assert.That(VersusBoardMath.RowDimmed(state), Is.True);
            Assert.That(VersusBoardMath.RowShowsVotes(state), Is.False);
            Assert.That(VersusBoardMath.RowTag(state), Is.EqualTo(4));
            Assert.That(VersusBoardMath.RowFramed(state), Is.False);
            // At exactly the recommendation it is fine.
            Assert.That(VersusBoardMath.RowState(Lobby, 4, 2, 0, -1, 4, true), Is.EqualTo(VersusBoardMath.RowNormal));
        }

        [TestCase(Locked)]
        [TestCase(Playing)]
        [TestCase(Results)]
        public void AfterTheLockOnlyTheRoundsMapIsDecidedAndTheRestIsGrey(int phase)
        {
            int decided = VersusBoardMath.RowState(phase, 3, 1, 1, 0, 8, true);
            int other = VersusBoardMath.RowState(phase, 3, 0, 1, 0, 8, true);
            Assert.That(decided, Is.EqualTo(VersusBoardMath.RowDecided));
            Assert.That(other, Is.EqualTo(VersusBoardMath.RowLockedOther));
            Assert.That(VersusBoardMath.RowFramed(decided), Is.True);
            Assert.That(VersusBoardMath.RowTag(decided), Is.EqualTo(2));
            Assert.That(VersusBoardMath.RowDimmed(other), Is.True);
            Assert.That(VersusBoardMath.RowShowsVotes(other), Is.True, "the votes of a map that lost stay visible");
            Assert.That(VersusBoardMath.RowTag(other), Is.EqualTo(0));
        }

        [Test]
        public void OnlyAMemberBeforeTheLockCanPressARowThatTakesVotes()
        {
            Assert.That(VersusBoardMath.RowClickable(Lobby, true, VersusBoardMath.RowNormal), Is.True);
            Assert.That(VersusBoardMath.RowClickable(Ready, true, VersusBoardMath.RowMine), Is.True);
            Assert.That(VersusBoardMath.RowClickable(Lobby, false, VersusBoardMath.RowNormal), Is.False, "not on the roster");
            Assert.That(VersusBoardMath.RowClickable(Locked, true, VersusBoardMath.RowNormal), Is.False, "locked");
            Assert.That(VersusBoardMath.RowClickable(Results, true, VersusBoardMath.RowNormal), Is.False);
            Assert.That(VersusBoardMath.RowClickable(Lobby, true, VersusBoardMath.RowOverCap), Is.False);
            Assert.That(VersusBoardMath.RowClickable(Lobby, true, VersusBoardMath.RowSoon), Is.False);
        }

        [TestCase(0, 0, 0)]
        [TestCase(1, 1, 0)]
        [TestCase(5, 5, 0)]
        [TestCase(6, 5, 1)]
        [TestCase(8, 5, 3)]
        [TestCase(-2, 0, 0)]
        public void AtMostFiveChipsAndTheRestAsAPlusCount(int votes, int shown, int extra)
        {
            Assert.That(VersusBoardMath.ChipsShown(votes), Is.EqualTo(shown));
            Assert.That(VersusBoardMath.ChipsExtra(votes), Is.EqualTo(extra));
        }

        // ------------------------------------------------------------------ the nine states of the signup column

        private static void Expect(int phase, bool member, int active, bool full, int main, int second)
        {
            Assert.That(VersusBoardMath.MainSlot(phase, member, active, full), Is.EqualTo(main), "main slot");
            Assert.That(VersusBoardMath.SecondSlot(phase, member, full), Is.EqualTo(second), "second slot");
        }

        [Test]
        public void State1NotJoinedAndNotEnoughPlayersShowsJoin()
        {
            Expect(Lobby, false, 1, false, VersusBoardMath.SlotJoin, VersusBoardMath.SlotNone);
        }

        [Test]
        public void State2JoinedButTooFewShowsAGreyStartAndLeave()
        {
            Expect(Lobby, true, 1, false, VersusBoardMath.SlotStartMissing, VersusBoardMath.SlotLeave);
        }

        [Test]
        public void State3JoinedWithTwoOrMoreShowsStartAndLeave()
        {
            Expect(Lobby, true, 2, false, VersusBoardMath.SlotStart, VersusBoardMath.SlotLeave);
            Expect(Lobby, true, 4, false, VersusBoardMath.SlotStart, VersusBoardMath.SlotLeave);
        }

        [Test]
        public void State4TheCountdownOffersLeaveToMembersAndJoinToOthers()
        {
            Expect(Ready, true, 4, false, VersusBoardMath.SlotNone, VersusBoardMath.SlotLeave);
            Expect(Ready, false, 4, false, VersusBoardMath.SlotNone, VersusBoardMath.SlotJoin);
            Expect(Ready, false, 8, true, VersusBoardMath.SlotNone, VersusBoardMath.SlotFull);
        }

        [Test]
        public void State5TheLockedRosterMakesLeavingAForfeitAndGreysTheJoin()
        {
            Expect(Locked, true, 4, false, VersusBoardMath.SlotNone, VersusBoardMath.SlotLeaveForfeit);
            Expect(Locked, false, 4, false, VersusBoardMath.SlotNone, VersusBoardMath.SlotLockedJoin);
            Assert.That(VersusBoardMath.SlotEnabled(VersusBoardMath.SlotLeaveForfeit), Is.True, "the forfeit stays pressable");
            Assert.That(VersusBoardMath.SlotEnabled(VersusBoardMath.SlotLockedJoin), Is.False);
            Assert.That(VersusBoardMath.SlotStyle(VersusBoardMath.SlotLeaveForfeit), Is.EqualTo(VersusBoardMath.StyleWarn));
        }

        [Test]
        public void State6TheMatchHasNoSignupSlotsAndShowsTheSpectatorRemote()
        {
            Expect(Playing, true, 4, false, VersusBoardMath.SlotNone, VersusBoardMath.SlotNone);
            Expect(Playing, false, 4, false, VersusBoardMath.SlotNone, VersusBoardMath.SlotNone);
            Assert.That(VersusBoardMath.IsSpectateView(Playing), Is.True);
            Assert.That(VersusBoardMath.IsSpectateView(Results), Is.False);
            Assert.That(VersusBoardMath.RightTitle(Playing), Is.EqualTo("观战"));
        }

        [Test]
        public void TheRosterListIsHiddenOnlyWhileTheSpectatorRemoteFillsTheColumn()
        {
            Assert.That(VersusBoardMath.RosterVisible(Playing), Is.False);
            foreach (int phase in new[] { VersusMatchMath.PhaseLobby, VersusMatchMath.PhaseReady, VersusMatchMath.PhasePreparing, Results })
                Assert.That(VersusBoardMath.RosterVisible(phase), Is.True, "phase " + phase);
            // One rule: the list shows exactly when the remote does not.
            foreach (int phase in new[] { VersusMatchMath.PhaseLobby, VersusMatchMath.PhaseReady, VersusMatchMath.PhasePreparing, Playing, Results })
                Assert.That(VersusBoardMath.RosterVisible(phase), Is.EqualTo(!VersusBoardMath.IsSpectateView(phase)));
        }

        [Test]
        public void State7TheResultsLetANonMemberJoinTheNextRound()
        {
            Expect(Results, true, 4, false, VersusBoardMath.SlotNone, VersusBoardMath.SlotLeaveNext);
            Expect(Results, false, 4, false, VersusBoardMath.SlotNone, VersusBoardMath.SlotJoinNext);
            Expect(Results, false, 8, true, VersusBoardMath.SlotNone, VersusBoardMath.SlotFull);
            Assert.That(VersusBoardMath.SlotEnabled(VersusBoardMath.SlotJoinNext), Is.True);
            Assert.That(VersusBoardMath.SlotRequest(VersusBoardMath.SlotJoinNext), Is.EqualTo(VersusMatchMath.RequestJoin));
            Assert.That(VersusBoardMath.SlotRequest(VersusBoardMath.SlotLeaveNext), Is.EqualTo(VersusMatchMath.RequestLeave));
            Assert.That(VersusBoardMath.RightTitle(Results), Is.EqualTo("结算中"));
        }

        [Test]
        public void State8BackInTheLobbyTheStandingRosterStartsWithOneClick()
        {
            Expect(Lobby, true, 4, false, VersusBoardMath.SlotStart, VersusBoardMath.SlotLeave);
        }

        [Test]
        public void State9AFullRosterShowsAGreyFullToAnOutsider()
        {
            Expect(Lobby, false, 8, true, VersusBoardMath.SlotFull, VersusBoardMath.SlotNone);
            Assert.That(VersusBoardMath.SlotEnabled(VersusBoardMath.SlotFull), Is.False);
            Assert.That(VersusBoardMath.SlotStyle(VersusBoardMath.SlotFull), Is.EqualTo(VersusBoardMath.StyleGrey));
            Assert.That(VersusBoardMath.SlotLabel(VersusBoardMath.SlotFull, 0, 8), Is.EqualTo("已满 8 人"));
        }

        [Test]
        public void EverySlotKindHasAnActionLabelAndStyleThatFitTogether()
        {
            for (int kind = VersusBoardMath.SlotNone; kind <= VersusBoardMath.SlotLockedJoin; kind++)
            {
                bool enabled = VersusBoardMath.SlotEnabled(kind);
                int request = VersusBoardMath.SlotRequest(kind);
                int style = VersusBoardMath.SlotStyle(kind);
                if (kind == VersusBoardMath.SlotNone)
                {
                    Assert.That(enabled, Is.False);
                    Assert.That(VersusBoardMath.SlotLabel(kind, 1, 8), Is.EqualTo(""));
                    continue;
                }
                Assert.That(VersusBoardMath.SlotLabel(kind, 1, 8), Is.Not.EqualTo(""), "kind " + kind);
                if (enabled) Assert.That(request, Is.GreaterThanOrEqualTo(0), "an enabled slot sends something (kind " + kind + ")");
                else Assert.That(request, Is.EqualTo(-1), "a disabled slot sends nothing (kind " + kind + ")");
                Assert.That(style == VersusBoardMath.StyleGrey, Is.EqualTo(!enabled), "grey exactly when disabled (kind " + kind + ")");
            }
        }

        [Test]
        public void TheSlotLabelsAreTheDesignedWords()
        {
            Assert.That(VersusBoardMath.SlotLabel(VersusBoardMath.SlotJoin, 0, 8), Is.EqualTo("加入"));
            Assert.That(VersusBoardMath.SlotLabel(VersusBoardMath.SlotStart, 0, 8), Is.EqualTo("开始"));
            Assert.That(VersusBoardMath.SlotLabel(VersusBoardMath.SlotStartMissing, 1, 8), Is.EqualTo("开始（还差 1 人）"));
            Assert.That(VersusBoardMath.SlotLabel(VersusBoardMath.SlotLeave, 0, 8), Is.EqualTo("退出"));
            Assert.That(VersusBoardMath.SlotLabel(VersusBoardMath.SlotLeaveForfeit, 0, 8), Is.EqualTo("退出（弃权）"));
            Assert.That(VersusBoardMath.SlotLabel(VersusBoardMath.SlotJoinNext, 0, 8), Is.EqualTo("加入（下一局）"));
            Assert.That(VersusBoardMath.SlotLabel(VersusBoardMath.SlotLockedJoin, 0, 8), Is.EqualTo("下一局再加入"));
        }

        [Test]
        public void StartMissingCountsTheMissingPlayers()
        {
            Assert.That(VersusBoardMath.Missing(0), Is.EqualTo(2));
            Assert.That(VersusBoardMath.Missing(1), Is.EqualTo(1));
            Assert.That(VersusBoardMath.Missing(2), Is.EqualTo(0));
            Assert.That(VersusBoardMath.Missing(8), Is.EqualTo(0));
        }

        // ------------------------------------------------------------------ the status area

        [Test]
        public void TheLobbyHeadlineAsksForPlayersThenSaysStartIsPossible()
        {
            Assert.That(VersusBoardMath.Headline(Lobby, 1), Is.EqualTo("还差 1 人"));
            Assert.That(VersusBoardMath.Headline(Lobby, 0), Is.EqualTo("还差 2 人"));
            Assert.That(VersusBoardMath.Headline(Lobby, 2), Is.EqualTo("可以开始了"));
            Assert.That(VersusBoardMath.SubLine(Lobby, 1, false), Is.EqualTo("2 人以上就能点「开始」"));
            Assert.That(VersusBoardMath.SubLine(Lobby, 2, false), Is.EqualTo("名单里谁都可以点「开始」"));
        }

        [Test]
        public void ANoteAboveTheHeadlineReplacesTheNeedTwoHint()
        {
            Assert.That(VersusBoardMath.SubLine(Lobby, 1, true), Is.EqualTo(""));
            Assert.That(VersusBoardMath.SubLine(Lobby, 2, true), Is.EqualTo("名单里谁都可以点「开始」"));
        }

        [Test]
        public void TheNoteSaysCancelledOrJustFinishedOnlyInTheLobby()
        {
            Assert.That(VersusBoardMath.Note(Lobby, VersusMatchMath.LockNoteCancelled, 0.0, false), Is.EqualTo("上一局人数不足 2 人，已取消"));
            Assert.That(VersusBoardMath.Note(Lobby, VersusMatchMath.LockNoteVote, 30.0, true), Is.EqualTo("刚结束一局，名单留着"));
            Assert.That(VersusBoardMath.Note(Lobby, VersusMatchMath.LockNoteVote, 600.0, true), Is.EqualTo(""), "long ago");
            Assert.That(VersusBoardMath.Note(Lobby, VersusMatchMath.LockNoteVote, -1.0, false), Is.EqualTo(""), "no round yet");
            foreach (int phase in new[] { Ready, Locked, Playing, Results })
                Assert.That(VersusBoardMath.Note(phase, VersusMatchMath.LockNoteCancelled, 5.0, true), Is.EqualTo(""));
        }

        [Test]
        public void TheCountdownShowsInReadyAndPreparingAndFillsTheBarByTheSecondsLeft()
        {
            Assert.That(VersusBoardMath.ShowsCountdown(Ready), Is.True);
            Assert.That(VersusBoardMath.ShowsCountdown(Locked), Is.True);
            Assert.That(VersusBoardMath.ShowsCountdown(Lobby), Is.False);
            Assert.That(VersusBoardMath.CountdownNumber(5.2f), Is.EqualTo(6));
            Assert.That(VersusBoardMath.CountdownNumber(0f), Is.EqualTo(0));
            Assert.That(VersusBoardMath.CountdownNumber(-1f), Is.EqualTo(0));
            Assert.That(VersusBoardMath.BarFill(8f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(VersusBoardMath.BarFill(4f), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(VersusBoardMath.BarFill(12f), Is.EqualTo(1f), "clamped");
            Assert.That(VersusBoardMath.BarFill(-1f), Is.EqualTo(0f), "clamped");
            Assert.That(VersusBoardMath.BarLockTick(), Is.EqualTo(0.375f).Within(1e-5f), "the last 3 of 8 s");
        }

        [Test]
        public void TheForfeitWarningIsForMembersOfALockedRosterAndTheResultsLinesFollowMembership()
        {
            Assert.That(VersusBoardMath.HintLine(Locked, true), Is.EqualTo("现在退出算弃权，这一局的分不再算"));
            Assert.That(VersusBoardMath.HintLine(Locked, false), Is.EqualTo(""));
            Assert.That(VersusBoardMath.HintLine(Results, true), Is.EqualTo("名单会留着，下一局不用再加入"));
            Assert.That(VersusBoardMath.HintLine(Results, false), Is.EqualTo("现在加入，进的是下一局"));
            Assert.That(VersusBoardMath.HintLine(Lobby, true), Is.EqualTo(""));
            Assert.That(VersusBoardMath.Headline(Results, 3), Is.EqualTo("请看北墙"));
            Assert.That(VersusBoardMath.SubLine(Results, 3, false), Is.EqualTo("18 秒左右后回到准备"));
            Assert.That(VersusBoardMath.Headline(Locked, 3), Is.EqualTo("名单已锁定"));
            Assert.That(VersusBoardMath.SubLine(Locked, 3, false), Is.EqualTo("准备入场"));
            Assert.That(VersusBoardMath.CountdownNote(Ready), Is.EqualTo("剩 3 秒锁名单"));
            Assert.That(VersusBoardMath.CountdownNote(Locked), Is.EqualTo(""));
        }

        // ------------------------------------------------------------------ the roster list

        [Test]
        public void ARosterRowIsEmptyAPlayerOrAPlayerWhoLeft()
        {
            Assert.That(VersusBoardMath.RosterRowKind(0), Is.EqualTo(0));
            Assert.That(VersusBoardMath.RosterRowKind(7), Is.EqualTo(1));
            Assert.That(VersusBoardMath.RosterRowKind(-7), Is.EqualTo(2));
            Assert.That(VersusBoardMath.RosterShown(new[] { 4, -6, 8, 0, 0, 0, 0, 0 }), Is.EqualTo(2), "a leaver is not counted");
        }

        // ------------------------------------------------------------------ the north wall

        [Test]
        public void TheBlackboardShowsTheHintTheLastRoundOrTheRunningMatch()
        {
            Assert.That(VersusBoardMath.NorthMode(Lobby, false, -1.0), Is.EqualTo(VersusBoardMath.NorthIdle));
            Assert.That(VersusBoardMath.NorthMode(Lobby, true, 600.0), Is.EqualTo(VersusBoardMath.NorthLast));
            Assert.That(VersusBoardMath.NorthMode(Ready, true, 600.0), Is.EqualTo(VersusBoardMath.NorthLast));
            Assert.That(VersusBoardMath.NorthMode(Locked, false, -1.0), Is.EqualTo(VersusBoardMath.NorthIdle));
            Assert.That(VersusBoardMath.NorthMode(Playing, false, -1.0), Is.EqualTo(VersusBoardMath.NorthPlay));
            Assert.That(VersusBoardMath.NorthMode(Playing, true, 600.0), Is.EqualTo(VersusBoardMath.NorthPlay));
        }

        [Test]
        public void TheBlackboardPlaysTheShowForEighteenSecondsThenShowsTheLastRound()
        {
            Assert.That(VersusBoardMath.NorthMode(Results, true, 0.0), Is.EqualTo(VersusBoardMath.NorthShow));
            Assert.That(VersusBoardMath.NorthMode(Results, true, 17.9), Is.EqualTo(VersusBoardMath.NorthShow));
            // The lobby a moment early (owner clock) still finishes the show; from 18 s it is the last round.
            Assert.That(VersusBoardMath.NorthMode(Lobby, true, 17.95), Is.EqualTo(VersusBoardMath.NorthShow));
            Assert.That(VersusBoardMath.NorthMode(Lobby, true, 18.0), Is.EqualTo(VersusBoardMath.NorthLast));
            Assert.That(VersusBoardMath.NorthMode(Results, true, 18.2), Is.EqualTo(VersusBoardMath.NorthLast));
            // A clock slightly behind the end stamp keeps the show (its opening), so the new ranking is not given away.
            Assert.That(VersusBoardMath.NorthMode(Results, true, -0.2), Is.EqualTo(VersusBoardMath.NorthShow));
        }

        [TestCase(Playing, 61f, false)]
        [TestCase(Playing, 60f, true)]
        [TestCase(Playing, 59.9f, true)]
        [TestCase(Playing, 0f, true)]
        [TestCase(Lobby, 30f, false)]
        [TestCase(Results, 30f, false)]
        public void ScoresAreHiddenOnlyInTheLastMinuteOfTheMatch(int phase, float secondsLeft, bool hidden)
        {
            Assert.That(VersusBoardMath.ScoresHidden(phase, secondsLeft), Is.EqualTo(hidden));
        }

        [Test]
        public void AHiddenScoreIsFiveQuestionMarks()
        {
            Assert.That(VersusBoardMath.ScoreText(390, true), Is.EqualTo("?????"));
            Assert.That(VersusBoardMath.ScoreText(390, false), Is.EqualTo("390 分"));
            Assert.That(VersusBoardMath.ScoreText(0, true), Is.EqualTo("?????"), "zero is hidden too");
        }

        [Test]
        public void TheRankingOrdersByScoreAndLeavesOutPlayersWhoLeft()
        {
            int[] ids = { 11, 12, -13, 14, 0, 0, 0, 0 };
            int[] scores = { 100, 300, 999, 200, 0, 0, 0, 0 };
            int[] order = new int[8];
            int count = VersusBoardMath.RankOrder(ids, scores, order);
            Assert.That(count, Is.EqualTo(3));
            Assert.That(new[] { order[0], order[1], order[2] }, Is.EqualTo(new[] { 1, 3, 0 }));
        }

        [Test]
        public void EqualScoresKeepTheLowerCellFirstAndShareAPlace()
        {
            int[] ids = { 11, 12, 13, 14, 15, 0, 0, 0 };
            int[] scores = { 50, 90, 90, 90, 10, 0, 0, 0 };
            int[] order = new int[8];
            int count = VersusBoardMath.RankOrder(ids, scores, order);
            Assert.That(count, Is.EqualTo(5));
            Assert.That(new[] { order[0], order[1], order[2], order[3], order[4] }, Is.EqualTo(new[] { 1, 2, 3, 0, 4 }));
            Assert.That(VersusBoardMath.RankOf(scores, order, 0), Is.EqualTo(1));
            Assert.That(VersusBoardMath.RankOf(scores, order, 1), Is.EqualTo(1));
            Assert.That(VersusBoardMath.RankOf(scores, order, 2), Is.EqualTo(1));
            Assert.That(VersusBoardMath.RankOf(scores, order, 3), Is.EqualTo(4), "1, 1, 1, 4");
            Assert.That(VersusBoardMath.RankOf(scores, order, 4), Is.EqualTo(5));
        }

        [Test]
        public void EveryoneAtZeroIsFirstTogether()
        {
            int[] ids = { 1, 2, 3, 0, 0, 0, 0, 0 };
            int[] scores = new int[8];
            int[] order = new int[8];
            Assert.That(VersusBoardMath.RankOrder(ids, scores, order), Is.EqualTo(3));
            for (int p = 0; p < 3; p++) Assert.That(VersusBoardMath.RankOf(scores, order, p), Is.EqualTo(1));
        }

        [Test]
        public void AFullRosterOfEightRanksAllEight()
        {
            int[] ids = { 1, 2, 3, 4, 5, 6, 7, 8 };
            int[] scores = { 10, 80, 30, 70, 20, 60, 40, 50 };
            int[] order = new int[8];
            Assert.That(VersusBoardMath.RankOrder(ids, scores, order), Is.EqualTo(8));
            Assert.That(order, Is.EqualTo(new[] { 1, 3, 5, 7, 6, 2, 4, 0 }));
            Assert.That(VersusBoardMath.RankOf(scores, order, 7), Is.EqualTo(8));
        }

        [Test]
        public void EveryRowGetsItsOwnPlayerWhenAllScoresAreEqual()
        {
            // The playing board with three players and no score yet: rows 1, 2, 3 are cells 0, 1, 2 and
            // the ids 1, 2, 3 (a "P2, P2" board would mean two rows read the same id).
            int[] ids = { 1, 2, 3, 0, 0, 0, 0, 0 };
            int[] scores = new int[8];
            int[] order = new int[8];
            int[] rankedIds = new int[8];
            Assert.That(VersusBoardMath.RankOrder(ids, scores, order), Is.EqualTo(3));
            Assert.That(VersusBoardMath.RankIds(ids, scores, rankedIds), Is.EqualTo(3));
            Assert.That(new[] { order[0], order[1], order[2] }, Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(new[] { rankedIds[0], rankedIds[1], rankedIds[2] }, Is.EqualTo(new[] { 1, 2, 3 }));
        }

        [Test]
        public void ARankedIdIsAlwaysTheIdOfTheCellTheOrderNames()
        {
            int[] ids = { 21, 22, 23, -24, 25, 0, 26, 27 };
            int[] scores = { 5, 90, 30, 999, 30, 0, 70, 70 };
            int[] order = new int[8];
            int[] rankedIds = new int[8];
            int count = VersusBoardMath.RankOrder(ids, scores, order);
            Assert.That(VersusBoardMath.RankIds(ids, scores, rankedIds), Is.EqualTo(count));
            Assert.That(count, Is.EqualTo(6), "the leaver and the empty cell are not ranked");
            var seen = new System.Collections.Generic.HashSet<int>();
            for (int r = 0; r < count; r++)
            {
                Assert.That(rankedIds[r], Is.EqualTo(ids[order[r]]), "row " + r);
                Assert.That(seen.Add(rankedIds[r]), Is.True, "no id appears on two rows (row " + r + ")");
            }
            // 90 (id 22), then the 70s in cell order (26, 27), then the 30s (23, 25), then 5 (21).
            Assert.That(new[] { rankedIds[0], rankedIds[1], rankedIds[2], rankedIds[3], rankedIds[4], rankedIds[5] },
                Is.EqualTo(new[] { 22, 26, 27, 23, 25, 21 }));
        }

        [Test]
        public void TiesStayInRosterOrderWhateverTheArrayHeldBefore()
        {
            // The boards reuse one order array across refreshes: stale entries must not leak into a ranking.
            int[] order = { 7, 7, 7, 7, 7, 7, 7, 7 };
            int[] rankedIds = { 99, 99, 99, 99, 99, 99, 99, 99 };
            int[] ids = { 4, 5, 6, 0, 0, 0, 0, 0 };
            int[] scores = { 10, 10, 10, 0, 0, 0, 0, 0 };
            Assert.That(VersusBoardMath.RankOrder(ids, scores, order), Is.EqualTo(3));
            Assert.That(VersusBoardMath.RankIds(ids, scores, rankedIds), Is.EqualTo(3));
            Assert.That(new[] { order[0], order[1], order[2] }, Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(new[] { rankedIds[0], rankedIds[1], rankedIds[2] }, Is.EqualTo(new[] { 4, 5, 6 }));
            // And a second call gives the same answer.
            Assert.That(VersusBoardMath.RankIds(ids, scores, rankedIds), Is.EqualTo(3));
            Assert.That(new[] { rankedIds[0], rankedIds[1], rankedIds[2] }, Is.EqualTo(new[] { 4, 5, 6 }));
        }

        [Test]
        public void RankedIdsOfMissingArraysAreEmpty()
        {
            Assert.That(VersusBoardMath.RankIds(null, new int[8], new int[8]), Is.EqualTo(0));
            Assert.That(VersusBoardMath.RankIds(new int[8], null, new int[8]), Is.EqualTo(0));
            Assert.That(VersusBoardMath.RankIds(new int[8], new int[8], null), Is.EqualTo(0));
        }

        [Test]
        public void MissingArraysAndShortOrdersRankNothingInsteadOfThrowing()
        {
            Assert.That(VersusBoardMath.RankOrder(null, new int[8], new int[8]), Is.EqualTo(0));
            Assert.That(VersusBoardMath.RankOrder(new int[8], null, new int[8]), Is.EqualTo(0));
            Assert.That(VersusBoardMath.RankOrder(new[] { 1, 2, 3 }, new[] { 5, 6, 7 }, new int[2]), Is.EqualTo(2), "capped by the order array");
            Assert.That(VersusBoardMath.RankOf(new int[8], new int[8], -1), Is.EqualTo(0));
            Assert.That(VersusBoardMath.RankOf(new int[8], new int[8], 8), Is.EqualTo(0));
        }

        [Test]
        public void ARankingMatchesTheAwardWinnersTheBlackboardListsBesideIt()
        {
            // The leavers are outside both: the ranking skips negative ids, the bonuses judge only positive ones.
            int[] ids = { 11, -12, 13, 0, 0, 0, 0, 0 };
            var eligible = new bool[8];
            for (int i = 0; i < 8; i++) eligible[i] = ids[i] > 0;
            var winners = new bool[8];
            Assert.That(VersusAwardMath.Winners(new float[] { 3f, 9f, 3f, 0f, 0f, 0f, 0f, 0f }, eligible, 8, winners), Is.EqualTo(2));
            Assert.That(winners[0] && winners[2] && !winners[1], Is.True);
        }
    }
}
