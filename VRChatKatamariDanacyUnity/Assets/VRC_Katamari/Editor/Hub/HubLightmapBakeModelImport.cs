using System;
using System.Collections.Generic;
using UnityEditor;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// Import rule for the hall's room model (the layout's <c>model.fbx</c>): its second
    /// UV set (<c>UVLightmap</c>, made by <c>Tools/hubart/build_hub_hall.py</c>) is the lightmap
    /// layout Blender bakes into, so Unity must use it as it is and never generate its own
    /// (which would move every texel the Blender lightmap was baked for).
    /// </summary>
    public sealed class HubLightmapBakeModelImport : AssetPostprocessor
    {
        private void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(HubRoomLayout.ArtFolder, StringComparison.Ordinal)
                || !assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) return;
            HubRoomLayout layout;
            if (!HubRoomLayout.TryLoad(out layout, new List<string>())
                || !string.Equals(assetPath, layout.ModelPath, StringComparison.Ordinal)) return;
            var importer = assetImporter as ModelImporter;
            if (importer == null) return;
            importer.generateSecondaryUV = false;
            importer.swapUVChannels = false;
        }
    }
}
