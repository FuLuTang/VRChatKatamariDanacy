using NUnit.Framework;
using VRCKatamari.Hub;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// EditMode tests for the level-select list's rules: which catalogue entries a scene
    /// offers and how they are renumbered.
    /// </summary>
    public class HubSelectMathTests
    {
        // ------------------------------------------------------------------ compaction

        [Test]
        public void CompactionClosesTheGapLeftByAnUnofferedEntry()
        {
            // Catalogue: level 0 is in the scene, level 1 is not, level 2 is.
            var offered = new[] { true, false, true };
            var source = new int[3];

            int count = HubSelectMath.CompactOffered(offered, source);

            Assert.AreEqual(2, count);
            Assert.AreEqual(0, source[0]);
            Assert.AreEqual(2, source[1]);
            Assert.AreEqual(-1, source[2]);
        }

        [Test]
        public void CompactionOfNothingOfferedIsEmpty()
        {
            var source = new[] { 7, 7 };

            Assert.AreEqual(0, HubSelectMath.CompactOffered(new[] { false, false }, source));
            Assert.AreEqual(-1, source[0]);
            Assert.AreEqual(-1, source[1]);
        }

        [Test]
        public void CompactionKeepsTheCatalogueOrder()
        {
            var source = new int[4];

            int count = HubSelectMath.CompactOffered(new[] { true, true, true, true }, source);

            Assert.AreEqual(4, count);
            for (int i = 0; i < 4; i++) Assert.AreEqual(i, source[i]);
        }

        [Test]
        public void CompactionRefusesMissingOrTooSmallBuffers()
        {
            Assert.AreEqual(0, HubSelectMath.CompactOffered(null, new int[2]));
            Assert.AreEqual(0, HubSelectMath.CompactOffered(new[] { true }, null));
            Assert.AreEqual(0, HubSelectMath.CompactOffered(new[] { true, true }, new int[1]));
        }

        // ------------------------------------------------------------------ ids

        [Test]
        public void UsableIdsAreNonEmptyAndNotJustWhitespace()
        {
            Assert.IsTrue(HubSelectMath.IsUsableId("_ref_cancer"));
            Assert.IsTrue(HubSelectMath.IsUsableId(" a "));
            Assert.IsFalse(HubSelectMath.IsUsableId(null));
            Assert.IsFalse(HubSelectMath.IsUsableId(""));
            Assert.IsFalse(HubSelectMath.IsUsableId("  \t"));
        }

        [Test]
        public void FirstDuplicateIdIsTheSecondOccurrence()
        {
            Assert.AreEqual(-1, HubSelectMath.FirstDuplicateId(new[] { "a", "b", "c" }));
            Assert.AreEqual(2, HubSelectMath.FirstDuplicateId(new[] { "a", "b", "a", "b" }));
            Assert.AreEqual(1, HubSelectMath.FirstDuplicateId(new[] { "x", "x" }));
        }

        [Test]
        public void DuplicateCheckIsCaseSensitiveAndIgnoresUnusableIds()
        {
            // Level ids are directory names; "A" and "a" are two levels.
            Assert.AreEqual(-1, HubSelectMath.FirstDuplicateId(new[] { "A", "a" }));
            Assert.AreEqual(-1, HubSelectMath.FirstDuplicateId(new[] { "", "", null }));
            Assert.AreEqual(-1, HubSelectMath.FirstDuplicateId(null));
            Assert.AreEqual(-1, HubSelectMath.FirstDuplicateId(new string[0]));
        }

        // ------------------------------------------------------------------ world spawn

        [Test]
        public void ALevelImportOwnsTheWorldSpawnOnlyInASceneWithoutAHub()
        {
            // The importer asks this before writing the descriptor's spawns: a scene with a
            // HubSpawn keeps the player in the hub.
            Assert.IsTrue(HubSelectMath.LevelMayOwnWorldSpawn(false));
            Assert.IsFalse(HubSelectMath.LevelMayOwnWorldSpawn(true));
        }
    }
}
