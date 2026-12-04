using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusBounceMathTests
    {
        private static bool Touch(float ox, float oz, float ovx, float ovz, float orad,
            float tx, float tz, float tvx, float tvz, float trad, out float dvx, out float dvz, int tie = 1)
        {
            return VersusBounceMath.TryBounce(ox, 0f, oz, ovx, ovz, orad, tx, 0f, tz, tvx, tvz, trad,
                VersusBounceMath.DefaultRestitution, VersusBounceMath.DefaultSeparationGain,
                VersusBounceMath.DefaultMaxDeltaMps, tie, out dvx, out dvz);
        }

        [Test]
        public void BallsThatDoNotTouchDoNotPush()
        {
            float dvx; float dvz;
            Assert.That(Touch(0f, 0f, 5f, 0f, 0.75f, 2f, 0f, 0f, 0f, 0.75f, out dvx, out dvz), Is.False);
            Assert.That(dvx, Is.EqualTo(0f));
            Assert.That(dvz, Is.EqualTo(0f));
        }

        [Test]
        public void TouchingBallsExactlyAtTheReachDoNotPush()
        {
            float dvx; float dvz;
            Assert.That(Touch(0f, 0f, 0f, 0f, 0.75f, 1.5f, 0f, 0f, 0f, 0.75f, out dvx, out dvz), Is.False);
        }

        [Test]
        public void ARunIntoAStandingBallPushesTheRunnerBack()
        {
            float dvx; float dvz;
            // Own ball at x=0 moving +x at 6 m/s, the other at x=1.4 standing: overlap 0.1 m.
            Assert.That(Touch(0f, 0f, 6f, 0f, 0.75f, 1.4f, 0f, 0f, 0f, 0.75f, out dvx, out dvz), Is.True);
            Assert.That(dvx, Is.LessThan(0f), "pushed back along the line");
            Assert.That(dvz, Is.EqualTo(0f).Within(1e-5f));
            // Equal balls: half of (1 + e) * 6 = 4.8.
            Assert.That(dvx, Is.EqualTo(-4.8f).Within(0.1f));
        }

        [Test]
        public void ASmallBallIsThrownFartherThanABigOne()
        {
            float smallDvx; float dvz;
            float bigDvx;
            // The small ball (radius 0.5) hits a big one (radius 2) at 5 m/s; then the big one hits the small one.
            Touch(0f, 0f, 5f, 0f, 0.5f, 2.4f, 0f, 0f, 0f, 2f, out smallDvx, out dvz);
            Touch(0f, 0f, 5f, 0f, 2f, 2.4f, 0f, 0f, 0f, 0.5f, out bigDvx, out dvz);
            Assert.That(System.Math.Abs(smallDvx), Is.GreaterThan(System.Math.Abs(bigDvx) * 3f));
        }

        [Test]
        public void TwoBallsRunningIntoEachOtherEachTakeTheirShare()
        {
            float aVx; float bVx; float dvz;
            Touch(0f, 0f, 4f, 0f, 0.75f, 1.4f, 0f, -4f, 0f, 0.75f, out aVx, out dvz, 1);
            Touch(1.4f, 0f, -4f, 0f, 0.75f, 0f, 0f, 4f, 0f, 0.75f, out bVx, out dvz, -1);
            Assert.That(aVx, Is.LessThan(0f));
            Assert.That(bVx, Is.GreaterThan(0f));
            Assert.That(aVx, Is.EqualTo(-bVx).Within(1e-3f), "equal balls get equal and opposite pushes");
        }

        [Test]
        public void ABallMovingAwayIsOnlyPushedOutOfTheOverlap()
        {
            float dvx; float dvz;
            // Overlap 0.5 m, own moving away at 1 m/s: the pushing-out speed (0.5 * 4 = 2 m/s) asks for more.
            Assert.That(Touch(0f, 0f, -1f, 0f, 0.75f, 1f, 0f, 0f, 0f, 0.75f, out dvx, out dvz), Is.True);
            Assert.That(dvx, Is.LessThan(0f));
            // Moving away fast enough: nothing more is needed.
            Assert.That(Touch(0f, 0f, -9f, 0f, 0.75f, 1f, 0f, 0f, 0f, 0.75f, out dvx, out dvz), Is.False);
        }

        [Test]
        public void AParkedBallInsideAnotherIsPushedOut()
        {
            float dvx; float dvz;
            Assert.That(Touch(0f, 0f, 0f, 0f, 0.75f, 1f, 0f, 0f, 0f, 0.75f, out dvx, out dvz), Is.True);
            Assert.That(dvx, Is.LessThan(0f));
        }

        [Test]
        public void ThePushIsHorizontalAndAlongTheLineOfCentres()
        {
            float dvx; float dvz;
            Touch(0f, 0f, 3f, 3f, 0.75f, 1f, 1f, 0f, 0f, 0.75f, out dvx, out dvz);
            Assert.That(dvx, Is.LessThan(0f));
            Assert.That(dvx, Is.EqualTo(dvz).Within(1e-4f));
        }

        [Test]
        public void ABallFarAboveOrBelowDoesNotTouch()
        {
            float dvx; float dvz;
            Assert.That(VersusBounceMath.TryBounce(0f, 0f, 0f, 0f, 0f, 0.75f, 0.2f, 3f, 0f, 0f, 0f, 0.75f,
                VersusBounceMath.DefaultRestitution, VersusBounceMath.DefaultSeparationGain,
                VersusBounceMath.DefaultMaxDeltaMps, 1, out dvx, out dvz), Is.False);
        }

        [Test]
        public void CentresOnTopOfEachOtherGoOppositeWaysByTheTieBreak()
        {
            float aVx; float aVz; float bVx; float bVz;
            Assert.That(Touch(2f, 2f, 0f, 0f, 0.75f, 2f, 2f, 0f, 0f, 0.75f, out aVx, out aVz, 1), Is.True);
            Assert.That(Touch(2f, 2f, 0f, 0f, 0.75f, 2f, 2f, 0f, 0f, 0.75f, out bVx, out bVz, -1), Is.True);
            Assert.That(aVx, Is.GreaterThan(0f));
            Assert.That(bVx, Is.LessThan(0f));
        }

        [Test]
        public void OneFrameNeverChangesTheVelocityByMoreThanTheCap()
        {
            float dvx; float dvz;
            Touch(0f, 0f, 500f, 0f, 0.5f, 0.2f, 0f, 0f, 0f, 20f, out dvx, out dvz);
            Assert.That(System.Math.Abs(dvx), Is.LessThanOrEqualTo(VersusBounceMath.DefaultMaxDeltaMps + 1e-4f));
        }

        [Test]
        public void NonPositiveRadiiDoNotPush()
        {
            float dvx; float dvz;
            Assert.That(Touch(0f, 0f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, out dvx, out dvz), Is.False);
            Assert.That(Touch(0f, 0f, 1f, 0f, 1f, 0f, 0f, 0f, 0f, -1f, out dvx, out dvz), Is.False);
        }
    }
}
