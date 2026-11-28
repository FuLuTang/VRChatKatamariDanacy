using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using VRCKatamari.Editor.LevelBuild;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// Imports the hub props (<c>Assets/VRC_Katamari/Art/Hub/Props/&lt;slug&gt;/</c>) exactly as
    /// <c>Tools/hubart/hub_props.json</c> says (<see cref="HubPropMaterials"/>): the FBX materials
    /// come from the model's material descriptions but every value is the record's - Standard
    /// shader, Opaque or Cutout (with the record's cut-off), base colour, normal map and
    /// metallic-gloss map by file name, smoothness, metallic, emission - and each image is
    /// imported as what a record uses it for (a normal map; a linear metallic-gloss image; a
    /// cut-out colour image keeps its alpha coverage in the mip chain).
    /// </summary>
    /// <remarks>
    /// <para>
    /// One implementation, at import time, rather than a step in the assembler: the props are
    /// FBX sub-assets whose materials Unity rebuilds on every reimport, so a fix applied to the
    /// scene would be lost (or fight the importer); an import rule makes every reimport, on any
    /// machine, give the same material. The JSON lives outside <c>Assets/</c>, so its content hash
    /// is a custom dependency (<see cref="DependencyName"/>): editing it and refreshing reimports
    /// the props.
    /// </para>
    /// <para>
    /// The render-mode switch reuses the level props' <see cref="ReferenceModelMaterialPostprocessor.Apply"/>
    /// (the Standard inspector's settings), so there is one implementation of Opaque/Cutout.
    /// </para>
    /// </remarks>
    public sealed class HubPropImportPostprocessor : AssetPostprocessor
    {
        /// <summary>Bump when the rules change so Unity reimports the props.</summary>
        private const uint Version = 2;

        public const string DependencyName = "VRCKatamari/HubPropMaterials";
        private const string StandardShaderName = "Standard";

        public override uint GetVersion()
        {
            return Version;
        }

        [InitializeOnLoadMethod]
        private static void RegisterDependency()
        {
            string text = ReadData();
            AssetDatabase.RegisterCustomDependency(DependencyName,
                Hash128.Compute(text ?? ""));
        }

        private static string ReadData()
        {
            string root = LevelPaths.RepoRoot();
            if (string.IsNullOrEmpty(root)) return null;
            string path = Path.Combine(root, HubPropMaterials.RepoRelativePath);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        private static HubPropMaterials Load(out string error)
        {
            error = null;
            string text = ReadData();
            if (text == null)
            {
                error = HubPropMaterials.RepoRelativePath + " was not found";
                return null;
            }
            var errors = new List<string>();
            HubPropMaterials data;
            if (!HubPropMaterials.TryParse(text, out data, errors)) error = string.Join("; ", errors.ToArray());
            return data;
        }

        // ------------------------------------------------------------ textures ---

        private void OnPreprocessTexture()
        {
            string prop = HubPropMaterials.PropOfAsset(assetPath);
            if (prop == null || !assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return;
            context.DependsOnCustomDependency(DependencyName);
            var importer = assetImporter as TextureImporter;
            if (importer == null) return;
            string error;
            HubPropMaterials data = Load(out error);
            if (data == null)
            {
                context.LogImportWarning("[hub-props] " + assetPath + " imported with default settings: " + error);
                return;
            }
            string file = Path.GetFileName(assetPath);
            HubPropMaterials.TextureUse use = data.UseOf(prop, file);
            importer.textureType = use == HubPropMaterials.TextureUse.Normal
                ? TextureImporterType.NormalMap : TextureImporterType.Default;
            // Normal and metallic-gloss images hold data, not colour.
            importer.sRGBTexture = use != HubPropMaterials.TextureUse.Normal
                && use != HubPropMaterials.TextureUse.MetallicGloss;
            importer.alphaSource = use == HubPropMaterials.TextureUse.MetallicGloss
                ? TextureImporterAlphaSource.FromInput : importer.alphaSource;
            importer.mipmapEnabled = true;
            bool cutout = use == HubPropMaterials.TextureUse.CutoutColor;
            importer.alphaIsTransparency = cutout;
            importer.mipMapsPreserveCoverage = cutout;
            if (cutout)
            {
                HubPropMaterials.Record rec = CutoutRecordUsing(data, prop, file);
                importer.alphaTestReferenceValue = rec != null ? rec.Cutoff : 0.5f;
            }
        }

        private static HubPropMaterials.Record CutoutRecordUsing(HubPropMaterials data, string prop, string file)
        {
            List<HubPropMaterials.Record> list;
            if (!data.ByProp.TryGetValue(prop, out list)) return null;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Mode == HubPropMaterials.Mode.Cutout && list[i].BaseColor == file) return list[i];
            }
            return null;
        }

        // ------------------------------------------------------------ models ---

        private void OnPreprocessModel()
        {
            if (HubPropMaterials.PropOfAsset(assetPath) == null) return;
            if (!assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) return;
            context.DependsOnCustomDependency(DependencyName);
            var importer = assetImporter as ModelImporter;
            if (importer == null) return;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        }

        public void OnPreprocessMaterialDescription(MaterialDescription description, Material material,
            AnimationClip[] clips)
        {
            string prop = HubPropMaterials.PropOfAsset(assetPath);
            if (prop == null || material == null) return;
            string error;
            HubPropMaterials data = Load(out error);
            if (data == null)
            {
                context.LogImportWarning("[hub-props] " + assetPath + ": " + error);
                return;
            }
            HubPropMaterials.Record rec = data.Find(prop, description.materialName);
            if (rec == null)
            {
                context.LogImportWarning("[hub-props] " + assetPath + " material '" + description.materialName
                    + "' has no record in " + HubPropMaterials.RepoRelativePath
                    + " (convert the prop again with Tools/hubart/convert_props.py)");
                return;
            }
            Shader standard = Shader.Find(StandardShaderName);
            if (standard == null) return;
            material.shader = standard;

            string folder = Path.GetDirectoryName(assetPath).Replace('\\', '/');
            material.color = rec.Tint;
            material.SetTexture("_MainTex", TextureAt(folder, rec.BaseColor));
            Texture normal = TextureAt(folder, rec.Normal);
            material.SetTexture("_BumpMap", normal);
            material.SetFloat("_BumpScale", rec.NormalScale);
            if (normal != null) material.EnableKeyword("_NORMALMAP");
            else material.DisableKeyword("_NORMALMAP");
            // Metallic and smoothness: an image where they vary (R metallic, A smoothness: Standard's
            // "Metallic Alpha" source), else the record's means.
            Texture gloss = TextureAt(folder, rec.MetallicGloss);
            material.SetTexture("_MetallicGlossMap", gloss);
            if (gloss != null) material.EnableKeyword("_METALLICGLOSSMAP");
            else material.DisableKeyword("_METALLICGLOSSMAP");
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            material.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            material.SetFloat("_GlossMapScale", 1f);
            material.SetFloat("_Glossiness", rec.Smoothness);
            material.SetFloat("_Metallic", rec.Metallic);
            if (rec.Emissive)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", rec.Emission);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            }
            else
            {
                material.DisableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", Color.black);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }
            ReferenceModelMaterialPostprocessor.Apply(material, rec.Mode == HubPropMaterials.Mode.Cutout
                ? ReferenceMaterialAlphaMath.RenderMode.Cutout : ReferenceMaterialAlphaMath.RenderMode.Opaque);
            if (rec.Mode == HubPropMaterials.Mode.Cutout) material.SetFloat("_Cutoff", rec.Cutoff);
        }

        // A sibling image. The model's import depends on it, so a model imported before its
        // textures (a fresh checkout) is imported again once they exist; a still-missing image is
        // a warning naming the file.
        private Texture TextureAt(string folder, string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            string path = folder + "/" + file;
            context.DependsOnSourceAsset(path);
            var texture = AssetDatabase.LoadAssetAtPath<Texture>(path);
            if (texture == null)
            {
                context.LogImportWarning("[hub-props] " + assetPath + ": " + path
                    + " is not imported yet; the model is imported again when it is");
            }
            return texture;
        }
    }
}
