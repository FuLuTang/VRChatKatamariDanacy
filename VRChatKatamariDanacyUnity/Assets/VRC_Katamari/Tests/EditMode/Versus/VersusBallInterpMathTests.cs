using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusBallInterpMathTests
    {
        private float[] buffer;
        private float[] result;
        private int count;

        [SetUp]
        public void SetUp()
        {
            buffer = new float[VersusBallInterpMath.Capacity * VersusBallInterpMath.Stride];
            result = new float[VersusBallInterpMath.OutStride];
            count = 0;
        }

        private bool Push(float t, float x, float z, float vx = 0f, float vz = 0f, float d = 1.5f, int flags = 1,
            float y = 0f)
        {
            return VersusBallInterpMath.Push(buffer, ref count, t, x, y, z, vx, 0f, vz, d, 0f, 0f, 0f, 1f, flags);
        }

        private int Sample(float t, float maxExtrapolate = 0.3f, float snap = 8f)
        {
            return VersusBallInterpMath.Sample(buffer, count, t, maxExtrapolate, snap, result);
        }

        [Test]
        public void AnEmptyBufferDrawsNothing()
        {
            Assert.That(Sample(1f), Is.EqualTo(VersusBallInterpMath.ModeNone));
        }

        [Test]
        public void SamplesMustArriveInOrder()
        {
            Assert.That(Push(1f, 0f, 0f), Is.True);
            Assert.That(Push(1f, 5f, 0f), Is.False);
            Assert.That(Push(0.5f, 5f, 0f), Is.False);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(Push(1.1f, 1f, 0f), Is.True);
        }

        [Test]
        public void TheBufferKeepsTheNewestFour()
        {
            for (int i = 0; i < 6; i++) Push(i, i, 0f);
            Assert.That(count, Is.EqualTo(4));
            Assert.That(VersusBallInterpMath.NewestTime(buffer, count), Is.EqualTo(5f));
            Assert.That(buffer[VersusBallInterpMath.T], Is.EqualTo(2f));
        }

        [Test]
        public void BeforeTheOldestSampleTheOldestIsDrawn()
        {
            Push(1f, 10f, 0f);
            Push(2f, 20f, 0f);
            Assert.That(Sample(0.2f), Is.EqualTo(VersusBallInterpMath.ModeOldest));
            Assert.That(result[VersusBallInterpMath.OutX], Is.EqualTo(10f));
        }

        [Test]
        public void BetweenTwoSamplesAtTheSameVelocityTheBallMovesEvenly()
        {
            Push(0f, 0f, 0f, 10f, 0f);
            Push(1f, 10f, 0f, 10f, 0f);
            Assert.That(Sample(0.25f, 0.3f, 100f), Is.EqualTo(VersusBallInterpMath.ModeInterpolated));
            Assert.That(result[VersusBallInterpMath.OutX], Is.EqualTo(2.5f).Within(1e-3f));
            Sample(0.5f, 0.3f, 100f);
            Assert.That(result[VersusBallInterpMath.OutX], Is.EqualTo(5f).Within(1e-3f));
            Sample(0.75f, 0.3f, 100f);
            Assert.That(result[VersusBallInterpMath.OutX], Is.EqualTo(7.5f).Within(1e-3f));
        }

        [Test]
        public void TheCurveHitsBothSamplesAndNeverLeavesTheSegmentTooFar()
        {
            Push(0f, 0f, 0f, 0f, 4f);
            Push(0.5f, 2f, 2f, 4f, 0f);
            Sample(0f + 1e-4f);
            Assert.That(result[VersusBallInterpMath.OutX], Is.EqualTo(0f).Within(0.01f));
            Sample(0.5f - 1e-4f);
            Assert.That(result[VersusBallInterpMath.OutX], Is.EqualTo(2f).Within(0.01f));
            Assert.That(result[VersusBallInterpMath.OutZ], Is.EqualTo(2f).Within(0.01f));
            for (float t = 0.05f; t < 0.5f; t += 0.05f)
            {
                Sample(t);
                Assert.That(result[VersusBallInterpMath.OutX], Is.InRange(-0.3f, 2.3f));
                Assert.That(result[VersusBallInterpMath.OutZ], Is.InRange(-0.3f, 2.3f));
            }
        }

        [Test]
        public void AWildVelocityCannotThrowTheBallOutOfTheSegment()
        {
            Push(0f, 0f, 0f, 500f, 0f);
            Push(0.1f, 0.1f, 0f, -500f, 0f);
            for (float t = 0.01f; t < 0.1f; t += 0.01f)
            {
                Sample(t);
                Assert.That(result[VersusBallInterpMath.OutX], Is.InRange(-0.3f, 0.4f), "t=" + t);
            }
        }

        [Test]
        public void AJumpBeyondTheSnapDistanceIsNotFlownAcross()
        {
            Push(0f, 0f, 0f);
            Push(0.2f, 50f, 0f);
            Assert.That(Sample(0.05f), Is.EqualTo(VersusBallInterpMath.ModeInterpolated));
            Assert.That(result[VersusBallInterpMath.OutX], Is.EqualTo(50f));
        }

        [Test]
        public void DiameterIsInterpolatedLinearly()
        {
            Push(0f, 0f, 0f, 0f, 0f, 1f);
            Push(1f, 0f, 0f, 0f, 0f, 2f);
            Sample(0.5f);
            Assert.That(result[VersusBallInterpMath.OutDiameter], Is.EqualTo(1.5f).Within(1e-4f));
        }

        [Test]
        public void PastTheNewestSampleTheBallKeepsItsVelocityForABoundedTime()
        {
            Push(0f, 0f, 0f);
            Push(1f, 10f, 0f, 10f, 0f);
            Assert.That(Sample(1.1f), Is.EqualTo(VersusBallInterpMath.ModeExtrapolated));
            Assert.That(result[VersusBallInterpMath.OutX], Is.EqualTo(11f).Within(1e-3f));
            Assert.That(result[VersusBallInterpMath.OutBeyond], Is.EqualTo(0.1f).Within(1e-4f));
            Assert.That(Sample(1.3f), Is.EqualTo(VersusBallInterpMath.ModeExtrapolated));
            Assert.That(Sample(5f), Is.EqualTo(VersusBallInterpMath.ModeHeld));
            Assert.That(result[VersusBallInterpMath.OutX], Is.EqualTo(13f).Within(1e-3f), "it stops at the bound");
        }

        [Test]
        public void AStandingBallDoesNotDriftOrRoll()
        {
            Push(0f, 3f, 4f);
            Sample(2f);
            Assert.That(result[VersusBallInterpMath.OutX], Is.EqualTo(3f));
            Assert.That(result[VersusBallInterpMath.OutZ], Is.EqualTo(4f));
            Assert.That(result[VersusBallInterpMath.OutQW], Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void ARollingBallTurnsAboutTheHorizontalAxisAtRightAnglesToItsMotion()
        {
            // Moving +x at 1 m/s on a 0.5 m radius ball for 1 s: 2 rad about -z.
            float rx; float ry; float rz; float rw;
            VersusBallInterpMath.RollRotation(0f, 0f, 0f, 1f, 1f, 0f, 1f, 0.5f, out rx, out ry, out rz, out rw);
            Assert.That(rx, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(ry, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(rz, Is.EqualTo(-(float)System.Math.Sin(1.0)).Within(1e-4f));
            Assert.That(rw, Is.EqualTo((float)System.Math.Cos(1.0)).Within(1e-4f));
        }

        [Test]
        public void RollingWithoutRadiusOrSpeedKeepsTheRotation()
        {
            float rx; float ry; float rz; float rw;
            VersusBallInterpMath.RollRotation(0.1f, 0.2f, 0.3f, 0.9f, 0f, 0f, 1f, 0.5f, out rx, out ry, out rz, out rw);
            Assert.That(rx, Is.EqualTo(0.1f));
            VersusBallInterpMath.RollRotation(0.1f, 0.2f, 0.3f, 0.9f, 2f, 0f, 1f, 0f, out rx, out ry, out rz, out rw);
            Assert.That(rw, Is.EqualTo(0.9f));
        }

        [Test]
        public void TheFlagsOfTheNearerSampleAreUsed()
        {
            Push(0f, 0f, 0f, 0f, 0f, 1.5f, 1);
            Push(1f, 0f, 0f, 0f, 0f, 1.5f, 5);
            Sample(0.2f);
            Assert.That(result[VersusBallInterpMath.OutFlags], Is.EqualTo(1f));
            Sample(0.8f);
            Assert.That(result[VersusBallInterpMath.OutFlags], Is.EqualTo(5f));
        }

        [Test]
        public void RotationIsInterpolatedAlongTheShortWay()
        {
            // 0 degrees to 90 degrees about y, the second one given as its negative: still the short way.
            float h = 0.38268343f;
            float c = 0.9238795f;
            VersusBallInterpMath.Push(buffer, ref count, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 1);
            VersusBallInterpMath.Push(buffer, ref count, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, 0f, -h, 0f, -c, 1);
            Sample(0.5f);
            // Halfway of 45 degrees about y is 22.5 degrees: y = sin(11.25 deg), w = cos(11.25 deg).
            Assert.That(System.Math.Abs(result[VersusBallInterpMath.OutQY]), Is.EqualTo(0.19509032f).Within(0.01f));
            Assert.That(System.Math.Abs(result[VersusBallInterpMath.OutQW]), Is.EqualTo(0.98078528f).Within(0.01f));
        }
    }
}
