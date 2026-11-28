using NUnit.Framework;
using VRCKatamari.Motion;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// 球速表插值（WLK REROLL+ v20230608 RunParam 与 18 号倍率表）。期望值来自表行与
    /// 「有效 SpeedF ÷ 36 = m/s、整型列插值后截断」的手算：
    /// 300 mm → 54；222 mm → 37；vs_2 1.5 m → 205 × 1.275。
    /// </summary>
    public class WlkRunParamMathTests
    {
        private const int None = WlkRunParamMath.NoAccWeightTable;
        private const int VsTwo = WlkRunParamMath.VsTwoAccWeightTable;

        [TestCase(0.30f, 1.500f)]
        [TestCase(1f, 4.444f)]
        [TestCase(3f, 9.444f)]
        [TestCase(12f, 26.583f)]
        [TestCase(0.222f, 1.028f)]
        [TestCase(0.05f, 0.250f)]
        public void ForwardSpeedMatchesTheTruncatedTableOverThirtySix(float diameterM, float mps)
        {
            Assert.AreEqual(mps, WlkRunParamMath.ForwardSpeedMps(diameterM, None), 0.005f);
        }

        [Test]
        public void VersusTwoStartUsesTheLevelEighteenMultiplier()
        {
            Assert.AreEqual(1.275f, WlkRunParamMath.AccWeight(VsTwo, 1.5f), 1e-5f);
            Assert.AreEqual(7.260f, WlkRunParamMath.ForwardSpeedMps(1.5f, VsTwo), 0.005f);
            Assert.AreEqual(5.694f, WlkRunParamMath.ForwardSpeedMps(1.5f, None), 0.005f);
        }

        [TestCase(0.05f, 1f)]
        [TestCase(0.5f, 1f)]
        [TestCase(1f, 1.4f)]
        [TestCase(3f, 0.9f)]
        [TestCase(5f, 0.7f)]
        [TestCase(10f, 1f)]
        [TestCase(400f, 1f)]
        public void LevelEighteenMultiplierHitsEveryTableRow(float diameterM, float weight)
        {
            Assert.AreEqual(weight, WlkRunParamMath.AccWeight(VsTwo, diameterM), 1e-5f);
            Assert.AreEqual(1f, WlkRunParamMath.AccWeight(None, diameterM), 0f);
        }

        [TestCase(0.05f, 9f)]
        [TestCase(0.2f, 33f)]
        [TestCase(0.5f, 97f)]
        [TestCase(1f, 160f)]
        [TestCase(5f, 463f)]
        [TestCase(30f, 1909f)]
        [TestCase(1000f, 40280f)]
        [TestCase(5000f, 40280f)]
        public void EveryTableRowReturnsItsOwnValueAndLastRowHolds(float diameterM, float speedUnits)
        {
            Assert.AreEqual(speedUnits / 36f, WlkRunParamMath.ForwardSpeedMps(diameterM, None), 1e-3f);
        }

        [TestCase(0.01f)]
        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        public void SmallOrInvalidDiameterReadsTheFirstRow(float diameterM)
        {
            Assert.AreEqual(0.25f, WlkRunParamMath.ForwardSpeedMps(diameterM, None), 1e-5f);
        }

        [Test]
        public void DashAndSideColumnsFollowTheirOwnRows()
        {
            // 300 mm：SpeedD 135、SpeedB/S 22、SpeedF 54（各列插值后截断）。
            Assert.AreEqual(135f / 36f, WlkRunParamMath.DashSpeedMps(0.3f, None), 1e-4f);
            Assert.AreEqual(22f / 54f, WlkRunParamMath.ReverseSpeedRatio(0.3f), 1e-5f);
            Assert.AreEqual(22f / 54f, WlkRunParamMath.LateralSpeedRatio(0.3f), 1e-5f);
            float speed;
            float acceleration;
            WlkRunParamMath.DashRatios(0.3f, out speed, out acceleration);
            Assert.AreEqual(135f / 54f, speed, 1e-5f);
            Assert.AreEqual((4f + 1f / 3f) / 1.1f, acceleration, 1e-5f);
        }

        [Test]
        public void TableLevelMappingNamesVersusTwoOnly()
        {
            Assert.AreEqual(VsTwo, WlkRunParamMath.AccWeightTableForLevel("_ref_wlk_vs2"));
            Assert.AreEqual(None, WlkRunParamMath.AccWeightTableForLevel("_ref_cancer"));
            Assert.AreEqual(None, WlkRunParamMath.AccWeightTableForLevel(null));
        }
    }
}
