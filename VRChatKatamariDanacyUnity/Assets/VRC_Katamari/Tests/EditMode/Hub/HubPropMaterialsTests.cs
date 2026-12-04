using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// EditMode tests for the hub props' material records (<c>Tools/hubart/hub_props.json</c>,
    /// <c>HubPropMaterials</c>): parsing, which image is a normal map or a cut-out colour, the
    /// material-name match, and the committed file (every leaf cut out, every named image on disk).
    /// </summary>
    /// <remarks>Reflection, like the other editor-code tests (the Editor assembly is not referenced).</remarks>
    public class HubPropMaterialsTests
    {
        private const string TypeName = "VRCKatamari.Editor.Hub.HubPropMaterials";
        private Type type;

        [SetUp]
        public void SetUp()
        {
            type = FindType(TypeName);
            Assert.IsNotNull(type, TypeName + " not loaded");
        }

        private const string Sample = "{'props':[{'slug':'plant','materials':["
            + "{'name':'leaves','mode':'cutout','cutoff':0.4,'backFaces':true,'smoothness':0.6,'metallic':0,"
            + "'baseColor':'plant_2.png','normal':'plant_3.png','normalScale':0.8},"
            + "{'name':'pot','mode':'opaque','smoothness':0.3,'metallic':0,'baseColor':'plant_0.png','normal':'plant_1.png','metallicGloss':'plant_mg1.png','occlusion':'plant_ao1.png'},"
            + "{'name':'glow','mode':'opaque','smoothness':0.5,'metallic':0,'emission':[2,1.5,1],'color':[0.9,0.8,0.7]},"
            + "{'name':'pane','shader':'HubWindowGlass','renderQueue':2503,'bakeSeeThrough':true,"
            + "'shaderParams':{'_CenterAlpha':0.05,'_Tint':[0.9,0.92,0.95]}}]}]}";

        [Test]
        public void ARecordCarriesTheConvertersValues()
        {
            object data = ParseOk(Sample);
            IList plant = Records(data, "plant");
            Assert.AreEqual(4, plant.Count);
            Assert.AreEqual("HubWindowGlass", (string)Field(plant[3], "Shader"));
            Assert.AreEqual(2503, (int)Field(plant[3], "RenderQueue"));
            Assert.IsTrue((bool)Field(plant[3], "BakeSeeThrough"));
            var shaderParams = (IDictionary)Field(plant[3], "ShaderParams");
            Assert.AreEqual(1, ((float[])shaderParams["_CenterAlpha"]).Length, "a number is a float");
            Assert.AreEqual(3, ((float[])shaderParams["_Tint"]).Length, "an array is a colour");
            Assert.AreEqual("", (string)Field(plant[2], "Shader"), "no shader: Standard");
            Assert.AreEqual(0, (int)Field(plant[2], "RenderQueue"));
            object leaves = plant[0];
            Assert.AreEqual("Cutout", Field(leaves, "Mode").ToString());
            Assert.AreEqual(0.4f, (float)Field(leaves, "Cutoff"), 1e-6f);
            Assert.IsTrue((bool)Field(leaves, "BackFaces"));
            Assert.AreEqual(0.6f, (float)Field(leaves, "Smoothness"), 1e-6f);
            Assert.AreEqual(0.8f, (float)Field(leaves, "NormalScale"), 1e-6f);
            Assert.AreEqual("Opaque", Field(plant[1], "Mode").ToString());
            Assert.AreEqual(1f, (float)Field(plant[1], "NormalScale"), 1e-6f, "normalScale defaults to 1");
            Assert.IsTrue((bool)Field(plant[2], "Emissive"));
            Assert.AreEqual(2f, ((Color)Field(plant[2], "Emission")).r, 1e-6f);
            Assert.AreEqual(0.9f, ((Color)Field(plant[2], "Tint")).r, 1e-6f, "a hand-set colour is the tint");
            Assert.AreEqual(1f, ((Color)Field(plant[0], "Tint")).r, 1e-6f, "no colour: white");
        }

        [Test]
        public void ANormalMapAndACutoutColourAreRecognisedByFileName()
        {
            object data = ParseOk(Sample);
            MethodInfo use = type.GetMethod("UseOf", BindingFlags.Public | BindingFlags.Instance);
            Func<string, string, string> of = (prop, file) => use.Invoke(data, new object[] { prop, file }).ToString();
            Assert.AreEqual("Normal", of("plant", "plant_3.png"));
            Assert.AreEqual("Normal", of("plant", "plant_1.png"));
            Assert.AreEqual("CutoutColor", of("plant", "plant_2.png"));
            Assert.AreEqual("Other", of("plant", "plant_0.png"), "an opaque colour image keeps the default import");
            Assert.AreEqual("MetallicGloss", of("plant", "plant_mg1.png"), "a metallic-gloss image is linear data");
            Assert.AreEqual("Occlusion", of("plant", "plant_ao1.png"), "an occlusion image is linear data");
            Assert.AreEqual("Other", of("other", "plant_3.png"), "another prop's file of the same name is not this one");
        }

        [Test]
        public void AnImportedMaterialIsFoundByItsSourceNameOrTheModelPrefixedName()
        {
            object data = ParseOk(Sample);
            MethodInfo find = type.GetMethod("Find", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(find.Invoke(data, new object[] { "plant", "leaves" }));
            Assert.IsNotNull(find.Invoke(data, new object[] { "plant", "plant_leaves" }));
            Assert.IsNull(find.Invoke(data, new object[] { "plant", "stem" }));
        }

        [Test]
        public void OnlyAFileDirectlyInAPropFolderBelongsToThatProp()
        {
            MethodInfo of = type.GetMethod("PropOfAsset", BindingFlags.Public | BindingFlags.Static);
            Func<string, string> prop = p => (string)of.Invoke(null, new object[] { p });
            Assert.AreEqual("sofa", prop("Assets/VRC_Katamari/Art/Hub/Props/sofa/sofa_1.png"));
            Assert.AreEqual("sofa", prop("Assets/VRC_Katamari/Art/Hub/Props/sofa/sofa.fbx"));
            Assert.IsNull(prop("Assets/VRC_Katamari/Art/Hub/Props/SOURCES.md"));
            Assert.IsNull(prop("Assets/VRC_Katamari/Art/Hub/Props/sofa/sub/x.png"));
            Assert.IsNull(prop("Assets/VRC_Katamari/Art/Hub/Textures/HubFloor_HoneyWood.png"));
        }

        [Test]
        public void ABadModeOrValueIsRefusedWithThePropName()
        {
            var errors = new List<string>();
            Assert.IsFalse(Parse("{'props':[{'slug':'x','materials':[{'name':'a','mode':'fade'}]}]}", errors));
            StringAssert.Contains("'x'", string.Join(" | ", errors.ToArray()));
            errors.Clear();
            Assert.IsFalse(Parse("{'props':[{'slug':'x','materials':[{'name':'a','smoothness':1.5}]}]}", errors));
            errors.Clear();
            Assert.IsFalse(Parse("{'props':[{'slug':'x','materials':[{'name':'a','shaderParams':{'_A':1}}]}]}", errors),
                "shaderParams without a shader");
            errors.Clear();
            Assert.IsFalse(Parse("{'props':[{'slug':'x','materials':[{'name':'a','shader':'Shaders/A.shader'}]}]}", errors),
                "a shader is a file name, not a path");
            errors.Clear();
            Assert.IsFalse(Parse("{'props':[{'slug':'x','materials':[{'name':'a','shader':'A','renderQueue':9000}]}]}", errors));
            errors.Clear();
            Assert.IsFalse(Parse("{'props':[{'slug':'x','materials':[{'name':'a','shader':'A','shaderParams':{'_A':'red'}}]}]}", errors),
                "a parameter is a number or a colour");
        }

        [Test]
        public void TheCommittedRecordsCutOutEveryLeafAndNameOnlyFilesOnDisk()
        {
            string path = FindRepoFile("Tools/hubart/hub_props.json");
            if (path == null) Assert.Ignore("Tools/hubart/hub_props.json is not reachable from here");
            string repo = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path)));
            string props = Path.Combine(repo, "VRChatKatamariDanacyUnity", "Assets", "VRC_Katamari", "Art", "Hub", "Props");
            var errors = new List<string>();
            object[] args = { File.ReadAllText(path), null, errors };
            Assert.IsTrue((bool)type.GetMethod("TryParse").Invoke(null, args), string.Join(" | ", errors.ToArray()));
            object data = args[1];

            int materials = 0;
            foreach (DictionaryEntry pair in (IDictionary)Field(data, "ByProp"))
            {
                string slug = (string)pair.Key;
                IList list = (IList)pair.Value;
                Assert.Greater(list.Count, 0, slug + " has no material records (convert it with convert_props.py)");
                foreach (object rec in list)
                {
                    materials++;
                    foreach (string key in new[] { "BaseColor", "Normal", "MetallicGloss", "Occlusion" })
                    {
                        string file = (string)Field(rec, key);
                        if (string.IsNullOrEmpty(file)) continue;
                        Assert.IsTrue(File.Exists(Path.Combine(props, slug, file)), slug + "/" + file + " is missing");
                    }
                }
            }
            Assert.GreaterOrEqual(materials, 30);
            Assert.AreEqual("Cutout", Mode(data, "potted-houseplant", "leaves_lod2"));
            Assert.AreEqual("Cutout", Mode(data, "potted-aspidistra", "alley_leaves"));
            Assert.AreEqual("Cutout", Mode(data, "fab-urban-arched-window", null), "the window's panes are cut out");
            Assert.AreEqual(0f, (float)Field(First(data, "fab-wooden-beam"), "Metallic"), 1e-6f, "the beam is matte wood");
            Assert.IsNotEmpty((string)Field(First(data, "coast-at-dusk-painting"), "MetallicGloss"),
                "the painting's frame and canvas differ: per-texel metallic and smoothness");
            Assert.LessOrEqual((float)Field(First(data, "fab-stylized-stools"), "Smoothness"), 0.05f,
                "the stools' source roughness image is fully rough");
            // probe-lit props carry their own occlusion (Lead 2026-11-29); the bookcase's is baked
            // on its new UVs together with its normal map
            Assert.IsNotEmpty((string)Field(First(data, "library-oak-bookcase"), "Occlusion"), "the bookcase's shelves are occluded");
            Assert.IsNotEmpty((string)Field(First(data, "library-oak-bookcase"), "Normal"), "the bookcase keeps its normal map");
            Assert.IsNotEmpty((string)Field(First(data, "sofa"), "Occlusion"));
            Assert.IsNotEmpty((string)Field(First(data, "fab-stylized-stools"), "Occlusion"), "the stools' AO image");
            // The pendant lamp (owner 2026-11-30): the bulb glows warm without clipping (no channel
            // above 1, a dark base), the shade is drawn by HubLampShade, the rod and canopy are plain.
            IList lamp = Records(data, "dome-pendant-lamp");
            Assert.AreEqual(3, lamp.Count);
            foreach (object rec in lamp)
            {
                string name = (string)Field(rec, "Name");
                var e = (Color)Field(rec, "Emission");
                Assert.LessOrEqual(Math.Max(e.r, Math.Max(e.g, e.b)), 1f, name + " emission clips");
                if (name == "interior-fixtures_light")
                    Assert.IsTrue((bool)Field(rec, "Emissive"), "the bulb glows");
                else if (name == "interior-fixtures_shade")
                    Assert.AreEqual("HubLampShade", (string)Field(rec, "Shader"), "the shade");
                else
                    Assert.IsFalse((bool)Field(rec, "Emissive"), name + " (rod, canopy) is lit, not glowing");
            }
            // Glow on screen, never in Unity's GI (owner 2026-12-04: EmissiveIsBlack made the Standard
            // editor switch the bulb's _EMISSION off and it drew black): a glowing record gets None,
            // every other EmissiveIsBlack.
            MethodInfo gi = type.GetMethod("GlobalIlluminationFlags", BindingFlags.Public | BindingFlags.Static);
            foreach (object rec in lamp)
            {
                var flags = (MaterialGlobalIlluminationFlags)gi.Invoke(null, new[] { rec });
                string name = (string)Field(rec, "Name");
                if (name == "interior-fixtures_1")
                    Assert.AreEqual(MaterialGlobalIlluminationFlags.EmissiveIsBlack, flags, name);
                else
                    Assert.AreEqual(MaterialGlobalIlluminationFlags.None, flags, name + " glows: None, not EmissiveIsBlack");
            }
            Assert.AreEqual(MaterialGlobalIlluminationFlags.EmissiveIsBlack,
                (MaterialGlobalIlluminationFlags)gi.Invoke(null, new[] { First(data, "sofa") }));

            // The window panes: their own material, glass, see-through for the bake, drawn after
            // the backdrop's blended layers (the hub layout's highest backdrop render queue).
            object glass = null;
            foreach (object rec in Records(data, "fab-urban-arched-window"))
                if ((string)Field(rec, "Shader") == "HubWindowGlass") glass = rec;
            Assert.IsNotNull(glass, "the window has a glass material");
            Assert.IsTrue((bool)Field(glass, "BakeSeeThrough"));
            Assert.Greater((int)Field(glass, "RenderQueue"), BackdropMaxRenderQueue(), "glass draws over the backdrop seen through it");
            Assert.Less((int)Field(glass, "RenderQueue"), 3000);

            // Seen at a glance, clear head-on (owner 2026-12-04): the share of the reflection probe
            // the pane adds, strength x (floor + (1 - floor) x (1 - cos)^power) as HubWindowGlass
            // draws it, is 25-35 % at 45 degrees and at most 5 % looking straight through; the
            // highlight streaks are on, faint, and leave most of the pane clear.
            var p = (Dictionary<string, float[]>)Field(glass, "ShaderParams");
            float strength = p["_ReflectionStrength"][0], floor = p["_ReflectionFloor"][0], power = p["_FresnelPower"][0];
            Func<float, float> share = deg =>
                strength * (floor + (1f - floor) * Mathf.Pow(1f - Mathf.Cos(deg * Mathf.Deg2Rad), power));
            Assert.That(share(45f), Is.InRange(0.25f, 0.35f), "reflection at 45 degrees");
            Assert.LessOrEqual(share(0f), 0.05f, "reflection looking straight through");
            Assert.That(p["_StreakStrength"][0], Is.InRange(0.1f, 0.35f), "streaks on and faint");
            Assert.LessOrEqual(1.85f * p["_StreakWidthM"][0], 0.3f * p["_StreakSpacingM"][0], "streaks cover at most 30 % of the pane");
            Assert.LessOrEqual(p["_CenterAlpha"][0], 0.05f, "the view head-on stays clear");
        }

        private static int BackdropMaxRenderQueue()
        {
            string text = File.ReadAllText(FindRepoFile("Tools/hubart/hub_layout.json"));
            int max = 0;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                         text, "\"renderQueue\":\\s*(\\d+)"))
                max = Math.Max(max, int.Parse(m.Groups[1].Value));
            Assert.Greater(max, 2500, "the backdrop's blended layers have render queues in hub_layout.json");
            return max;
        }

        [Test]
        public void EveryHubShaderExistsDeclaresItsParametersAndSupportsSinglePassInstancing()
        {
            string path = FindRepoFile("Tools/hubart/hub_props.json");
            if (path == null) Assert.Ignore("Tools/hubart/hub_props.json is not reachable from here");
            string repo = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path)));
            var errors = new List<string>();
            object[] args = { File.ReadAllText(path), null, errors };
            Assert.IsTrue((bool)type.GetMethod("TryParse").Invoke(null, args), string.Join(" | ", errors.ToArray()));
            object data = args[1];
            string folder = (string)type.GetField("ShaderFolder").GetValue(null);
            int used = 0;
            foreach (DictionaryEntry pair in (IDictionary)Field(data, "ByProp"))
            {
                foreach (object rec in (IList)pair.Value)
                {
                    string shader = (string)Field(rec, "Shader");
                    if (string.IsNullOrEmpty(shader)) continue;
                    used++;
                    string file = Path.Combine(repo, "VRChatKatamariDanacyUnity", folder, shader + ".shader");
                    Assert.IsTrue(File.Exists(file), file + " is missing");
                    string text = File.ReadAllText(file);
                    StringAssert.Contains("Shader \"VRCKatamari/" + shader + "\"", text);
                    foreach (DictionaryEntry p in (IDictionary)Field(rec, "ShaderParams"))
                        StringAssert.Contains((string)p.Key + " (", text, shader + " declares " + p.Key);
                    if (!text.Contains("#pragma surface"))
                    {
                        // a vertex/fragment shader carries the stereo macros itself (a Surface Shader gets them generated)
                        foreach (string macro in new[] { "UNITY_VERTEX_INPUT_INSTANCE_ID", "UNITY_VERTEX_OUTPUT_STEREO",
                                     "UNITY_SETUP_INSTANCE_ID", "UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO", "multi_compile_instancing" })
                            StringAssert.Contains(macro, text, shader + " single-pass instancing");
                    }
                    Assert.IsTrue(File.Exists(file + ".meta"), file + " has no .meta");
                }
            }
            Assert.AreEqual(2, used, "the lamp shade and the window glass");
        }

        // ------------------------------------------------------------------ helpers

        private string Mode(object data, string prop, string material)
        {
            foreach (object rec in Records(data, prop))
            {
                if (material == null || (string)Field(rec, "Name") == material) return Field(rec, "Mode").ToString();
            }
            Assert.Fail(prop + " has no material '" + material + "'");
            return null;
        }

        private object First(object data, string prop)
        {
            IList list = Records(data, prop);
            Assert.Greater(list.Count, 0, prop);
            return list[0];
        }

        private object ParseOk(string json)
        {
            var errors = new List<string>();
            object[] args = { json.Replace('\'', '"'), null, errors };
            Assert.IsTrue((bool)type.GetMethod("TryParse").Invoke(null, args), string.Join(" | ", errors.ToArray()));
            return args[1];
        }

        private bool Parse(string json, List<string> errors)
        {
            object[] args = { json.Replace('\'', '"'), null, errors };
            return (bool)type.GetMethod("TryParse").Invoke(null, args);
        }

        private static IList Records(object data, string prop)
        {
            var map = (IDictionary)Field(data, "ByProp");
            Assert.IsTrue(map.Contains(prop), "no records for " + prop);
            return (IList)map[prop];
        }

        private static object Field(object owner, string name)
        {
            Assert.IsNotNull(owner, "reading '" + name + "' of null");
            Type t = owner.GetType();
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(f, t.Name + "." + name + " not found");
            return f.GetValue(owner);
        }

        private static string FindRepoFile(string relative)
        {
            string current = Directory.GetCurrentDirectory();
            for (int i = 0; i < 12 && !string.IsNullOrEmpty(current); i++)
            {
                string candidate = Path.Combine(current, relative);
                if (File.Exists(candidate)) return candidate;
                current = Path.GetDirectoryName(current);
            }
            return null;
        }

        private static Type FindType(string fullName)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = assembly.GetType(fullName, false);
                if (t != null) return t;
            }
            return null;
        }
    }
}
