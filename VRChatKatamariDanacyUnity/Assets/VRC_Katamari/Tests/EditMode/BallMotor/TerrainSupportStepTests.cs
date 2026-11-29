using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// The motor-level half of the terrain support checks: the grid really cuts the
    /// triangles the support query walks, the contact solver reads the list collected last,
    /// and the microsecond counter really measures the query.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Same headless pattern as <see cref="ContactModelV2Tests"/>: the motor is a
    /// <c>UdonSharpBehaviour</c>, so in EditMode it is added to a temporary
    /// <see cref="GameObject"/> through reflection and stepped with an explicit
    /// <c>StepBall(0.02f)</c> (that method takes its delta as an argument and reads no
    /// <c>Time.deltaTime</c>). The ball's serialized start is the 0.2997 m ball at
    /// (0, 0.15, 0), so its bottom starts 0.15 mm above y=0 and the step limit is 0.0749 m.
    /// </para>
    /// <para>
    /// The host object is marked <see cref="HideFlags.DontSave"/> and destroyed in
    /// <see cref="TearDown"/>, so a test run leaves nothing in the open scene and nothing in
    /// a saved one.
    /// </para>
    /// </remarks>
    public class TerrainSupportStepTests
    {
        private const string MotorTypeName =
            "VRCKatamari.BallMotor.KatamariBallMotor, VRCKatamari.Runtime";
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic |
            BindingFlags.Public;

        private GameObject host;
        private Component motor;
        private Type motorType;

        [SetUp]
        public void SetUp()
        {
            motorType = Type.GetType(MotorTypeName);
            if (motorType == null)
            {
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type candidate = assembly.GetType("VRCKatamari.BallMotor.KatamariBallMotor");
                    if (candidate != null)
                    {
                        motorType = candidate;
                        break;
                    }
                }
            }
            Assert.IsNotNull(motorType, "KatamariBallMotor type not loaded");
            CreateMotor();
        }

        /// <summary>
        /// A fresh motor on a fresh host. A case that needs a different mesh (one terrain per
        /// motor) recreates instead of re-entering SetUp/TearDown, so nothing leaks.
        /// </summary>
        private void CreateMotor()
        {
            host = new GameObject("TerrainSupportStepTests");
            host.hideFlags = HideFlags.DontSave;
            motor = host.AddComponent(motorType);
            Invoke("Start");
        }

        private void SetField(string name, object value)
        {
            FieldInfo field = motorType.GetField(name, Any);
            Assert.IsNotNull(field, name + " field not found");
            field.SetValue(motor, value);
        }

        private object GetField(string name)
        {
            FieldInfo field = motorType.GetField(name, Any);
            Assert.IsNotNull(field, name + " field not found");
            return field.GetValue(motor);
        }

        private void RegisterMesh(Vector3[] vertices, int[] indices, int[] starts, int[] counts,
            int[] zones, int chunkCount)
        {
            Invoke("SetTerrainMeshContactEnabled", true);
            Assert.IsTrue((bool)Invoke("SetTerrainMesh", vertices, vertices.Length, indices,
                indices.Length, starts, counts, zones, chunkCount), "the mesh registered");
        }

        [TearDown]
        public void TearDown()
        {
            if (host != null) UnityEngine.Object.DestroyImmediate(host);
            host = null;
            motor = null;
        }

        private object Invoke(string name, params object[] args)
        {
            MethodInfo method = motorType.GetMethod(name, Any);
            Assert.IsNotNull(method, name + " not found");
            return method.Invoke(motor, args);
        }

        private void Step(int count)
        {
            for (int i = 0; i < count; i++)
            {
                Invoke("StepBall", 0.02f);
            }
        }

        private static Vector3[] GridVertices(int cells)
        {
            // (cells + 1)^2 vertices over a 4 x 4 m patch; two triangles per cell.
            int side = cells + 1;
            Vector3[] vertices = new Vector3[side * side];
            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    vertices[z * side + x] = new Vector3(-2f + 4f * x / cells, 0f,
                        -2f + 4f * z / cells);
                }
            }
            return vertices;
        }

        private static int[] GridIndices(int cells)
        {
            int side = cells + 1;
            int[] indices = new int[cells * cells * 6];
            int at = 0;
            for (int z = 0; z < cells; z++)
            {
                for (int x = 0; x < cells; x++)
                {
                    int corner = z * side + x;
                    indices[at] = corner;
                    indices[at + 1] = corner + side;
                    indices[at + 2] = corner + side + 1;
                    indices[at + 3] = corner;
                    indices[at + 4] = corner + side + 1;
                    indices[at + 5] = corner + 1;
                    at = at + 6;
                }
            }
            return indices;
        }

        private void RegisterFlatMesh(float height, int cells)
        {
            Vector3[] vertices = GridVertices(cells);
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = new Vector3(vertices[i].x, height, vertices[i].z);
            }
            int[] indices = GridIndices(cells);
            int[] starts = { 0 };
            int[] counts = { indices.Length / 3 };
            int[] zones = { 0 };
            Invoke("SetTerrainMeshContactEnabled", true);
            Assert.IsTrue((bool)Invoke("SetTerrainMesh", vertices, vertices.Length, indices,
                indices.Length, starts, counts, zones, 1), "the mesh registered");
            Assert.AreEqual(indices.Length / 3, (int)Invoke("GetTerrainMeshTriangleCount"));
        }

        [Test]
        public void TheGridCutsTheTrianglesTheSupportQueryWalks()
        {
            // 4 x 4 m of 16 x 16 quads = 512 triangles in ONE chunk: before the grid every
            // probe walked all 512. The grid cuts the ball's footprint down to the 1 m cell it
            // stands in, and the invariants below say exactly how much work that saved.
            RegisterFlatMesh(0f, 16);
            Step(1);
            Assert.IsTrue((bool)Invoke("IsTerrainGridReady"), "a 4 x 4 m mesh is grid-able");
            int cells = (int)Invoke("GetTerrainGridCellCount");
            int candidates = (int)Invoke("GetTerrainCandidates");
            int tested = (int)Invoke("GetTerrainTrianglesTested");
            Assert.That(cells, Is.GreaterThan(0));
            Assert.That((float)Invoke("GetTerrainGridCellM"),
                Is.EqualTo(1f).Within(1e-6f), "the default cell size");
            Assert.That(candidates, Is.GreaterThan(0));
            Assert.That(candidates, Is.LessThan(512 / 4),
                "one 1 m cell of a 16 x 16 grid holds far fewer than the whole mesh");
            Assert.AreEqual(candidates, tested,
                "on a floor the ball's own XZ probe supports at once, so one probe walks the " +
                "candidate list and the other 16 are never run");
            Assert.That(tested, Is.LessThan(17 * 512 / 2),
                "the grid at least halves the per-step triangle iterations on this fixture");
        }

        [Test]
        public void WithTheShortcutsOffAllSeventeenProbesWalkTheCandidateList()
        {
            // The original full query is what the switch restores: every probe walks the list.
            Invoke("SetContactReuseEnabled", false);
            RegisterFlatMesh(0f, 16);
            Step(1);
            int candidates = (int)Invoke("GetTerrainCandidates");
            int tested = (int)Invoke("GetTerrainTrianglesTested");
            Assert.That(candidates, Is.GreaterThan(0));
            Assert.AreEqual(17 * candidates, tested,
                "17 probes walk exactly the candidate list; the full scan would walk 17 x 512");
        }

        /// <summary>A flat nx x nz mesh of 10 m quads from the origin, in one chunk.</summary>
        private void RegisterWideFlatMesh(int nx, int nz)
        {
            int sideX = nx + 1;
            Vector3[] vertices = new Vector3[sideX * (nz + 1)];
            for (int z = 0; z <= nz; z++)
            {
                for (int x = 0; x <= nx; x++)
                {
                    vertices[z * sideX + x] = new Vector3(10f * x, 0f, 10f * z);
                }
            }
            int[] indices = new int[nx * nz * 6];
            int at = 0;
            for (int z = 0; z < nz; z++)
            {
                for (int x = 0; x < nx; x++)
                {
                    int corner = z * sideX + x;
                    indices[at] = corner;
                    indices[at + 1] = corner + sideX;
                    indices[at + 2] = corner + sideX + 1;
                    indices[at + 3] = corner;
                    indices[at + 4] = corner + sideX + 1;
                    indices[at + 5] = corner + 1;
                    at = at + 6;
                }
            }
            int[] starts = { 0 };
            int[] counts = { indices.Length / 3 };
            int[] zones = { 0 };
            RegisterMesh(vertices, indices, starts, counts, zones, 1);
        }

        [Test]
        public void TheGridCellIsChosenPerMeshAndDoesNotLeakIntoTheNextMap()
        {
            // A 120 x 90 m mesh (the vs_2 size: 121 x 91 = 11,011 cells at 1 m) gets a coarser
            // cell instead of falling back to the full scan; the serialized target stays 1 m.
            RegisterWideFlatMesh(12, 9);
            Assert.IsTrue((bool)Invoke("IsTerrainGridReady"), "the big map still has a grid");
            Assert.AreEqual(0, (int)Invoke("GetTerrainGridRefusalCode"));
            float bigCell = (float)Invoke("GetTerrainGridCellM");
            Assert.That(bigCell, Is.GreaterThan(1f).And.LessThanOrEqualTo(2.25f),
                "about 2 m for a 120 x 90 m map");
            Assert.That((int)Invoke("GetTerrainGridCellCount"),
                Is.GreaterThan(0).And.LessThanOrEqualTo(4096));
            Assert.AreEqual(1f, (float)Invoke("GetTerrainGridTargetCellM"), 1e-6f,
                "the target is never overwritten");
            Assert.AreEqual(1f, (float)GetField("terrainGridCellM"), 1e-6f);

            // The same motor switched to a small map goes back to the 1 m target.
            Invoke("ClearTerrainMesh");
            Assert.AreEqual(0f, (float)Invoke("GetTerrainGridCellM"), 1e-6f, "cleared with the mesh");
            RegisterWideFlatMesh(2, 2);
            Assert.IsTrue((bool)Invoke("IsTerrainGridReady"));
            Assert.AreEqual(1f, (float)Invoke("GetTerrainGridCellM"), 1e-6f,
                "a 20 x 20 m map is not left at the previous map's coarser cell");
        }

        [Test]
        public void TheV2SolverReadsTheContactListItCollectedLast()
        {
            // THE ORDER CONTRACT. Both the v2 support query and the v2 contact collection
            // write the SAME terrainCandidates array; the solver reads (array, count) as one
            // pair. If the support collection runs last, the solver reads the support list
            // with the sweep count: candidates lost where the two lists differ, duplicates
            // where the old tail survives.
            //
            // The lip makes that observable: a thin quad toward -Z at z in [-0.1545,
            // -0.1535] is OUTSIDE the support window (r = 0.14985, plus the 1e-6 slack) but
            // INSIDE the contact window (r + half the step travel + the 5 mm contact skin =
            // 0.15485). It is registered FIRST, so it sits at the front of the candidate list
            // - exactly the part a later support collection would overwrite.
            Vector3[] vertices =
            {
                new Vector3(-0.2f, 0f, -0.1545f), new Vector3(-0.2f, 0f, -0.1535f),
                new Vector3(0.2f, 0f, -0.1535f), new Vector3(0.2f, 0f, -0.1545f),
                new Vector3(-2f, 0f, -2f), new Vector3(-2f, 0f, 2f),
                new Vector3(2f, 0f, 2f), new Vector3(2f, 0f, -2f),
            };
            int[] indices = { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 };
            RegisterMesh(vertices, indices, new[] { 0 }, new[] { 4 }, new[] { 0 }, 1);
            Assert.IsTrue((bool)Invoke("IsTerrainGridReady"), "the 4-triangle mesh is grid-able");

            // Drive toward -X and -Z (heading 0 faces +Z; forward -1 and lateral -1 give the
            // negative quadrant).
            SetField("debugForward", -1f);
            SetField("debugLateral", -1f);
            Vector3 before = (Vector3)Invoke("GetCenterWorld");
            Step(1);

            int contactCandidates = (int)Invoke("GetTerrainContactCandidates");
            int supportCandidates = (int)Invoke("GetTerrainCandidates");
            Assert.That(supportCandidates, Is.GreaterThan(0), "the support query ran first");
            Assert.That(contactCandidates, Is.GreaterThan(supportCandidates),
                "the contact window (r + travel/2 + skin) holds the support set AND the lip");
            int[] array = (int[])GetField("terrainCandidates");
            Assert.IsNotNull(array);
            bool lipPresent = false;
            for (int i = 0; i < contactCandidates; i++)
            {
                if (array[i] == 0 || array[i] == 1) lipPresent = true;
            }
            Assert.IsTrue(lipPresent,
                "the contact list still holds the lip (triangles 0/1): the support collection " +
                "must not have overwritten the list the solver reads");
            for (int i = 0; i < contactCandidates; i++)
            {
                for (int j = i + 1; j < contactCandidates; j++)
                {
                    Assert.AreNotEqual(array[i], array[j],
                        "the contact list has no duplicate triangles");
                }
            }
            Assert.That((int)Invoke("GetContactCount"), Is.GreaterThan(0),
                "the solver received terrain contacts, not an empty list");

            // And the ball really travels toward -X/-Z on the mesh without falling through.
            Step(10);
            Vector3 after = (Vector3)Invoke("GetCenterWorld");
            Assert.That(after.x, Is.LessThan(before.x - 0.005f), "moved toward -X");
            Assert.That(after.z, Is.LessThan(before.z - 0.005f), "moved toward -Z");
            Assert.That(after.y, Is.GreaterThan(0.13f), "still standing on the terrain mesh");
        }

        [Test]
        public void TheTerrainQueryMicrosecondsAreReal()
        {
            // The counter used Time.time, a FRAME timestamp, so two reads inside one step
            // were identical and the four-cell sample read 0 on every step. 512 triangles
            // x 17 probes is far above any plausible timer resolution.
            RegisterFlatMesh(0f, 16);
            Step(1);
            float micros = (float)Invoke("GetLastTerrainQueryMicros");
            Assert.That(micros, Is.GreaterThan(1f),
                "a real query must measure more than 1 us; 0 means the clock did not advance");
            Assert.That(micros, Is.LessThan(100000f),
                "the reading is microseconds, not seconds or milliseconds");
        }
    }
}
