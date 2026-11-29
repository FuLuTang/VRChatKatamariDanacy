using System;
using System.Collections.Generic;
using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusAnchorMathTests
    {
        // A flat grid of (cells x cells) squares, spacing metres each, y = 0, faces looking up,
        // centred on the origin. Returns vertices and indices.
        private static void Grid(int cells, float spacing, out float[] vertices, out int[] indices)
        {
            int n = cells + 1;
            vertices = new float[n * n * 3];
            float half = cells * spacing / 2f;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    int v = i * n + j;
                    vertices[v * 3] = i * spacing - half;
                    vertices[v * 3 + 1] = 0f;
                    vertices[v * 3 + 2] = j * spacing - half;
                }
            }
            List<int> list = new List<int>();
            for (int i = 0; i < cells; i++)
            {
                for (int j = 0; j < cells; j++)
                {
                    int v00 = i * n + j;
                    int v01 = i * n + j + 1;
                    int v10 = (i + 1) * n + j;
                    int v11 = (i + 1) * n + j + 1;
                    list.Add(v00); list.Add(v01); list.Add(v10);
                    list.Add(v10); list.Add(v01); list.Add(v11);
                }
            }
            indices = list.ToArray();
        }

        private static float[] Box(float cx, float cz, float hx, float hz)
        {
            return new[] { cx, 0f, cz, hx, 1f, hz, 0f, 0f, 0f, 1f };
        }

        [Test]
        public void NormalYIsPlusOneForAnUpFaceAndMinusOneForADownFace()
        {
            float[] v = { 0, 0, 0, 0, 0, 1, 1, 0, 0 };
            Assert.That(VersusAnchorMath.NormalY(v, 0, 1, 2), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(VersusAnchorMath.NormalY(v, 0, 2, 1), Is.EqualTo(-1f).Within(1e-5f));
            float[] line = { 0, 0, 0, 1, 0, 0, 2, 0, 0 };
            Assert.That(VersusAnchorMath.NormalY(line, 0, 1, 2), Is.EqualTo(0f));
        }

        [Test]
        public void AFlatGridIsOneWalkablePiece()
        {
            float[] v;
            int[] idx;
            Grid(10, 2f, out v, out idx);
            int[] comp = new int[idx.Length / 3];
            int count = VersusAnchorMath.WalkableComponents(v, idx, VersusAnchorMath.WalkableNormalY, comp);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(VersusAnchorMath.LargestComponent(comp, count), Is.EqualTo(0));
        }

        [Test]
        public void ADownFacingStripSplitsTheGroundInTwo()
        {
            float[] v;
            int[] idx;
            Grid(10, 2f, out v, out idx);
            // Flip the winding of every triangle whose centroid x is within the middle column.
            for (int t = 0; t < idx.Length / 3; t++)
            {
                float x = (v[idx[t * 3] * 3] + v[idx[t * 3 + 1] * 3] + v[idx[t * 3 + 2] * 3]) / 3f;
                if (Math.Abs(x) < 1.5f)
                {
                    int tmp = idx[t * 3 + 1];
                    idx[t * 3 + 1] = idx[t * 3 + 2];
                    idx[t * 3 + 2] = tmp;
                }
            }
            int[] comp = new int[idx.Length / 3];
            int count = VersusAnchorMath.WalkableComponents(v, idx, VersusAnchorMath.WalkableNormalY, comp);
            Assert.That(count, Is.EqualTo(2));
            int flipped = 0;
            for (int t = 0; t < comp.Length; t++) if (comp[t] < 0) flipped++;
            Assert.That(flipped, Is.GreaterThan(0));
        }

        [Test]
        public void LargestComponentPrefersTheBiggerPieceAndHandlesNone()
        {
            int[] comp = { 0, 1, 1, -1, 1 };
            Assert.That(VersusAnchorMath.LargestComponent(comp, 2), Is.EqualTo(1));
            Assert.That(VersusAnchorMath.LargestComponent(comp, 0), Is.EqualTo(-1));
        }

        [Test]
        public void HeightAtInterpolatesInsideAndRefusesOutside()
        {
            float[] v = { 0, 0, 0, 0, 2, 4, 4, 2, 0 };
            float y;
            Assert.That(VersusAnchorMath.TryHeightAt(v, 0, 1, 2, 1f, 1f, out y), Is.True);
            Assert.That(y, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(VersusAnchorMath.TryHeightAt(v, 0, 1, 2, 3.5f, 3.5f, out y), Is.False);
        }

        [Test]
        public void BoxFootprintGrowsByTheMargin()
        {
            float[] boxes = Box(10f, 0f, 2f, 1f);
            Assert.That(VersusAnchorMath.InsideBoxFootprint(boxes, 0, 11.5f, 0f, 0f, 0f), Is.True);
            Assert.That(VersusAnchorMath.InsideBoxFootprint(boxes, 0, 13f, 0f, 0f, 0f), Is.False);
            Assert.That(VersusAnchorMath.InsideBoxFootprint(boxes, 0, 13f, 0f, 0f, 1.5f), Is.True);
            Assert.That(VersusAnchorMath.InsideBoxFootprint(boxes, 0, 10f, 0f, 3f, 1.5f), Is.False);
        }

        [Test]
        public void BoxFootprintFollowsTheRotation()
        {
            // A box 4 m long in x, 1 m wide in z, turned a quarter turn about y: long in z now.
            float s = (float)Math.Sin(Math.PI / 4.0);
            float[] boxes = { 0f, 0f, 0f, 2f, 1f, 0.5f, 0f, s, 0f, s };
            Assert.That(VersusAnchorMath.InsideBoxFootprint(boxes, 0, 0f, 0f, 1.8f, 0f), Is.True);
            Assert.That(VersusAnchorMath.InsideBoxFootprint(boxes, 0, 1.8f, 0f, 0f, 0f), Is.False);
        }

        [Test]
        public void LevelDiscNeedsGroundAndFlatnessAllTheWayOut()
        {
            float[] v;
            int[] idx;
            Grid(20, 2f, out v, out idx);
            int[] comp = new int[idx.Length / 3];
            VersusAnchorMath.WalkableComponents(v, idx, VersusAnchorMath.WalkableNormalY, comp);
            Assert.That(VersusAnchorMath.IsLevelDisc(v, idx, comp, 0, 0f, 0f, 0f, 3f, 0.15f), Is.True);
            // The grid ends at +-20: a disc of radius 3 centred at 19 sticks out over the edge.
            Assert.That(VersusAnchorMath.IsLevelDisc(v, idx, comp, 0, 19f, 0f, 0f, 3f, 0.15f), Is.False);
            // Raise one vertex 1 m near the centre: the disc around it is no longer level.
            int n = 21;
            v[(10 * n + 11) * 3 + 1] = 1f;
            Assert.That(VersusAnchorMath.IsLevelDisc(v, idx, comp, 0, 0f, 0f, 0f, 3f, 0.15f), Is.False);
        }

        private static int Choose(float[] v, int[] idx, float[] spawnXz, float[] boxes, int boxCount, float[] chosen)
        {
            int[] comp = new int[idx.Length / 3];
            int count = VersusAnchorMath.WalkableComponents(v, idx, VersusAnchorMath.WalkableNormalY, comp);
            int component = VersusAnchorMath.LargestComponent(comp, count);
            return VersusAnchorMath.SelectAnchors(v, idx, comp, component, spawnXz, spawnXz.Length / 2,
                boxes, boxCount, VersusAnchorMath.AnchorCount, chosen);
        }

        [Test]
        public void ChoosesFourAnchorsFarFromSpawnsAndFromEachOther()
        {
            float[] v;
            int[] idx;
            Grid(40, 2f, out v, out idx);
            float[] spawns = { -30f, -30f, -30f, 30f, 30f, -30f, 30f, 30f, 0f, 0f };
            float[] chosen = new float[12];
            int count = Choose(v, idx, spawns, new float[0], 0, chosen);
            Assert.That(count, Is.EqualTo(4));
            for (int a = 0; a < 4; a++)
            {
                for (int s = 0; s < 5; s++)
                {
                    float dx = chosen[a * 3] - spawns[s * 2];
                    float dz = chosen[a * 3 + 2] - spawns[s * 2 + 1];
                    Assert.That(Math.Sqrt(dx * dx + dz * dz), Is.GreaterThanOrEqualTo(VersusAnchorMath.MinSpawnDistanceM));
                }
                for (int b = a + 1; b < 4; b++)
                {
                    float dx = chosen[a * 3] - chosen[b * 3];
                    float dz = chosen[a * 3 + 2] - chosen[b * 3 + 2];
                    Assert.That(Math.Sqrt(dx * dx + dz * dz), Is.GreaterThan(10f));
                }
                Assert.That(chosen[a * 3 + 1], Is.EqualTo(0f).Within(1e-4f));
                // The level-disc rule keeps the whole disc on the 40-cell grid (+-40 m).
                Assert.That(Math.Abs(chosen[a * 3]), Is.LessThanOrEqualTo(40f - VersusAnchorMath.FlatRadiusM + 1f));
            }
        }

        [Test]
        public void TheChoiceIsDeterministic()
        {
            float[] v;
            int[] idx;
            Grid(30, 2f, out v, out idx);
            float[] spawns = { -20f, 0f, 20f, 0f };
            float[] first = new float[12];
            float[] second = new float[12];
            Assert.That(Choose(v, idx, spawns, new float[0], 0, first), Is.EqualTo(4));
            Assert.That(Choose(v, idx, spawns, new float[0], 0, second), Is.EqualTo(4));
            Assert.That(second, Is.EqualTo(first));
        }

        [Test]
        public void AnchorsStayOutOfObstacleFootprints()
        {
            float[] v;
            int[] idx;
            Grid(40, 2f, out v, out idx);
            float[] spawns = { 0f, 0f };
            // Obstacles over the four corners the unobstructed run would favour.
            float[] boxes = new float[40];
            float[] corner = { -30f, -30f, -30f, 30f, 30f, -30f, 30f, 30f };
            for (int k = 0; k < 4; k++) Array.Copy(Box(corner[k * 2], corner[k * 2 + 1], 8f, 8f), 0, boxes, k * 10, 10);
            float[] chosen = new float[12];
            int count = Choose(v, idx, spawns, boxes, 4, chosen);
            Assert.That(count, Is.EqualTo(4));
            for (int a = 0; a < count; a++)
            {
                for (int k = 0; k < 4; k++)
                {
                    Assert.That(VersusAnchorMath.InsideBoxFootprint(boxes, k, chosen[a * 3], chosen[a * 3 + 1],
                        chosen[a * 3 + 2], VersusAnchorMath.SolidMarginM), Is.False);
                }
            }
        }

        [Test]
        public void ReturnsFewerWhenTheLevelHasNoRoom()
        {
            float[] v;
            int[] idx;
            Grid(8, 2f, out v, out idx);
            float[] chosen = new float[12];
            // A 16 m grid with a spawn at its centre has nothing 15 m from the spawn.
            Assert.That(Choose(v, idx, new[] { 0f, 0f }, new float[0], 0, chosen), Is.EqualTo(0));
        }

        [Test]
        public void AnchorsOnlyComeFromTheChosenPiece()
        {
            float[] v;
            int[] idx;
            Grid(40, 2f, out v, out idx);
            // Flip a wide band on the right so the right side is a separate, smaller piece... flipped
            // faces are not walkable, so the band cuts the ground in two and only the larger side counts.
            for (int t = 0; t < idx.Length / 3; t++)
            {
                float x = (v[idx[t * 3] * 3] + v[idx[t * 3 + 1] * 3] + v[idx[t * 3 + 2] * 3]) / 3f;
                if (x > 10f && x < 14f)
                {
                    int tmp = idx[t * 3 + 1];
                    idx[t * 3 + 1] = idx[t * 3 + 2];
                    idx[t * 3 + 2] = tmp;
                }
            }
            float[] chosen = new float[12];
            int count = Choose(v, idx, new[] { -30f, 0f }, new float[0], 0, chosen);
            Assert.That(count, Is.GreaterThan(0));
            for (int a = 0; a < count; a++) Assert.That(chosen[a * 3], Is.LessThan(10f));
        }
    }
}
