using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    /// <summary>
    /// The versus block of <c>Tools/hubart/hub_layout.json</c> as <c>VersusLayout</c> reads it
    /// (the join zone's trigger, the status board, the selectable maps). Reflection, like the
    /// other editor-code tests: the Editor assembly is not referenced from here.
    /// </summary>
    public class VersusLayoutTests
    {
        private const string TypeName = "VRCKatamari.Editor.Hub.VersusLayout";
        private const string LayoutPath = "Tools/hubart/hub_layout.json";

        private Type layoutType;
        private string text;

        [SetUp]
        public void SetUp()
        {
            layoutType = FindType(TypeName);
            Assert.IsNotNull(layoutType, TypeName + " not loaded");
            string path = FindRepoFile(LayoutPath);
            if (path == null) Assert.Ignore(LayoutPath + " is not reachable from here");
            text = File.ReadAllText(path);
        }

        [Test]
        public void TheCommittedLayoutGivesTheZoneAndTheMaps()
        {
            object layout = ParseOk(text);
            // The footprint is the hall's floor inlay (one number for both).
            Assert.AreEqual(3.2f, FieldFloat(layout, "JoinSize", "x"), 1e-4f);
            Assert.AreEqual(3.2f, FieldFloat(layout, "JoinSize", "y"), 1e-4f);
            Assert.AreEqual(-5.6f, FieldFloat(layout, "JoinCentre", "x"), 1e-4f);
            Assert.AreEqual(-0.6f, FieldFloat(layout, "JoinCentre", "y"), 1e-4f);
            // A player standing on the floor is inside the trigger.
            float bottom = (float)layoutType.GetField("TriggerBottomM").GetValue(layout);
            float height = (float)layoutType.GetField("TriggerHeightM").GetValue(layout);
            Assert.LessOrEqual(bottom, 0.05f);
            Assert.GreaterOrEqual(bottom + height, 1.9f);

            var maps = (IList)layoutType.GetField("Maps").GetValue(layout);
            Assert.GreaterOrEqual(maps.Count, 1);
            object first = maps[0];
            Assert.AreEqual("_ref_wlk_vs2", first.GetType().GetField("LevelId").GetValue(first));
            int recommended = (int)first.GetType().GetField("RecommendedMax").GetValue(first);
            Assert.AreEqual(VersusMatchMath.MaxPlayers, VersusMatchMath.CapFor(recommended));
        }

        [Test]
        public void ATriggerAboveTheFloorIsRefused()
        {
            List<string> errors = ParseFail(text.Replace("\"triggerBottomM\": -0.1", "\"triggerBottomM\": 0.5"));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain("triggerBottomM"));
        }

        [Test]
        public void AMapWithMoreThanEightPlayersIsRefused()
        {
            List<string> errors = ParseFail(text.Replace("\"recommendedMax\": 8", "\"recommendedMax\": 9"));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain("recommendedMax"));
        }

        [Test]
        public void ALayoutWithoutTheVersusBlockIsRefused()
        {
            List<string> errors = ParseFail(text.Replace("\"versus\": {", "\"versusX\": {"));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain("versus"));
        }

        // ------------------------------------------------------------------ helpers

        private object ParseOk(string json)
        {
            var errors = new List<string>();
            object[] args = { json, null, errors };
            bool ok = (bool)Invoke(args);
            Assert.IsTrue(ok, "expected the layout to parse, errors: " + string.Join(" | ", errors.ToArray()));
            return args[1];
        }

        private List<string> ParseFail(string json)
        {
            var errors = new List<string>();
            object[] args = { json, null, errors };
            bool ok = (bool)Invoke(args);
            Assert.IsFalse(ok, "expected the layout to be refused");
            Assert.Greater(errors.Count, 0, "a refusal must say why");
            return errors;
        }

        private object Invoke(object[] args)
        {
            MethodInfo method = layoutType.GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(method, "VersusLayout.TryParse not found");
            return method.Invoke(null, args);
        }

        private float FieldFloat(object layout, string field, string component)
        {
            object vector = layoutType.GetField(field).GetValue(layout);
            return (float)vector.GetType().GetField(component).GetValue(vector);
        }

        private static Type FindType(string fullName)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type type = assembly.GetType(fullName, false);
                if (type != null) return type;
            }
            return null;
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
            string directory = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 12 && !string.IsNullOrEmpty(directory); i++)
            {
                string candidate = Path.Combine(directory, relative);
                if (File.Exists(candidate)) return candidate;
                directory = Path.GetDirectoryName(directory);
            }
            return null;
        }
    }
}
