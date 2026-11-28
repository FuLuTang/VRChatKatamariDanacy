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
            + "{'name':'pot','mode':'opaque','smoothness':0.3,'metallic':0,'baseColor':'plant_0.png','normal':'plant_1.png','metallicGloss':'plant_mg1.png'},"
            + "{'name':'glow','mode':'opaque','smoothness':0.5,'metallic':0,'emission':[2,1.5,1],'color':[0.9,0.8,0.7]}]}]}";

        [Test]
        public void ARecordCarriesTheConvertersValues()
        {
            object data = ParseOk(Sample);
            IList plant = Records(data, "plant");
            Assert.AreEqual(3, plant.Count);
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
                    foreach (string key in new[] { "BaseColor", "Normal", "MetallicGloss" })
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
            Assert.IsNotEmpty((string)Field(First(data, "gold-cup-trophy"), "MetallicGloss"),
                "the gold cup and its black base differ: per-texel metallic and smoothness");
            Assert.LessOrEqual((float)Field(First(data, "fab-stylized-stools"), "Smoothness"), 0.05f,
                "the stools' source roughness image is fully rough");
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
