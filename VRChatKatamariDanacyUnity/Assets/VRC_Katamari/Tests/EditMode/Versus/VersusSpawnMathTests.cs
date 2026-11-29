using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusSpawnMathTests
    {
        [TestCase(0, 0, 0)]
        [TestCase(1, 0, 1)]
        [TestCase(2, 1, 0)]
        [TestCase(7, 3, 1)]
        [TestCase(8, -1, -1)]
        [TestCase(-1, -1, -1)]
        public void SlotSplitsIntoGroupAndPlayer(int slot, int group, int player)
        {
            Assert.That(VersusSpawnMath.GroupOfSlot(slot), Is.EqualTo(group));
            Assert.That(VersusSpawnMath.PlayerOfSlot(slot), Is.EqualTo(player));
            if (group >= 0) Assert.That(VersusSpawnMath.SlotOf(group, player), Is.EqualTo(slot));
        }

        [Test]
        public void SlotOfRejectsOutOfRange()
        {
            Assert.That(VersusSpawnMath.SlotOf(4, 0), Is.EqualTo(-1));
            Assert.That(VersusSpawnMath.SlotOf(0, 2), Is.EqualTo(-1));
            Assert.That(VersusSpawnMath.SlotOf(-1, 0), Is.EqualTo(-1));
        }

        [TestCase(0, 1)]
        [TestCase(1, 0)]
        [TestCase(4, 5)]
        [TestCase(7, 6)]
        [TestCase(8, -1)]
        public void PartnerIsTheOtherPointOfTheGroup(int slot, int partner)
        {
            Assert.That(VersusSpawnMath.PartnerSlot(slot), Is.EqualTo(partner));
        }

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(2, 1)]
        [TestCase(3, 2)]
        [TestCase(8, 4)]
        [TestCase(20, 4)]
        public void GroupsNeededUsesWholeGroups(int players, int groups)
        {
            Assert.That(VersusSpawnMath.GroupsNeeded(players), Is.EqualTo(groups));
        }

        [Test]
        public void TwoPlayersTakeOneWholeGroup()
        {
            for (int first = 0; first < VersusSpawnMath.GroupCount; first++)
            {
                int a = VersusSpawnMath.SlotForPlayer(0, first);
                int b = VersusSpawnMath.SlotForPlayer(1, first);
                Assert.That(VersusSpawnMath.GroupOfSlot(a), Is.EqualTo(first));
                Assert.That(VersusSpawnMath.PartnerSlot(a), Is.EqualTo(b));
            }
        }

        [Test]
        public void EightPlayersUseEverySlotOnceWhateverTheDraw()
        {
            for (int first = 0; first < VersusSpawnMath.GroupCount; first++)
            {
                bool[] used = new bool[VersusSpawnMath.SlotCount];
                for (int p = 0; p < VersusSpawnMath.SlotCount; p++)
                {
                    int slot = VersusSpawnMath.SlotForPlayer(p, first);
                    Assert.That(slot, Is.InRange(0, VersusSpawnMath.SlotCount - 1));
                    Assert.That(used[slot], Is.False, "slot " + slot + " used twice for draw " + first);
                    used[slot] = true;
                }
            }
        }

        [Test]
        public void GroupsWrapPastTheLastOne()
        {
            // Draw 3: players 0,1 -> group 3; players 2,3 -> group 0.
            Assert.That(VersusSpawnMath.GroupOfSlot(VersusSpawnMath.SlotForPlayer(1, 3)), Is.EqualTo(3));
            Assert.That(VersusSpawnMath.GroupOfSlot(VersusSpawnMath.SlotForPlayer(2, 3)), Is.EqualTo(0));
        }

        [Test]
        public void SlotForPlayerRejectsBadInput()
        {
            Assert.That(VersusSpawnMath.SlotForPlayer(-1, 0), Is.EqualTo(-1));
            Assert.That(VersusSpawnMath.SlotForPlayer(8, 0), Is.EqualTo(-1));
            Assert.That(VersusSpawnMath.SlotForPlayer(0, 4), Is.EqualTo(-1));
        }

        [Test]
        public void CoordinateConversionIsMinusOverHundred()
        {
            Assert.That(VersusSpawnMath.OriginalToMetres(113793.6f), Is.EqualTo(-1137.936f).Within(1e-3f));
            Assert.That(VersusSpawnMath.OriginalToMetres(-1613.6f), Is.EqualTo(16.136f).Within(1e-4f));
            Assert.That(VersusSpawnMath.OriginalToMetres(0f), Is.EqualTo(0f));
        }

        [TestCase(0, 180f)]
        [TestCase(180, 0f)]
        [TestCase(-90, 90f)]
        [TestCase(90, -90f)]
        [TestCase(-1, 179f)]
        [TestCase(36, -144f)]
        public void HeadingAddsAHalfTurnAndWraps(int originalDir, float expected)
        {
            Assert.That(VersusSpawnMath.HeadingDegrees(originalDir), Is.EqualTo(expected).Within(1e-4f));
        }

        [Test]
        public void ConvertedPairFacesEachOther()
        {
            // Two original points on the x axis. Original heading 0 is +z, 90 is +x, so the point
            // at x=+1000 cm looks towards -x with dir 270 and the other looks towards +x with 90.
            float ax = VersusSpawnMath.OriginalToMetres(1000f);
            float bx = VersusSpawnMath.OriginalToMetres(-1000f);
            float az = VersusSpawnMath.OriginalToMetres(0f);
            float ah = VersusSpawnMath.HeadingDegrees(270);
            float bh = VersusSpawnMath.HeadingDegrees(90);
            Assert.That(VersusSpawnMath.FacingCosine(ah, ax, az, bx, az), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(VersusSpawnMath.FacingCosine(bh, bx, az, ax, az), Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void WithoutTheHalfTurnTheyWouldFaceAway()
        {
            float ax = VersusSpawnMath.OriginalToMetres(1000f);
            float bx = VersusSpawnMath.OriginalToMetres(-1000f);
            Assert.That(VersusSpawnMath.FacingCosine(270f, ax, 0f, bx, 0f), Is.EqualTo(-1f).Within(1e-4f));
        }

        [Test]
        public void FacingCosineIsZeroOnTheSpot()
        {
            Assert.That(VersusSpawnMath.FacingCosine(45f, 3f, 4f, 3f, 4f), Is.EqualTo(0f));
        }

        [Test]
        public void MarkerNamesRoundTrip()
        {
            for (int slot = 0; slot < VersusSpawnMath.SlotCount; slot++)
            {
                string name = VersusSpawnMath.SpawnMarkerName(slot);
                int parsed;
                Assert.That(VersusSpawnMath.TryParseSpawnMarkerName(name, out parsed), Is.True, name);
                Assert.That(parsed, Is.EqualTo(slot));
            }
            Assert.That(VersusSpawnMath.SpawnMarkerName(2), Is.EqualTo("VersusSpawn_G1_P0"));
            Assert.That(VersusSpawnMath.SpawnMarkerName(8), Is.Null);
            for (int i = 0; i < VersusAnchorMath.AnchorCount; i++)
            {
                int parsed;
                Assert.That(VersusSpawnMath.TryParseAnchorMarkerName(VersusSpawnMath.AnchorMarkerName(i), out parsed), Is.True);
                Assert.That(parsed, Is.EqualTo(i));
            }
            Assert.That(VersusSpawnMath.AnchorMarkerName(3), Is.EqualTo("VersusAnchor_03"));
        }

        [TestCase("Spawn")]
        [TestCase("VersusSpawn_G4_P0")]
        [TestCase("VersusSpawn_G0_P2")]
        [TestCase("VersusSpawn_G0P0")]
        [TestCase("VersusSpawn_Gx_P0")]
        [TestCase("VersusAnchor_3")]
        [TestCase("VersusAnchor_ab")]
        [TestCase("")]
        [TestCase(null)]
        public void OtherNamesDoNotParse(string name)
        {
            int slot;
            int index;
            Assert.That(VersusSpawnMath.TryParseSpawnMarkerName(name, out slot), Is.False);
            Assert.That(VersusSpawnMath.TryParseAnchorMarkerName(name, out index), Is.False);
        }

        [Test]
        public void SoloStartSlotIsAValidSlot()
        {
            Assert.That(VersusSpawnMath.GroupOfSlot(VersusSpawnMath.SoloStartSlot), Is.GreaterThanOrEqualTo(0));
        }
    }
}
