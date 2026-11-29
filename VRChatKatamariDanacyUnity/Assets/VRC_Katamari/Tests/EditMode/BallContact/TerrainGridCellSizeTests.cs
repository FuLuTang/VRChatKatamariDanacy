using NUnit.Framework;
using UnityEngine;
using VRCKatamari.BallContact;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// The per-map cell size of the terrain grid: a small map keeps the 1 m target, a big one
    /// gets the smallest coarser cell whose count fits the cap, and a mesh that the first
    /// choice still refuses can be retried coarser.
    /// </summary>
    /// <remarks>
    /// Pure arithmetic on extents plus one build over a plain-array fixture; no scene object.
    /// The vs_2 extent (119.84 x 90.06 m, 120 x 91 = 10,920 cells at 1 m) is the case that
    /// fell back to the full terrain scan when the shared hub motor used one fixed 1 m cell.
    /// </remarks>
    public class TerrainGridCellSizeTests
    {
        private const int Cap = TerrainGridMath.MaxGridCells;

        [Test]
        public void VsTwoExtentNeedsMoreThanOneMetreButOnlyAboutTwo()
        {
            Assert.AreEqual(10920f, TerrainGridMath.CellCountFor(119.84f, 90.06f, 1f),
                "the audit's 10,920 cells at 1 m");
            float cell = TerrainGridMath.ChooseCellM(119.84f, 90.06f, 1f, Cap);
            Assert.That(TerrainGridMath.CellCountFor(119.84f, 90.06f, cell), Is.LessThanOrEqualTo(Cap));
            Assert.That(cell, Is.InRange(1.5f, 2.25f), "about 2 m, not 4 m or 16 m");
            Assert.AreEqual(1.75f, cell, 1e-6f, "the smallest quantum step that fits");
        }

        [Test]
        public void SmallMapsKeepTheOneMetreTarget()
        {
            // Cancer ~40 x 40 (about 1,600 cells), physics test field ~30 x 30, a 63.9 m
            // square that just fits (64 x 64 = 4,096).
            Assert.AreEqual(1f, TerrainGridMath.ChooseCellM(40f, 40f, 1f, Cap), 1e-6f);
            Assert.AreEqual(1f, TerrainGridMath.ChooseCellM(30f, 30f, 1f, Cap), 1e-6f);
            Assert.AreEqual(1f, TerrainGridMath.ChooseCellM(63.9f, 63.9f, 1f, Cap), 1e-6f);
            Assert.AreEqual(1f, TerrainGridMath.ChooseCellM(0f, 0f, 1f, Cap), 1e-6f,
                "a degenerate point mesh is one cell");
        }

        [Test]
        public void JustOverTheCapGrowsByOneQuantumOnly()
        {
            // 64 m squares are 65 x 65 = 4,225 cells at 1 m: refused before, 1.25 m now.
            float cell = TerrainGridMath.ChooseCellM(64f, 64f, 1f, Cap);
            Assert.AreEqual(1.25f, cell, 1e-6f);
        }

        [Test]
        public void ResultAlwaysFitsAndIsTheSmallestFittingStep()
        {
            float[] extents = { 1f, 5f, 33f, 64f, 90.06f, 119.84f, 200f, 333f, 480f, 700f, 900f };
            float[] targets = { 0.25f, 0.5f, 1f, 1.5f, 2f };
            for (int a = 0; a < extents.Length; a++)
            {
                for (int b = 0; b < extents.Length; b++)
                {
                    for (int t = 0; t < targets.Length; t++)
                    {
                        float ex = extents[a];
                        float ez = extents[b];
                        float target = targets[t];
                        float cell = TerrainGridMath.ChooseCellM(ex, ez, target, Cap);
                        string at = ex + "x" + ez + " target " + target + " -> " + cell;
                        Assert.That(cell, Is.GreaterThanOrEqualTo(target), at);
                        Assert.That(cell, Is.LessThanOrEqualTo(TerrainGridMath.MaxCellM), at);
                        if (cell < TerrainGridMath.MaxCellM)
                        {
                            Assert.That(TerrainGridMath.CellCountFor(ex, ez, cell),
                                Is.LessThanOrEqualTo(Cap), "fits: " + at);
                        }
                        if (cell > target)
                        {
                            float smaller = cell - TerrainGridMath.CellQuantumM;
                            Assert.That(smaller < target ||
                                TerrainGridMath.CellCountFor(ex, ez, smaller) > Cap,
                                "one quantum smaller must not also fit: " + at);
                        }
                    }
                }
            }
        }

        [Test]
        public void AnExtentNothingFitsGetsTheLargestCellAndTheBuildRefuses()
        {
            // 2,400 x 2,400 m is 150 x 150 = 22,500 cells even at 16 m.
            float cell = TerrainGridMath.ChooseCellM(2400f, 2400f, 1f, Cap);
            Assert.AreEqual(TerrainGridMath.MaxCellM, cell, 1e-6f);
        }

        [Test]
        public void UnusableInputsFallBackToTheClampedTarget()
        {
            Assert.AreEqual(1f, TerrainGridMath.ChooseCellM(float.NaN, 10f, 1f, Cap), 1e-6f);
            Assert.AreEqual(1f, TerrainGridMath.ChooseCellM(-5f, 10f, 1f, Cap), 1e-6f);
            Assert.AreEqual(1f, TerrainGridMath.ChooseCellM(10f, 10f, float.NaN, Cap), 1e-6f,
                "a non-finite target reads as the default");
            Assert.AreEqual(1f, TerrainGridMath.ChooseCellM(10f, 10f, 0.01f, Cap), 1e-6f,
                "a target below the minimum reads as the default");
            Assert.AreEqual(TerrainGridMath.MaxCellM,
                TerrainGridMath.ChooseCellM(10f, 10f, 99f, Cap), 1e-6f, "a huge target is capped");
            Assert.AreEqual(1f, TerrainGridMath.ChooseCellM(500f, 500f, 1f, 0), 1e-6f,
                "a non-positive cap changes nothing");
        }

        [Test]
        public void NextCellGrowsUntilTheCapAndStops()
        {
            float cell = 1f;
            for (int i = 0; i < 100; i++)
            {
                float next = TerrainGridMath.NextCellM(cell);
                if (cell >= TerrainGridMath.MaxCellM)
                {
                    Assert.AreEqual(TerrainGridMath.MaxCellM, next, 1e-6f);
                    break;
                }
                Assert.That(next, Is.GreaterThan(cell), "strictly growing below the cap");
                Assert.That(next, Is.LessThanOrEqualTo(TerrainGridMath.MaxCellM));
                cell = next;
            }
            Assert.AreEqual(TerrainGridMath.MaxCellM, cell, 1e-6f, "the ladder reaches the cap");
            Assert.AreEqual(1.25f, TerrainGridMath.NextCellM(1f), 1e-6f);
        }

        [Test]
        public void OnlyCapRefusalsAreCuredByACoarserCell()
        {
            Assert.IsTrue(TerrainGridMath.RefusalGrowsWithCoarserCell(TerrainGridMath.RefusalCellCount));
            Assert.IsTrue(TerrainGridMath.RefusalGrowsWithCoarserCell(TerrainGridMath.RefusalCellsPerTriangle));
            Assert.IsTrue(TerrainGridMath.RefusalGrowsWithCoarserCell(TerrainGridMath.RefusalReferences));
            Assert.IsTrue(TerrainGridMath.RefusalGrowsWithCoarserCell(TerrainGridMath.RefusalOversizedList));
            Assert.IsFalse(TerrainGridMath.RefusalGrowsWithCoarserCell(TerrainGridMath.RefusalNone));
            Assert.IsFalse(TerrainGridMath.RefusalGrowsWithCoarserCell(TerrainGridMath.RefusalInvalidInput));
        }

        [Test]
        public void ARowTooLongForOneMetreBuildsAtTheChosenCell()
        {
            // 1,200 quads of 2 x 2 m in a row: 2,400 x 2 m, 2,401 x 3 = 7,203 cells at 1 m.
            const int quads = 1200;
            const float extentX = 2f * quads;
            const float extentZ = 2f;
            Assert.That(TerrainGridMath.CellCountFor(extentX, extentZ, 1f), Is.GreaterThan(Cap));
            float cellM = TerrainGridMath.ChooseCellM(extentX, extentZ, 1f, Cap);
            Assert.That(cellM, Is.GreaterThan(1f));

            Vector3[] vertices = new Vector3[TerrainMeshMath.MaxVertices];
            int[] indices = new int[TerrainMeshMath.MaxTriangles * 3];
            for (int q = 0; q < quads; q++)
            {
                float x0 = -1f + 2f * q;
                int first = q * 4;
                int at = q * 6;
                vertices[first] = new Vector3(x0, 0f, -1f);
                vertices[first + 1] = new Vector3(x0, 0f, 1f);
                vertices[first + 2] = new Vector3(x0 + 2f, 0f, 1f);
                vertices[first + 3] = new Vector3(x0 + 2f, 0f, -1f);
                indices[at] = first;
                indices[at + 1] = first + 1;
                indices[at + 2] = first + 2;
                indices[at + 3] = first;
                indices[at + 4] = first + 2;
                indices[at + 5] = first + 3;
            }
            int triangles = quads * 2;
            int[] chunkStarts = { 0 };
            int[] chunkCounts = { triangles };
            int[] chunkZones = { 0 };
            float[] triMinX = new float[TerrainMeshMath.MaxTriangles];
            float[] triMaxX = new float[TerrainMeshMath.MaxTriangles];
            float[] triMinZ = new float[TerrainMeshMath.MaxTriangles];
            float[] triMaxZ = new float[TerrainMeshMath.MaxTriangles];
            int[] triSurfaceId = new int[TerrainMeshMath.MaxTriangles];
            int[] cellStart = new int[Cap + 1];
            int[] cellTriangles = new int[TerrainGridMath.MaxGridReferences];
            int[] cellCursor = new int[Cap];
            int[] oversizedTriangles = new int[TerrainGridMath.MaxOversizedTriangles];

            Assert.IsFalse(TerrainGridMath.TryBuild(-1f, -1f, extentX - 1f, 1f, 1f, vertices,
                indices, triangles, chunkStarts, chunkCounts, chunkZones, 1, triMinX, triMaxX,
                triMinZ, triMaxZ, triSurfaceId, cellStart, cellTriangles, cellCursor,
                oversizedTriangles, out _, out _, out _, out _, out _, out _, out _,
                out int refusal, out _), "a fixed 1 m cell is refused");
            Assert.AreEqual(TerrainGridMath.RefusalCellCount, refusal);

            Assert.IsTrue(TerrainGridMath.TryBuild(-1f, -1f, extentX - 1f, 1f, cellM, vertices,
                indices, triangles, chunkStarts, chunkCounts, chunkZones, 1, triMinX, triMaxX,
                triMinZ, triMaxZ, triSurfaceId, cellStart, cellTriangles, cellCursor,
                oversizedTriangles, out _, out _, out _, out _, out int cellCount, out _, out _,
                out refusal, out _), "the per-map cell builds");
            Assert.That(cellCount, Is.GreaterThan(0).And.LessThanOrEqualTo(Cap));
            Assert.AreEqual(TerrainGridMath.RefusalNone, refusal);
        }
    }
}
