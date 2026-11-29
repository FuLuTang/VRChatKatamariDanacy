using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using VRCKatamari.Versus;

namespace VRCKatamari.Editor.LevelBuild
{
    /// <summary>
    /// The versus half of the v2 import: the eight original spawn slots and the bank anchors as
    /// marker Transforms, plus the report of the overlay that fixed the collision.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything here is derived: spawn slots from the local reference start table, anchors
    /// from the level's own terrain by <see cref="VersusAnchorMath"/>, collision fixes by
    /// <see cref="VersusPlacementOverlay"/>. A marker carries no component: the group is in its
    /// name (<see cref="VersusSpawnMath.SpawnMarkerName"/>), the pose in its Transform. A spawn
    /// marker is the BALL CENTRE, the same meaning as <c>Markers/BallStart</c>. Logic (the
    /// round, the banking) is not here: this only places and names.
    /// </para>
    /// </remarks>
    public static partial class PlacementImporter
    {
        private const string VersusTag = "[versus] ";

        /// <summary>Reports the overlay the importer has just applied to the document.</summary>
        private static void ReportVersusOverlay(VersusPlacementOverlay.Result overlay, PlacementImportReport report)
        {
            if (overlay == null || !overlay.Applies) return;
            report.Note(VersusTag + "overlay: +" + overlay.BoxesAdded + " collision box (" + overlay.BoxesPresent
                        + " already there), collision off on " + overlay.CollisionRemoved + " (" + overlay.CollisionAlreadyOff
                        + " already off), round " + VersusLevelRules.RoundSeconds.ToString("0.#", CultureInfo.InvariantCulture)
                        + " s");
            for (int i = 0; i < overlay.Notes.Count; i++) report.Error(VersusTag + overlay.Notes[i]);
        }

        private static void ApplyVersusMarkers(PlacementV2Document doc, Transform levelRoot,
            PlacementImportReport report)
        {
            string table = VersusLevelRules.CoreInitTableFor(doc.Meta.Id);
            if (table == null) return;

            Transform markersRoot = EnsureFolder(levelRoot, MarkersFolderName, report);
            if (markersRoot == null)
            {
                report.Error(VersusTag + "the markers folder collides with an object that is not a folder");
                return;
            }

            var wanted = new HashSet<string>(StringComparer.Ordinal);
            float[] spawnXz = new float[VersusSpawnMath.SlotCount * 2];
            int spawnCount = 0;

            float[] positionCm;
            int[] dir;
            int[] sizeMm;
            string error;
            if (!ReferenceVersusSpawns.TryLoad(table, out positionCm, out dir, out sizeMm, out error))
            {
                report.Error(VersusTag + "no spawn markers: " + error);
            }
            else
            {
                for (int slot = 0; slot < VersusSpawnMath.SlotCount; slot++)
                {
                    float[] pose =
                    {
                        VersusSpawnMath.OriginalToMetres(positionCm[slot * 3]),
                        VersusSpawnMath.OriginalToMetres(positionCm[slot * 3 + 1]),
                        VersusSpawnMath.OriginalToMetres(positionCm[slot * 3 + 2])
                    };
                    float heading = VersusSpawnMath.HeadingDegrees(dir[slot]);
                    string name = VersusSpawnMath.SpawnMarkerName(slot);
                    Transform marker = EnsureMarker(markersRoot, name, pose, RotationOfFacing(heading), report);
                    if (marker == null) continue;
                    wanted.Add(name);
                    spawnXz[spawnCount * 2] = pose[0];
                    spawnXz[spawnCount * 2 + 1] = pose[2];
                    spawnCount++;
                    report.Note(VersusTag + "spawn " + name + " " + FormatPoint(pose) + " heading "
                                + heading.ToString("0.#", CultureInfo.InvariantCulture) + " deg, ball "
                                + sizeMm[slot].ToString(CultureInfo.InvariantCulture) + " mm");
                }
            }

            ApplyVersusAnchors(doc, markersRoot, spawnXz, spawnCount, wanted, report);
            RemoveStaleVersusMarkers(markersRoot, wanted, report);
        }

