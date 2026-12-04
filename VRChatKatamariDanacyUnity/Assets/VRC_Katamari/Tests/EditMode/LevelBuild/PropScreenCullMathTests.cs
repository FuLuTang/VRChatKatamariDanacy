using System;
using System.Reflection;
using NUnit.Framework;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// EditMode tests for <c>PropScreenCullMath</c>: which props get a one-level LODGroup
    /// and where it culls. Reached by reflection (this assembly does not reference the Editor
    /// code). The component pass (<c>PropScreenCull</c>) needs a scene and is covered by the
    /// Unity operator's check; these pin the numbers it writes.
    /// </summary>
    public class PropScreenCullMathTests
    {
        private static readonly Type Math = FindMath();

        private static Type FindMath()
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type type = assembly.GetType("VRCKatamari.Editor.LevelBuild.PropScreenCullMath");
                if (type != null) return type;
            }
            return null;
        }

        private static float Const(string name)
        {
            Assert.IsNotNull(Math, "PropScreenCullMath not found");
            return (float)Math.GetField(name).GetRawConstantValue();
        }

        private static bool TryCullHeight(float edge, out float height)
        {
            Assert.IsNotNull(Math, "PropScreenCullMath not found");
            object[] args = { edge, 0f };
            bool ok = (bool)Math.GetMethod("TryCullHeight").Invoke(null, args);
            height = (float)args[1];
            return ok;
        }

        private static bool IsUpToDate(int levels, float current, float wanted, bool same)
        {
            return (bool)Math.GetMethod("IsUpToDate").Invoke(null, new object[] { levels, current, wanted, same });
        }

        private static bool IsOwnGroup(int levels)
        {
            return (bool)Math.GetMethod("IsOwnGroup").Invoke(null, new object[] { levels });
        }

        [TestCase(0.02f)]
        [TestCase(0.1f)]
        [TestCase(0.5f)]
        public void SmallPropsAreCulledBelowOnePercentOfTheScreen(float edge)
        {
            float height;
            Assert.IsTrue(TryCullHeight(edge, out height));
            Assert.AreEqual(0.01f, height, 1e-6f);
        }

        [Test]
        public void CullHeightFallsLinearlyToHalfAtTheLargestCullableSize()
        {
            float height;
            Assert.IsTrue(TryCullHeight(Const("MaxCullableSizeM"), out height));
            Assert.AreEqual(0.005f, height, 1e-6f);
            Assert.IsTrue(TryCullHeight(1.25f, out height));
            Assert.AreEqual(0.0075f, height, 1e-6f);
        }

        [Test]
        public void CullHeightNeverRisesWithSize()
        {
            float previous = float.MaxValue;
            for (float edge = 0.01f; edge <= 2f; edge += 0.01f)
            {
                float height;
                Assert.IsTrue(TryCullHeight(edge, out height), "edge " + edge);
                Assert.LessOrEqual(height, previous + 1e-7f, "edge " + edge);
                Assert.Greater(height, 0f);
                previous = height;
            }
        }

        [TestCase(2.01f)]
        [TestCase(30f)]
        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void BigOrUnmeasurablePropsGetNoGroup(float edge)
        {
            float height;
            Assert.IsFalse(TryCullHeight(edge, out height));
            Assert.AreEqual(0f, height);
        }

        [Test]
        public void AnExistingGroupIsUpToDateOnlyWhenLevelCountHeightAndRenderersAllMatch()
        {
            Assert.IsTrue(IsUpToDate(1, 0.01f, 0.01f, true));
            Assert.IsTrue(IsUpToDate(1, 0.01005f, 0.01f, true), "within tolerance");
            Assert.IsFalse(IsUpToDate(1, 0.0108f, 0.01f, true), "height moved");
            Assert.IsFalse(IsUpToDate(1, 0.01f, 0.01f, false), "renderer set changed");
            Assert.IsFalse(IsUpToDate(2, 0.01f, 0.01f, true), "two levels is not ours");
            Assert.IsFalse(IsUpToDate(0, 0.01f, 0.01f, true));
        }

        [Test]
        public void OnlyGroupsWithAtMostOneLevelAreOurs()
        {
            Assert.IsTrue(IsOwnGroup(0));
            Assert.IsTrue(IsOwnGroup(1));
            Assert.IsFalse(IsOwnGroup(2));
            Assert.IsFalse(IsOwnGroup(4));
        }
    }
}
