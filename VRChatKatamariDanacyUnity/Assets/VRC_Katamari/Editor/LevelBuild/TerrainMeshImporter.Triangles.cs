using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace VRCKatamari.Editor.LevelBuild
{
    public static partial class TerrainMeshImporter
    {
        /// <summary>
        /// Reads a v2 level's terrain triangles (world metres, the file's own frame) without
        /// writing anything: the same document, the same sidecar check and the same reader the
        /// import uses, for the consumers that only need the geometry (the versus bank-anchor
        /// choice).
        /// </summary>
        internal static bool TryReadTriangles(string levelId, out Vector3[] vertices, out int[] indices,
            out string error)
        {
            vertices = null;
            indices = null;
            error = null;
            string levelDir;
            var tried = new System.Collections.Generic.List<string>();
            if (!LevelPaths.TryResolveLevelDirectory(levelId, out levelDir, tried))
            {
                error = "[terrain_source] no level directory for '" + levelId + "'";
                return false;
            }

            string path;
            if (!LevelPaths.TryResolvePlacementIn(levelDir, out path, tried))
            {
                error = "[terrain_source] no placement document in " + levelDir;
                return false;
            }

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (json.Length > 0 && json[0] == '\uFEFF') json = json.Substring(1);
                LevelJsonNode root = new LevelJsonParser(json).Parse();
                LevelJsonNode terrain = root == null ? null : root.Get("terrain");
                if (terrain == null || terrain.Kind != LevelJsonKind.Object)
                {
                    error = "[terrain_source] no terrain block";
                    return false;
                }

                TerrainGeometry geometry;
                if (!TryReadGeometry(levelDir, terrain, out geometry, out error)) return false;
                vertices = geometry.Vertices;
                indices = geometry.Indices;
                return true;
            }
            catch (Exception exception)
            {
                error = "[terrain_source] " + exception.Message;
                return false;
            }
        }
    }
}
