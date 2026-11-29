using NUnit.Framework;
using VRCKatamari.Pickup;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// EditMode tests for <see cref="PropCollisionOwnerMath"/>: who owns the collision of an
    /// absorb-proof pickup prop - its own runtime proxy or the static twin boxes the level
    /// authored for the same id. Pure decisions on counts; the host wiring (the arena's
    /// registration records, the prop scan) needs a scene and is on the Unity operator's list.
    /// </summary>
    public class PropCollisionOwnerMathTests
    {
        [Test]
        public void ANormalPropWithNoTwinKeepsItsOwnProxy()
        {
            int owner = PropCollisionOwnerMath.Decide(false, 0, 0);
            Assert.AreEqual(PropCollisionOwnerMath.OwnerPropNoTwin, owner);
            Assert.IsTrue(PropCollisionOwnerMath.PropSubmitsCollision(owner));
            Assert.IsFalse(PropCollisionOwnerMath.IsRegistrationGap(owner));
        }

        [Test]
        public void ALaundryRackWithAllFourTwinBoxesLiveSubmitsNoOwnSolid()
        {
            int owner = PropCollisionOwnerMath.Decide(false, 4, 4);
            Assert.AreEqual(PropCollisionOwnerMath.OwnerTwinSolid, owner);
            Assert.IsFalse(PropCollisionOwnerMath.PropSubmitsCollision(owner));
            Assert.IsFalse(PropCollisionOwnerMath.IsRegistrationGap(owner));
        }

        [Test]
        public void ARolledUpPropsTwinsAreAllRemovedSoTheDecisionNoLongerOwnsThem()
        {
            // 4 authored, 0 live (RemoveSolidsOf took them out). The row is attached by then
            // and never reaches this decision; if it did, the prop must not hide a gap.
            int owner = PropCollisionOwnerMath.Decide(false, 4, 0);
            Assert.AreEqual(PropCollisionOwnerMath.OwnerPropTwinIncomplete, owner);
            Assert.IsTrue(PropCollisionOwnerMath.PropSubmitsCollision(owner));
        }

        [Test]
        public void AFieldResetPutsTheTwinsBackAndTheTwinOwnsAgain()
        {
            Assert.AreEqual(PropCollisionOwnerMath.OwnerPropTwinIncomplete,
                PropCollisionOwnerMath.Decide(false, 4, 0));
            Assert.AreEqual(PropCollisionOwnerMath.OwnerTwinSolid,
                PropCollisionOwnerMath.Decide(false, 4, 4));
        }

        [Test]
        public void APartiallyRegisteredTwinKeepsTheProxyAndIsAGap()
        {
            for (int live = 0; live < 4; live++)
            {
                int owner = PropCollisionOwnerMath.Decide(false, 4, live);
                Assert.AreEqual(PropCollisionOwnerMath.OwnerPropTwinIncomplete, owner, "live=" + live);
                Assert.IsTrue(PropCollisionOwnerMath.PropSubmitsCollision(owner));
                Assert.IsTrue(PropCollisionOwnerMath.IsRegistrationGap(owner));
            }
        }

        [Test]
        public void ASingleBoxTwinOwnsOnlyWhenThatBoxIsLive()
        {
            Assert.AreEqual(PropCollisionOwnerMath.OwnerTwinSolid, PropCollisionOwnerMath.Decide(false, 1, 1));
            Assert.AreEqual(PropCollisionOwnerMath.OwnerPropTwinIncomplete, PropCollisionOwnerMath.Decide(false, 1, 0));
        }

        [Test]
        public void AMobilePropKeepsItsOwnProxyBecauseTheStaticTwinDoesNotFollowIt()
        {
            int owner = PropCollisionOwnerMath.Decide(true, 2, 2);
            Assert.AreEqual(PropCollisionOwnerMath.OwnerPropMobile, owner);
            Assert.IsTrue(PropCollisionOwnerMath.PropSubmitsCollision(owner));
            Assert.IsFalse(PropCollisionOwnerMath.IsRegistrationGap(owner));
        }

        [Test]
        public void NegativeLiveCountIsTreatedAsIncomplete()
        {
            Assert.AreEqual(PropCollisionOwnerMath.OwnerPropTwinIncomplete,
                PropCollisionOwnerMath.Decide(false, 2, -1));
        }

        [Test]
        public void NegativeAuthoredCountMeansNoTwin()
        {
            Assert.AreEqual(PropCollisionOwnerMath.OwnerPropNoTwin, PropCollisionOwnerMath.Decide(false, -3, 5));
        }
    }
}
