using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The pure part of writing Blender-baked light probes into the hub (owner/Lead 2026-12-03:
    /// Unity's own probes came out 2-6 times brighter than the Blender lightmap and bluer, by
    /// direction; the props, lit by probes, clipped to white). Blender renders the light arriving
    /// at each probe and reports, for a fixed set of directions n, how bright a white diffuse
    /// surface facing n would be there - the same quantity a probe evaluates to. Apply asks
    /// Unity's own <c>SphericalHarmonicsL2.Evaluate</c> for each coefficient's response in those
    /// directions (no assumption about Unity's SH normalisation) and solves the 9 coefficients per
    /// colour channel by least squares (<see cref="Solve"/>). Probes are matched by position
    /// (<see cref="MatchProbes"/>): a probe set that changed since the bake is refused.
    /// </summary>
    /// <remarks>No engine calls: tested in EditMode on synthetic data.</remarks>
    internal static class HubProbeMath
    {
        /// <summary>Coefficients per channel of an L2 spherical-harmonics probe.</summary>
        public const int Coefficients = 9;

        /// <summary>
        /// Least-squares coefficients c (length <see cref="Coefficients"/>) with basis x c ~ values,
        /// where basis[i, k] is coefficient k's response in direction i. False when the directions
        /// do not determine all coefficients (fewer than 9, or degenerate).
        /// </summary>
        public static bool Solve(float[,] basis, float[] values, out float[] coefficients)
        {
            coefficients = null;
            int n = basis.GetLength(0), m = basis.GetLength(1);
            if (m != Coefficients || values.Length != n || n < m) return false;
            // normal equations (B^T B) c = B^T v, in double
            var a = new double[m, m + 1];
            for (int r = 0; r < m; r++)
            {
                for (int c = 0; c < m; c++)
                {
                    double s = 0;
                    for (int i = 0; i < n; i++) s += (double)basis[i, r] * basis[i, c];
                    a[r, c] = s;
                }
                double t = 0;
                for (int i = 0; i < n; i++) t += (double)basis[i, r] * values[i];
                a[r, m] = t;
            }
            double scale = 0;
            for (int r = 0; r < m; r++) scale = Math.Max(scale, Math.Abs(a[r, r]));
            if (scale <= 0) return false;
            for (int col = 0; col < m; col++)
            {
                int pivot = col;
                for (int r = col + 1; r < m; r++)
                    if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col])) pivot = r;
                if (Math.Abs(a[pivot, col]) < 1e-9 * scale) return false;
                if (pivot != col)
                    for (int c = col; c <= m; c++) { double tmp = a[col, c]; a[col, c] = a[pivot, c]; a[pivot, c] = tmp; }
                for (int r = 0; r < m; r++)
                {
                    if (r == col) continue;
                    double f = a[r, col] / a[col, col];
                    if (f == 0) continue;
                    for (int c = col; c <= m; c++) a[r, c] -= f * a[col, c];
                }
            }
            coefficients = new float[m];
            for (int r = 0; r < m; r++) coefficients[r] = (float)(a[r, m] / a[r, r]);
            return true;
        }

        /// <summary>
        /// The most a probe's L2 fit may miss its brightest direction by, as a share of that
        /// brightness. An L2 (9-coefficient) fit cannot follow irradiance exactly: for a single
        /// directional source (clamped cosine, max(0, n.l)) sampled in the bake's 26 directions it
        /// misses by up to 11.1 % of the peak (2000 random directions; with ambient light it is
        /// less). Real lighting is never sharper than one direction, so more than this means the
        /// data is wrong: one blocked direction (a sensor inside geometry) on the hub's probes
        /// misses by 13 % or more in 95 % of cases, a blocked brightest direction by 60 % or more.
        /// The hub's first Blender probes (2026-12-03) miss by at most 6.4 % (median 2.9 %).
        /// A fixed absolute bound (0.05) refused them: the brightest probes, under the north
        /// windows, are 4 times brighter than the median and miss by up to 0.2 in absolute terms.
        /// </summary>
        public const float MaxRelativeResidual = 0.12f;

        /// <summary>A fit's largest miss as a share of the probe's brightest value (0 for a dark probe).</summary>
        public static float RelativeResidual(float residual, float peak)
        {
            return peak > 1e-4f ? residual / peak : 0f;
        }

        /// <summary>The largest |basis x c - values| over the directions.</summary>
        public static float Residual(float[,] basis, float[] coefficients, float[] values)
        {
            float worst = 0f;
            for (int i = 0; i < values.Length; i++)
            {
                double s = 0;
                for (int k = 0; k < coefficients.Length; k++) s += (double)basis[i, k] * coefficients[k];
                worst = Math.Max(worst, (float)Math.Abs(s - values[i]));
            }
            return worst;
        }

        /// <summary>
        /// For each scene probe, the index of the baked probe at the same position (within
        /// toleranceM), or the reason they do not correspond: other counts, or a scene probe with
        /// no baked probe there (the probes changed since the layout was exported: rebake).
        /// </summary>
        public static string MatchProbes(IList<Vector3> scene, IList<Vector3> baked, float toleranceM, out int[] bakedOf)
        {
            bakedOf = null;
            if (scene.Count != baked.Count)
                return "the scene has " + scene.Count + " hub light probes, the Blender bake " + baked.Count;
            var taken = new bool[baked.Count];
            var map = new int[scene.Count];
            var cell = new Dictionary<long, List<int>>();
            float size = Math.Max(toleranceM * 4f, 1e-4f);
            for (int j = 0; j < baked.Count; j++)
            {
                long key = Key(baked[j], size);
                List<int> list;
                if (!cell.TryGetValue(key, out list)) cell[key] = list = new List<int>();
                list.Add(j);
            }
            for (int i = 0; i < scene.Count; i++)
            {
                int found = -1;
                Vector3 p = scene[i];
                for (int dx = -1; dx <= 1 && found < 0; dx++)
                    for (int dy = -1; dy <= 1 && found < 0; dy++)
                        for (int dz = -1; dz <= 1 && found < 0; dz++)
                        {
                            List<int> list;
                            if (!cell.TryGetValue(Key(p + new Vector3(dx, dy, dz) * size, size), out list)) continue;
                            foreach (int j in list)
                            {
                                if (taken[j] || (baked[j] - p).magnitude > toleranceM) continue;
                                found = j;
                                break;
                            }
                        }
                if (found < 0)
                    return "the hub light probe at " + p.ToString("F3") + " has no Blender probe within "
                        + (toleranceM * 1000f).ToString("0.#") + " mm";
                taken[found] = true;
                map[i] = found;
            }
            bakedOf = map;
            return null;
        }

        /// <summary>
        /// Why the scene's baked light probes must not be written now, or null. Written only from
        /// a quiet editor (no bake, compile, asset import or play-mode change running), only into a
        /// scene loaded after its lighting data last changed in this editor session, and only when
        /// the probe object is whole (as many positions and coefficient sets as probes) and the
        /// array to write has exactly that length. Writing bakedProbes crashed the Editor (SIGSEGV
        /// in LightProbes::SetBakedCoefficientsSubset) twice: right after re-importing the lightmap
        /// in the same call (2026-12-03), and in a later call after Apply Blender Lightmap and a
        /// save but no reload (2026-12-04). The one write that worked ran after the scene was closed
        /// and opened again; an Editor started fresh has loaded the scene from disk too.
        /// </summary>
        public static string WriteRefusal(bool baking, bool compiling, bool updatingAssets, bool changingPlayMode,
            bool lightingChangedSinceLoad, int count, int positions, int baked, int toWrite)
        {
            if (lightingChangedSinceLoad)
                return "the scene's lighting data changed since the scene was opened (a lightmap applied, reflection probes or "
                    + "light probes written, or lighting generated): save it, open it again (File > Open Scene) and retry";
            if (baking) return "a lighting bake is running";
            if (compiling) return "scripts are compiling";
            if (updatingAssets) return "assets are being imported";
            if (changingPlayMode) return "the Editor is in or entering Play mode";
            if (count <= 0) return "the scene has no baked light probes";
            if (positions != count || baked != count)
                return "the scene's light probes are inconsistent (" + count + " probes, " + positions + " positions, "
                    + baked + " coefficient sets)";
            if (toWrite != count) return "the coefficients to write are " + toWrite + " sets for " + count + " probes";
            return null;
        }

        private static long Key(Vector3 p, float size)
        {
            long x = (long)Math.Floor(p.x / size), y = (long)Math.Floor(p.y / size), z = (long)Math.Floor(p.z / size);
            return (x & 0x1FFFFF) | ((y & 0x1FFFFF) << 21) | ((z & 0x1FFFFF) << 42);
        }
    }
}
