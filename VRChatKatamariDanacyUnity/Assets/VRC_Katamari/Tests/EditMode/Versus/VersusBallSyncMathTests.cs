using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusBallSyncMathTests
    {
        private const float Min = 0.1f;
        private const float Beat = 0.5f;

        private static int Reason(bool sentBefore, float since, float posError = 0f, float velChange = 0f,
            bool diameter = false, bool flags = false)
        {
            return VersusBallSyncMath.SendReason(sentBefore, since, Min, Beat, posError, 0.15f, velChange, 1f,
                diameter, flags);
        }

        [Test]
        public void TheFirstMessageGoesOutAtOnce()
        {
            Assert.That(Reason(false, 0f), Is.EqualTo(VersusBallSyncMath.ReasonFirst));
        }

        [Test]
        public void NothingGoesOutFasterThanTheMinimumInterval()
        {
            Assert.That(Reason(true, 0.05f, posError: 5f, velChange: 9f, diameter: true, flags: true),
                Is.EqualTo(VersusBallSyncMath.ReasonNone));
        }

        [Test]
        public void ASteadyBallOnlySendsTheHeartbeat()
        {
            Assert.That(Reason(true, 0.3f), Is.EqualTo(VersusBallSyncMath.ReasonNone));
            Assert.That(Reason(true, 0.49f), Is.EqualTo(VersusBallSyncMath.ReasonNone));
            Assert.That(Reason(true, 0.5f), Is.EqualTo(VersusBallSyncMath.ReasonHeartbeat));
        }

        [Test]
        public void AWrongGuessSendsSoonerAndTheReasonIsTheMostSpecificOne()
        {
            Assert.That(Reason(true, 0.1f, posError: 0.2f), Is.EqualTo(VersusBallSyncMath.ReasonPosition));
            Assert.That(Reason(true, 0.1f, posError: 0.15f), Is.EqualTo(VersusBallSyncMath.ReasonNone));
            Assert.That(Reason(true, 0.1f, velChange: 1.5f), Is.EqualTo(VersusBallSyncMath.ReasonVelocity));
            Assert.That(Reason(true, 0.1f, diameter: true), Is.EqualTo(VersusBallSyncMath.ReasonDiameter));
            Assert.That(Reason(true, 0.1f, flags: true), Is.EqualTo(VersusBallSyncMath.ReasonFlags));
            Assert.That(Reason(true, 0.1f, posError: 1f, diameter: true, flags: true), Is.EqualTo(VersusBallSyncMath.ReasonFlags));
        }

        [Test]
        public void ConstantVelocityIsPredictedExactly()
        {
            float error = VersusBallSyncMath.PredictionErrorM(1f, 2f, 3f, 2f, 0f, -1f, 0.4f, 1.8f, 2f, 2.6f);
            Assert.That(error, Is.EqualTo(0f).Within(1e-5f));
            float off = VersusBallSyncMath.PredictionErrorM(0f, 0f, 0f, 1f, 0f, 0f, 1f, 1f, 0f, 0.3f);
            Assert.That(off, Is.EqualTo(0.3f).Within(1e-5f));
        }

        [Test]
        public void VelocityChangeIsTheLengthOfTheDifference()
        {
            Assert.That(VersusBallSyncMath.VelocityChangeMps(0f, 0f, 0f, 3f, 0f, 4f), Is.EqualTo(5f).Within(1e-5f));
        }

        [TestCase(0f)]
        [TestCase(1.234f)]
        [TestCase(-7.5f)]
        [TestCase(20f)]
        public void VelocityRoundTripsWithinOneStep(float value)
        {
            float back = VersusBallSyncMath.DequantizeVelocity(VersusBallSyncMath.QuantizeVelocity(value));
            Assert.That(back, Is.EqualTo(value).Within(VersusBallSyncMath.VelocityStepMps * 0.5f + 1e-4f));
        }

        [Test]
        public void VelocityIsClampedAndNanIsZero()
        {
            Assert.That(VersusBallSyncMath.QuantizeVelocity(1e9f), Is.EqualTo((short)32767));
            Assert.That(VersusBallSyncMath.QuantizeVelocity(-1e9f), Is.EqualTo((short)-32767));
            Assert.That(VersusBallSyncMath.QuantizeVelocity(float.NaN), Is.EqualTo((short)0));
        }

        [TestCase(1.5f)]
        [TestCase(0.37f)]
        [TestCase(30f)]
        public void DiameterRoundTripsWithinOneCentimetre(float value)
        {
            float back = VersusBallSyncMath.DequantizeDiameter(VersusBallSyncMath.QuantizeDiameter(value));
            Assert.That(back, Is.EqualTo(value).Within(VersusBallSyncMath.DiameterStepM * 0.5f + 1e-4f));
        }

        [Test]
        public void DiameterIsClampedAndNonsenseIsZero()
        {
            Assert.That(VersusBallSyncMath.QuantizeDiameter(-1f), Is.EqualTo((ushort)0));
            Assert.That(VersusBallSyncMath.QuantizeDiameter(float.NaN), Is.EqualTo((ushort)0));
            Assert.That(VersusBallSyncMath.QuantizeDiameter(1e9f), Is.EqualTo((ushort)65535));
        }

        // Angle between two unit quaternions in degrees.
        private static float AngleDegrees(float ax, float ay, float az, float aw, float bx, float by, float bz, float bw)
        {
            float dot = System.Math.Abs(ax * bx + ay * by + az * bz + aw * bw);
            if (dot > 1f) dot = 1f;
            return 2f * (float)System.Math.Acos(dot) * 57.29578f;
        }

        [TestCase(0f, 0f, 0f, 1f)]
        [TestCase(0.5f, 0.5f, 0.5f, 0.5f)]
        [TestCase(0f, 0.7071068f, 0f, 0.7071068f)]
        [TestCase(0.1f, -0.9f, 0.3f, -0.3f)]
        [TestCase(-0.6f, 0.2f, 0.1f, 0.7f)]
        [TestCase(0f, 0f, 1f, 0f)]
        public void RotationRoundTripsWithinAFractionOfADegree(float x, float y, float z, float w)
        {
            float length = (float)System.Math.Sqrt(x * x + y * y + z * z + w * w);
            x /= length; y /= length; z /= length; w /= length;
            int packed = VersusBallSyncMath.PackRotation(x, y, z, w);
            float rx; float ry; float rz; float rw;
            VersusBallSyncMath.UnpackRotation(packed, out rx, out ry, out rz, out rw);
            Assert.That(AngleDegrees(x, y, z, w, rx, ry, rz, rw), Is.LessThan(0.5f));
            float unit = rx * rx + ry * ry + rz * rz + rw * rw;
            Assert.That(unit, Is.EqualTo(1f).Within(0.01f));
        }

        [Test]
        public void AnUnnormalisedOrEmptyRotationBecomesAValidOne()
        {
            float rx; float ry; float rz; float rw;
            VersusBallSyncMath.UnpackRotation(VersusBallSyncMath.PackRotation(0f, 0f, 0f, 0f), out rx, out ry, out rz, out rw);
            Assert.That(AngleDegrees(0f, 0f, 0f, 1f, rx, ry, rz, rw), Is.LessThan(0.5f));
            VersusBallSyncMath.UnpackRotation(VersusBallSyncMath.PackRotation(0f, 0f, 0f, 5f), out rx, out ry, out rz, out rw);
            Assert.That(AngleDegrees(0f, 0f, 0f, 1f, rx, ry, rz, rw), Is.LessThan(0.5f));
        }

        [Test]
        public void ARotationAndItsNegativeAreTheSameRotation()
        {
            // q and -q: the packing keeps the largest component positive, so both give the same rotation.
            float rx; float ry; float rz; float rw;
            VersusBallSyncMath.UnpackRotation(VersusBallSyncMath.PackRotation(-0.2f, -0.3f, -0.1f, -0.9273618f), out rx, out ry, out rz, out rw);
            Assert.That(AngleDegrees(-0.2f, -0.3f, -0.1f, -0.9273618f, rx, ry, rz, rw), Is.LessThan(0.5f));
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(int.MaxValue)]
        [TestCase(int.MinValue)]
        [TestCase(0x15555555)]
        public void WhateverTheIntIsTheUnpackedRotationIsAUnitQuaternion(int packed)
        {
            float rx; float ry; float rz; float rw;
            VersusBallSyncMath.UnpackRotation(packed, out rx, out ry, out rz, out rw);
            Assert.That(rx * rx + ry * ry + rz * rz + rw * rw, Is.EqualTo(1f).Within(0.002f),
                "a non-unit quaternion on a transform scales and shears it (an unwritten attachRotation of 0 did this)");
        }

        [Test]
        public void ServerStampsSubtractAcrossTheIntWrap()
        {
            Assert.That(VersusBallSyncMath.ElapsedMs(1000, 1250), Is.EqualTo(250));
            Assert.That(VersusBallSyncMath.ElapsedMs(int.MaxValue - 100, int.MinValue + 99), Is.EqualTo(200));
            Assert.That(VersusBallSyncMath.ElapsedSeconds(0, 1500), Is.EqualTo(1.5f).Within(1e-5f));
        }

        [Test]
        public void ThePayloadIsTheSumOfItsParts()
        {
            Assert.That(VersusBallSyncMath.PayloadBytes, Is.EqualTo(12 + 3 * 2 + 2 + 4 + 4 + 1));
        }
    }
}
