using NUnit.Framework;
using UnityEngine;
using VRCKatamari.Hub;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// Which island a point is in: box test with margins, hysteresis against boundary flicker,
    /// teleports that ignore the stay band, and the probe point (ball while riding).
    /// </summary>
    public class IslandPresenceMathTests
    {
        // Island 0 at the origin (60 x 40 m, y 0..10), island 1 1200 m east, hub room far away.
        private static readonly Vector3[] Centers =
        {
            new Vector3(0f, 5f, 0f),
            new Vector3(1200f, 5f, 0f),
        };

        private static readonly Vector3[] Halves =
        {
            new Vector3(30f, 5f, 20f),
            new Vector3(30f, 5f, 20f),
        };

        private const float Enter = 25f;
        private const float Stay = 100f;
        private const float Vertical = 200f;

        private static int Resolve(Vector3 p, int current)
        {
            return IslandPresenceMath.Resolve(p, Centers, Halves, 2, current, Enter, Stay, Vertical);
        }

        [Test]
        public void ContainsUsesHalfExtentsAndMargins()
        {
            Vector3 c = Centers[0];
            Vector3 h = Halves[0];
            Assert.IsTrue(IslandPresenceMath.Contains(new Vector3(29f, 5f, 19f), c, h, 0f, 0f));
            Assert.IsFalse(IslandPresenceMath.Contains(new Vector3(31f, 5f, 0f), c, h, 0f, 0f));
            Assert.IsTrue(IslandPresenceMath.Contains(new Vector3(31f, 5f, 0f), c, h, 2f, 0f));
            Assert.IsFalse(IslandPresenceMath.Contains(new Vector3(0f, 11f, 0f), c, h, 0f, 0f));
            Assert.IsTrue(IslandPresenceMath.Contains(new Vector3(0f, 11f, 0f), c, h, 0f, 2f));
        }

        [Test]
        public void NegativeMarginsAndExtentsAreTreatedAsZero()
        {
            Assert.IsTrue(IslandPresenceMath.Contains(new Vector3(30f, 5f, 0f), Centers[0], Halves[0], -50f, -50f));
            Assert.IsFalse(IslandPresenceMath.Contains(new Vector3(1f, 5f, 0f), Centers[0], new Vector3(-5f, 5f, 20f), 0f, 0f));
        }

        [Test]
        public void NonFiniteInputIsNeverInside()
        {
            Assert.IsFalse(IslandPresenceMath.Contains(new Vector3(float.NaN, 0f, 0f), Centers[0], Halves[0], 100f, 100f));
            Assert.IsFalse(IslandPresenceMath.Contains(Vector3.zero, Centers[0], new Vector3(float.PositiveInfinity, 1f, 1f), 0f, 0f));
            Assert.AreEqual(IslandPresenceMath.None, Resolve(new Vector3(float.NaN, 5f, 0f), 0));
        }

        [Test]
        public void TheRoomIsNoIsland()
        {
            Assert.AreEqual(IslandPresenceMath.None, Resolve(new Vector3(600f, 0.2f, 0.8f), -1));
            Assert.AreEqual(IslandPresenceMath.None, Resolve(new Vector3(600f, 0.2f, 0.8f), 0));
        }

        [Test]
        public void StandingInAnIslandOpensIt()
        {
            Assert.AreEqual(0, Resolve(new Vector3(5f, 6f, 5f), -1));
            Assert.AreEqual(1, Resolve(new Vector3(1210f, 6f, -5f), -1));
        }

        [Test]
        public void EnterMarginOpensAnIslandJustBeforeTheEdge()
        {
            // 30 + 25 = 55 m from the centre in X is the enter limit.
            Assert.AreEqual(0, Resolve(new Vector3(54f, 5f, 0f), -1));
            Assert.AreEqual(IslandPresenceMath.None, Resolve(new Vector3(56f, 5f, 0f), -1));
        }

        [Test]
        public void StayBandKeepsAnOpenIslandAgainstEdgeJitter()
        {
            // 56 m is outside the enter box, inside the stay band (30 + 100): already open stays open.
            Assert.AreEqual(0, Resolve(new Vector3(56f, 5f, 0f), 0));
            Assert.AreEqual(0, Resolve(new Vector3(129f, 5f, 0f), 0));
            Assert.AreEqual(IslandPresenceMath.None, Resolve(new Vector3(131f, 5f, 0f), 0));
        }

        [Test]
        public void WalkingOutAndBackAcrossTheEdgeDoesNotFlicker()
        {
            // A path that oscillates around the enter limit (55 m) must change state at most
            // once: open when first inside, then stay open through the whole oscillation.
            int current = -1;
            int changes = 0;
            float[] xs = { 50f, 54f, 56f, 54f, 57f, 55.5f, 53f, 58f, 54.9f, 56f };
            for (int i = 0; i < xs.Length; i++)
            {
                int next = Resolve(new Vector3(xs[i], 5f, 0f), current);
                if (next != current) changes++;
                current = next;
            }
            Assert.AreEqual(1, changes);
            Assert.AreEqual(0, current);
        }

        [Test]
        public void FallingOffTheIslandKeepsItOpenUntilFarBelow()
        {
            Assert.AreEqual(0, Resolve(new Vector3(0f, -100f, 0f), 0));
            Assert.AreEqual(IslandPresenceMath.None, Resolve(new Vector3(0f, -300f, 0f), 0));
        }

        [Test]
        public void OverlappingBoxesPickTheNearerCentre()
        {
            var centers = new[] { new Vector3(0f, 5f, 0f), new Vector3(70f, 5f, 0f) };
            var halves = new[] { new Vector3(30f, 5f, 20f), new Vector3(30f, 5f, 20f) };
            int near0 = IslandPresenceMath.Resolve(new Vector3(30f, 5f, 0f), centers, halves, 2, -1, 25f, 100f, 200f);
            int near1 = IslandPresenceMath.Resolve(new Vector3(45f, 5f, 0f), centers, halves, 2, -1, 25f, 100f, 200f);
            Assert.AreEqual(0, near0);
            Assert.AreEqual(1, near1);
        }

        [Test]
        public void StayMarginBelowEnterMarginIsRaisedToIt()
        {
            int r = IslandPresenceMath.Resolve(new Vector3(54f, 5f, 0f), Centers, Halves, 2, 0, 25f, 0f, 200f);
            Assert.AreEqual(0, r);
        }

        [Test]
        public void MissingOrShortTablesGiveNone()
        {
            Assert.AreEqual(IslandPresenceMath.None, IslandPresenceMath.Resolve(Vector3.zero, null, Halves, 2, -1, Enter, Stay, Vertical));
            Assert.AreEqual(IslandPresenceMath.None, IslandPresenceMath.Resolve(Vector3.zero, Centers, null, 2, -1, Enter, Stay, Vertical));
            Assert.AreEqual(IslandPresenceMath.None, IslandPresenceMath.Resolve(Vector3.zero, Centers, Halves, 0, -1, Enter, Stay, Vertical));
            // count larger than the arrays is clamped to the shorter one
            Assert.AreEqual(1, IslandPresenceMath.Resolve(new Vector3(1200f, 5f, 0f), Centers, Halves, 9, -1, Enter, Stay, Vertical));
        }

        [Test]
        public void CurrentOutOfRangeIsIgnored()
        {
            Assert.AreEqual(0, Resolve(new Vector3(0f, 5f, 0f), 7));
            Assert.AreEqual(IslandPresenceMath.None, Resolve(new Vector3(600f, 5f, 0f), 7));
        }

        [Test]
        public void ATeleportDoesNotCarryTheOldIslandAcrossTheStayBand()
        {
            Vector3 before = new Vector3(0f, 5f, 0f);
            // Respawn-style jump to a point inside island 0's stay band but outside its enter box.
            Vector3 after = new Vector3(100f, 5f, 0f);
            int current = IslandPresenceMath.CurrentForResolve(0, true, before, after, 50f);
            Assert.AreEqual(IslandPresenceMath.None, current);
            Assert.AreEqual(IslandPresenceMath.None, Resolve(after, current));
            // The same move taken slowly (below the jump threshold) keeps the island open.
            Vector3 step = new Vector3(40f, 5f, 0f);
            Assert.AreEqual(0, IslandPresenceMath.CurrentForResolve(0, true, before, step, 50f));
        }

        [Test]
        public void TeleportFromTheRoomIntoAnIslandOpensItAtOnce()
        {
            Vector3 room = new Vector3(600f, 0.2f, 0.8f);
            Vector3 start = new Vector3(1205f, 6f, 2f);
            int current = IslandPresenceMath.CurrentForResolve(IslandPresenceMath.None, true, room, start, 50f);
            Assert.AreEqual(1, Resolve(start, current));
        }

        [Test]
        public void TeleportBetweenIslandsSwitchesDirectly()
        {
            Vector3 a = new Vector3(0f, 6f, 0f);
            Vector3 b = new Vector3(1200f, 6f, 0f);
            int current = IslandPresenceMath.CurrentForResolve(0, true, a, b, 50f);
            Assert.AreEqual(1, Resolve(b, current));
        }

        [Test]
        public void FirstReadHasNoPreviousAnswer()
        {
            Assert.AreEqual(IslandPresenceMath.None,
                IslandPresenceMath.CurrentForResolve(0, false, Vector3.zero, Vector3.zero, 50f));
        }

        [Test]
        public void UnmeasurableMovesCountAsJumps()
        {
            Assert.IsTrue(IslandPresenceMath.IsJump(new Vector3(float.NaN, 0f, 0f), Vector3.zero, 50f));
            Assert.IsTrue(IslandPresenceMath.IsJump(Vector3.zero, new Vector3(0f, float.PositiveInfinity, 0f), 50f));
            Assert.IsFalse(IslandPresenceMath.IsJump(Vector3.zero, new Vector3(10f, 0f, 10f), 50f));
            Assert.IsTrue(IslandPresenceMath.IsJump(Vector3.zero, new Vector3(1200f, 0f, 0f), 50f));
        }

        [Test]
        public void TheBallIsTheProbeWhileRiding()
        {
            Vector3 ball = new Vector3(1200f, 6f, 0f);
            Vector3 player = new Vector3(600f, 0.2f, 0.8f);
            Assert.AreEqual(ball, IslandPresenceMath.ProbePoint(true, ball, player));
            Assert.AreEqual(player, IslandPresenceMath.ProbePoint(false, ball, player));
            Assert.AreEqual(player, IslandPresenceMath.ProbePoint(true, new Vector3(float.NaN, 0f, 0f), player));
        }

        [Test]
        public void SpectatorForcingAndPositionCombine()
        {
            // A spectator in the room (no island by position) with island 1 forced: only island 1 is on.
            int presence = Resolve(new Vector3(600f, 0.2f, 0.8f), -1);
            Assert.AreEqual(1, IslandActivationMath.ActiveCount(2, presence, -1, 1));
            Assert.IsTrue(IslandActivationMath.ShouldBeActive(1, presence, -1, 1));
            Assert.IsFalse(IslandActivationMath.ShouldBeActive(0, presence, -1, 1));
        }

        [Test]
        public void StayMarginMustFitBetweenIslands()
        {
            Assert.IsTrue(IslandPresenceMath.MarginsFitGap(1000f, IslandPresenceMath.DefaultStayMarginM));
            Assert.IsFalse(IslandPresenceMath.MarginsFitGap(150f, IslandPresenceMath.DefaultStayMarginM));
        }
    }
}
