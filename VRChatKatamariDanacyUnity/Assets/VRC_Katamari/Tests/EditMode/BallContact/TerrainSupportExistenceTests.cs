using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VRCKatamari.BallContact;
using VRCKatamari.BallLayers;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// <see cref="TerrainMeshMath.TryHasSupport"/> is the yes/no of
    /// <see cref="TerrainMeshMath.TrySelectSupport"/>, computed by stopping at the first
    /// supporting probe. The motor only reads the yes/no, so these cases pin that the two
    /// agree on every pose of a layered, holed, sloped mesh - through the grid candidate list
    /// and through the full chunk scan - and that the early exit really does less work.
    /// </summary>
    /// <remarks>
    /// The mesh and the poses are generated from a fixed seed: nothing is random between runs,
    /// and no engine object is created (the rotations are built from managed quaternion
    /// components, not <c>Quaternion.Euler</c>).
    /// </remarks>
    public class TerrainSupportExistenceTests
    {
        private sealed class Mesh
        {
            public Vector3[] Vertices;
            public int[] Indices;
            public int[] ChunkStarts;
            public int[] ChunkCounts;
            public int[] ChunkZones;
            public Vector3[] ChunkMin;
            public Vector3[] ChunkMax;
            public int TriangleCount;
            public int ChunkCount;
            public float[] TriMinX;
            public float[] TriMaxX;
            public float[] TriMinZ;
            public float[] TriMaxZ;
            public int[] TriSurfaceId;
            public int[] CellStart;
            public int[] CellTriangles;
            public int[] CellCursor;
            public int[] Oversized;
            public int OversizedCount;
            public int[] Candidates;
            public bool[] Mark;
            public float OriginX;
            public float OriginZ;
            public int CellsX;
            public int CellsZ;
            public int CellCount;
            public float CellM;
            public int LastCount;
        }

        /// <summary>Deterministic generator (LCG) so the fixture never changes between runs.</summary>
        private sealed class Rng
        {
            private uint state;
            public Rng(uint seed) { state = seed; }
            public float Next()
            {
                state = state * 1664525u + 1013904223u;
                return (state >> 8) / 16777216f;
            }
            public float Range(float low, float high) { return low + (high - low) * Next(); }
        }

        private static Vector3[] Directions()
        {
            Vector3[] directions = new Vector3[RadialProxyMath.DirectionCount];
            Assert.IsTrue(RadialProxyMath.TryFillDirections(directions),
                "the motor's own 16-direction set");
            return directions;
        }

        /// <summary>
        /// A rolling floor of 1 m tiles with holes in it, a second layer above half of it (a
        /// roof whose underside faces down) and a few walls: poses over it hit every answer.
        /// </summary>
        private static Mesh BuildLayeredMesh(uint seed)
        {
            Rng rng = new Rng(seed);
            List<Vector3> vertices = new List<Vector3>();
            List<int> indices = new List<int>();
            const int tiles = 8;
            for (int tz = 0; tz < tiles; tz++)
            {
                for (int tx = 0; tx < tiles; tx++)
                {
                    float x0 = -4f + tx;
                    float z0 = -4f + tz;
                    if (rng.Next() < 0.12f) continue;
                    float baseHeight = rng.Range(-0.1f, 0.25f);
                    Vector3 a = new Vector3(x0, baseHeight + rng.Range(-0.05f, 0.1f), z0);
                    Vector3 b = new Vector3(x0, baseHeight + rng.Range(-0.05f, 0.1f), z0 + 1f);
                    Vector3 c = new Vector3(x0 + 1f, baseHeight + rng.Range(-0.05f, 0.1f), z0 + 1f);
                    Vector3 d = new Vector3(x0 + 1f, baseHeight + rng.Range(-0.05f, 0.1f), z0);
                    AddQuad(vertices, indices, a, b, c, d);
                    if (tx >= tiles / 2 && rng.Next() < 0.6f)
                    {
                        float roof = 0.9f + rng.Range(0f, 0.3f);
                        AddQuad(vertices, indices, new Vector3(x0, roof, z0),
                            new Vector3(x0 + 1f, roof, z0), new Vector3(x0 + 1f, roof, z0 + 1f),
                            new Vector3(x0, roof, z0 + 1f));
                    }
                    if (rng.Next() < 0.1f)
                    {
                        AddQuad(vertices, indices, new Vector3(x0, 0f, z0),
                            new Vector3(x0 + 1f, 0f, z0), new Vector3(x0 + 1f, 0.8f, z0),
                            new Vector3(x0, 0.8f, z0));
                    }
                }
            }
            return Build(vertices.ToArray(), indices.ToArray());
        }

        private static void AddQuad(List<Vector3> vertices, List<int> indices, Vector3 a,
            Vector3 b, Vector3 c, Vector3 d)
        {
            int first = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            vertices.Add(d);
            indices.Add(first);
            indices.Add(first + 1);
            indices.Add(first + 2);
            indices.Add(first);
            indices.Add(first + 2);
            indices.Add(first + 3);
        }

        private static Mesh Build(Vector3[] soupVertices, int[] soupIndices)
        {
            int triangleCount = soupIndices.Length / 3;
            Assert.That(triangleCount, Is.InRange(1, TerrainMeshMath.MaxTrianglesPerChunk),
                "the fixture stays inside one chunk");
            Mesh mesh = new Mesh
            {
                Vertices = new Vector3[TerrainMeshMath.MaxVertices],
                Indices = new int[TerrainMeshMath.MaxTriangles * 3],
                ChunkStarts = new int[TerrainMeshMath.MaxChunks],
                ChunkCounts = new int[TerrainMeshMath.MaxChunks],
                ChunkZones = new int[TerrainMeshMath.MaxChunks],
                ChunkMin = new Vector3[TerrainMeshMath.MaxChunks],
                ChunkMax = new Vector3[TerrainMeshMath.MaxChunks],
                TriMinX = new float[TerrainMeshMath.MaxTriangles],
                TriMaxX = new float[TerrainMeshMath.MaxTriangles],
                TriMinZ = new float[TerrainMeshMath.MaxTriangles],
                TriMaxZ = new float[TerrainMeshMath.MaxTriangles],
                TriSurfaceId = new int[TerrainMeshMath.MaxTriangles],
                CellStart = new int[TerrainGridMath.MaxGridCells + 1],
                CellTriangles = new int[TerrainGridMath.MaxGridReferences],
                CellCursor = new int[TerrainGridMath.MaxGridCells],
                Oversized = new int[TerrainGridMath.MaxOversizedTriangles],
                Candidates = new int[TerrainMeshMath.MaxTriangles],
                Mark = new bool[TerrainMeshMath.MaxTriangles],
            };
            int[] sourceStarts = { 0 };
            int[] sourceCounts = { triangleCount };
            int[] sourceZones = { 0 };
            int builtTriangles;
            int builtChunks;
            Assert.IsTrue(TerrainMeshMath.TryBuildMesh(soupVertices, soupVertices.Length,
                soupIndices, soupIndices.Length, sourceStarts, sourceCounts, sourceZones, 1,
                mesh.Vertices, mesh.Indices, mesh.ChunkStarts, mesh.ChunkCounts, mesh.ChunkZones,
                mesh.ChunkMin, mesh.ChunkMax, out builtTriangles, out builtChunks), "build mesh");
            mesh.TriangleCount = builtTriangles;
            mesh.ChunkCount = builtChunks;
            float minX = float.MaxValue;
            float minZ = float.MaxValue;
            float maxX = -float.MaxValue;
            float maxZ = -float.MaxValue;
            for (int c = 0; c < builtChunks; c++)
            {
                minX = Mathf.Min(minX, mesh.ChunkMin[c].x);
                minZ = Mathf.Min(minZ, mesh.ChunkMin[c].z);
                maxX = Mathf.Max(maxX, mesh.ChunkMax[c].x);
                maxZ = Mathf.Max(maxZ, mesh.ChunkMax[c].z);
            }
            int refusalCode;
            int refusalDetail;
            int referenceCount;
            bool grid = TerrainGridMath.TryBuild(minX, minZ, maxX, maxZ,
                TerrainGridMath.DefaultCellM, mesh.Vertices, mesh.Indices, builtTriangles,
                mesh.ChunkStarts, mesh.ChunkCounts, mesh.ChunkZones, builtChunks, mesh.TriMinX,
                mesh.TriMaxX, mesh.TriMinZ, mesh.TriMaxZ, mesh.TriSurfaceId, mesh.CellStart,
                mesh.CellTriangles, mesh.CellCursor, mesh.Oversized, out mesh.OriginX,
                out mesh.OriginZ, out mesh.CellsX, out mesh.CellsZ, out mesh.CellCount,
                out referenceCount, out mesh.OversizedCount, out refusalCode,
                out refusalDetail);
            Assert.IsTrue(grid, "the fixture's grid built: code " + refusalCode);
            mesh.CellM = TerrainGridMath.DefaultCellM;
            return mesh;
        }

        private static int Collect(Mesh mesh, Vector3 center, float halfExtent)
        {
            TerrainGridMath.ClearCandidates(mesh.Candidates, mesh.LastCount, mesh.Mark);
            mesh.LastCount = TerrainGridMath.CollectCandidates(center.x, center.z, halfExtent,
                mesh.CellM, mesh.OriginX, mesh.OriginZ, mesh.CellsX, mesh.CellsZ,
                mesh.CellCount, mesh.CellStart, mesh.CellTriangles, mesh.TriMinX, mesh.TriMaxX,
                mesh.TriMinZ, mesh.TriMaxZ, mesh.Oversized, mesh.OversizedCount,
                mesh.TriangleCount, mesh.Candidates, mesh.Mark);
            return mesh.LastCount;
        }

        /// <summary>A unit quaternion from managed arithmetic only (yaw then pitch).</summary>
        private static Quaternion Rotation(float yaw, float pitch)
        {
            Quaternion yawRotation = new Quaternion(0f, Mathf.Sin(yaw * 0.5f), 0f,
                Mathf.Cos(yaw * 0.5f));
            Quaternion pitchRotation = new Quaternion(Mathf.Sin(pitch * 0.5f), 0f, 0f,
                Mathf.Cos(pitch * 0.5f));
            return yawRotation * pitchRotation;
        }

        private static bool Full(Mesh mesh, Vector3 center, float bottom, float limit,
            Vector3[] directions, Quaternion rotation, float ring, int candidateCount,
            out int tested, out int evals)
        {
            tested = 0;
            evals = 0;
            Vector3 normal;
            float height;
            int surfaceId;
            return TerrainMeshMath.TrySelectSupport(center, bottom, limit, directions, rotation,
                ring, mesh.Vertices, mesh.Indices, mesh.TriangleCount, mesh.ChunkMin,
                mesh.ChunkMax, mesh.ChunkStarts, mesh.ChunkCounts, mesh.ChunkZones,
                mesh.ChunkCount, candidateCount >= 0 ? mesh.Candidates : null, candidateCount,
                candidateCount >= 0 ? mesh.TriMinX : null,
                candidateCount >= 0 ? mesh.TriMaxX : null,
                candidateCount >= 0 ? mesh.TriMinZ : null,
                candidateCount >= 0 ? mesh.TriMaxZ : null,
                candidateCount >= 0 ? mesh.TriSurfaceId : null, ref tested, ref evals,
                out normal, out height, out surfaceId);
        }

        private static bool Any(Mesh mesh, Vector3 center, float bottom, float limit,
            Vector3[] directions, Quaternion rotation, float ring, int candidateCount,
            out int tested, out int evals)
        {
            tested = 0;
            evals = 0;
            return TerrainMeshMath.TryHasSupport(center, bottom, limit, directions, rotation,
                ring, mesh.Vertices, mesh.Indices, mesh.TriangleCount, mesh.ChunkMin,
                mesh.ChunkMax, mesh.ChunkStarts, mesh.ChunkCounts, mesh.ChunkZones,
                mesh.ChunkCount, candidateCount >= 0 ? mesh.Candidates : null, candidateCount,
                candidateCount >= 0 ? mesh.TriMinX : null,
                candidateCount >= 0 ? mesh.TriMaxX : null,
                candidateCount >= 0 ? mesh.TriMinZ : null,
                candidateCount >= 0 ? mesh.TriMaxZ : null,
                candidateCount >= 0 ? mesh.TriSurfaceId : null, ref tested, ref evals);
        }

        [TestCase(11u)]
        [TestCase(2024u)]
        [TestCase(70123u)]
        public void TheYesNoMatchesTheFullQueryOnEveryPose(uint seed)
        {
            Mesh mesh = BuildLayeredMesh(seed);
            Vector3[] directions = Directions();
            Rng rng = new Rng(seed ^ 0x5bd1e995u);
            int yes = 0;
            int no = 0;
            int strictlyCheaper = 0;
            for (int pose = 0; pose < 1500; pose++)
            {
                float radius = rng.Range(0.1f, 0.6f);
                Vector3 center = new Vector3(rng.Range(-4.5f, 4.5f), rng.Range(-0.4f, 1.4f),
                    rng.Range(-4.5f, 4.5f));
                float bottom = center.y - radius;
                float limit = rng.Next() < 0.1f ? 0f : rng.Range(0f, 0.5f) * radius * 2f;
                Quaternion rotation = Rotation(rng.Range(0f, 6.283f), rng.Range(0f, 3.14f));
                float ring = 0.9f * radius;

                // The grid path: the candidate list is the ball's footprint window.
                int candidates = Collect(mesh, center, radius);
                Assert.That(candidates, Is.GreaterThanOrEqualTo(0), "the grid answers");
                int fullTested;
                int fullEvals;
                int anyTested;
                int anyEvals;
                bool full = Full(mesh, center, bottom, limit, directions, rotation, ring,
                    candidates, out fullTested, out fullEvals);
                bool any = Any(mesh, center, bottom, limit, directions, rotation, ring,
                    candidates, out anyTested, out anyEvals);
                Assert.AreEqual(full, any, "grid path, pose " + pose);
                Assert.That(anyTested, Is.LessThanOrEqualTo(fullTested),
                    "the early exit never walks more");
                if (anyTested < fullTested) strictlyCheaper++;
                if (full) yes++; else no++;

                // The full chunk scan (no candidate list) must agree too.
                int scanTested;
                int scanEvals;
                bool scanFull = Full(mesh, center, bottom, limit, directions, rotation, ring,
                    -1, out scanTested, out scanEvals);
                bool scanAny = Any(mesh, center, bottom, limit, directions, rotation, ring, -1,
                    out scanTested, out scanEvals);
                Assert.AreEqual(scanFull, scanAny, "full-scan path, pose " + pose);
            }
            Assert.That(yes, Is.GreaterThan(100), "the poses include many supported ones");
            Assert.That(no, Is.GreaterThan(100), "and many with no support in the band");
            Assert.That(strictlyCheaper, Is.GreaterThan(yes / 2),
                "most supported poses stop before the 17th probe");
        }

        [Test]
        public void OnAFlatFloorTheBallsOwnProbeAnswersAtOnce()
        {
            // One tile: the centre probe supports, so exactly one probe walks the list.
            List<Vector3> vertices = new List<Vector3>();
            List<int> indices = new List<int>();
            AddQuad(vertices, indices, new Vector3(-2f, 0f, -2f), new Vector3(-2f, 0f, 2f),
                new Vector3(2f, 0f, 2f), new Vector3(2f, 0f, -2f));
            Mesh mesh = Build(vertices.ToArray(), indices.ToArray());
            Vector3 center = new Vector3(0.3f, 0.15f, -0.2f);
            int candidates = Collect(mesh, center, 0.15f);
            int fullTested;
            int fullEvals;
            int anyTested;
            int anyEvals;
            Vector3[] directions = Directions();
            Assert.IsTrue(Full(mesh, center, 0f, 0.075f, directions, Quaternion.identity,
                0.135f, candidates, out fullTested, out fullEvals));
            Assert.IsTrue(Any(mesh, center, 0f, 0.075f, directions, Quaternion.identity,
                0.135f, candidates, out anyTested, out anyEvals));
            Assert.AreEqual(17 * candidates, fullTested, "the full query walks all 17 probes");
            Assert.AreEqual(candidates, anyTested, "the yes/no walks one");
            Assert.AreEqual(fullEvals / 17, anyEvals);
        }

        [Test]
        public void InvalidInputsAreRefusedExactlyLikeTheFullQuery()
        {
            Mesh mesh = BuildLayeredMesh(5u);
            Vector3[] directions = Directions();
            int tested = 0;
            int evals = 0;
            Vector3[] centers =
            {
                new Vector3(float.NaN, 0f, 0f), new Vector3(0f, float.PositiveInfinity, 0f),
                Vector3.zero,
            };
            float[] limits = { 0.075f, -0.01f, float.NaN, 0.075f };
            float[] rings = { 0.1f, 0.1f, 0.1f, -1f };
            float[] bottoms = { 0f, 0f, 0f, float.NaN };
            for (int c = 0; c < centers.Length; c++)
            {
                for (int k = 0; k < limits.Length; k++)
                {
                    bool full = Full(mesh, centers[c], bottoms[k], limits[k], directions,
                        Quaternion.identity, rings[k], -1, out tested, out evals);
                    bool any = Any(mesh, centers[c], bottoms[k], limits[k], directions,
                        Quaternion.identity, rings[k], -1, out tested, out evals);
                    Assert.AreEqual(full, any, "centre " + c + " argument set " + k);
                }
            }
            // No direction table: only the ball's own XZ probes, in both queries.
            Vector3 over = new Vector3(0.5f, 0.2f, 0.5f);
            Vector3 discardedNormal;
            float discardedHeight;
            int discardedId;
            bool fullNoDirections = TerrainMeshMath.TrySelectSupport(over, 0.05f, 0.075f, null,
                Quaternion.identity, 0.1f, mesh.Vertices, mesh.Indices, mesh.TriangleCount,
                mesh.ChunkMin, mesh.ChunkMax, mesh.ChunkStarts, mesh.ChunkCounts,
                mesh.ChunkZones, mesh.ChunkCount, null, -1, null, null, null, null, null,
                ref tested, ref evals, out discardedNormal, out discardedHeight,
                out discardedId);
            bool anyNoDirections = TerrainMeshMath.TryHasSupport(over, 0.05f, 0.075f, null,
                Quaternion.identity, 0.1f, mesh.Vertices, mesh.Indices, mesh.TriangleCount,
                mesh.ChunkMin, mesh.ChunkMax, mesh.ChunkStarts, mesh.ChunkCounts,
                mesh.ChunkZones, mesh.ChunkCount, null, -1, null, null, null, null, null,
                ref tested, ref evals);
            Assert.AreEqual(fullNoDirections, anyNoDirections);
        }
    }
}
