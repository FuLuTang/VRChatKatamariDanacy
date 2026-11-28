using NUnit.Framework;
using UnityEngine;
using VRCKatamari.BallContact;
using VRCKatamari.BallLayers;
using VRCKatamari.Motion;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// Time invariance of the ball's feel (BALL_INERTIA.md, owner 2026-11-27): the forward
    /// cap is the WLK RunParam speed of the diameter and s = cap / 4 m/s multiplies every
    /// other length-type value, so start-up times, glide time and the climb gate read the
    /// same at any ball size (glide metres grow with s), and the downhill slide starts
    /// only after the ball has been still. Expected values are the invariants themselves
    /// (equal across sizes) plus hand-solved ODE numbers. D = 0.222 / 0.8 / 5 m.
    /// </summary>
    public class SizeScaleTests
    {
        private const float Dt = 0.02f;
        private static readonly float[] Diameters = { 0.222f, 0.8f, 5f };

        // Inertia values of the reference ball (the motor defaults).
        private const float MaxSpeed = 4f;
        private const float Acceleration = 7.5f;
        private const float Braking = 8f;
        private const float Friction = 0f;
        private const float Rolling = 1.9f;
        private const float Grip = 2.9f;
        private const float TurnRate = 110f;
        private const float MaxLateral = 1.2f;

        private static float ScaleOf(float diameterM)
        {
            return WlkRunParamMath.ForwardSpeedMps(diameterM, WlkRunParamMath.NoAccWeightTable) / MaxSpeed;
        }

        private static bool Step(float forward, float scale, ref Vector3 velocity, ref float heading,
            out Vector3 displacement)
        {
            float nextHeading;
            Vector3 nextVelocity;
            bool ok = BallMotionMath.TryStep(forward, 0f, 0f, heading, velocity, Dt, scale,
                MaxSpeed, 0.5f, Acceleration, Braking, Friction, Rolling, Grip, TurnRate, MaxLateral,
                out nextHeading, out nextVelocity, out displacement);
            if (ok)
            {
                heading = nextHeading;
                velocity = nextVelocity;
            }
            return ok;
        }

        [Test]
        public void StartUpTimesAreTheSameAtEverySize()
        {
            float first50 = 0f;
            float first95 = 0f;
            for (int k = 0; k < Diameters.Length; k++)
            {
                float scale = ScaleOf(Diameters[k]);
                float cap = MaxSpeed * scale;
                Vector3 velocity = Vector3.zero;
                float heading = 0f;
                float t50 = -1f;
                float t95 = -1f;
                Vector3 displacement;
                for (int i = 1; i <= 200; i++)
                {
                    Assert.IsTrue(Step(1f, scale, ref velocity, ref heading, out displacement));
                    float time = i * Dt;
                    if (t50 < 0f && velocity.z >= 0.5f * cap) t50 = time;
                    if (t95 < 0f && velocity.z >= 0.95f * cap) t95 = time;
                }
                Assert.Greater(t50, 0f);
                Assert.Greater(t95, 0f);
                if (k == 0) { first50 = t50; first95 = t95; }
                Assert.AreEqual(first50, t50, 1e-4f, "D=" + Diameters[k]);
                Assert.AreEqual(first95, t95, 1e-4f, "D=" + Diameters[k]);
            }
            // 地图 0：7.5 m/s² 匀加速，0.02 s 步进。
            Assert.AreEqual(0.52f, first95, 0.05f);
            Assert.AreEqual(0.28f, first50, 0.05f);
        }

        [Test]
        public void ReleaseGlideTimeIsTheSameAndGlideMetresScaleWithSpeed()
        {
            float firstGlide = 0f;
            float firstTime = 0f;
            for (int k = 0; k < Diameters.Length; k++)
            {
                float scale = ScaleOf(Diameters[k]);
                Vector3 velocity = new Vector3(0f, 0f, MaxSpeed * scale);
                float heading = 0f;
                float distance = 0f;
                float time = 0f;
                Vector3 displacement;
                while (velocity.z >= 0.1f * scale && time < 10f)
                {
                    Assert.IsTrue(Step(0f, scale, ref velocity, ref heading, out displacement));
                    distance += displacement.z;
                    time += Dt;
                }
                float glideInScales = distance / scale;
                if (k == 0) { firstGlide = glideInScales; firstTime = time; }
                Assert.AreEqual(firstGlide, glideInScales, 1e-3f, "D=" + Diameters[k]);
                Assert.AreEqual(firstTime, time, 1e-4f, "D=" + Diameters[k]);
            }
            // 4.17 m of glide for the reference ball, times s.
            Assert.AreEqual(4.17f, firstGlide, 0.1f);
            Assert.AreEqual(2.06f, firstTime, 0.2f);
        }

        [Test]
        public void ClimbGateReadsTheSameFullPushAndHalfPushAtEverySize()
        {
            for (int k = 0; k < Diameters.Length; k++)
            {
                float scale = ScaleOf(Diameters[k]);
                float required = ClimbMath.RequiredSpeed(90f);
                float full = ClimbMath.GateSpeed(0f, MaxSpeed * scale, scale);
                float half = ClimbMath.GateSpeed(0f, BallMotionMath.DriveSpeedFraction(0.5f) * MaxSpeed * scale, scale);
                Assert.GreaterOrEqual(full, required, "full push climbs, D=" + Diameters[k]);
                Assert.Less(half, required, "half push does not, D=" + Diameters[k]);
                Assert.IsTrue(ClimbMath.IsClimbEligible(1f, full, 90f, 0f, 1f, 0f));
                Assert.IsFalse(ClimbMath.IsClimbEligible(1f, half, 90f, 0f, 1f, 0f));
                // The actual speed counts too, in the same units.
                Assert.AreEqual(4f, ClimbMath.GateSpeed(MaxSpeed * scale, 0f, scale), 1e-4f);
            }
            // A bad scale is read as 1.
            Assert.AreEqual(2f, ClimbMath.GateSpeed(0f, 4f, 0f), 1e-6f);
            Assert.AreEqual(2f, ClimbMath.GateSpeed(0f, 4f, float.NaN), 1e-6f);
        }

        [Test]
        public void RestLatchOpensOnlyAfterTheHoldAndShutsOnAnyPush()
        {
            float rest = 0f;
            bool sliding = false;
            // 14 still steps of 0.02 s = 0.28 s: not yet.
            for (int i = 0; i < 14; i++)
            {
                Assert.IsTrue(RampSlideMath.TryStepRestLatch(rest, sliding, 0f, 0.05f, 0f,
                    true, Dt, 0.3f, out rest, out sliding));
                Assert.IsFalse(sliding);
            }
            for (int i = 0; i < 2; i++)
            {
                Assert.IsTrue(RampSlideMath.TryStepRestLatch(rest, sliding, 0f, 0.05f, 0f,
                    true, Dt, 0.3f, out rest, out sliding));
            }
            Assert.IsTrue(sliding, "0.32 s of rest on a slope opens the latch");

            // The slide is motion; the latch stays on while there is no push.
            Assert.IsTrue(RampSlideMath.TryStepRestLatch(rest, sliding, 1f, 0.05f, 0f,
                true, Dt, 0.3f, out rest, out sliding));
            Assert.IsTrue(sliding);
            Assert.AreEqual(0f, rest, 0f);

            // Any push, or leaving the slope, shuts it and resets the rest.
            Assert.IsTrue(RampSlideMath.TryStepRestLatch(rest, sliding, 1f, 0.05f, 1f,
                true, Dt, 0.3f, out rest, out sliding));
            Assert.IsFalse(sliding);
            Assert.IsTrue(RampSlideMath.TryStepRestLatch(0.5f, true, 0f, 0.05f, 0f,
                false, Dt, 0.3f, out rest, out sliding));
            Assert.IsFalse(sliding);

            // A moving ball never accumulates rest, so it never opens the latch.
            rest = 0f;
            sliding = false;
            for (int i = 0; i < 100; i++)
            {
                Assert.IsTrue(RampSlideMath.TryStepRestLatch(rest, sliding, 0.5f, 0.05f, 0f,
                    true, Dt, 0.3f, out rest, out sliding));
                Assert.IsFalse(sliding);
            }
            Assert.IsFalse(RampSlideMath.TryStepRestLatch(0f, false, float.NaN, 0.05f, 0f,
                true, Dt, 0.3f, out rest, out sliding));
        }

        // The motor's order: BallMotionMath step, then the latch, then (latched) the
        // downhill component with gravity and the cap scaled by s. The slope drops
        // towards +X (the support normal tilts to +X), the ball faces +Z, so the slide
        // is a sideways drift that the lateral grip limits.
        private static void RunSlope(float scale, float slopeDegrees, float initialAlongZ,
            float seconds, out float slideStartSeconds, out float distanceX,
            out float maxDownhillSpeedWhileMoving)
        {
            float radians = slopeDegrees * Mathf.Deg2Rad;
            Vector3 normal = new Vector3(Mathf.Sin(radians), Mathf.Cos(radians), 0f);
            Vector3 velocity = new Vector3(0f, 0f, initialAlongZ * scale);
            float heading = 0f;
            float rest = 0f;
            bool sliding = false;
            slideStartSeconds = -1f;
            distanceX = 0f;
            maxDownhillSpeedWhileMoving = 0f;
            int steps = (int)(seconds / Dt);
            for (int i = 1; i <= steps; i++)
            {
                Vector3 displacement;
                Assert.IsTrue(Step(0f, scale, ref velocity, ref heading, out displacement));
                distanceX += displacement.x;
                float speed = Mathf.Sqrt(velocity.x * velocity.x + velocity.z * velocity.z);
                Assert.IsTrue(RampSlideMath.TryStepRestLatch(rest, sliding, speed, 0.05f * scale,
                    0f, true, Dt, 0.3f, out rest, out sliding));
                if (sliding && slideStartSeconds < 0f) slideStartSeconds = i * Dt;
                if (!sliding) maxDownhillSpeedWhileMoving =
                    Mathf.Max(maxDownhillSpeedWhileMoving, Mathf.Abs(velocity.x));
                if (sliding)
                {
                    Vector3 slid;
                    Assert.IsTrue(SupportSurfaceMath.TryApplyRampTangentialGravity(velocity,
                        normal, 9.81f * scale, 1f, Dt, MaxSpeed * scale, out slid));
                    velocity = BallMotionMath.HoldLongitudinalSlope(velocity, slid, heading,
                        Rolling * scale * Dt);
                }
            }
        }

        [TestCase(5f, 90f, false)]
        [TestCase(10f, 90f, false)]
        [TestCase(10f, 270f, false)]
        [TestCase(12f, 90f, true)]
        [TestCase(10f, 0f, true)]
        public void RestingSlopeHoldsOnlyTheLongitudinalComponentBelowRollingResistance(
            float slope, float heading, bool shouldMove)
        {
            float radians = slope * Mathf.Deg2Rad;
            Vector3 normal = new Vector3(Mathf.Sin(radians), Mathf.Cos(radians), 0f);
            foreach (float diameter in Diameters)
            {
                float scale = ScaleOf(diameter);
                Vector3 raw;
                Assert.IsTrue(SupportSurfaceMath.TryApplyRampTangentialGravity(Vector3.zero,
                    normal, 9.81f * scale, 1f, Dt, MaxSpeed * scale, out raw));
                Vector3 held = BallMotionMath.HoldLongitudinalSlope(Vector3.zero, raw, heading,
                    Rolling * scale * Dt);
                Assert.AreEqual(shouldMove ? raw.x : 0f, held.x, 1e-6f, "D=" + diameter);
                Assert.AreEqual(0f, held.z, 1e-6f);
            }
        }

        [Test]
        public void ABallAtRestStartsSlidingDownASlopeAfterTheHoldAndNotBefore()
        {
            for (int k = 0; k < Diameters.Length; k++)
            {
                float scale = ScaleOf(Diameters[k]);
                float start;
                float distanceX;
                float movingDownhill;
                RunSlope(scale, 10f, 0f, 0.28f, out start, out distanceX, out movingDownhill);
                Assert.Less(start, 0f, "no slide inside the 0.3 s hold, D=" + Diameters[k]);
                Assert.AreEqual(0f, distanceX, 0f);

                RunSlope(scale, 10f, 0f, 3f, out start, out distanceX, out movingDownhill);
                Assert.AreEqual(0.30f, start, 0.021f, "D=" + Diameters[k]);
                Assert.Greater(distanceX / scale, 0.5f,
                    "slid downhill, D=" + Diameters[k]);
            }
        }

        [Test]
        public void DownhillSlideDistanceScalesWithTheSpeedScale()
        {
            float first = 0f;
            for (int k = 0; k < Diameters.Length; k++)
            {
                float scale = ScaleOf(Diameters[k]);
                float start;
                float distanceX;
                float movingDownhill;
                RunSlope(scale, 10f, 0f, 3f, out start, out distanceX, out movingDownhill);
                float perScale = distanceX / scale;
                if (k == 0) first = perScale;
                Assert.AreEqual(first, perScale, 1e-3f * Mathf.Max(1f, first), "D=" + Diameters[k]);
            }
        }

        [Test]
        public void AMovingBallGetsNoExtraDownhillAcceleration()
        {
            // Rolling along the contour (+Z) at 1 m/s per unit of s on a 10 deg slope: while it
            // moves, nothing pushes it downhill (velocity.x stays exactly 0). It only
            // starts to drift after it has come to rest and held still for 0.3 s.
            for (int k = 0; k < Diameters.Length; k++)
            {
                float scale = ScaleOf(Diameters[k]);
                float start;
                float distanceX;
                float movingDownhill;
                RunSlope(scale, 10f, 1f, 4f, out start, out distanceX, out movingDownhill);
                Assert.AreEqual(0f, movingDownhill, 0f, "D=" + Diameters[k]);
                // It needs >= 0.3 s after the speed fell under 0.05 m/s per unit of s, and
                // that takes longer than the 0.3 s hold alone.
                Assert.Greater(start, 0.3f, "D=" + Diameters[k]);
            }
        }

        [Test]
        public void FlatGroundNeverSlides()
        {
            for (int k = 0; k < Diameters.Length; k++)
            {
                float scale = ScaleOf(Diameters[k]);
                float start;
                float distanceX;
                float movingDownhill;
                // Gravity on a flat normal is a no-op, so even a latched ball stays put.
                Vector3 slid;
                Assert.IsTrue(SupportSurfaceMath.TryApplyRampTangentialGravity(Vector3.zero,
                    Vector3.up, 9.81f * scale, 1f, Dt, MaxSpeed * scale, out slid));
                Assert.AreEqual(0f, slid.magnitude, 0f);
                RunSlope(scale, 0f, 0f, 2f, out start, out distanceX, out movingDownhill);
                Assert.AreEqual(0f, distanceX, 1e-6f);
            }
        }
    }
}
