using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// The exact contact shortcuts (the support yes/no query and the support memo) against
    /// the original full queries, on two motors stepped identically: every observable
    /// state must be equal bit for bit, step after step.
    /// </summary>
    /// <remarks>
    /// Same headless pattern as <see cref="TerrainSupportStepTests"/>: the motor is a
    /// <c>UdonSharpBehaviour</c>, added to a temporary <see cref="GameObject"/> by reflection
    /// and stepped with <c>StepBall(0.02f)</c>. Both hosts are <c>DontSave</c> and destroyed in
    /// <see cref="TearDown"/>. One motor keeps the shortcuts on; the other runs
    /// <c>SetContactReuseEnabled(false)</c>, i.e. the code path as it was before them.
    /// </remarks>
    public class ContactReuseTests
    {
        private const string MotorTypeName =
            "VRCKatamari.BallMotor.KatamariBallMotor, VRCKatamari.Runtime";
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic |
            BindingFlags.Public;

        private sealed class Rig
        {
            public GameObject Host;
            public Component Motor;
            public Type MotorType;

            public object Invoke(string name, params object[] args)
            {
                MethodInfo method = MotorType.GetMethod(name, Any);
                Assert.IsNotNull(method, name + " not found");
                return method.Invoke(Motor, args);
            }

            public void SetField(string name, object value)
            {
                FieldInfo field = MotorType.GetField(name, Any);
                Assert.IsNotNull(field, name + " field not found");
                field.SetValue(Motor, value);
            }

            public void Step(int count)
            {
                for (int i = 0; i < count; i++) Invoke("StepBall", 0.02f);
            }
        }

        private Type motorType;
        private Rig reuse;
        private Rig reference;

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
            reuse = Create("ContactReuseTests.On");
            reference = Create("ContactReuseTests.Off");
            reference.Invoke("SetContactReuseEnabled", false);
            Assert.IsTrue((bool)reuse.Invoke("IsContactReuseEnabled"));
            Assert.IsFalse((bool)reference.Invoke("IsContactReuseEnabled"));
        }

        private Rig Create(string name)
        {
            Rig rig = new Rig();
            rig.MotorType = motorType;
            rig.Host = new GameObject(name);
            rig.Host.hideFlags = HideFlags.DontSave;
            rig.Motor = rig.Host.AddComponent(motorType);
            rig.Invoke("Start");
            return rig;
        }

        [TearDown]
        public void TearDown()
        {
            if (reuse != null && reuse.Host != null) UnityEngine.Object.DestroyImmediate(reuse.Host);
            if (reference != null && reference.Host != null)
                UnityEngine.Object.DestroyImmediate(reference.Host);
            reuse = null;
            reference = null;
        }

        /// <summary>A flat (cells x cells) patch of 4 x 4 m centred on the origin, one chunk.</summary>
        private static void FlatMesh(float height, int cells, float offsetX, out Vector3[] vertices,
            out int[] indices)
        {
            int side = cells + 1;
            vertices = new Vector3[side * side];
            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    vertices[z * side + x] = new Vector3(offsetX - 2f + 4f * x / cells, height,
                        -2f + 4f * z / cells);
                }
            }
            indices = new int[cells * cells * 6];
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
        }

        private static void Register(Rig rig, float height, int cells, float offsetX)
        {
            Vector3[] vertices;
            int[] indices;
            FlatMesh(height, cells, offsetX, out vertices, out indices);
            rig.Invoke("SetTerrainMeshContactEnabled", true);
            Assert.IsTrue((bool)rig.Invoke("SetTerrainMesh", vertices, vertices.Length, indices,
                indices.Length, new[] { 0 }, new[] { indices.Length / 3 }, new[] { 0 }, 1),
                "the mesh registered");
        }

        private static void AssertSameState(Rig on, Rig off, string when)
        {
            Vector3 a = (Vector3)on.Invoke("GetCenterWorld");
            Vector3 b = (Vector3)off.Invoke("GetCenterWorld");
            Assert.AreEqual(b.x, a.x, when + " centre x");
            Assert.AreEqual(b.y, a.y, when + " centre y");
            Assert.AreEqual(b.z, a.z, when + " centre z");
            Vector3 va = (Vector3)on.Invoke("GetPlanarVelocity");
            Vector3 vb = (Vector3)off.Invoke("GetPlanarVelocity");
            Assert.AreEqual(vb.x, va.x, when + " velocity x");
            Assert.AreEqual(vb.y, va.y, when + " velocity y");
            Assert.AreEqual(vb.z, va.z, when + " velocity z");
            Assert.AreEqual((int)off.Invoke("GetContactCount"), (int)on.Invoke("GetContactCount"),
                when + " contact count");
            Assert.AreEqual((int)off.Invoke("GetSupportSurfaceId"),
                (int)on.Invoke("GetSupportSurfaceId"), when + " support surface");
            Assert.AreEqual((int)off.Invoke("GetSupportKind"), (int)on.Invoke("GetSupportKind"),
                when + " support kind");
            Assert.AreEqual((float)off.Invoke("GetSupportSurfaceHeightWorldM"),
                (float)on.Invoke("GetSupportSurfaceHeightWorldM"), when + " support height");
            Assert.AreEqual((int)off.Invoke("GetContactSolveFailureCount"),
                (int)on.Invoke("GetContactSolveFailureCount"), when + " failures");
            for (int i = 0; i < (int)off.Invoke("GetContactCount"); i++)
            {
                Vector3 na = (Vector3)on.Invoke("GetContactNormal", i);
                Vector3 nb = (Vector3)off.Invoke("GetContactNormal", i);
                Assert.AreEqual(nb.x, na.x, when + " contact " + i + " normal x");
                Assert.AreEqual(nb.y, na.y, when + " contact " + i + " normal y");
                Assert.AreEqual(nb.z, na.z, when + " contact " + i + " normal z");
                Assert.AreEqual((float)off.Invoke("GetContactDepth", i),
                    (float)on.Invoke("GetContactDepth", i), when + " contact " + i + " depth");
                Assert.AreEqual((int)off.Invoke("GetContactSurfaceId", i),
                    (int)on.Invoke("GetContactSurfaceId", i), when + " contact " + i + " surface");
            }
        }

        [Test]
        public void DrivingOffTheMeshAndBackGivesTheSameStateStepForStep()
        {
            // Both motors see one 4 x 4 m mesh. The ball is driven forward over its edge (the
            // support answer flips from yes to no on the way), steered round, then left idle:
            // every step compares equal, including the steps that reuse the memo.
            Register(reuse, 0f, 16, 0f);
            Register(reference, 0f, 16, 0f);
            reuse.Step(2);
            reference.Step(2);
            AssertSameState(reuse, reference, "after settling");
            foreach (Rig rig in new[] { reuse, reference }) rig.SetField("debugForward", 1f);
            for (int i = 0; i < 160; i++)
            {
                reuse.Step(1);
                reference.Step(1);
                AssertSameState(reuse, reference, "driving step " + i);
            }
            foreach (Rig rig in new[] { reuse, reference })
            {
                rig.SetField("debugForward", 0f);
                rig.SetField("debugTurn", 1f);
            }
            for (int i = 0; i < 60; i++)
            {
                reuse.Step(1);
                reference.Step(1);
                AssertSameState(reuse, reference, "turning step " + i);
            }
            foreach (Rig rig in new[] { reuse, reference }) rig.SetField("debugTurn", 0f);
            for (int i = 0; i < 120; i++)
            {
                reuse.Step(1);
                reference.Step(1);
                AssertSameState(reuse, reference, "idle step " + i);
            }
            Assert.AreEqual(0, (int)reference.Invoke("GetSupportReuseCount"),
                "the reference path never reuses");
        }

        [Test]
        public void ABallAtRestReusesTheSupportAnswerAndTheStateStaysEqual()
        {
            Register(reuse, 0f, 16, 0f);
            Register(reference, 0f, 16, 0f);
            reuse.Step(40);
            reference.Step(40);
            AssertSameState(reuse, reference, "at rest");
            Assert.That((int)reuse.Invoke("GetSupportReuseCount"), Is.GreaterThan(20),
                "a ball standing still is posed exactly like the step before, so the " +
                "support yes/no is answered from the memo on nearly every step");
            Assert.IsTrue((bool)reuse.Invoke("WasSupportReusedLastStep"));
            Assert.AreEqual(0, (int)reuse.Invoke("GetTerrainTrianglesTested"),
                "a reused step walks no triangle for the support");
        }

        [Test]
        public void AReplacedMeshInvalidatesTheMemo()
        {
            Register(reuse, 0f, 16, 0f);
            reuse.Step(10);
            int before = (int)reuse.Invoke("GetSupportReuseCount");
            Assert.That(before, Is.GreaterThan(0), "the memo is warm");

            // Swap in a mesh that is nowhere near the ball: the same pose now has no support
            // from the mesh, so a stale answer would be a wrong one.
            reuse.Invoke("ClearTerrainMesh");
            Register(reuse, 0f, 16, 20f);
            reuse.Step(1);
            Assert.AreEqual(before, (int)reuse.Invoke("GetSupportReuseCount"),
                "the first step on the new mesh queries the mesh again");
            Assert.IsFalse((bool)reuse.Invoke("WasSupportReusedLastStep"));
        }
    }
}
