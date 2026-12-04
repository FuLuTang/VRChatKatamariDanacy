using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    /// <summary>The result show's timeline, pillar heights, bubbles and result data (panel-design 1204-5).</summary>
    public class VersusShowMathTests
    {
        private const float Opening = VersusShowMath.DefaultOpeningHeightM;
        private const float Span = VersusShowMath.DefaultFinalSpanM;
        private const float Max = VersusShowMath.DefaultMaxHeightM;
        private const float Bump = VersusShowMath.DefaultWinnerBumpM;

        // ------------------------------------------------------------------ the timeline

        [TestCase(-0.1f, VersusShowMath.BeatNone)]
        [TestCase(0f, VersusShowMath.BeatOpening)]
        [TestCase(1.99f, VersusShowMath.BeatOpening)]
        [TestCase(2f, VersusShowMath.BeatAnnounce)]
        [TestCase(4.59f, VersusShowMath.BeatAnnounce)]
        [TestCase(4.6f, VersusShowMath.BeatReveal)]
        [TestCase(6f, VersusShowMath.BeatAnnounce)]
        [TestCase(8.6f, VersusShowMath.BeatReveal)]
        [TestCase(10f, VersusShowMath.BeatAnnounce)]
        [TestCase(12.6f, VersusShowMath.BeatReveal)]
        [TestCase(13.99f, VersusShowMath.BeatReveal)]
        [TestCase(14f, VersusShowMath.BeatFinal)]
        [TestCase(16.5f, VersusShowMath.BeatFirst)]
        [TestCase(17.99f, VersusShowMath.BeatFirst)]
        [TestCase(18f, VersusShowMath.BeatAfter)]
        [TestCase(28.9f, VersusShowMath.BeatAfter)]
        [TestCase(29f, VersusShowMath.BeatNone)]
        public void TheBeatsFollowTheDesignTable(float t, int beat)
        {
            Assert.That(VersusShowMath.Beat(t), Is.EqualTo(beat));
        }

        [Test]
        public void TheItemTimesAreTwoSixAndTenWithRevealsAtFourSixEightSixAndTwelveSix()
        {
            Assert.That(VersusShowMath.ItemStart(0), Is.EqualTo(2f).Within(1e-5f));
            Assert.That(VersusShowMath.ItemStart(1), Is.EqualTo(6f).Within(1e-5f));
            Assert.That(VersusShowMath.ItemStart(2), Is.EqualTo(10f).Within(1e-5f));
            Assert.That(VersusShowMath.RevealAt(0), Is.EqualTo(4.6f).Within(1e-5f));
            Assert.That(VersusShowMath.RevealAt(1), Is.EqualTo(8.6f).Within(1e-5f));
            Assert.That(VersusShowMath.RevealAt(2), Is.EqualTo(12.6f).Within(1e-5f));
            Assert.That(VersusShowMath.ItemIndex(1.9f), Is.EqualTo(-1));
            Assert.That(VersusShowMath.ItemIndex(5.9f), Is.EqualTo(0));
            Assert.That(VersusShowMath.ItemIndex(13.9f), Is.EqualTo(2));
            Assert.That(VersusShowMath.ItemIndex(14f), Is.EqualTo(-1));
        }

        [Test]
        public void TheShowEndsWithThePhaseAndTheLocalTailLastsElevenSeconds()
        {
            Assert.That(VersusShowMath.ShowEndAt, Is.EqualTo((float)VersusMatchMath.ResultsSeconds));
            Assert.That(VersusShowMath.SinkAt, Is.EqualTo(28f).Within(1e-5f));
            Assert.That(VersusShowMath.DoneAt, Is.EqualTo(29f).Within(1e-5f));
            Assert.That(VersusShowMath.IsOn(-0.4f), Is.True, "a start a little in the future already runs");
            Assert.That(VersusShowMath.IsOn(28.99f), Is.True);
            Assert.That(VersusShowMath.IsOn(29f), Is.False);
            Assert.That(VersusShowMath.IsOn(-3f), Is.False);
            Assert.That(VersusShowMath.IsOnBoard(17.99f), Is.True);
            Assert.That(VersusShowMath.IsOnBoard(18f), Is.False);
        }

        [Test]
        public void BubblesAndBeamsFollowTheReveals()
        {
            Assert.That(VersusShowMath.BubblesShown(1.9f), Is.False);
            Assert.That(VersusShowMath.BubblesShown(2f), Is.True);
            Assert.That(VersusShowMath.BubblesShown(14f), Is.False, "the bubbles go at the final result");
            Assert.That(VersusShowMath.LitTier(4.5f), Is.EqualTo(-1));
            Assert.That(VersusShowMath.LitTier(4.6f), Is.EqualTo(0));
            Assert.That(VersusShowMath.LitTier(6f), Is.EqualTo(-1), "the next item puts the beam out");
            Assert.That(VersusShowMath.LitTier(13f), Is.EqualTo(2));
            Assert.That(VersusShowMath.LitTier(14f), Is.EqualTo(-1));
            Assert.That(VersusShowMath.FirstLit(16.4f), Is.False);
            Assert.That(VersusShowMath.FirstLit(16.5f), Is.True);
            Assert.That(VersusShowMath.FirstLit(18f), Is.False);
            Assert.That(VersusShowMath.ScoresPublic(13.9f), Is.False);
            Assert.That(VersusShowMath.ScoresPublic(14f), Is.True);
        }

        [Test]
        public void AOneOffFiresOnlyInTheFrameThatReachesItsTime()
        {
            Assert.That(VersusShowMath.Crossed(16.4f, 16.6f, VersusShowMath.WinnerAt), Is.True);
            Assert.That(VersusShowMath.Crossed(16.6f, 16.7f, VersusShowMath.WinnerAt), Is.False);
            Assert.That(VersusShowMath.Crossed(16.2f, 16.3f, VersusShowMath.WinnerAt), Is.False);
            // A client that arrives after the beat (its first frame: previous = now) never fires it.
            Assert.That(VersusShowMath.Crossed(17f, 17f, VersusShowMath.WinnerAt), Is.False);
        }

        [TestCase(VersusMatchMath.PhaseLobby, false, true, false)]
        [TestCase(VersusMatchMath.PhaseReady, false, true, false)]
        [TestCase(VersusMatchMath.PhasePreparing, false, true, true)]
        [TestCase(VersusMatchMath.PhasePlaying, false, true, true)]
        [TestCase(VersusMatchMath.PhasePlaying, false, false, false)]
        [TestCase(VersusMatchMath.PhaseLobby, true, false, true)]
        public void TheShowIsPutAwayOnlyForAPlayerOfTheNextRound(int phase, bool inRound, bool onRoster, bool hidden)
        {
            Assert.That(VersusShowMath.HiddenForNewRound(phase, inRound, onRoster), Is.EqualTo(hidden));
        }

        // ------------------------------------------------------------------ bubbles

        [Test]
        public void AllBubblesRollTogetherAndStopAtTheirOwnValues()
        {
            // Item 0: rolling from 2.8 s to 4.6 s; the largest (579) arrives at 4.6 s.
            Assert.That(VersusShowMath.RollValue(2.5f, 0, 0f, 359f, 579f), Is.EqualTo(0f));
            float mid = 2.8f + 0.9f;
            Assert.That(VersusShowMath.RollValue(mid, 0, 0f, 579f, 579f), Is.EqualTo(289.5f).Within(0.01f));
            Assert.That(VersusShowMath.RollValue(mid, 0, 0f, 200f, 579f), Is.EqualTo(200f), "a small value has stopped");
            Assert.That(VersusShowMath.RollValue(mid, 0, 0f, 400f, 579f), Is.EqualTo(289.5f).Within(0.01f),
                "a larger value is still on the common count");
            Assert.That(VersusShowMath.RollValue(4.6f, 0, 0f, 579f, 579f), Is.EqualTo(579f).Within(0.01f));
        }

        [Test]
        public void TheDiameterRollsFromTheMapsStartingDiameter()
        {
            // Item 1 (6 s): start 1500 mm, best 2580 mm.
            Assert.That(VersusShowMath.RollValue(6.5f, 1, 1500f, 2410f, 2580f), Is.EqualTo(1500f));
            Assert.That(VersusShowMath.RollValue(8.6f, 1, 1500f, 2580f, 2580f), Is.EqualTo(2580f).Within(0.5f));
            Assert.That(VersusShowMath.RollValue(8.6f, 1, 1500f, 2410f, 2580f), Is.EqualTo(2410f));
            // A value below the start (a player with no ledger reading) is shown as it is.
            Assert.That(VersusShowMath.RollValue(7f, 1, 1500f, 0f, 2580f), Is.EqualTo(0f));
        }

        [Test]
        public void AllZeroValuesStayAtZero()
        {
            Assert.That(VersusShowMath.RollValue(4f, 0, 0f, 0f, 0f), Is.EqualTo(0f));
        }

        // ------------------------------------------------------------------ pillars

        [TestCase(2, 0.9f)]
        [TestCase(4, 0.9f)]
        [TestCase(5, 0.5f)]
        [TestCase(8, 0.5f)]
        public void ThePitchIsWideForFourOrFewerAndNarrowAbove(int count, float pitch)
        {
            Assert.That(VersusShowMath.Pitch(count, VersusShowMath.DefaultPitchManyM, VersusShowMath.DefaultPitchFewM,
                VersusShowMath.DefaultFewMax), Is.EqualTo(pitch));
        }

        [Test]
        public void ThePillarsAreCentredOnTheRow()
        {
            Assert.That(VersusShowMath.PillarOffset(0, 8, 0.5f), Is.EqualTo(-1.75f).Within(1e-5f));
            Assert.That(VersusShowMath.PillarOffset(7, 8, 0.5f), Is.EqualTo(1.75f).Within(1e-5f));
            Assert.That(VersusShowMath.PillarOffset(0, 2, 0.9f), Is.EqualTo(-0.45f).Within(1e-5f));
            Assert.That(VersusShowMath.PillarOffset(1, 2, 0.9f), Is.EqualTo(0.45f).Within(1e-5f));
        }

        [Test]
        public void TheFinalHeightIsProportionalToTheBestTotalAndCapped()
        {
            Assert.That(VersusShowMath.FinalHeight(390, 390, Opening, Span, Max), Is.EqualTo(Opening + Span).Within(1e-5f));
            Assert.That(VersusShowMath.FinalHeight(195, 390, Opening, Span, Max), Is.EqualTo(Opening + Span * 0.5f).Within(1e-5f));
            Assert.That(VersusShowMath.FinalHeight(0, 390, Opening, Span, Max), Is.EqualTo(Opening));
            Assert.That(VersusShowMath.FinalHeight(0, 0, Opening, Span, Max), Is.EqualTo(Opening), "nobody scored");
            Assert.That(VersusShowMath.FinalHeight(500, 390, Opening, Span, Max), Is.EqualTo(Max));
        }

        [Test]
        public void ThePillarsRiseStaggeredToTheOpeningHeightAndHoldIt()
        {
            Assert.That(VersusShowMath.PillarHeight(-0.1f, 0, 0, Opening, 1.3f, 0f, false), Is.EqualTo(0f));
            Assert.That(VersusShowMath.PillarHeight(0.1f, 1, 0, Opening, 1.3f, 0f, false), Is.EqualTo(0f),
                "the second pillar starts 0.15 s later");
            Assert.That(VersusShowMath.PillarHeight(0.3f, 0, 0, Opening, 1.3f, 0f, false), Is.GreaterThan(0f).And.LessThan(Opening));
            Assert.That(VersusShowMath.PillarHeight(2f, 7, 0, Opening, 1.3f, 0f, false), Is.EqualTo(Opening).Within(1e-5f),
                "all eight are up before the first item");
            Assert.That(VersusShowMath.PillarHeight(13.9f, 3, 2, Opening, 1.3f, 0f, false), Is.EqualTo(Opening).Within(1e-5f));
        }

        [Test]
        public void TheFinalRiseGoesFromTheLowestToTheHighestTotal()
        {
            // rank 0 (lowest) starts at 14.0 s, rank 4 at 15.0 s; each takes 1.2 s.
            Assert.That(VersusShowMath.PillarHeight(14.6f, 0, 0, Opening, 0.6f, 0f, false), Is.GreaterThan(Opening));
            Assert.That(VersusShowMath.PillarHeight(14.6f, 4, 4, Opening, 1.3f, Bump, false), Is.EqualTo(Opening).Within(1e-5f));
            Assert.That(VersusShowMath.PillarHeight(16.2f, 4, 4, Opening, 1.3f, Bump, false), Is.EqualTo(1.3f).Within(1e-5f));
            Assert.That(VersusShowMath.PillarHeight(15.2f, 0, 0, Opening, 0.6f, 0f, false), Is.EqualTo(0.6f).Within(1e-5f));
        }

        [Test]
        public void TheFirstPlaceBumpsAtSixteenAndAHalfAndHoldsUntilTheSink()
        {
            Assert.That(VersusShowMath.PillarHeight(16.5f, 4, 4, Opening, 1.3f, Bump, false), Is.EqualTo(1.3f).Within(1e-5f));
            Assert.That(VersusShowMath.PillarHeight(17f, 4, 4, Opening, 1.3f, Bump, false), Is.EqualTo(1.45f).Within(1e-5f));
            Assert.That(VersusShowMath.PillarHeight(27.9f, 4, 4, Opening, 1.3f, Bump, false), Is.EqualTo(1.45f).Within(1e-5f));
            Assert.That(VersusShowMath.PillarHeight(28.5f, 4, 4, Opening, 1.3f, Bump, false), Is.EqualTo(0.725f).Within(1e-4f),
                "half sunk half-way through the last second");
            Assert.That(VersusShowMath.PillarHeight(29f, 4, 4, Opening, 1.3f, Bump, false), Is.EqualTo(0f));
        }

        [Test]
        public void WithLowEffectsEveryMoveIsAJumpAndTheFirstPlaceDoesNotBump()
        {
            Assert.That(VersusShowMath.PillarHeight(0.14f, 1, 0, Opening, 1.3f, Bump, true), Is.EqualTo(0f));
            Assert.That(VersusShowMath.PillarHeight(0.15f, 1, 0, Opening, 1.3f, Bump, true), Is.EqualTo(Opening));
            Assert.That(VersusShowMath.PillarHeight(14.74f, 0, 3, Opening, 1.3f, Bump, true), Is.EqualTo(Opening));
            Assert.That(VersusShowMath.PillarHeight(14.75f, 0, 3, Opening, 1.3f, Bump, true), Is.EqualTo(1.3f));
            Assert.That(VersusShowMath.PillarHeight(17.5f, 0, 3, Opening, 1.3f, Bump, true), Is.EqualTo(1.3f));
        }

        [Test]
        public void APlayerWhoLeftKeepsTheOpeningHeight()
        {
            Assert.That(VersusShowMath.PillarHeight(17f, 2, -1, Opening, Opening, 0f, false), Is.EqualTo(Opening).Within(1e-5f));
        }

        // ------------------------------------------------------------------ the result data

        // Five players; cell 3 left. Tier 0: cell 0 wins alone; tier 1: cells 1 and 2 tie; tier 2: all zero.
        private static readonly int[] Ids = { 11, 12, 13, -14, 15, 0, 0, 0 };

        private static float[] Values()
        {
            var v = new float[24];
            float[] t0 = { 579, 479, 577, 900, 402 };
            float[] t1 = { 2410, 2580, 2580, 3000, 2100 };
            for (int i = 0; i < 5; i++)
            {
                v[i] = t0[i];
                v[8 + i] = t1[i];
            }
            return v;
        }

        [Test]
        public void TheWinnersAreJudgedLikeTheOwnerDidWithTiesAndNobodyOnAllZero()
        {
            var winners = new bool[24];
            var counts = new int[3];
            VersusShowMath.TierWinners(Ids, Values(), winners, counts);
            Assert.That(counts, Is.EqualTo(new[] { 1, 2, 0 }));
            Assert.That(VersusShowMath.IsTierWinner(winners, 0, 0), Is.True);
            Assert.That(VersusShowMath.IsTierWinner(winners, 0, 3), Is.False, "a player who left is not judged, even with the most");
            Assert.That(VersusShowMath.IsTierWinner(winners, 1, 1), Is.True);
            Assert.That(VersusShowMath.IsTierWinner(winners, 1, 2), Is.True);
            Assert.That(VersusShowMath.IsTierWinner(winners, 2, 0), Is.False);
        }

        [Test]
        public void TheBankedScoreIsTheFinalScoreLessFiftyPerTierWon()
        {
            var winners = new bool[24];
            var counts = new int[3];
            VersusShowMath.TierWinners(Ids, Values(), winners, counts);
            int[] finals = { 390, 400, 410, 120, 150, 0, 0, 0 };
            var banked = new int[8];
            VersusShowMath.BankedScores(finals, winners, banked);
            Assert.That(banked, Is.EqualTo(new[] { 340, 350, 360, 120, 150, 0, 0, 0 }));

            // The own plate rolls the +50 in after the reveal.
            Assert.That(VersusShowMath.ShownScore(4.5f, 340, winners, 0), Is.EqualTo(340f));
            Assert.That(VersusShowMath.ShownScore(4.9f, 340, winners, 0), Is.EqualTo(365f).Within(0.01f));
            Assert.That(VersusShowMath.ShownScore(6f, 340, winners, 0), Is.EqualTo(390f));
            Assert.That(VersusShowMath.ShownScore(13f, 350, winners, 1), Is.EqualTo(400f));
        }

        [Test]
        public void TheFinalRiseOrderAndTheFirstPlaceSkipThePlayerWhoLeft()
        {
            int[] scores = { 390, 350, 390, 999, 150, 0, 0, 0 };
            var rise = new int[8];
            int best = VersusShowMath.RiseOrder(Ids, scores, rise);
            Assert.That(best, Is.EqualTo(390));
            Assert.That(rise[4], Is.EqualTo(0), "the lowest total rises first");
            Assert.That(rise[1], Is.EqualTo(1));
            Assert.That(rise[3], Is.EqualTo(-1), "the leaver does not rise");
            Assert.That(rise[5], Is.EqualTo(-1));
            Assert.That(new[] { rise[0], rise[2] }, Is.EquivalentTo(new[] { 2, 3 }));

            var firsts = new bool[8];
            Assert.That(VersusShowMath.FirstPlaces(Ids, scores, firsts), Is.EqualTo(2), "a tie for first gives two");
            Assert.That(firsts[0] && firsts[2], Is.True);
            Assert.That(firsts[3], Is.False);
        }

        [Test]
        public void ThePlayerCountAndTheSlotIndexComeFromTheLastRoster()
        {
            Assert.That(VersusShowMath.PlayerCount(Ids), Is.EqualTo(5), "a leaver keeps a pillar");
            Assert.That(VersusShowMath.SlotIndex(Ids, 4), Is.EqualTo(4));
            Assert.That(VersusShowMath.SlotIndex(Ids, 5), Is.EqualTo(-1));
            int[] gap = { 0, 7, 0, 9, 0, 0, 0, 0 };
            Assert.That(VersusShowMath.PlayerCount(gap), Is.EqualTo(2));
            Assert.That(VersusShowMath.SlotIndex(gap, 3), Is.EqualTo(1));
        }

        [TestCase(2)]
        [TestCase(3)]
        [TestCase(8)]
        public void EveryRosterSizeFromTwoToEightGetsAHeightForEveryPlayer(int n)
        {
            var ids = new int[8];
            var scores = new int[8];
            for (int i = 0; i < n; i++)
            {
                ids[i] = 100 + i;
                scores[i] = 10 * (i + 1);
            }
            var rise = new int[8];
            int best = VersusShowMath.RiseOrder(ids, scores, rise);
            Assert.That(best, Is.EqualTo(10 * n));
            for (int i = 0; i < n; i++)
            {
                Assert.That(rise[i], Is.EqualTo(i));
                float h = VersusShowMath.PillarHeight(17f, i, rise[i], Opening,
                    VersusShowMath.FinalHeight(scores[i], best, Opening, Span, Max), 0f, false);
                Assert.That(h, Is.GreaterThan(Opening).And.LessThanOrEqualTo(Max + 1e-5f));
            }
        }

        // ---- what stands in front of the blackboard ----

        [Test]
        public void ClearTopFollowsTheSightLineToTheBoard()
        {
            // At the eye's own height the limit is the eye's; a limit above the eye lets the thing stand higher than the
            // eye's line would, a limit below it forces it lower, by distance / (distance + gap) of the difference.
            Assert.That(VersusShowMath.ClearTopM(1.6f, 4f, 1f, 1.6f), Is.EqualTo(1.6f).Within(1e-5f));
            Assert.That(VersusShowMath.ClearTopM(1.6f, 4f, 1f, 2.0f), Is.EqualTo(1.6f + 0.4f * 0.8f).Within(1e-5f));
            Assert.That(VersusShowMath.ClearTopM(1.6f, 4f, 1f, 1.2f), Is.EqualTo(1.6f - 0.4f * 0.8f).Within(1e-5f));
            Assert.That(VersusShowMath.ClearTopM(1.6f, 0f, 1f, 2f), Is.EqualTo(1.6f), "no distance: the eye's height");
        }

        [Test]
        public void TheBoardLinesAreWhereTheDesignPutsThem()
        {
            // 1204-4: the top 1500 mm carry the show's text, the bonus rows of the last-round board end at 1950 mm.
            Assert.That(VersusShowMath.ShowTextLowestM(), Is.EqualTo(1.925f).Within(1e-4f));
            Assert.That(VersusShowMath.AwardRowsLowestM(), Is.EqualTo(1.475f).Within(1e-4f));
        }

        [Test]
        public void TheTightestViewerDecidesTheClearTop()
        {
            float limit = VersusShowMath.AwardRowsLowestM();
            float both = VersusShowMath.ClearTopForViewersM(limit);
            Assert.That(both, Is.LessThanOrEqualTo(VersusShowMath.ClearTopM(VersusShowMath.ViewerEyeM, VersusShowMath.ViewerNearM, VersusShowMath.BoardGapM, limit) + 1e-6f));
            Assert.That(both, Is.LessThanOrEqualTo(VersusShowMath.ClearTopM(VersusShowMath.ViewerEyeM, VersusShowMath.ViewerFarM, VersusShowMath.BoardGapM, limit) + 1e-6f));
            Assert.That(both, Is.EqualTo(1.496f).Within(0.002f), "the figure quoted in the layout notes");
            Assert.That(VersusShowMath.ClearTopForViewersM(VersusShowMath.ShowTextLowestM()), Is.EqualTo(1.857f).Within(0.002f));
        }

        [Test]
        public void TheDefaultPillarsAndTheirBallStayBelowTheBonusRowsAndTheBeamBelowTheText()
        {
            float tallest = VersusShowMath.TallestTopM(VersusShowMath.DefaultMaxHeightM, VersusShowMath.DefaultWinnerBumpM,
                VersusShowMath.DefaultBallDiameterM);
            Assert.That(tallest, Is.LessThanOrEqualTo(VersusShowMath.ClearTopForViewersM(VersusShowMath.AwardRowsLowestM())));
            // The best pillar reaches the cap: nothing rises above it.
            Assert.That(VersusShowMath.FinalHeight(390, 390, VersusShowMath.DefaultOpeningHeightM,
                VersusShowMath.DefaultFinalSpanM, VersusShowMath.DefaultMaxHeightM), Is.EqualTo(VersusShowMath.DefaultMaxHeightM).Within(1e-5f));
            // The old design numbers (1.3 m pillar, 2.4 m beam) did not.
            Assert.That(VersusShowMath.TallestTopM(1.3f, 0.15f, 0.32f), Is.GreaterThan(VersusShowMath.ClearTopForViewersM(VersusShowMath.AwardRowsLowestM())));
        }
    }
}
