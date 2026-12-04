using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusSpectateMathTests
    {
        private const int Playing = VersusMatchMath.PhasePlaying;

        // ------------------------------------------------------------------ availability

        [Test]
        public void WatchingIsPossibleOnlyWhileAMatchPlaysAndTheLocalPlayerIsNotInIt()
        {
            Assert.That(VersusSpectateMath.Availability(Playing, false, false, 2), Is.EqualTo(VersusSpectateMath.ReasonOk));
            Assert.That(VersusSpectateMath.Availability(VersusMatchMath.PhaseLobby, false, false, 2), Is.EqualTo(VersusSpectateMath.ReasonNoMatch));
            Assert.That(VersusSpectateMath.Availability(VersusMatchMath.PhasePreparing, false, false, 2), Is.EqualTo(VersusSpectateMath.ReasonNoMatch));
            Assert.That(VersusSpectateMath.Availability(VersusMatchMath.PhaseResults, false, false, 2), Is.EqualTo(VersusSpectateMath.ReasonNoMatch));
            Assert.That(VersusSpectateMath.Availability(Playing, true, false, 2), Is.EqualTo(VersusSpectateMath.ReasonOnRoster));
            Assert.That(VersusSpectateMath.Availability(Playing, false, true, 2), Is.EqualTo(VersusSpectateMath.ReasonSoloLevel));
            Assert.That(VersusSpectateMath.Availability(Playing, false, false, -1), Is.EqualTo(VersusSpectateMath.ReasonNoMap));
        }

        [Test]
        public void TheReasonsAreCheckedInTheOrderTheBoardExplainsThem()
        {
            // No match beats everything; on the roster beats a single-player level.
            Assert.That(VersusSpectateMath.Availability(VersusMatchMath.PhaseLobby, true, true, -1), Is.EqualTo(VersusSpectateMath.ReasonNoMatch));
            Assert.That(VersusSpectateMath.Availability(Playing, true, true, -1), Is.EqualTo(VersusSpectateMath.ReasonOnRoster));
            Assert.That(VersusSpectateMath.Availability(Playing, false, true, -1), Is.EqualTo(VersusSpectateMath.ReasonSoloLevel));
        }

        [Test]
        public void AnOpenViewClosesWhenWatchingStopsBeingPossible()
        {
            Assert.That(VersusSpectateMath.ShouldClose(true, VersusSpectateMath.ReasonNoMatch), Is.True);
            Assert.That(VersusSpectateMath.ShouldClose(true, VersusSpectateMath.ReasonSoloLevel), Is.True);
            Assert.That(VersusSpectateMath.ShouldClose(true, VersusSpectateMath.ReasonOk), Is.False);
            Assert.That(VersusSpectateMath.ShouldClose(false, VersusSpectateMath.ReasonNoMatch), Is.False);
        }

        [Test]
        public void TheControlsAreGreyOnlyWhenClosedAndNotPossible()
        {
            Assert.That(VersusSpectateMath.ControlEnabled(false, VersusSpectateMath.ReasonOk), Is.True);
            Assert.That(VersusSpectateMath.ControlEnabled(false, VersusSpectateMath.ReasonSoloLevel), Is.False);
            Assert.That(VersusSpectateMath.ControlEnabled(true, VersusSpectateMath.ReasonOk), Is.True);
            Assert.That(VersusSpectateMath.ControlEnabled(true, VersusSpectateMath.ReasonNoMatch), Is.True, "stopping is always possible");
        }

        // ------------------------------------------------------------------ views and follow targets

        [Test]
        public void AnUnknownViewFallsBackToTheBirdsEye()
        {
            Assert.That(VersusSpectateMath.NormalizeView(VersusSpectateMath.ViewFollow), Is.EqualTo(VersusSpectateMath.ViewFollow));
            Assert.That(VersusSpectateMath.NormalizeView(VersusSpectateMath.ViewBird), Is.EqualTo(VersusSpectateMath.ViewBird));
            Assert.That(VersusSpectateMath.NormalizeView(7), Is.EqualTo(VersusSpectateMath.ViewBird));
        }

        [Test]
        public void AFollowButtonIsHiddenForAnEmptyCellAndGreyForAPlayerWhoLeft()
        {
            Assert.That(VersusSpectateMath.FollowState(0), Is.EqualTo(VersusSpectateMath.FollowHidden));
            Assert.That(VersusSpectateMath.FollowState(12), Is.EqualTo(VersusSpectateMath.FollowEnabled));
            Assert.That(VersusSpectateMath.FollowState(-12), Is.EqualTo(VersusSpectateMath.FollowLeft));
        }

        [Test]
        public void TheFollowTargetIsTheRequestedCellWhenItHoldsAPlayerElseTheFirstPlayer()
        {
            int[] roster = { 0, 21, -22, 23, 0, 0, 0, 0 };
            Assert.That(VersusSpectateMath.ResolveFollow(3, roster), Is.EqualTo(3));
            Assert.That(VersusSpectateMath.ResolveFollow(2, roster), Is.EqualTo(1), "that player left");
            Assert.That(VersusSpectateMath.ResolveFollow(0, roster), Is.EqualTo(1), "empty cell");
            Assert.That(VersusSpectateMath.ResolveFollow(-1, roster), Is.EqualTo(1), "nothing chosen yet");
            Assert.That(VersusSpectateMath.ResolveFollow(99, roster), Is.EqualTo(1));
            Assert.That(VersusSpectateMath.ResolveFollow(1, new[] { 0, 0, -5, 0, 0, 0, 0, 0 }), Is.EqualTo(-1), "nobody to follow");
            Assert.That(VersusSpectateMath.ResolveFollow(1, null), Is.EqualTo(-1));
        }

        // ------------------------------------------------------------------ render schedule

        [Test]
        public void TheRenderIntervalFollowsTheRateAndIsClamped()
        {
            Assert.That(VersusSpectateMath.RenderInterval(20f), Is.EqualTo(0.05f).Within(1e-6f));
            Assert.That(VersusSpectateMath.RenderInterval(0f), Is.EqualTo(1f).Within(1e-6f), "floor 1 fps");
            Assert.That(VersusSpectateMath.RenderInterval(-5f), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(VersusSpectateMath.RenderInterval(500f), Is.EqualTo(1f / 60f).Within(1e-6f), "ceiling 60 fps");
            Assert.That(VersusSpectateMath.RenderInterval(float.NaN), Is.EqualTo(1f).Within(1e-6f));
        }

        [Test]
        public void ARenderIsDueOnTheFirstFrameAndThenEveryInterval()
        {
            float interval = VersusSpectateMath.RenderInterval(20f);
            Assert.That(VersusSpectateMath.RenderDue(10f, -1f, interval), Is.True, "first");
            Assert.That(VersusSpectateMath.RenderDue(10.02f, 10f, interval), Is.False);
            Assert.That(VersusSpectateMath.RenderDue(10.05f, 10f, interval), Is.True);
            Assert.That(VersusSpectateMath.RenderDue(10.2f, 10f, interval), Is.True);
        }

        [Test]
        public void TheCameraRateOverAWindowIsRendersPerSecond()
        {
            Assert.That(VersusSpectateMath.Rate(100, 5f), Is.EqualTo(20f).Within(1e-4f));
            Assert.That(VersusSpectateMath.Rate(0, 5f), Is.EqualTo(0f));
            Assert.That(VersusSpectateMath.Rate(10, 0f), Is.EqualTo(0f));
        }

        // ------------------------------------------------------------------ the bird's-eye frame

        private static void Frame(float[] xs, float[] zs, int n, bool fit, out float cx, out float cz, out float half)
        {
            // Arena centred on (100, 50), 80 wide (hx 40) and 60 deep (hz 30); picture ratio 1.4.
            VersusSpectateMath.BirdFrame(xs, zs, n, fit, 100f, 50f, 40f, 30f, 1.4f, 5f, 8f, out cx, out cz, out half);
        }

        [Test]
        public void WithNoBallTheFrameIsTheWholeArena()
        {
            float cx;
            float cz;
            float half;
            Frame(new float[8], new float[8], 0, false, out cx, out cz, out half);
            Assert.That(cx, Is.EqualTo(100f));
            Assert.That(cz, Is.EqualTo(50f));
            // The arena is 40 / 1.4 = 28.6 wide in half-height units, 30 deep: the deeper side decides.
            Assert.That(half, Is.EqualTo(30f).Within(1e-4f));
        }

        [Test]
        public void TheFitArenaOptionIgnoresTheBalls()
        {
            float cx;
            float cz;
            float half;
            Frame(new[] { 90f, 95f }, new[] { 45f, 50f }, 2, true, out cx, out cz, out half);
            Assert.That(cx, Is.EqualTo(100f));
            Assert.That(half, Is.EqualTo(30f).Within(1e-4f));
        }

        [Test]
        public void TheFrameHugsTheBallsWithAMarginAndCentresOnThem()
        {
            float cx;
            float cz;
            float half;
            // Two balls 10 apart in x and 4 apart in z: the width decides ((5 + 5) / 1.4 = 7.14 < the 8 minimum).
            Frame(new[] { 95f, 105f }, new[] { 48f, 52f }, 2, false, out cx, out cz, out half);
            Assert.That(cx, Is.EqualTo(100f).Within(1e-4f));
            Assert.That(cz, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(half, Is.EqualTo(8f).Within(1e-4f), "never tighter than the minimum");
        }

        [Test]
        public void ASpreadOutGroupWidensTheFrameByTheWiderSide()
        {
            float cx;
            float cz;
            float half;
            // 30 apart in x: (15 + 5) / 1.4 = 14.29; 10 apart in z: 5 + 5 = 10.
            Frame(new[] { 90f, 120f }, new[] { 45f, 55f }, 2, false, out cx, out cz, out half);
            Assert.That(half, Is.EqualTo(20f / 1.4f).Within(1e-3f));
            Assert.That(cx, Is.EqualTo(105f).Within(1e-4f));
        }

        [Test]
        public void TheFrameNeverGrowsPastTheArenaAndStaysInsideIt()
        {
            float cx;
            float cz;
            float half;
            Frame(new[] { 30f, 170f }, new[] { 0f, 100f }, 2, false, out cx, out cz, out half);
            Assert.That(half, Is.EqualTo(30f).Within(1e-4f), "capped at the whole arena");
            Assert.That(cz, Is.EqualTo(50f).Within(1e-4f), "no room to move: centred");

            // One ball in a corner: the window is shifted back inside the arena.
            Frame(new[] { 138f }, new[] { 79f }, 1, false, out cx, out cz, out half);
            Assert.That(half, Is.EqualTo(8f).Within(1e-4f));
            float windowHalfWidth = half * 1.4f;
            Assert.That(cx + windowHalfWidth, Is.LessThanOrEqualTo(140f + 1e-3f));
            Assert.That(cz + half, Is.LessThanOrEqualTo(80f + 1e-3f));
        }

        [Test]
        public void TheCameraStandsAboveTheArenaAndSeesDownPastTheFloor()
        {
            float y = VersusSpectateMath.BirdCameraY(10f, 20f, 15f);
            Assert.That(y, Is.EqualTo(45f));
            Assert.That(VersusSpectateMath.BirdFar(y, 10f, 20f), Is.EqualTo(45f - (10f - 20f) + 20f).Within(1e-3f));
            Assert.That(VersusSpectateMath.BirdCameraY(0f, 0f, 0f), Is.EqualTo(1f), "at least 1 m of clearance");
        }

        // ------------------------------------------------------------------ markers

        [Test]
        public void AMarkerLandsWhereTheGroundPointIsOnThePicture()
        {
            float mmX;
            float mmY;
            bool inside;
            // The frame centre is the middle of the picture.
            VersusSpectateMath.BirdMarker(100f, 50f, 100f, 50f, 10f, 1.4f, 2600f, 1857f, out mmX, out mmY, out inside);
            Assert.That(mmX, Is.EqualTo(1300f).Within(1e-3f));
            Assert.That(mmY, Is.EqualTo(928.5f).Within(1e-3f));
            Assert.That(inside, Is.True);

            // +X is to the right and +Z is up the picture (y counted from the top).
            VersusSpectateMath.BirdMarker(107f, 55f, 100f, 50f, 10f, 1.4f, 2600f, 1857f, out mmX, out mmY, out inside);
            Assert.That(mmX, Is.GreaterThan(1300f));
            Assert.That(mmY, Is.LessThan(928.5f));
            // 7 m of a 14 m half width = half way to the right edge.
            Assert.That(mmX, Is.EqualTo(1300f + 650f).Within(1e-2f));
            // 5 m of a 10 m half height = half way to the top.
            Assert.That(mmY, Is.EqualTo(928.5f * 0.5f).Within(1e-2f));
        }

        [Test]
        public void APointOutsideTheFrameIsPinnedToTheEdgeAndFlagged()
        {
            float mmX;
            float mmY;
            bool inside;
            VersusSpectateMath.BirdMarker(500f, -500f, 100f, 50f, 10f, 1.4f, 2600f, 1857f, out mmX, out mmY, out inside);
            Assert.That(inside, Is.False);
            Assert.That(mmX, Is.EqualTo(2600f).Within(1e-3f));
            Assert.That(mmY, Is.EqualTo(1857f).Within(1e-3f));
        }

        [Test]
        public void AMarkerIsTheBallsRealSizeButNeverTooSmallOrTooBig()
        {
            // The picture is 2 x 10 m tall over 1857 mm: a ball of radius 1 m (2 m across) is 2 / 20 * 1857 = 185.7 mm.
            Assert.That(VersusSpectateMath.MarkerSizeMm(1f, 10f, 1857f, 110f, 420f), Is.EqualTo(185.7f).Within(0.1f));
            Assert.That(VersusSpectateMath.MarkerSizeMm(0.05f, 10f, 1857f, 110f, 420f), Is.EqualTo(110f), "small ball: the minimum");
            Assert.That(VersusSpectateMath.MarkerSizeMm(5f, 10f, 1857f, 110f, 420f), Is.EqualTo(420f), "big ball: the maximum");
        }

        // ------------------------------------------------------------------ smoothing

        [Test]
        public void DampHalvesTheDistanceEveryHalfLifeWhateverTheStep()
        {
            Assert.That(VersusSpectateMath.Damp(0f, 10f, 0.5f, 0.5f), Is.EqualTo(5f).Within(1e-4f));
            // Two half steps give the same as one whole step.
            float twice = VersusSpectateMath.Damp(VersusSpectateMath.Damp(0f, 10f, 0.25f, 0.5f), 10f, 0.25f, 0.5f);
            Assert.That(twice, Is.EqualTo(VersusSpectateMath.Damp(0f, 10f, 0.5f, 0.5f)).Within(1e-4f));
            Assert.That(VersusSpectateMath.Damp(3f, 10f, 0.1f, 0f), Is.EqualTo(10f), "no half life: snap");
            Assert.That(VersusSpectateMath.Damp(3f, 10f, 0f, 0.5f), Is.EqualTo(3f), "no time: stay");
        }

        [Test]
        public void DampAngleTakesTheShortWayRound()
        {
            // From 350 toward 10 degrees: 20 degrees the short way, half of it in one half life.
            Assert.That(VersusSpectateMath.DampAngle(350f, 10f, 0.5f, 0.5f), Is.EqualTo(360f).Within(1e-3f));
            Assert.That(VersusSpectateMath.DampAngle(10f, 350f, 0.5f, 0.5f), Is.EqualTo(0f).Within(1e-3f));
        }

        [Test]
        public void TheHeadingFollowsTheVelocityAndHoldsWhenTheBallStands()
        {
            Assert.That(VersusSpectateMath.HeadingDegrees(0f, 3f, 77f, 0.5f), Is.EqualTo(0f).Within(1e-3f), "+Z is heading 0");
            Assert.That(VersusSpectateMath.HeadingDegrees(3f, 0f, 77f, 0.5f), Is.EqualTo(90f).Within(1e-3f), "+X is heading 90");
            Assert.That(VersusSpectateMath.HeadingDegrees(0.1f, 0.1f, 77f, 0.5f), Is.EqualTo(77f), "too slow: keep the heading");
        }
    }
}
