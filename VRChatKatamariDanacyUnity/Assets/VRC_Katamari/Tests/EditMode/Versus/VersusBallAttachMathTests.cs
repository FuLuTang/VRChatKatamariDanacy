using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusBallAttachMathTests
    {
        [Test]
        public void TheRemoteCapIsFiveBiggestPlusFiveRecent()
        {
            Assert.That(VersusBallAttachMath.BiggestCap, Is.EqualTo(5));
            Assert.That(VersusBallAttachMath.RecentCap, Is.EqualTo(5));
            Assert.That(VersusBallAttachMath.MaxEntries, Is.EqualTo(10));
        }

        [Test]
        public void RowsMustFitAShort()
        {
            Assert.That(VersusBallAttachMath.RowFits(0), Is.True);
            Assert.That(VersusBallAttachMath.RowFits(797), Is.True);
            Assert.That(VersusBallAttachMath.RowFits(32767), Is.True);
            Assert.That(VersusBallAttachMath.RowFits(32768), Is.False);
            Assert.That(VersusBallAttachMath.RowFits(-1), Is.False);
        }

        [TestCase(0f)]
        [TestCase(0.734f)]
        [TestCase(-1.2f)]
        [TestCase(12.5f)]
        public void PositionRoundTripsWithinAHalfCentimetre(float value)
        {
            float back = VersusBallAttachMath.DequantizePosition(VersusBallAttachMath.QuantizePosition(value));
            Assert.That(back, Is.EqualTo(value).Within(0.0051f));
        }

        [Test]
        public void PositionIsClampedAndNanIsZero()
        {
            Assert.That(VersusBallAttachMath.QuantizePosition(1e9f), Is.EqualTo((short)32767));
            Assert.That(VersusBallAttachMath.QuantizePosition(float.NaN), Is.EqualTo((short)0));
        }

        [Test]
        public void AStandInEdgeIsClampedBetweenTheMinimumAndTheMaximum()
        {
            Assert.That(VersusBallAttachMath.ProxyEdge(0.2f, 0.02f, 3f), Is.EqualTo(0.2f));
            Assert.That(VersusBallAttachMath.ProxyEdge(0.015f, 0.02f, 3f), Is.EqualTo(0.02f), "a coaster is not thinner than the minimum");
            Assert.That(VersusBallAttachMath.ProxyEdge(40f, 0.02f, 3f), Is.EqualTo(3f), "a wrong row cannot draw a wall");
            Assert.That(VersusBallAttachMath.ProxyEdge(float.NaN, 0.02f, 3f), Is.EqualTo(0.02f));
            Assert.That(VersusBallAttachMath.ProxyEdge(float.PositiveInfinity, 0.02f, 3f), Is.EqualTo(0.02f));
        }

        [Test]
        public void AReceiverNeverDrawsMoreThanTheCapOrTheTable()
        {
            Assert.That(VersusBallAttachMath.ShownCount(10, 10), Is.EqualTo(10));
            Assert.That(VersusBallAttachMath.ShownCount(200, 10), Is.EqualTo(10), "a garbled count cannot exceed 5 + 5");
            Assert.That(VersusBallAttachMath.ShownCount(10, 6), Is.EqualTo(6));
            Assert.That(VersusBallAttachMath.ShownCount(-3, 10), Is.EqualTo(0));
            Assert.That(VersusBallAttachMath.ShownCount(4, 10), Is.EqualTo(4));
        }

        [Test]
        public void ChangedRowsAreSpotted()
        {
            short[] sent = { 4, 9, 2, 0, 0, 0, 0, 0, 0, 0 };
            Assert.That(VersusBallAttachMath.RowsChanged(sent, 3, new[] { 4, 9, 2 }, 3), Is.False);
            Assert.That(VersusBallAttachMath.RowsChanged(sent, 3, new[] { 4, 9, 3 }, 3), Is.True);
            Assert.That(VersusBallAttachMath.RowsChanged(sent, 3, new[] { 4, 9 }, 2), Is.True);
            Assert.That(VersusBallAttachMath.RowsChanged(sent, 0, new int[0], 0), Is.False);
            Assert.That(VersusBallAttachMath.RowsChanged(sent, 0, new[] { 1 }, 1), Is.True);
        }
    }
}
