using System;
using System.Globalization;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// What the versus overlay decides about a reference versus level, as pure functions: which
    /// original start table belongs to a level, how an original object's collision is
    /// corrected, the round length, and the parser of the original start table.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The collision corrections are owner 2026-11-23 (OPEN_DECISIONS, vs_2 spawn slots): the
    /// convenience store <c>CONVENI03_F</c> that holds slot 0/1 on its roof needs collision, and
    /// the grass platform <c>VSGREEN01_E</c> that slot 4/5 stand inside is <c>u8NoCrash=1</c> in
    /// the original, so it must not collide. Both are keyed by the original <c>MonoID</c>
    /// (<c>wlk_mono_NNNN</c> in the placement data), not by item id: the id is an instance
    /// number, the MonoID is what the object is.
    /// </para>
    /// <para>
    /// The placement file of a reference level is read-only and is regenerated outside the
    /// repository, so the corrections live here as an overlay that the importer applies to the
    /// parsed document, never as an edit of the file.
    /// </para>
    /// </remarks>
    public static class VersusLevelRules
    {
        /// <summary>The importer does nothing to this object.</summary>
        public const int ActionNone = 0;

        /// <summary>The prop is solid ground for the ball: add an invisible box collision at its pose.</summary>
        public const int ActionAddCollisionBox = 1;

        /// <summary>The object must not collide with the ball (original <c>u8NoCrash</c>).</summary>
        public const int ActionRemoveCollision = 2;

        /// <summary>WLK <c>CONVENI03_F</c>, the convenience store (slot 0/1 stand on its roof).</summary>
        public const int MonoConvenienceStore = 2344;

        /// <summary>WLK <c>VSGREEN01_E</c>, the grass platform (slot 4/5 stand inside it).</summary>
        public const int MonoGreenPlatform = 2460;

        /// <summary>Round length in seconds: the original sports mode is 3 minutes (OPEN_DECISIONS 2026-11-26).</summary>
        public const float RoundSeconds = 180f;

        private const string DefPrefix = "wlk_mono_";

        /// <summary>The <c>ssCoreInit_*</c> table of a versus level id, or null for a level that has none here.</summary>
        public static string CoreInitTableFor(string levelId)
        {
            if (string.Equals(levelId, "_ref_wlk_vs2", StringComparison.Ordinal)) return "ssCoreInit_vs_2";
            return null;
        }

        /// <summary>Parses <c>wlk_mono_NNNN</c> into the original MonoID.</summary>
        public static bool TryParseMonoId(string defId, out int monoId)
        {
            monoId = -1;
            if (defId == null || !defId.StartsWith(DefPrefix, StringComparison.Ordinal)) return false;
            string digits = defId.Substring(DefPrefix.Length);
            if (digits.Length == 0 || digits.Length > 6) return false;
            for (int i = 0; i < digits.Length; i++)
            {
                if (digits[i] < '0' || digits[i] > '9') return false;
            }
            monoId = int.Parse(digits, CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>The correction for an original object (one of the <c>Action*</c> values).</summary>
        public static int ActionFor(int monoId)
        {
            if (monoId == MonoConvenienceStore) return ActionAddCollisionBox;
            if (monoId == MonoGreenPlatform) return ActionRemoveCollision;
            return ActionNone;
        }

        /// <summary>The correction for a def id; <see cref="ActionNone"/> when the id is not a WLK def.</summary>
        public static int ActionForDef(string defId)
        {
            int monoId;
            if (!TryParseMonoId(defId, out monoId)) return ActionNone;
            return ActionFor(monoId);
        }

        /// <summary>
        /// Parses the rows of one table out of <c>mission_core_init_posi.tsv</c> (columns
        /// <c>field slot posX posY posZ s32Dir s32Size_mm hash16</c>, tab separated, one header
        /// line). The arrays are indexed by slot; every slot of the table must be present once.
        /// </summary>
        /// <returns>
        /// False with a reason when the table is missing, has a bad row, repeats or skips a slot,
        /// or its slot count is not <see cref="VersusSpawnMath.SlotCount"/>.
        /// </returns>
        public static bool TryParseCoreInitTable(string[] lines, string tableName, float[] positionCm,
            int[] dir, int[] sizeMm, out string error)
        {
            error = null;
            if (lines == null || tableName == null || positionCm == null || dir == null || sizeMm == null
                || positionCm.Length != VersusSpawnMath.SlotCount * 3
                || dir.Length != VersusSpawnMath.SlotCount || sizeMm.Length != VersusSpawnMath.SlotCount)
            {
                error = "bad arguments";
                return false;
            }

            bool[] seen = new bool[VersusSpawnMath.SlotCount];
            int rows = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line == null || line.Length == 0) continue;
                string[] cells = line.Split('\t');
                if (cells.Length < 7 || !string.Equals(cells[0], tableName, StringComparison.Ordinal)) continue;

                int slot;
                float x;
                float y;
                float z;
                int d;
                int size;
                if (!int.TryParse(cells[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out slot)
                    || !float.TryParse(cells[2], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                    || !float.TryParse(cells[3], NumberStyles.Float, CultureInfo.InvariantCulture, out y)
                    || !float.TryParse(cells[4], NumberStyles.Float, CultureInfo.InvariantCulture, out z)
                    || !int.TryParse(cells[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out d)
                    || !int.TryParse(cells[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out size))
                {
                    error = "line " + (i + 1) + " of table '" + tableName + "' is not numeric";
                    return false;
                }
                if (slot < 0 || slot >= VersusSpawnMath.SlotCount)
                {
                    error = "line " + (i + 1) + ": slot " + slot + " is outside 0.." + (VersusSpawnMath.SlotCount - 1);
                    return false;
                }
                if (seen[slot])
                {
                    error = "slot " + slot + " of table '" + tableName + "' appears twice";
                    return false;
                }
                if (float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y)
                    || float.IsNaN(z) || float.IsInfinity(z))
                {
                    error = "slot " + slot + " has a non-finite coordinate";
                    return false;
                }

                seen[slot] = true;
                positionCm[slot * 3] = x;
                positionCm[slot * 3 + 1] = y;
                positionCm[slot * 3 + 2] = z;
                dir[slot] = d;
                sizeMm[slot] = size;
                rows++;
            }

            if (rows != VersusSpawnMath.SlotCount)
            {
                error = "table '" + tableName + "' has " + rows + " slot rows, expected " + VersusSpawnMath.SlotCount;
                return false;
            }
            return true;
        }
    }
}
