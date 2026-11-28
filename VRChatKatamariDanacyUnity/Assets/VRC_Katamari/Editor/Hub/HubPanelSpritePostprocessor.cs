using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using VRCKatamari.Editor.LevelBuild;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// Import settings of the south panel's sprites (<c>Art/Hub/Panel/*.png</c>), from the
    /// manifest <c>Tools/hubart/hub_panel_sprites.json</c> that
    /// <c>Tools/hubart/build_hub_panel_art.py</c> writes next to the PNGs: Sprite (2D and UI),
    /// Single, Full Rect, the manifest's 9-slice border, Clamp, Bilinear, no mipmaps, alpha is
    /// transparency, the manifest's max size, compressed (Android ASTC 4x4).
    /// </summary>
    /// <remarks>
    /// The same settings the room's panel sprites get from <see cref="HubTexturePostprocessor"/>,
    /// which only touches files <c>hub_layout.json</c> names; this folder has its own manifest so
    /// the room layout file stays about the room. A PNG here that the manifest does not list is
    /// left with the default importer and fails the assembler's sprite check.
    /// </remarks>
    public sealed class HubPanelSpritePostprocessor : AssetPostprocessor
    {
        public const string Folder = "Assets/VRC_Katamari/Art/Hub/Panel/";
        public const string ManifestRepoPath = "Tools/hubart/hub_panel_sprites.json";

        /// <summary>One manifest row.</summary>
        public sealed class Entry
        {
            public string Name;
            public int MaxSize;
            public Vector4 Border;
        }

        /// <summary>Reads the manifest text; entries by sprite name. False with a message when it is malformed.</summary>
        public static bool TryParse(string text, Dictionary<string, Entry> entries, out string error)
        {
            error = null;
            try
            {
                LevelJsonNode root = LevelJsonParser.ParseText(text);
                LevelJsonNode sprites = root.Get("sprites");
                for (int i = 0; sprites != null && i < sprites.Count; i++)
                {
                    LevelJsonNode s = sprites.At(i);
                    string name = s.GetString("name", "");
                    float[] border;
                    if (name.Length == 0 || !LevelJsonValues.TryNumbers(s.Get("border"), 4, out border))
                    {
                        error = "sprite " + i + " needs a name and border[4]";
                        return false;
                    }
                    entries[name] = new Entry
                    {
                        Name = name,
                        MaxSize = s.GetInt("maxSize", 256),
                        Border = new Vector4(border[0], border[1], border[2], border[3]),
                    };
                }
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
            return true;
        }

        private void OnPreprocessTexture()
        {
            if (string.IsNullOrEmpty(assetPath)
                || !assetPath.StartsWith(Folder, StringComparison.Ordinal)
                || !assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            var importer = assetImporter as TextureImporter;
            if (importer == null) return;
            string root = LevelPaths.RepoRoot();
            if (string.IsNullOrEmpty(root)) return;
            string path = Path.Combine(root, ManifestRepoPath);
            if (!File.Exists(path))
            {
                Debug.LogWarning("[hub-art] " + assetPath + " imported with default settings: no " + ManifestRepoPath);
                return;
            }
            var entries = new Dictionary<string, Entry>();
            string error;
            if (!TryParse(File.ReadAllText(path), entries, out error))
            {
                Debug.LogWarning("[hub-art] " + ManifestRepoPath + ": " + error);
                return;
            }
            Entry entry;
            if (!entries.TryGetValue(Path.GetFileNameWithoutExtension(assetPath), out entry)) return;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = entry.Border;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
            importer.sRGBTexture = true;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.anisoLevel = 1;
            importer.maxTextureSize = entry.MaxSize;
            importer.textureCompression = TextureImporterCompression.Compressed;
            TextureImporterPlatformSettings android = importer.GetPlatformTextureSettings("Android");
            android.overridden = true;
            android.maxTextureSize = entry.MaxSize;
            android.format = TextureImporterFormat.ASTC_4x4;
            importer.SetPlatformTextureSettings(android);
        }
    }
}
