using UnityEngine;

namespace VRCKatamari.Editor.LevelBuild
{
    public static partial class PlacementImporter
    {
        // Every prop gets the one-level LODGroup that culls it when it covers too little of the
        // screen (PropScreenCull). Engine-side culling: nothing at play time, and the absorb path
        // never reads a renderer. Runs on every import so a re-import keeps it current (idempotent).
        private static void ApplyPropScreenCull(Transform propsRoot, PlacementImportReport report)
        {
            PropScreenCull.Result lod = PropScreenCull.Apply(propsRoot);
            report.PropLodWrites += lod.Writes;
            report.Note(lod.Summary());
        }
    }
}