        private static void ApplyVersusAnchors(PlacementV2Document doc, Transform markersRoot,
            float[] spawnXz, int spawnCount, HashSet<string> wanted, PlacementImportReport report)
        {
            Vector3[] terrain;
            int[] indices;
            string error;
            if (!TerrainMeshImporter.TryReadTriangles(doc.Meta.Id, out terrain, out indices, out error))
            {
                report.Error(VersusTag + "no anchor markers: " + error);
                return;
            }

            float[] vertices = new float[terrain.Length * 3];
            for (int i = 0; i < terrain.Length; i++)
            {
                vertices[i * 3] = terrain[i].x;
                vertices[i * 3 + 1] = terrain[i].y;
                vertices[i * 3 + 2] = terrain[i].z;
            }

            int[] componentOfTriangle = new int[indices.Length / 3];
            int components = VersusAnchorMath.WalkableComponents(vertices, indices,
                VersusAnchorMath.WalkableNormalY, componentOfTriangle);
            int component = VersusAnchorMath.LargestComponent(componentOfTriangle, components);
            if (component < 0)
            {
                report.Error(VersusTag + "no anchor markers: the terrain has no walkable face");
                return;
            }

            // The obstacles the ball collides with, as footprint rows for the anchor choice.
            var rows = new List<float>();
            for (int i = 0; i < doc.Solids.Length; i++)
            {
                PlacementV2Solid solid = doc.Solids[i];
                if (solid == null || !string.Equals(solid.Role, "box", StringComparison.Ordinal)) continue;
                if (!string.Equals(solid.Collision, "box", StringComparison.Ordinal)) continue;
                if (solid.Center == null || solid.Center.Length != 3 || solid.Size == null || solid.Size.Length != 3) continue;
                float[] q = solid.RotationQuat != null && solid.RotationQuat.Length == 4
                    ? solid.RotationQuat : new[] { 0f, 0f, 0f, 1f };
                rows.Add(solid.Center[0]); rows.Add(solid.Center[1]); rows.Add(solid.Center[2]);
                rows.Add(solid.Size[0] * 0.5f); rows.Add(solid.Size[1] * 0.5f); rows.Add(solid.Size[2] * 0.5f);
                rows.Add(q[0]); rows.Add(q[1]); rows.Add(q[2]); rows.Add(q[3]);
            }

            float[] chosen = new float[VersusAnchorMath.AnchorCount * 3];
            int count = VersusAnchorMath.SelectAnchors(vertices, indices, componentOfTriangle, component,
                spawnXz, spawnCount, rows.ToArray(), rows.Count / VersusAnchorMath.BoxStride,
                VersusAnchorMath.AnchorCount, chosen);
            if (count < VersusAnchorMath.AnchorCount)
            {
                report.Error(VersusTag + "only " + count + " of " + VersusAnchorMath.AnchorCount
                             + " bank anchors fit (spawn distance " + VersusAnchorMath.MinSpawnDistanceM
                             + " m, level disc " + VersusAnchorMath.FlatRadiusM + " m)");
            }

            for (int k = 0; k < count; k++)
            {
                float[] pose = { chosen[k * 3], chosen[k * 3 + 1], chosen[k * 3 + 2] };
                string name = VersusSpawnMath.AnchorMarkerName(k);
                if (EnsureMarker(markersRoot, name, pose, Quaternion.identity, report) == null) continue;
                wanted.Add(name);
                report.Note(VersusTag + "anchor " + name + " " + FormatPoint(pose));
            }
        }

        // A re-import must not leave a marker the data no longer asks for (a slot that vanished,
        // a fifth anchor from an earlier parameter): only names this class owns are touched.
        private static void RemoveStaleVersusMarkers(Transform markersRoot, HashSet<string> wanted,
            PlacementImportReport report)
        {
            for (int i = markersRoot.childCount - 1; i >= 0; i--)
            {
                Transform child = markersRoot.GetChild(i);
                int slot;
                int index;
                bool ours = VersusSpawnMath.TryParseSpawnMarkerName(child.name, out slot)
                            || VersusSpawnMath.TryParseAnchorMarkerName(child.name, out index);
                if (!ours || wanted.Contains(child.name)) continue;
                report.Note(VersusTag + "removed stale marker " + child.name);
                Undo.DestroyObjectImmediate(child.gameObject);
            }
        }
    }
}
