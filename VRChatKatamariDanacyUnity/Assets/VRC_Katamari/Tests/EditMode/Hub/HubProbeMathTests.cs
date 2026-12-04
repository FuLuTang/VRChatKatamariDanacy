using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// EditMode tests for <c>HubProbeMath</c>: the least-squares solve of a probe's SH
    /// coefficients from its brightness in fixed directions (synthetic SH data with known
    /// coefficients) and the match of the scene's probes to the Blender-baked ones by position.
    /// </summary>
    public class HubProbeMathTests
    {
        private Type type;

        [SetUp]
        public void SetUp()
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = a.GetType("VRCKatamari.Editor.Hub.HubProbeMath");
                if (type != null) break;
            }
            Assert.IsNotNull(type, "VRCKatamari.Editor.Hub.HubProbeMath not loaded");
        }

        // the 26 directions Tools/hubart/bake_hub_lightmap.py samples: axes, edges, corners
        private static List<Vector3> Directions()
        {
            var d = new List<Vector3>();
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                        if (x != 0 || y != 0 || z != 0) d.Add(new Vector3(x, y, z).normalized);
            return d;
        }

        // a real L2 SH basis (any basis serves: Apply takes Unity's own responses)
        private static float[] Basis(Vector3 n)
        {
            return new[]
            {
                0.282095f, 0.488603f * n.y, 0.488603f * n.z, 0.488603f * n.x,
                1.092548f * n.x * n.y, 1.092548f * n.y * n.z, 0.315392f * (3f * n.z * n.z - 1f),
                1.092548f * n.x * n.z, 0.546274f * (n.x * n.x - n.y * n.y),
            };
        }

        private static float[,] Matrix(List<Vector3> dirs)
        {
            var m = new float[dirs.Count, 9];
            for (int i = 0; i < dirs.Count; i++)
            {
                float[] b = Basis(dirs[i]);
                for (int k = 0; k < 9; k++) m[i, k] = b[k];
            }
            return m;
        }

        private bool Solve(float[,] basis, float[] values, out float[] c)
        {
            object[] args = { basis, values, null };
            bool ok = (bool)type.GetMethod("Solve").Invoke(null, args);
            c = (float[])args[2];
            return ok;
        }

        [Test]
        public void TheSolveRecoversKnownCoefficients()
        {
            List<Vector3> dirs = Directions();
            float[,] basis = Matrix(dirs);
            var rng = new System.Random(7);
            for (int trial = 0; trial < 20; trial++)
            {
                var known = new float[9];
                for (int k = 0; k < 9; k++) known[k] = (float)(rng.NextDouble() * 4.0 - 2.0);
                var values = new float[dirs.Count];
                for (int i = 0; i < dirs.Count; i++)
                    for (int k = 0; k < 9; k++) values[i] += basis[i, k] * known[k];
                float[] c;
                Assert.IsTrue(Solve(basis, values, out c));
                for (int k = 0; k < 9; k++) Assert.AreEqual(known[k], c[k], 1e-4f, "coefficient " + k);
                float residual = (float)type.GetMethod("Residual").Invoke(null, new object[] { basis, c, values });
                Assert.Less(residual, 1e-4f);
            }
        }

        // the fit's largest miss as a share of the brightest value
        private float RelativeMiss(float[,] basis, float[] values)
        {
            float[] c;
            Assert.IsTrue(Solve(basis, values, out c));
            float residual = (float)type.GetMethod("Residual").Invoke(null, new object[] { basis, c, values });
            float peak = 0f;
            foreach (float v in values) peak = Math.Max(peak, v);
            return (float)type.GetMethod("RelativeResidual").Invoke(null, new object[] { residual, peak });
        }

        [Test]
        public void RealLightingFitsWithinTheBoundAndABlockedSensorDoesNot()
        {
            float bound = (float)type.GetField("MaxRelativeResidual").GetValue(null);
            List<Vector3> dirs = Directions();
            float[,] basis = Matrix(dirs);
            var rng = new System.Random(11);
            for (int trial = 0; trial < 200; trial++)
            {
                // a single directional source plus some ambient: the sharpest real irradiance
                var l = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f).normalized;
                float ambient = (float)rng.NextDouble() * 0.3f;
                var values = new float[dirs.Count];
                for (int i = 0; i < dirs.Count; i++) values[i] = Math.Max(0f, Vector3.Dot(dirs[i], l)) + ambient;
                Assert.LessOrEqual(RelativeMiss(basis, values), bound, "real lighting from " + l + " passes");

                // the same light with the brightest direction's sensor blocked (inside geometry)
                int brightest = 0;
                for (int i = 1; i < dirs.Count; i++) if (values[i] > values[brightest]) brightest = i;
                float peak = values[brightest];
                values[brightest] = 0f;
                float[] c;
                Assert.IsTrue(Solve(basis, values, out c));
                float residual = (float)type.GetMethod("Residual").Invoke(null, new object[] { basis, c, values });
                Assert.Greater(residual / peak, bound, "a blocked brightest sensor is caught");
            }
        }

        [Test]
        public void TheSolveRefusesDirectionsThatCannotDetermineNineCoefficients()
        {
            float[] c;
            List<Vector3> few = Directions().GetRange(0, 8);
            Assert.IsFalse(Solve(Matrix(few), new float[8], out c), "fewer than 9 directions");
            var same = new List<Vector3>();
            for (int i = 0; i < 26; i++) same.Add(Vector3.up);
            Assert.IsFalse(Solve(Matrix(same), new float[26], out c), "one direction 26 times");
        }

        private string Match(List<Vector3> scene, List<Vector3> baked, out int[] map)
        {
            object[] args = { scene, baked, 0.001f, null };
            var refusal = (string)type.GetMethod("MatchProbes").Invoke(null, args);
            map = (int[])args[3];
            return refusal;
        }

        private string Refusal(bool baking, bool compiling, bool updating, bool playing, int count, int positions, int baked, int toWrite,
            bool changedSinceLoad = false)
        {
            return (string)type.GetMethod("WriteRefusal").Invoke(null,
                new object[] { baking, compiling, updating, playing, changedSinceLoad, count, positions, baked, toWrite });
        }

        [Test]
        public void ProbesAreWrittenOnlyFromAQuietEditorIntoAWholeProbeSet()
        {
            Assert.IsNull(Refusal(false, false, false, false, 558, 558, 558, 558));
            StringAssert.Contains("bake", Refusal(true, false, false, false, 558, 558, 558, 558));
            StringAssert.Contains("compiling", Refusal(false, true, false, false, 558, 558, 558, 558));
            StringAssert.Contains("imported", Refusal(false, false, true, false, 558, 558, 558, 558));
            StringAssert.Contains("Play", Refusal(false, false, false, true, 558, 558, 558, 558));
            StringAssert.Contains("no baked light probes", Refusal(false, false, false, false, 0, 0, 0, 0));
            StringAssert.Contains("inconsistent", Refusal(false, false, false, false, 558, 558, 492, 558));
            StringAssert.Contains("sets for", Refusal(false, false, false, false, 558, 558, 558, 492));
            StringAssert.Contains("open it again", Refusal(false, false, false, false, 558, 558, 558, 558, true),
                "lighting changed since the scene was opened: reload first (the write crashed the Editor otherwise)");
        }

        [Test]
        public void ProbesMatchByPositionAndAMovedOneIsRefused()
        {
            var scene = new List<Vector3>();
            for (int x = -3; x <= 3; x++)
                for (int z = -2; z <= 2; z++)
                    foreach (float y in new[] { 0.3f, 1.2f, 2.2f }) scene.Add(new Vector3(x + 0.5f, y, z + 0.5f));
            var order = new List<int>();
            for (int i = 0; i < scene.Count; i++) order.Add(i);
            var rng = new System.Random(3);
            for (int i = order.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); int t = order[i]; order[i] = order[j]; order[j] = t; }
            var baked = new List<Vector3>();
            foreach (int i in order) baked.Add(scene[i] + new Vector3(0.0003f, -0.0002f, 0.0001f)); // float rounding in the JSON
            int[] map;
            Assert.IsNull(Match(scene, baked, out map));
            for (int i = 0; i < scene.Count; i++) Assert.AreEqual(i, order[map[i]], "scene probe " + i + " paired with its own position");

            var moved = new List<Vector3>(baked);
            moved[5] += new Vector3(0.005f, 0f, 0f);
            StringAssert.Contains("no Blender probe", Match(scene, moved, out map), "a probe 5 mm away is another probe");
            StringAssert.Contains("hub light probes", Match(scene, baked.GetRange(0, baked.Count - 1), out map), "a probe fewer");
        }
    }
}
