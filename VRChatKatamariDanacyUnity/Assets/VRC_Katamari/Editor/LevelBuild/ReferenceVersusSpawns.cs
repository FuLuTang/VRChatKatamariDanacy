using System;
using System.IO;
using VRCKatamari.Versus;

namespace VRCKatamari.Editor.LevelBuild
{
    /// <summary>
    /// The original versus start table (<c>ssCoreInit_*</c>: position, heading and size of each
    /// slot) from the local reference tables.
    /// </summary>
    /// <remarks>
    /// The numbers are original game data, so they are not committed: they are read from
    /// <c>%USERPROFILE%/KatamariRef/wlkrr/tables/mission_core_init_posi.tsv</c>, the same place
    /// <see cref="ReferenceCatchNames"/> reads its table, and the parser is
    /// <see cref="VersusLevelRules.TryParseCoreInitTable"/>.
    /// </remarks>
    internal static class ReferenceVersusSpawns
    {
        internal const string TableRelativePath = "KatamariRef/wlkrr/tables/mission_core_init_posi.tsv";

        internal static string TablePath()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(root, TableRelativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        /// <summary>
        /// Loads one table. <paramref name="positionCm"/> holds 3 floats per slot (the original's
        /// centimetres, before <see cref="VersusSpawnMath.OriginalToMetres"/>), the other two one
        /// int per slot.
        /// </summary>
        internal static bool TryLoad(string tableName, out float[] positionCm, out int[] dir,
            out int[] sizeMm, out string error)
        {
            positionCm = new float[VersusSpawnMath.SlotCount * 3];
            dir = new int[VersusSpawnMath.SlotCount];
            sizeMm = new int[VersusSpawnMath.SlotCount];
            string path = TablePath();
            if (!File.Exists(path))
            {
                error = "local " + TableRelativePath + " missing (copy it from ~/KatamariRef/wlkrr/tables/ on the Linux machine)";
                return false;
            }

            try
            {
                string[] lines = File.ReadAllLines(path);
                return VersusLevelRules.TryParseCoreInitTable(lines, tableName, positionCm, dir, sizeMm, out error);
            }
            catch (Exception exception)
            {
                error = "cannot read " + TableRelativePath + ": " + exception.Message;
                return false;
            }
        }
    }
}
