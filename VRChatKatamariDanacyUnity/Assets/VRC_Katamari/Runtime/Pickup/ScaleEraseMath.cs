using UnityEngine;
using VRCKatamari.Core;

namespace VRCKatamari.Pickup
{
    /// <summary>
    /// The pure half of "the ball outgrew it, so it is deleted": the first game's rule that a
    /// prop whose pickup size is at most a fraction of the ball's diameter and that is not on
    /// screen is removed from the map (We Love Katamari REROLL+: <c>gYm_CoreMakeCurrentSize</c>
    /// derives the erase diameter, <c>Game_Mono.sSize</c> deletes at most four per frame, only on
    /// the not-visible branch, and props that count toward the mission are exempt). No component,
    /// no transform, no allocation, no static field.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not an absorb. An erased prop gives no volume, no ledger event and no score: it is a
    /// view-state change that <see cref="PickupFieldHost"/> makes on the local client only. The
    /// host owns the state and the <c>SetActive</c>; this class only answers "is this row
    /// erasable now" and "is this sphere outside the view", so NUnit can pin both without a scene.
    /// </para>
    /// <para>
    /// "Off screen" is decided by view-cone maths from the local player's head, not by
    /// <c>Renderer.isVisible</c>: the Udon exposure of that property is unverified, and the cone
    /// is deliberately wider than any real field of view (80 degrees half-angle by default; a
    /// desktop view is about 30-50, a headset 50-60), so a prop that might be seen is kept.
    /// </para>
    /// </remarks>
    public static class ScaleEraseMath
    {
        /// <summary>The first game's usual per-level parameter: 1000 / 10000 = 10 % of the ball diameter.</summary>
        public const int DefaultParam = 1000;

        /// <summary>The parameter is a fraction of this (the original's divisor).</summary>
        public const int ParamScale = 10000;

        /// <summary>A parameter above this (10x the ball) is nonsense and is treated as this.</summary>
        public const int MaxParam = 100000;

        /// <summary><c>Game_Mono.ss16OneFrmDelCount</c> limit: at most this many props are erased per frame.</summary>
        public const int MaxErasesPerFrame = 4;

        /// <summary>Rows the host looks at per frame; the rest wait for a later frame.</summary>
        public const int RowsPerFrame = 48;

        /// <summary>Half-angle of the "might be on screen" cone, degrees.</summary>
        public const float DefaultViewHalfAngleDeg = 80f;

        /// <summary>
        /// The ball diameter the erase rule reads: the real one, unless a debug override is set
        /// (finite and above 0). The override exists so an operator can test the rule at a size the
        /// ball has not grown to (the ball's own size is re-derived from its ledger every frame, so
        /// it cannot be set from outside); it replaces the number this one rule reads and nothing
        /// else: not the ball, not the ledger, not the absorb gate.
        /// </summary>
        public static float ResolveBallDiameterM(float realDiameterM, float debugOverrideM)
        {
            if (KatamariMath.IsFiniteFloat(debugOverrideM) && debugOverrideM > 0f) return debugOverrideM;
            return realDiameterM;
        }

        /// <summary>
        /// The erase diameter in whole millimetres: <c>ballMm * param / 10000</c>, truncated like the
        /// original's float divide-and-convert. 0 (nothing is erasable) for a ball of no size or a
        /// parameter of 0 or less; a parameter above <see cref="MaxParam"/> counts as that.
        /// </summary>
        public static int EraseDiameterMm(int ballDiameterMm, int param)
        {
            if (ballDiameterMm <= 0 || param <= 0) return 0;
            long p = param > MaxParam ? MaxParam : param;
            long erase = (long)ballDiameterMm * p / ParamScale;
            return erase > int.MaxValue ? int.MaxValue : (int)erase;
        }

        /// <summary>
        /// Whether a row may be erased by the size rule: its pickup size (<paramref name="reqMm"/>,
        /// whole mm, negative = invalid) is at most the erase diameter. An exempt row (it counts
        /// toward the mission, or it is part of a stack) is never erasable, and an erase diameter
        /// of 0 erases nothing.
        /// </summary>
        public static bool IsErasable(float reqMm, int eraseMm, bool exempt)
        {
            if (exempt || eraseMm <= 0) return false;
            if (!KatamariMath.IsFiniteFloat(reqMm) || reqMm < 0f) return false;
            return reqMm <= eraseMm;
        }

