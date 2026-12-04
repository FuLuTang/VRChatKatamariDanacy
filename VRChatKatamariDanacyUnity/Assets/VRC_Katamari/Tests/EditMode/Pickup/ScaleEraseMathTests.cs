using NUnit.Framework;
using UnityEngine;
using VRCKatamari.Pickup;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// EditMode tests for <see cref="ScaleEraseMath"/>: the first game's "the ball outgrew it, so
    /// off-screen small props are deleted" rule (We Love Katamari REROLL+ gYm_CoreMakeCurrentSize
    /// and Game_Mono.sSize). Pure maths, no scene.
    /// </summary>
    public class ScaleEraseMathTests
    {
        // --- erase diameter -------------------------------------------------

        [TestCase(2000, 1000, 200)]
        [TestCase(2000, 1500, 300)]
        [TestCase(2000, 5000, 1000)]
        [TestCase(333, 1000, 33)]      // truncates like the original's float convert
        [TestCase(9, 1000, 0)]
        [TestCase(0, 1000, 0)]
        [TestCase(-5, 1000, 0)]
        [TestCase(2000, 0, 0)]
        [TestCase(2000, -1, 0)]
        public void EraseDiameterIsTheTruncatedShareOfTheBall(int ballMm, int param, int expected)
        {
            Assert.AreEqual(expected, ScaleEraseMath.EraseDiameterMm(ballMm, param));
        }

        [Test]
        public void EraseDiameterGrowsMonotonicallyWithTheBall()
        {
            int previous = 0;
            for (int ball = 0; ball <= 2200; ball += 7)
            {
                int erase = ScaleEraseMath.EraseDiameterMm(ball, ScaleEraseMath.DefaultParam);
                Assert.GreaterOrEqual(erase, previous, "ball " + ball);
                previous = erase;
            }
        }

        [Test]
        public void HugeParameterAndBallDoNotOverflow()
        {
            Assert.AreEqual(2200 * 10, ScaleEraseMath.EraseDiameterMm(2200, int.MaxValue));
            Assert.AreEqual(2200 * 10, ScaleEraseMath.EraseDiameterMm(2200, ScaleEraseMath.MaxParam));
            Assert.GreaterOrEqual(ScaleEraseMath.EraseDiameterMm(int.MaxValue, ScaleEraseMath.MaxParam), 0);
        }

        // --- debug ball diameter --------------------------------------------

        [Test]
        public void DebugOverrideReplacesTheRealDiameterOnlyWhenPositiveAndFinite()
        {
            Assert.AreEqual(0.8f, ScaleEraseMath.ResolveBallDiameterM(0.233f, 0.8f), 1e-6f);
            Assert.AreEqual(0.233f, ScaleEraseMath.ResolveBallDiameterM(0.233f, 0f), 1e-6f, "0 = off");
            Assert.AreEqual(0.233f, ScaleEraseMath.ResolveBallDiameterM(0.233f, -1f), 1e-6f);
            Assert.AreEqual(0.233f, ScaleEraseMath.ResolveBallDiameterM(0.233f, float.NaN), 1e-6f);
            Assert.AreEqual(0.233f, ScaleEraseMath.ResolveBallDiameterM(0.233f, float.PositiveInfinity), 1e-6f);
        }

        [Test]
        public void DebugEightyCentimetreBallGivesAnEraseDiameterOf80Mm()
        {
            float ball = ScaleEraseMath.ResolveBallDiameterM(0.233f, 0.8f);
            Assert.AreEqual(80, ScaleEraseMath.EraseDiameterMm((int)(ball * 1000f + 0.5f), ScaleEraseMath.DefaultParam));
        }

        // --- the size rule --------------------------------------------------

        [Test]
        public void ErasableWhenPickupSizeIsAtMostTheEraseDiameter()
        {
            Assert.IsTrue(ScaleEraseMath.IsErasable(199f, 200, false));
            Assert.IsTrue(ScaleEraseMath.IsErasable(200f, 200, false), "equal is erased, like >= in the original");
            Assert.IsFalse(ScaleEraseMath.IsErasable(201f, 200, false));
        }

        [Test]
        public void ExemptRowsAreNeverErasedWhateverTheirSize()
        {
            Assert.IsFalse(ScaleEraseMath.IsErasable(1f, 200, true));
            Assert.IsFalse(ScaleEraseMath.IsErasable(0f, 1000000, true));
        }

        [Test]
        public void NothingIsErasedWithoutAnEraseDiameterOrWithAnInvalidRequirement()
        {
            Assert.IsFalse(ScaleEraseMath.IsErasable(0f, 0, false));
            Assert.IsFalse(ScaleEraseMath.IsErasable(5f, -3, false));
            Assert.IsFalse(ScaleEraseMath.IsErasable(-1f, 200, false), "invalid requirement (-1) is not small");
            Assert.IsFalse(ScaleEraseMath.IsErasable(float.NaN, 200, false));
            Assert.IsFalse(ScaleEraseMath.IsErasable(float.PositiveInfinity, 200, false));
        }

        // --- off-screen test ------------------------------------------------

        private static readonly Vector3 Eye = new Vector3(0f, 2f, 0f);
        private static readonly Vector3 Forward = new Vector3(0f, 0f, 1f);

        [Test]
        public void SphereStraightAheadIsInsideTheView()
        {
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, Forward, new Vector3(0f, 2f, 10f), 0.2f, 80f));
        }

        [Test]
        public void SphereBehindTheViewerIsOutside()
        {
            Assert.IsTrue(ScaleEraseMath.IsOutsideView(Eye, Forward, new Vector3(0f, 2f, -10f), 0.2f, 80f));
        }

        [Test]
        public void ConeEdgeIsDecidedByHalfAnglePlusTheSphereAngularRadius()
        {
            // 80 degrees to the side at 10 m, tiny sphere: at the edge, just inside / just outside.
            Vector3 at79 = Eye + new Vector3(Mathf.Sin(79f * Mathf.Deg2Rad), 0f, Mathf.Cos(79f * Mathf.Deg2Rad)) * 10f;
            Vector3 at82 = Eye + new Vector3(Mathf.Sin(82f * Mathf.Deg2Rad), 0f, Mathf.Cos(82f * Mathf.Deg2Rad)) * 10f;
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, Forward, at79, 0.01f, 80f));
            Assert.IsTrue(ScaleEraseMath.IsOutsideView(Eye, Forward, at82, 0.01f, 80f));
            // A sphere with a 1 m radius at 10 m subtends ~5.7 degrees: 82 degrees is now reached.
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, Forward, at82, 1f, 80f));
        }

        [Test]
        public void ViewerInsideTheSphereSeesIt()
        {
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, Forward, Eye + new Vector3(0f, 0f, -0.3f), 0.5f, 80f));
        }

        [Test]
        public void ConeOfOneEightyDegreesOrMoreCoversEverything()
        {
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, Forward, new Vector3(0f, 2f, -10f), 0.2f, 180f));
        }

        [Test]
        public void NonFiniteInputsKeepTheProp()
        {
            Vector3 behind = new Vector3(0f, 2f, -10f);
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(new Vector3(float.NaN, 0f, 0f), Forward, behind, 0.2f, 80f));
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, new Vector3(0f, float.NaN, 1f), behind, 0.2f, 80f));
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, Forward, new Vector3(0f, 0f, float.PositiveInfinity), 0.2f, 80f));
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, Forward, behind, float.NaN, 80f));
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, Forward, behind, 0.2f, float.NaN));
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, Vector3.zero, behind, 0.2f, 80f), "no view direction");
        }

        [Test]
        public void ForwardNeedNotBeNormalised()
        {
            Vector3 stretched = new Vector3(0f, 0f, 7f);
            Assert.IsFalse(ScaleEraseMath.IsOutsideView(Eye, stretched, new Vector3(0f, 2f, 10f), 0.2f, 80f));
            Assert.IsTrue(ScaleEraseMath.IsOutsideView(Eye, stretched, new Vector3(0f, 2f, -10f), 0.2f, 80f));
        }

        // --- exemptions -----------------------------------------------------

        [Test]
        public void StackRelatedRowsAreMarkedOnBothEnds()
        {
            // row 2 stands on row 0; row 3 stands on row 2; rows 1 and 4 are free.
            int[] parent = { -1, -1, 0, 2, -1 };
            bool[] related = new bool[5];
            int count = ScaleEraseMath.MarkRelatedRows(parent, 5, related);
            Assert.AreEqual(3, count);
            Assert.IsTrue(related[0]);
            Assert.IsFalse(related[1]);
            Assert.IsTrue(related[2]);
            Assert.IsTrue(related[3]);
            Assert.IsFalse(related[4]);
        }

        [Test]
        public void ParentColumnProblemsMarkNothingExtra()
        {
            bool[] related = { true, true, true };
            Assert.AreEqual(0, ScaleEraseMath.MarkRelatedRows(null, 3, related), "no column: nothing related");
            Assert.IsFalse(related[0], "the output is cleared first");
            Assert.AreEqual(0, ScaleEraseMath.MarkRelatedRows(new[] { -1, 9, -2 }, 3, related), "out-of-range parents are ignored");
            int[] shortColumn = { 1 };
            Assert.AreEqual(2, ScaleEraseMath.MarkRelatedRows(shortColumn, 3, related));
            Assert.IsFalse(related[2], "a row past the short column is not related");
        }

        [Test]
        public void ObjectiveRowsAreTheOnesWithAnObjectiveLabel()
        {
            string[] column = { "crab", "", null, "crab" };
            Assert.IsTrue(ScaleEraseMath.IsObjectiveRow(column, 0));
            Assert.IsFalse(ScaleEraseMath.IsObjectiveRow(column, 1));
            Assert.IsFalse(ScaleEraseMath.IsObjectiveRow(column, 2));
            Assert.IsTrue(ScaleEraseMath.IsObjectiveRow(column, 3));
            Assert.IsFalse(ScaleEraseMath.IsObjectiveRow(column, 4), "past the column");
            Assert.IsFalse(ScaleEraseMath.IsObjectiveRow(column, -1));
            Assert.IsFalse(ScaleEraseMath.IsObjectiveRow(null, 0), "no column counts nothing here");
        }

        // --- per-frame limits -----------------------------------------------

        [Test]
        public void AtMostFourErasesPerFrame()
        {
            Assert.AreEqual(4, ScaleEraseMath.MaxErasesPerFrame);
            for (int done = 0; done < 4; done++) Assert.IsTrue(ScaleEraseMath.CanEraseMore(done), "after " + done);
            Assert.IsFalse(ScaleEraseMath.CanEraseMore(4));
            Assert.IsFalse(ScaleEraseMath.CanEraseMore(9));
        }

        [Test]
        public void SweepVisitsEveryRowOnceAndWraps()
        {
            const int rowCount = 130;
            int[] visits = new int[rowCount];
            int cursor = 0;
            int frames = 0;
            int visited = 0;
            while (visited < rowCount)
            {
                int rows = ScaleEraseMath.RowsToCheck(rowCount);
                Assert.LessOrEqual(rows, ScaleEraseMath.RowsPerFrame);
                for (int n = 0; n < rows && visited < rowCount; n++)
                {
                    visits[cursor] = visits[cursor] + 1;
                    cursor = ScaleEraseMath.NextCursor(cursor, rowCount);
                    visited = visited + 1;
                }
                frames = frames + 1;
            }
            for (int i = 0; i < rowCount; i++) Assert.AreEqual(1, visits[i], "row " + i);
            Assert.AreEqual(0, cursor, "wrapped after a full pass");
            Assert.AreEqual(3, frames);
        }

        [Test]
        public void SweepHelpersHandleEmptyAndSmallFields()
        {
            Assert.AreEqual(0, ScaleEraseMath.RowsToCheck(0));
            Assert.AreEqual(0, ScaleEraseMath.RowsToCheck(-4));
            Assert.AreEqual(5, ScaleEraseMath.RowsToCheck(5));
            Assert.AreEqual(0, ScaleEraseMath.NextCursor(3, 0));
            Assert.AreEqual(0, ScaleEraseMath.NextCursor(4, 5));
            Assert.AreEqual(0, ScaleEraseMath.NextCursor(int.MaxValue, int.MaxValue));
        }

        // --- a worked case --------------------------------------------------

        [Test]
        public void EightyCentimetreBallWithTheDefaultParameterErasesPropsUpTo80Mm()
        {
            // The Cancer goal size: parameter 1000 -> 80 mm erase diameter; Req 80 mm goes, 81 stays.
            int erase = ScaleEraseMath.EraseDiameterMm(800, ScaleEraseMath.DefaultParam);
            Assert.AreEqual(80, erase);
            Assert.IsTrue(ScaleEraseMath.IsErasable(80f, erase, false));
            Assert.IsFalse(ScaleEraseMath.IsErasable(81f, erase, false));
        }
    }
}
