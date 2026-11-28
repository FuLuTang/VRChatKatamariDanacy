using System;
using System.Collections.Generic;
using UnityEngine;
using VRCKatamari.Editor.LevelBuild;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The hub props' material records, read from <c>Tools/hubart/hub_props.json</c>
    /// (<c>props[].materials</c>, written by <c>Tools/hubart/convert_props.py</c> from the source
    /// models): per prop and per material, which image is the base colour and which the normal
    /// map, whether it is opaque or cut out (and its cut-off), whether its back faces were built
    /// into the mesh, its smoothness, metallic (constants, or a metallic-gloss image when they
    /// vary) and emission. <see cref="HubPropImportPostprocessor"/>
    /// applies them on import; nothing else decides how a prop looks.
    /// </summary>
    /// <remarks>Pure (no AssetDatabase), so the parsing and the rules are tested in EditMode.</remarks>
    internal sealed class HubPropMaterials
    {
        public const string RepoRelativePath = "Tools/hubart/hub_props.json";

        public enum Mode { Opaque, Cutout }

        public sealed class Record
        {
            public string Prop;
            public string Name;
            public Mode Mode = Mode.Opaque;
            public float Cutoff = 0.5f;
            public bool BackFaces;
            public float Smoothness = 0.2f;
            public float Metallic;
            public string BaseColor;
            public string Normal;
            public float NormalScale = 1f;
            /// <summary>Unity metallic-gloss image (R metallic, A smoothness, linear), or empty for the constants.</summary>
            public string MetallicGloss;
            public Color Emission = Color.black;
            public bool Emissive;
            /// <summary>Colour multiplied onto the base colour; a hand-set "color" (kept by the converter), else white.</summary>
            public Color Tint = Color.white;
        }

        /// <summary>prop slug -> its material records, in file order.</summary>
        public readonly Dictionary<string, List<Record>> ByProp =
            new Dictionary<string, List<Record>>(StringComparer.Ordinal);

        public static bool TryParse(string text, out HubPropMaterials result, List<string> errors)
        {
            result = null;
            LevelJsonNode root;
            try
            {
                root = LevelJsonParser.ParseText(text);
            }
            catch (FormatException exception)
            {
                errors.Add(RepoRelativePath + " is not valid JSON: " + exception.Message);
                return false;
            }
            int before = errors.Count;
            var r = new HubPropMaterials();
            LevelJsonNode props = root != null ? root.Get("props") : null;
            for (int i = 0; props != null && i < props.Count; i++)
            {
                LevelJsonNode p = props.At(i);
                string slug = p.GetString("slug", "");
                var list = new List<Record>();
                LevelJsonNode mats = p.Get("materials");
                for (int k = 0; mats != null && k < mats.Count; k++)
                {
                    LevelJsonNode m = mats.At(k);
                    string where = RepoRelativePath + " '" + slug + "' materials[" + k + "]";
                    var rec = new Record
                    {
                        Prop = slug,
                        Name = m.GetString("name", ""),
                        Cutoff = m.GetFloat("cutoff", 0.5f),
                        BackFaces = m.GetBool("backFaces", false),
                        Smoothness = m.GetFloat("smoothness", 0.2f),
                        Metallic = m.GetFloat("metallic", 0f),
                        BaseColor = m.GetString("baseColor", ""),
                        Normal = m.GetString("normal", ""),
                        NormalScale = m.GetFloat("normalScale", 1f),
                        MetallicGloss = m.GetString("metallicGloss", ""),
                    };
                    string mode = m.GetString("mode", "opaque");
                    if (mode == "cutout") rec.Mode = Mode.Cutout;
                    else if (mode != "opaque") errors.Add(where + " mode '" + mode + "' is not opaque or cutout");
                    float[] tint;
                    if (LevelJsonValues.TryNumbers(m.Get("color"), 3, out tint)) rec.Tint = new Color(tint[0], tint[1], tint[2], 1f);
                    float[] e;
                    if (LevelJsonValues.TryNumbers(m.Get("emission"), 3, out e))
                    {
                        rec.Emission = new Color(e[0], e[1], e[2], 1f);
                        rec.Emissive = true;
                    }
                    if (string.IsNullOrEmpty(rec.Name)) errors.Add(where + " has no name");
                    if (!(rec.Smoothness >= 0f && rec.Smoothness <= 1f)) errors.Add(where + " smoothness outside 0-1");
                    if (!(rec.Metallic >= 0f && rec.Metallic <= 1f)) errors.Add(where + " metallic outside 0-1");
                    if (!(rec.Cutoff > 0f && rec.Cutoff < 1f)) errors.Add(where + " cutoff outside (0, 1)");
                    list.Add(rec);
                }
                r.ByProp[slug] = list;
            }
            result = r;
            return errors.Count == before;
        }

        /// <summary>
        /// The prop slug of an asset under <see cref="HubRoomLayout.PropsFolder"/>
        /// (<c>…/Props/&lt;slug&gt;/file</c>), or null.
        /// </summary>
        public static string PropOfAsset(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;
            string path = assetPath.Replace('\\', '/');
            if (!path.StartsWith(HubRoomLayout.PropsFolder, StringComparison.Ordinal)) return null;
            string rest = path.Substring(HubRoomLayout.PropsFolder.Length);
            int slash = rest.IndexOf('/');
            return slash > 0 && rest.IndexOf('/', slash + 1) < 0 ? rest.Substring(0, slash) : null;
        }

        /// <summary>How an image of a prop is imported: a normal map, or a colour image whose alpha is a cut-out mask.</summary>
        public enum TextureUse { Other, Normal, CutoutColor, MetallicGloss }

        /// <summary>The use of <paramref name="fileName"/> among the prop's records.</summary>
        public TextureUse UseOf(string prop, string fileName)
        {
            List<Record> list;
            if (prop == null || !ByProp.TryGetValue(prop, out list)) return TextureUse.Other;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Normal, fileName, StringComparison.Ordinal)) return TextureUse.Normal;
                if (string.Equals(list[i].MetallicGloss, fileName, StringComparison.Ordinal)) return TextureUse.MetallicGloss;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Mode == Mode.Cutout && string.Equals(list[i].BaseColor, fileName, StringComparison.Ordinal))
                    return TextureUse.CutoutColor;
            }
            return TextureUse.Other;
        }

        /// <summary>
        /// The record for an imported material. Unity names an FBX material either as the source
        /// material or as "&lt;model&gt;_&lt;material&gt;" (search-and-remap naming), so both are accepted.
        /// </summary>
        public Record Find(string prop, string materialName)
        {
            List<Record> list;
            if (prop == null || materialName == null || !ByProp.TryGetValue(prop, out list)) return null;
            for (int i = 0; i < list.Count; i++)
            {
                string n = list[i].Name;
                if (materialName == n || materialName == prop + "_" + n) return list[i];
            }
            return null;
        }
    }
}
