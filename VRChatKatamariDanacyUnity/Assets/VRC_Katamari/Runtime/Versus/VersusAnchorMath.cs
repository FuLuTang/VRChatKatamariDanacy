using System;
using System.Collections.Generic;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// Picks the versus bank-anchor positions from the level's own terrain, so the anchors are
    /// derived data and not hand-placed numbers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// VERSUS_MODE §2.4: the original has no bank zones, so they are project-placed. The first
    /// version has 4 anchors, each on level ground, far enough from every spawn point, not
    /// inside an obstacle, and every pair of them (and each spawn) reachable on the ground. This
    /// class turns those words into a deterministic selection: no random numbers, ties go to the
    /// lower triangle index, so a re-import reproduces the same anchors.
    /// </para>
    /// <para>
    /// The inputs are flat arrays (<c>x,y,z</c> triples, a triangle index list, box rows) so the
    /// rule is testable on a hand-made grid. Triangle winding is the one the terrain files use:
    /// <c>cross(b - a, c - a).y &gt; 0</c> is a face looking up.
    /// </para>
    /// <para>
    /// Every number below is a PROJECT value to be judged by playing, not an original value; the
    /// importer reports the anchors it chose so a change of a value is visible.
    /// </para>
    /// </remarks>
    public static class VersusAnchorMath
    {
        public const int AnchorCount = 4;

        /// <summary>A face with at least this upward normal can be walked (about 45 degrees).</summary>
        public const float WalkableNormalY = 0.7f;

        /// <summary>An anchor stands on a face at least this level (about 20 degrees).</summary>
        public const float FlatNormalY = 0.94f;

        /// <summary>The ground around an anchor must be level out to this radius, metres.</summary>
        public const float FlatRadiusM = 3f;

        /// <summary>Largest height difference inside that radius, metres.</summary>
        public const float FlatHeightSpreadM = 0.15f;

        /// <summary>An anchor keeps at least this far from every spawn point, metres.</summary>
        public const float MinSpawnDistanceM = 15f;

        /// <summary>An anchor keeps this far outside every obstacle box footprint, metres.</summary>
        public const float SolidMarginM = 3f;

        /// <summary>Floats per obstacle box row: centre xyz, half size xyz, rotation quaternion xyzw.</summary>
        public const int BoxStride = 10;

        /// <summary>The upward component of a triangle's unit normal; 0 for a degenerate triangle.</summary>
        public static float NormalY(float[] vertices, int a, int b, int c)
        {
            float ux = vertices[b * 3] - vertices[a * 3];
            float uy = vertices[b * 3 + 1] - vertices[a * 3 + 1];
            float uz = vertices[b * 3 + 2] - vertices[a * 3 + 2];
            float vx = vertices[c * 3] - vertices[a * 3];
            float vy = vertices[c * 3 + 1] - vertices[a * 3 + 1];
            float vz = vertices[c * 3 + 2] - vertices[a * 3 + 2];
            float nx = uy * vz - uz * vy;
            float ny = uz * vx - ux * vz;
            float nz = ux * vy - uy * vx;
            float length = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (length < 1e-9f) return 0f;
            return ny / length;
        }

        /// <summary>
        /// Groups the walkable triangles (normal.y at least <paramref name="minNormalY"/>) into
        /// connected pieces: two triangles join when they share an edge. Writes the piece number
        /// per triangle (-1 for a face that is not walkable) and returns the piece count.
        /// </summary>
        public static int WalkableComponents(float[] vertices, int[] indices, float minNormalY,
            int[] componentOfTriangle)
        {
            int triangles = indices.Length / 3;
            int[] parent = new int[triangles];
            bool[] walkable = new bool[triangles];
            for (int t = 0; t < triangles; t++)
            {
                parent[t] = t;
                walkable[t] = NormalY(vertices, indices[t * 3], indices[t * 3 + 1], indices[t * 3 + 2]) >= minNormalY;
            }

            long stride = vertices.Length / 3 + 1;
            Dictionary<long, int> firstOwner = new Dictionary<long, int>();
            for (int t = 0; t < triangles; t++)
            {
                if (!walkable[t]) continue;
                for (int e = 0; e < 3; e++)
                {
                    int p = indices[t * 3 + e];
                    int q = indices[t * 3 + (e + 1) % 3];
                    long key = p < q ? p * stride + q : q * stride + p;
                    int other;
                    if (firstOwner.TryGetValue(key, out other)) Union(parent, t, other);
                    else firstOwner[key] = t;
                }
            }

            int[] label = new int[triangles];
            for (int t = 0; t < triangles; t++) label[t] = -1;
            int count = 0;
            for (int t = 0; t < triangles; t++)
            {
                if (!walkable[t]) { componentOfTriangle[t] = -1; continue; }
                int root = Find(parent, t);
                if (label[root] < 0) { label[root] = count; count++; }
                componentOfTriangle[t] = label[root];
            }
            return count;
        }

        /// <summary>The piece with the most triangles (lowest number on a tie), or -1 when there is none.</summary>
        public static int LargestComponent(int[] componentOfTriangle, int componentCount)
        {
            if (componentCount <= 0) return -1;
            int[] sizes = new int[componentCount];
            for (int t = 0; t < componentOfTriangle.Length; t++)
            {
                int c = componentOfTriangle[t];
                if (c >= 0 && c < componentCount) sizes[c]++;
            }
            int best = 0;
            for (int c = 1; c < componentCount; c++)
            {
                if (sizes[c] > sizes[best]) best = c;
            }
            return best;
        }

        /// <summary>
        /// True when (x, z) lies inside a box row grown by <paramref name="marginM"/> on the
        /// horizontal axes. Height is ignored: an obstacle footprint is enough to keep a bank
        /// zone out of its way.
        /// </summary>
        public static bool InsideBoxFootprint(float[] boxes, int boxIndex, float x, float y, float z, float marginM)
        {
            int o = boxIndex * BoxStride;
            float px = x - boxes[o];
            float py = y - boxes[o + 1];
            float pz = z - boxes[o + 2];
            // Rotate the offset by the inverse of the box rotation (conjugate of a unit quaternion).
            float qx = -boxes[o + 6];
            float qy = -boxes[o + 7];
            float qz = -boxes[o + 8];
            float qw = boxes[o + 9];
            float tx = 2f * (qy * pz - qz * py);
            float ty = 2f * (qz * px - qx * pz);
            float tz = 2f * (qx * py - qy * px);
            float lx = px + qw * tx + (qy * tz - qz * ty);
            float lz = pz + qw * tz + (qx * ty - qy * tx);
            return Math.Abs(lx) <= boxes[o + 3] + marginM && Math.Abs(lz) <= boxes[o + 5] + marginM;
        }

        /// <summary>
        /// True when the ground around (cx, cz) is level and present all the way out to
        /// <paramref name="radiusM"/>: the centre and 16 points (two rings of 8) each lie on a
        /// face of the given piece within <paramref name="spreadM"/> of the centre height.
        /// </summary>
        public static bool IsLevelDisc(float[] vertices, int[] indices, int[] componentOfTriangle,
            int component, float cx, float cy, float cz, float radiusM, float spreadM)
        {
            if (!HasGround(vertices, indices, componentOfTriangle, component, cx, cz, cy, spreadM)) return false;
            for (int ring = 1; ring <= 2; ring++)
            {
                float r = radiusM * ring / 2f;
                for (int k = 0; k < 8; k++)
                {
                    double angle = k * Math.PI / 4.0;
                    float x = cx + r * (float)Math.Cos(angle);
                    float z = cz + r * (float)Math.Sin(angle);
                    if (!HasGround(vertices, indices, componentOfTriangle, component, x, z, cy, spreadM)) return false;
                }
            }
            return true;
        }

        private static bool HasGround(float[] vertices, int[] indices, int[] componentOfTriangle,
            int component, float x, float z, float referenceY, float spreadM)
        {
            int triangles = indices.Length / 3;
            for (int t = 0; t < triangles; t++)
            {
                if (componentOfTriangle[t] != component) continue;
                float y;
                if (!TryHeightAt(vertices, indices[t * 3], indices[t * 3 + 1], indices[t * 3 + 2], x, z, out y)) continue;
                if (Math.Abs(y - referenceY) <= spreadM) return true;
            }
            return false;
        }

        /// <summary>The height of triangle (a, b, c) above the point (x, z), when the point is inside its footprint.</summary>
        public static bool TryHeightAt(float[] vertices, int a, int b, int c, float x, float z, out float y)
        {
            y = 0f;
            float ax = vertices[a * 3];
            float az = vertices[a * 3 + 2];
            float bx = vertices[b * 3];
            float bz = vertices[b * 3 + 2];
            float cx = vertices[c * 3];
            float cz = vertices[c * 3 + 2];
            float det = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
            if (Math.Abs(det) < 1e-9f) return false;
            float l1 = ((bz - cz) * (x - cx) + (cx - bx) * (z - cz)) / det;
            float l2 = ((cz - az) * (x - cx) + (ax - cx) * (z - cz)) / det;
            float l3 = 1f - l1 - l2;
            const float eps = -1e-5f;
            if (l1 < eps || l2 < eps || l3 < eps) return false;
            y = l1 * vertices[a * 3 + 1] + l2 * vertices[b * 3 + 1] + l3 * vertices[c * 3 + 1];
            return true;
        }

        /// <summary>
        /// Chooses up to <paramref name="wanted"/> anchors. A candidate is the centroid of a
        /// level face of <paramref name="component"/>; it must keep
        /// <see cref="MinSpawnDistanceM"/> from every spawn, stay <see cref="SolidMarginM"/> out of
        /// every obstacle box, and pass <see cref="IsLevelDisc"/>. Among the candidates the next
        /// anchor is the one farthest from everything already chosen (spawns included), so the
        /// anchors spread over the arena.
        /// </summary>
        /// <param name="spawnXz">Spawn points as (x, z) pairs.</param>
        /// <param name="boxes">Obstacle rows of <see cref="BoxStride"/> floats each.</param>
        /// <param name="chosenXyz">Receives the anchor points, 3 floats each; length at least 3 * wanted.</param>
        /// <returns>How many anchors were chosen (fewer than wanted when the level has no room).</returns>
        public static int SelectAnchors(float[] vertices, int[] indices, int[] componentOfTriangle,
            int component, float[] spawnXz, int spawnCount, float[] boxes, int boxCount, int wanted,
            float[] chosenXyz)
        {
            int triangles = indices.Length / 3;
            List<float> cx = new List<float>();
            List<float> cy = new List<float>();
            List<float> cz = new List<float>();
            for (int t = 0; t < triangles; t++)
            {
                if (componentOfTriangle[t] != component) continue;
                int a = indices[t * 3];
                int b = indices[t * 3 + 1];
                int c = indices[t * 3 + 2];
                if (NormalY(vertices, a, b, c) < FlatNormalY) continue;
                float x = (vertices[a * 3] + vertices[b * 3] + vertices[c * 3]) / 3f;
                float y = (vertices[a * 3 + 1] + vertices[b * 3 + 1] + vertices[c * 3 + 1]) / 3f;
                float z = (vertices[a * 3 + 2] + vertices[b * 3 + 2] + vertices[c * 3 + 2]) / 3f;

                bool ok = true;
                for (int s = 0; s < spawnCount && ok; s++)
                {
                    if (Distance(x, z, spawnXz[s * 2], spawnXz[s * 2 + 1]) < MinSpawnDistanceM) ok = false;
                }
                for (int k = 0; k < boxCount && ok; k++)
                {
                    if (InsideBoxFootprint(boxes, k, x, y, z, SolidMarginM)) ok = false;
                }
                if (!ok) continue;
                cx.Add(x);
                cy.Add(y);
                cz.Add(z);
            }

            int candidates = cx.Count;
            bool[] rejected = new bool[candidates];
            int chosen = 0;
            while (chosen < wanted)
            {
                int best = -1;
                float bestScore = -1f;
                for (int i = 0; i < candidates; i++)
                {
                    if (rejected[i]) continue;
                    float score = float.MaxValue;
                    for (int s = 0; s < spawnCount; s++)
                    {
                        float d = Distance(cx[i], cz[i], spawnXz[s * 2], spawnXz[s * 2 + 1]);
                        if (d < score) score = d;
                    }
                    for (int k = 0; k < chosen; k++)
                    {
                        float d = Distance(cx[i], cz[i], chosenXyz[k * 3], chosenXyz[k * 3 + 2]);
                        if (d < score) score = d;
                    }
                    if (score > bestScore) { bestScore = score; best = i; }
                }
                if (best < 0) break;

                if (!IsLevelDisc(vertices, indices, componentOfTriangle, component, cx[best], cy[best],
                        cz[best], FlatRadiusM, FlatHeightSpreadM))
                {
                    rejected[best] = true;
                    continue;
                }
                chosenXyz[chosen * 3] = cx[best];
                chosenXyz[chosen * 3 + 1] = cy[best];
                chosenXyz[chosen * 3 + 2] = cz[best];
                rejected[best] = true;
                chosen++;
            }
            return chosen;
        }

        private static float Distance(float ax, float az, float bx, float bz)
        {
            float dx = ax - bx;
            float dz = az - bz;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        private static int Find(int[] parent, int t)
        {
            while (parent[t] != t)
            {
                parent[t] = parent[parent[t]];
                t = parent[t];
            }
            return t;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra == rb) return;
            if (ra < rb) parent[rb] = ra;
            else parent[ra] = rb;
        }
    }
}
