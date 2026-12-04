using NUnit.Framework;
using VRCKatamari.BallLayers;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusBankMathTests
    {
        private const double Go = 1000.0;
        private const float MaxDiameter = 400f;

        // ---- the lit zone -------------------------------------------------------

        [Test]
        public void TheLitZoneChangesEverySixtySecondsFromTheGoTimeAndWrapsAroundTheZones()
        {
            Assert.That(VersusBankMath.ActiveAnchor(Go, Go, 2, 4), Is.EqualTo(2));
            Assert.That(VersusBankMath.ActiveAnchor(Go + 59.9, Go, 2, 4), Is.EqualTo(2));
            Assert.That(VersusBankMath.ActiveAnchor(Go + 60.0, Go, 2, 4), Is.EqualTo(3));
            Assert.That(VersusBankMath.ActiveAnchor(Go + 120.0, Go, 2, 4), Is.EqualTo(0));
            Assert.That(VersusBankMath.ActiveAnchor(Go + 179.9, Go, 2, 4), Is.EqualTo(0));
            Assert.That(VersusBankMath.ActiveAnchor(Go + 180.0, Go, 2, 4), Is.EqualTo(1));
        }

        [Test]
        public void ThreeDifferentZonesAreLitInA180SecondRound()
        {
            var seen = new bool[4];
            for (double t = 0.0; t < 180.0; t += 1.0) seen[VersusBankMath.ActiveAnchor(Go + t, Go, 1, 4)] = true;
            int lit = 0;
            for (int i = 0; i < 4; i++) if (seen[i]) lit++;
            Assert.That(lit, Is.EqualTo(3));
        }

        [Test]
        public void BeforeTheGoTimeTheFirstZoneIsLitAndAMapWithoutZonesLightsNone()
        {
            Assert.That(VersusBankMath.ActiveAnchor(Go - 5.0, Go, 3, 4), Is.EqualTo(3));
            Assert.That(VersusBankMath.ActiveAnchor(Go + 10.0, Go, 0, 0), Is.EqualTo(-1));
        }

        [Test]
        public void TheSecondsLeftCountFrom60ToZeroAndStartAgainAtEveryChange()
        {
            Assert.That(VersusBankMath.AnchorSecondsLeft(Go, Go), Is.EqualTo(60f).Within(0.001f));
            Assert.That(VersusBankMath.AnchorSecondsLeft(Go + 15.0, Go), Is.EqualTo(45f).Within(0.001f));
            Assert.That(VersusBankMath.AnchorSecondsLeft(Go + 59.0, Go), Is.EqualTo(1f).Within(0.001f));
            Assert.That(VersusBankMath.AnchorSecondsLeft(Go + 60.0, Go), Is.EqualTo(60f).Within(0.001f));
            Assert.That(VersusBankMath.AnchorSecondsLeft(Go - 1.0, Go), Is.EqualTo(0f));
        }

        [Test]
        public void AHopForAnUnlitZoneIsRefusedButTheZoneThatJustWentOutStillCountsInsideTheGrace()
        {
            // Lit zone is 3 from Go+60 on; zone 2 went out half a second before.
            double now = Go + 60.3;
            Assert.That(VersusBankMath.AcceptsAnchor(3, now, Go, 2, 4, 0.5), Is.True);
            Assert.That(VersusBankMath.AcceptsAnchor(2, now, Go, 2, 4, 0.5), Is.True);
            Assert.That(VersusBankMath.AcceptsAnchor(2, Go + 61.0, Go, 2, 4, 0.5), Is.False);
            Assert.That(VersusBankMath.AcceptsAnchor(0, now, Go, 2, 4, 0.5), Is.False);
            Assert.That(VersusBankMath.AcceptsAnchor(-1, now, Go, 2, 4, 0.5), Is.False);
            Assert.That(VersusBankMath.AcceptsAnchor(4, now, Go, 2, 4, 0.5), Is.False);
        }

        [Test]
        public void HopsAreHalfASecondApartAndASequenceCountsOnce()
        {
            Assert.That(VersusBankMath.HopIsOnTime(10.0, -1.0, 0.1), Is.True);
            Assert.That(VersusBankMath.HopIsOnTime(10.5, 10.0, 0.1), Is.True);
            Assert.That(VersusBankMath.HopIsOnTime(10.41, 10.0, 0.1), Is.True, "inside the tolerance");
            Assert.That(VersusBankMath.HopIsOnTime(10.3, 10.0, 0.1), Is.False, "too soon");
            Assert.That(VersusBankMath.IsNewSequence(4, 5), Is.True);
            Assert.That(VersusBankMath.IsNewSequence(5, 5), Is.False, "a repeat");
            Assert.That(VersusBankMath.IsNewSequence(5, 3), Is.False, "an old one");
        }

        [Test]
        public void ABallCentreIsInsideAZoneWithinTheRadiusAndTheVerticalReach()
        {
            Assert.That(VersusBankMath.InsideZone(1f, 0.8f, 1f, 0f, 0f, 0f, 3f, 4f), Is.True);
            Assert.That(VersusBankMath.InsideZone(3.1f, 0.8f, 0f, 0f, 0f, 0f, 3f, 4f), Is.False);
            Assert.That(VersusBankMath.InsideZone(0f, 6f, 0f, 0f, 0f, 0f, 3f, 4f), Is.False, "too high (airborne)");
            Assert.That(VersusBankMath.InsideZone(0f, -2f, 0f, 0f, 0f, 0f, 3f, 4f), Is.False, "far below");
        }

        // ---- one hop ----------------------------------------------------------------

        private static void Start(float startDiameter, out long startVolume)
        {
            Assert.That(VersusBankMath.TryStartVolumeMm3(startDiameter, 1f, out startVolume), Is.True);
        }

        private static long GrowthFor(float diameter, long startVolume)
        {
            long growth;
            Assert.That(SizeModelMath.TryConfirmedVolumeMm3ForSemanticDiameter(diameter, startVolume, 1f, out growth), Is.True);
            return growth;
        }

        [TestCase(1.5f)]
        [TestCase(30f)]
        public void AHopTakesOffTenPercentOfTheStartingDiameter(float d0)
        {
            long start;
            Start(d0, out start);
            long growth = GrowthFor(d0 * 1.8f, start);
            long next;
            float before;
            float after;
            int result = VersusBankMath.PlanHop(start, growth, d0, MaxDiameter, 1f, 1f, out next, out before, out after);
            Assert.That(result, Is.EqualTo(VersusBankMath.HopOk));
            Assert.That(before, Is.EqualTo(d0 * 1.8f).Within(d0 * 0.001f));
            Assert.That(after, Is.EqualTo(d0 * 1.7f).Within(d0 * 0.001f));
            Assert.That(next, Is.LessThan(growth));
            Assert.That(VersusBankMath.DiameterOf(start, next, MaxDiameter, 1f, 1f), Is.EqualTo(d0 * 1.7f).Within(d0 * 0.001f));
        }

        [TestCase(1.5f, 4)]
        [TestCase(1.5f, 7)]
        [TestCase(30f, 3)]
        public void HopsRunUntilLessThanOneIsLeftAndThenStop(float d0, int hopsExpected)
        {
            long start;
            Start(d0, out start);
            // A ball that is exactly hopsExpected hops above the start.
            long growth = GrowthFor(d0 * (1f + 0.1f * hopsExpected), start);
            Assert.That(VersusBankMath.RemainingHops(VersusBankMath.DiameterOf(start, growth, MaxDiameter, 1f, 1f), d0),
                Is.EqualTo(hopsExpected));
            int hops = 0;
            for (int guard = 0; guard < 50; guard++)
            {
                long next;
                float before;
                float after;
                int result = VersusBankMath.PlanHop(start, growth, d0, MaxDiameter, 1f, 1f, out next, out before, out after);
                if (result != VersusBankMath.HopOk)
                {
                    Assert.That(result, Is.EqualTo(VersusBankMath.HopTooSmall));
                    Assert.That(next, Is.EqualTo(growth), "a refused hop changes nothing");
                    break;
                }
                hops++;
                growth = next;
            }
            Assert.That(hops, Is.EqualTo(hopsExpected));
            float last = VersusBankMath.DiameterOf(start, growth, MaxDiameter, 1f, 1f);
            Assert.That(last, Is.GreaterThanOrEqualTo(d0 - VersusBankMath.DiameterToleranceM));
            Assert.That(last, Is.LessThan(d0 * 1.1f));
        }

        [Test]
        public void ABallBelowOneHopAboveTheStartCannotHop()
        {
            long start;
            Start(1.5f, out start);
            long next;
            float before;
            float after;
            Assert.That(VersusBankMath.PlanHop(start, 0L, 1.5f, MaxDiameter, 1f, 1f, out next, out before, out after),
                Is.EqualTo(VersusBankMath.HopTooSmall));
            long growth = GrowthFor(1.6f, start);
            Assert.That(VersusBankMath.PlanHop(start, growth, 1.5f, MaxDiameter, 1f, 1f, out next, out before, out after),
                Is.EqualTo(VersusBankMath.HopTooSmall));
            Assert.That(VersusBankMath.RemainingHops(1.6f, 1.5f), Is.EqualTo(0));
        }

        [Test]
        public void BadInputIsRefusedNotGuessed()
        {
            long next;
            float before;
            float after;
            Assert.That(VersusBankMath.PlanHop(0L, 10L, 1.5f, MaxDiameter, 1f, 1f, out next, out before, out after),
                Is.EqualTo(VersusBankMath.HopBadInput));
            Assert.That(VersusBankMath.PlanHop(1000000L, -1L, 1.5f, MaxDiameter, 1f, 1f, out next, out before, out after),
                Is.EqualTo(VersusBankMath.HopBadInput));
            Assert.That(VersusBankMath.PlanHop(1000000L, 5L, 0f, MaxDiameter, 1f, 1f, out next, out before, out after),
                Is.EqualTo(VersusBankMath.HopBadInput));
        }

        [Test]
        public void TheRuleConstantsAreTheDecidedOnes()
        {
            Assert.That(VersusBankMath.HopPoints, Is.EqualTo(10));
            Assert.That(VersusBankMath.HopPercent, Is.EqualTo(10));
            Assert.That(VersusBankMath.HopIntervalSeconds, Is.EqualTo(0.5f));
            Assert.That(VersusBankMath.AnchorSeconds, Is.EqualTo(60.0));
            Assert.That(VersusBankMath.HopStepM(1.5f), Is.EqualTo(0.15f).Within(1e-6f));
        }
    }
}
