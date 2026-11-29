using NUnit.Framework;
using VRCKatamari.Story;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// EditMode tests for the story round's clock: the countdown both levels run
    /// (120 s) and the clamps a HUD needs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The clock is the round's own rule, and it has to hold whether or not the optional
    /// result presenter is in the scene: a round that could not time itself without a
    /// grader would put scoring back in the core loop. Nothing here reads a scene or a
    /// motor; the calls take their own time readings.
    /// </para>
    /// <para>
    /// Only the static math class is touched. The time limit defaults to 120 s and a level may
    /// override it (ROUND_RULES section 3 item 2); the edges below are the non-positive or
    /// non-finite inputs the math refuses.
    /// </para>
    /// <para>
    /// The star table lives in StoryStarMath and is tested in StoryStarMathTests; the
    /// round-without-a-presenter claim is in StoryRoundControllerTests.
    /// </para>
    /// </remarks>
    public class StoryRoundMathTests
    {
        [TestCase(0.001f, 1.25f, StoryRoundMath.ClearPending)]
        [TestCase(0f, 1.2499f, StoryRoundMath.ClearFailed)]
        [TestCase(0f, 1.25f, StoryRoundMath.ClearPassed)]
        [TestCase(-0.1f, 1.3f, StoryRoundMath.ClearPassed)]
        public void TypeAUsesOnlyDiameterAtTheBell(float timeLeft, float diameter, int expected)
        {
            Assert.AreEqual(expected, StoryRoundMath.EvaluateClear((int)StoryGoalType.A,
                true, timeLeft, diameter, 1.25f, 100, 10));
        }

        [TestCase(0.001f, 10, StoryRoundMath.ClearPending)]
        [TestCase(0f, 9, StoryRoundMath.ClearFailed)]
        [TestCase(0f, 10, StoryRoundMath.ClearPassed)]
        [TestCase(-0.1f, 11, StoryRoundMath.ClearPassed)]
        public void TypeBUsesOnlyCountAtTheBell(float timeLeft, int count, int expected)
        {
            // 九只即使超过 80 cm 也失败；十只即使低于 80 cm 也过关。
            float diameter = count < 10 ? 0.81f : 0.5f;
            Assert.AreEqual(expected, StoryRoundMath.EvaluateClear((int)StoryGoalType.B,
                true, timeLeft, diameter, 0.8f, count, 10));
        }

        [TestCase(true, 120f)]
        [TestCase(true, 0f)]
        [TestCase(false, 0f)]
        public void TypeFDoesNotSettle(bool validClock, float timeLeft)
        {
            Assert.AreEqual(StoryRoundMath.ClearPending, StoryRoundMath.EvaluateClear((int)StoryGoalType.F,
                validClock, timeLeft, 2f, 1f, 10, 10));
        }

        [TestCase(true, 0f)]
        [TestCase(true, 0.5f)]
        [TestCase(false, 0f)]
        public void TimedVersusRoundNeverGradesClear(bool validClock, float timeLeft)
        {
            Assert.IsTrue(StoryRoundMath.IsSupportedGoal((int)StoryGoalType.V));
            Assert.AreEqual(StoryRoundMath.ClearPending, StoryRoundMath.EvaluateClear((int)StoryGoalType.V,
                validClock, timeLeft, 2f, 1f, 10, 10));
        }

        [Test]
        public void OnlyFreePracticeHasNoClock()
        {
            Assert.IsFalse(StoryRoundMath.HasClock((int)StoryGoalType.F));
            Assert.IsTrue(StoryRoundMath.HasClock((int)StoryGoalType.A));
            Assert.IsTrue(StoryRoundMath.HasClock((int)StoryGoalType.B));
            Assert.IsTrue(StoryRoundMath.HasClock((int)StoryGoalType.V));
            Assert.IsFalse(StoryRoundMath.HasClock((int)StoryGoalType.N));
            Assert.IsFalse(StoryRoundMath.HasClock(-1));
        }

        [Test]
        public void VersusRoundStopsWhenThreeMinutesPass()
        {
            float remaining;
            Assert.IsTrue(StoryRoundMath.TryRemainingSeconds(10f, 10f + 179f, VRCKatamari.Versus.VersusLevelRules.RoundSeconds, out remaining));
            Assert.AreEqual(1f, remaining, 1e-4f);
            Assert.IsTrue(StoryRoundMath.TryRemainingSeconds(10f, 10f + 181f, VRCKatamari.Versus.VersusLevelRules.RoundSeconds, out remaining));
            Assert.AreEqual(0f, remaining, 1e-4f);
        }

        [TestCase(StoryGoalType.N)]
        [TestCase(StoryGoalType.C)]
        [TestCase(StoryGoalType.D)]
        [TestCase(StoryGoalType.E)]
        [TestCase(StoryGoalType.X)]
        public void UnimplementedTypesCannotClear(StoryGoalType type)
        {
            Assert.IsFalse(StoryRoundMath.IsSupportedGoal((int)type));
            Assert.AreEqual(StoryRoundMath.ClearFailed, StoryRoundMath.EvaluateClear((int)type,
                true, 0f, 2f, 1f, 10, 10));
        }

        [Test]
        public void InvalidClockOrThresholdCannotClear()
        {
            Assert.AreEqual(StoryRoundMath.ClearFailed, StoryRoundMath.EvaluateClear((int)StoryGoalType.B,
                false, 0f, 2f, 1f, 10, 10));
            Assert.AreEqual(StoryRoundMath.ClearFailed, StoryRoundMath.EvaluateClear((int)StoryGoalType.B,
                true, 0f, 2f, 1f, 10, 0));
            Assert.AreEqual(StoryRoundMath.ClearFailed, StoryRoundMath.EvaluateClear((int)StoryGoalType.A,
                true, 0f, float.PositiveInfinity, 1f, 10, 10));
        }

        [Test]
        public void RemainingTimeCountsDownAndClampsAtZero()
        {
            float remaining;

            // 120 s limit started at t=100: at t=100 a full limit is left, at t=160
            // exactly half, at t=220 the round is over and reads zero, not -20.
            Assert.IsTrue(StoryRoundMath.TryRemainingSeconds(100f, 100f, 120f, out remaining));
            Assert.AreEqual(120f, remaining, 1e-4f);

            Assert.IsTrue(StoryRoundMath.TryRemainingSeconds(100f, 160f, 120f, out remaining));
            Assert.AreEqual(60f, remaining, 1e-4f);

            Assert.IsTrue(StoryRoundMath.TryRemainingSeconds(100f, 220f, 120f, out remaining));
            Assert.AreEqual(0f, remaining);

            Assert.IsTrue(StoryRoundMath.TryRemainingSeconds(100f, 1000f, 120f, out remaining));
            Assert.AreEqual(0f, remaining);
        }

        [Test]
        public void RemainingTimeNeverReportsMoreThanTheLimit()
        {
            float remaining;

            // A clock read before the round's recorded start (a frame that ran during
            // startup) shows the full limit rather than a value above it.
            Assert.IsTrue(StoryRoundMath.TryRemainingSeconds(100f, 90f, 120f, out remaining));
            Assert.AreEqual(120f, remaining, 1e-4f);
        }

        [Test]
        public void RemainingTimeRefusesInvalidInputs()
        {
            float remaining;

            Assert.IsFalse(StoryRoundMath.TryRemainingSeconds(float.NaN, 0f, 120f, out remaining));
            Assert.IsFalse(StoryRoundMath.TryRemainingSeconds(0f, float.PositiveInfinity, 120f,
                out remaining));
            Assert.IsFalse(StoryRoundMath.TryRemainingSeconds(0f, 0f, float.NaN, out remaining));
            // A zero or negative limit cannot produce a countdown at all.
            Assert.IsFalse(StoryRoundMath.TryRemainingSeconds(0f, 0f, 0f, out remaining));
            Assert.IsFalse(StoryRoundMath.TryRemainingSeconds(0f, 0f, -5f, out remaining));
            Assert.AreEqual(0f, remaining);
        }
    }
}
