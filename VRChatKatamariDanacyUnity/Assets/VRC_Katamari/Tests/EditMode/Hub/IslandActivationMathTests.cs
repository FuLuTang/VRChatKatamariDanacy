using NUnit.Framework;
using VRCKatamari.Hub;

namespace VRCKatamari.Tests
{
    /// <summary>The island on/off rule: position first, plus the entry pin and a forced (spectated) level.</summary>
    public class IslandActivationMathTests
    {
        [Test]
        public void NoIslandIsOnWhenNothingAsksForOne()
        {
            for (int i = 0; i < 6; i++)
            {
                Assert.IsFalse(IslandActivationMath.ShouldBeActive(i, -1, -1, -1));
            }
            Assert.AreEqual(0, IslandActivationMath.ActiveCount(6, -1, -1, -1));
        }

        [Test]
        public void ThePlayersIslandIsOnAndOnlyThat()
        {
            for (int i = 0; i < 6; i++)
            {
                Assert.AreEqual(i == 4, IslandActivationMath.ShouldBeActive(i, 4, -1, -1));
            }
            Assert.AreEqual(1, IslandActivationMath.ActiveCount(6, 4, -1, -1));
        }

        [Test]
        public void ThePinHoldsTheStartedIslandWhileThePlayerIsStillInTheRoom()
        {
            Assert.IsTrue(IslandActivationMath.ShouldBeActive(2, -1, 2, -1));
            Assert.AreEqual(1, IslandActivationMath.ActiveCount(6, -1, 2, -1));
        }

        [Test]
        public void ASpectatorForcesTheirIslandOpenFromTheRoom()
        {
            Assert.IsTrue(IslandActivationMath.ShouldBeActive(5, -1, -1, 5));
            Assert.IsFalse(IslandActivationMath.ShouldBeActive(4, -1, -1, 5));
        }

        [Test]
        public void SeveralReasonsCanKeepDifferentIslandsOn()
        {
            Assert.AreEqual(3, IslandActivationMath.ActiveCount(6, 1, 2, 3));
            Assert.AreEqual(1, IslandActivationMath.ActiveCount(6, 1, 1, 1));
        }

        [Test]
        public void OutOfRangeIndexIsNeverOn()
        {
            Assert.IsFalse(IslandActivationMath.ShouldBeActive(-1, -1, -1, -1));
            Assert.IsFalse(IslandActivationMath.ShouldBeActive(7, 0, 1, 2));
        }

        [Test]
        public void PinIsDroppedWhenThePlayerArrivesOrTheTimeRunsOut()
        {
            Assert.IsFalse(IslandActivationMath.ShouldDropPin(-1, -1, true, 5f, 3f));
            Assert.IsTrue(IslandActivationMath.ShouldDropPin(2, 2, true, 1f, 11f), "arrived");
            Assert.IsFalse(IslandActivationMath.ShouldDropPin(2, -1, true, 1f, 11f), "still in the room, time left");
            Assert.IsTrue(IslandActivationMath.ShouldDropPin(2, -1, true, 11f, 11f), "timed out");
            Assert.IsTrue(IslandActivationMath.ShouldDropPin(2, 3, true, 12f, 11f), "in another island and late");
        }

        [Test]
        public void PinStaysWithoutIslandBoxes()
        {
            Assert.IsFalse(IslandActivationMath.ShouldDropPin(2, 2, false, 99f, 11f));
            Assert.IsFalse(IslandActivationMath.ShouldDropPin(2, -1, false, 99f, 11f));
        }

        [Test]
        public void NonFiniteClockExpiresThePin()
        {
            Assert.IsTrue(IslandActivationMath.PinExpired(float.NaN, 5f));
            Assert.IsTrue(IslandActivationMath.PinExpired(1f, float.NaN));
        }

        [Test]
        public void RootListMustMatchTheLevelList()
        {
            Assert.IsTrue(IslandActivationMath.RootsMatchLevels(4, 4));
            Assert.IsFalse(IslandActivationMath.RootsMatchLevels(3, 4));
            Assert.IsFalse(IslandActivationMath.RootsMatchLevels(5, 4));
            Assert.IsTrue(IslandActivationMath.RootsMatchLevels(0, 0));
        }
    }
}