        /// <summary>
        /// True when the whole bounding sphere lies outside the view cone, i.e. the angle between
        /// the view direction and the sphere's centre exceeds the cone's half-angle plus the sphere's
        /// angular radius. A viewer inside the sphere, or any input that is not finite, answers false
        /// ("cannot tell, so it may be seen"): the caller keeps the prop.
        /// </summary>
        public static bool IsOutsideView(Vector3 viewPosition, Vector3 viewForward, Vector3 center,
            float radiusM, float halfAngleDeg)
        {
            if (!KatamariMath.IsFiniteVector(viewPosition) || !KatamariMath.IsFiniteVector(viewForward)
                || !KatamariMath.IsFiniteVector(center) || !KatamariMath.IsFiniteFloat(radiusM)
                || !KatamariMath.IsFiniteFloat(halfAngleDeg)) return false;
            float forwardLength = Mathf.Sqrt(viewForward.x * viewForward.x + viewForward.y * viewForward.y
                + viewForward.z * viewForward.z);
            if (forwardLength < 1e-6f) return false;
            float radius = radiusM > 0f ? radiusM : 0f;
            float dx = center.x - viewPosition.x;
            float dy = center.y - viewPosition.y;
            float dz = center.z - viewPosition.z;
            float distance = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
            if (distance <= radius) return false;

            float cosAngle = (dx * viewForward.x + dy * viewForward.y + dz * viewForward.z)
                / (distance * forwardLength);
            if (cosAngle > 1f) cosAngle = 1f;
            if (cosAngle < -1f) cosAngle = -1f;
            float sinRadius = radius / distance;
            float sphereRad = Mathf.Asin(sinRadius > 1f ? 1f : sinRadius);
            float half = halfAngleDeg < 0f ? 0f : halfAngleDeg;
            float limit = half * Mathf.Deg2Rad + sphereRad;
            // The cone covers the whole sphere up to pi radians; beyond it everything is "inside".
            if (limit >= Mathf.PI) return false;
            return cosAngle < Mathf.Cos(limit);
        }

        /// <summary>
        /// Marks every row that has a stack relation (it stands on / belongs to another row, or
        /// another row stands on / belongs to it) so those rows are never erased: removing a
        /// parent would leave its children floating or falling. A short or missing column marks
        /// nothing. Returns the number of related rows.
        /// </summary>
        public static int MarkRelatedRows(int[] parentIndex, int rowCount, bool[] related)
        {
            if (related == null || rowCount <= 0) return 0;
            for (int i = 0; i < rowCount && i < related.Length; i++) related[i] = false;
            if (parentIndex == null) return 0;
            for (int i = 0; i < rowCount && i < parentIndex.Length && i < related.Length; i++)
            {
                int parent = parentIndex[i];
                if (parent < 0 || parent >= rowCount || parent >= related.Length) continue;
                related[i] = true;
                related[parent] = true;
            }
            int count = 0;
            for (int i = 0; i < rowCount && i < related.Length; i++)
            {
                if (related[i]) count = count + 1;
            }
            return count;
        }

        /// <summary>
        /// Whether the row counts toward the level's mission: the objective column has an
        /// entry for it that is not empty. An absent column counts nothing here (a level with a
        /// kind-count goal and no column has to bake one; see <c>HubAssembler.BakeObjectiveKinds</c>).
        /// </summary>
        public static bool IsObjectiveRow(string[] objectiveKinds, int row)
        {
            if (objectiveKinds == null || row < 0 || row >= objectiveKinds.Length) return false;
            string label = objectiveKinds[row];
            return label != null && label.Length > 0;
        }

        /// <summary>The cursor after one row, wrapped; a count of 0 gives 0.</summary>
        public static int NextCursor(int cursor, int rowCount)
        {
            if (rowCount <= 0) return 0;
            int next = cursor + 1;
            return next >= rowCount || next < 0 ? 0 : next;
        }

        /// <summary>How many rows to look at this frame: <see cref="RowsPerFrame"/> or all of them, if fewer.</summary>
        public static int RowsToCheck(int rowCount)
        {
            if (rowCount <= 0) return 0;
            return rowCount < RowsPerFrame ? rowCount : RowsPerFrame;
        }

        /// <summary>Whether another prop may be erased in a frame that has erased <paramref name="erasedThisFrame"/> already.</summary>
        public static bool CanEraseMore(int erasedThisFrame)
        {
            return erasedThisFrame < MaxErasesPerFrame;
        }
    }
}
