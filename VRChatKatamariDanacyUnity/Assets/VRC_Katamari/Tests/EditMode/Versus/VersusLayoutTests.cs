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
    /// (the two boards the displays sit on, the slot colours, the selectable maps with names and recommended maximums, the standing points). Reflection, like the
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

        private static object Field(object o, string name)
        {
            return o.GetType().GetField(name).GetValue(o);
        }

        [Test]
        public void TheCommittedLayoutGivesTheTwoBoardsAndTheMaps()
        {
            object layout = ParseOk(text);
            object west = Field(layout, "West");
            object north = Field(layout, "North");
            Assert.AreEqual("VersusMaps", Field(west, "Id"));
            Assert.AreEqual("VersusStatus", Field(north, "Id"));
            // The canvases are the boards' faces at one unit per millimetre.
            object westPx = Field(west, "CanvasPx");
            object northPx = Field(north, "CanvasPx");
            Assert.AreEqual(4400f, (float)Field(westPx, "x"), 1e-2f);
            Assert.AreEqual(2500f, (float)Field(westPx, "y"), 1e-2f);
            Assert.AreEqual(4000f, (float)Field(northPx, "x"), 1e-2f);
            Assert.AreEqual(2250f, (float)Field(northPx, "y"), 1e-2f);
            // The signup board is on the west wall (x < 0), the blackboard on the north wall (z > 0).
            object westBoard = Field(west, "Board");
            object westCentre = Field(westBoard, "Center");
            Assert.AreEqual(-7.8f, (float)Field(westCentre, "x"), 1e-3f);
            object northBoard = Field(north, "Board");
            object northCentre = Field(northBoard, "Center");
            Assert.Greater((float)Field(northCentre, "z"), 3f);

            var maps = (IList)Field(layout, "Maps");
            Assert.GreaterOrEqual(maps.Count, 1);
            object first = maps[0];
            Assert.AreEqual("_ref_wlk_vs2", Field(first, "LevelId"));
            int recommended = (int)Field(first, "RecommendedMax");
            Assert.AreEqual(VersusMatchMath.MaxPlayers, VersusMatchMath.CapFor(recommended));
        }

        [Test]
        public void TheSlotColoursAreEightDistinctColours()
        {
            object layout = ParseOk(text);
            var colors = (IList)Field(layout, "SlotColors");
            Assert.AreEqual(VersusMatchMath.MaxPlayers, colors.Count);
            var seen = new HashSet<string>();
            foreach (object color in colors)
            {
                float r = (float)Field(color, "r");
                float g = (float)Field(color, "g");
                float b = (float)Field(color, "b");
                Assert.IsTrue(seen.Add(r.ToString("0.00") + g.ToString("0.00") + b.ToString("0.00")), "two slots share a colour");
            }
        }

        [Test]
        public void ASlotColourThatIsNotAColourIsRefused()
        {
            List<string> errors = ParseFail(text.Replace("\"#D9503C\"", "\"red-ish\""));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain("slotColors"));
        }

        [Test]
        public void TheEightReturnPointsAreTwoRowsOfFourFacingNorthOnTheVersusFloor()
        {
            object layout = ParseOk(text);
            var points = (IList)layoutType.GetField("ReturnPoints").GetValue(layout);
            Assert.AreEqual(VersusSpawnMath.SlotCount, points.Count);
            var seen = new HashSet<string>();
            foreach (object p in points)
            {
                float x = (float)p.GetType().GetField("x").GetValue(p);
                float y = (float)p.GetType().GetField("y").GetValue(p);
                float z = (float)p.GetType().GetField("z").GetValue(p);
                Assert.That(x, Is.InRange(-7.5f, -3.4f), "west of the partition, inside the versus area");
                Assert.That(z, Is.InRange(-2.5f, 2.5f));
                Assert.That(y, Is.InRange(0f, 0.5f));
                Assert.IsTrue(seen.Add(x + "," + z), "no two slots share a point");
            }
            Assert.AreEqual(0f, (float)layoutType.GetField("ReturnYawDeg").GetValue(layout), 1e-4f, "north");
            // Cell 0 is the front-left point, cell 4 the first of the second row.
            object p0 = points[0];
            object p4 = points[4];
            Assert.AreEqual(-6.95f, (float)p0.GetType().GetField("x").GetValue(p0), 1e-4f);
            Assert.AreEqual(-0.6f, (float)p0.GetType().GetField("z").GetValue(p0), 1e-4f);
            Assert.AreEqual(-6.95f, (float)p4.GetType().GetField("x").GetValue(p4), 1e-4f);
            Assert.AreEqual(-1.6f, (float)p4.GetType().GetField("z").GetValue(p4), 1e-4f);
        }

        [Test]
        public void ReturnPointsThatAreNotEightSlotsAreRefused()
        {
            List<string> errors = ParseFail(text.Replace("-4.25\n   ],", "-4.25,\n    -3.35\n   ],"));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain("returnPoints"));
        }

        [Test]
        public void EveryMapNameIsInThePanelFont()
        {
            string charsetPath = FindRepoFile("Tools/hubart/hub_panel_charset.txt");
            if (charsetPath == null) Assert.Ignore("the panel charset is not reachable from here");
            string charset = File.ReadAllText(charsetPath).TrimEnd('\n', '\r');
            object layout = ParseOk(text);
            string missing = "";
            foreach (object map in (IList)layoutType.GetField("Maps").GetValue(layout))
            {
                string label = (string)map.GetType().GetField("Name").GetValue(map);
                foreach (char ch in label)
                    if (charset.IndexOf(ch) < 0 && missing.IndexOf(ch) < 0) missing += ch;
            }
            Assert.AreEqual("", missing, "map names use characters the panel font does not have (run Tools/hubart/build_hub_font.py)");
        }

        [Test]
        public void ABoardThatIsNotInTheBoardListIsRefused()
        {
            List<string> errors = ParseFail(text.Replace("\"west\": \"VersusMaps\"", "\"west\": \"NoSuchBoard\""));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain("NoSuchBoard"));
        }

        [Test]
        public void TheSameBoardForBothDisplaysIsRefused()
        {
            List<string> errors = ParseFail(text.Replace("\"north\": \"VersusStatus\"", "\"north\": \"VersusMaps\""));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain("same board"));
        }

        [Test]
        public void AMapWithMoreThanEightPlayersIsRefused()
        {
            List<string> errors = ParseFail(text.Replace("\"recommendedMax\": 8", "\"recommendedMax\": 9"));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain("recommendedMax"));
        }

        [Test]
        public void AMapWithoutANameIsRefused()
        {
            List<string> errors = ParseFail(text.Replace("\"name\": \"海边小镇\"", "\"name\": \"\""));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain("name"));
        }

        [Test]
        public void ALayoutWithoutTheVersusBlockIsRefused()
        {
            List<string> errors = ParseFail(text.Replace("\"versus\": {", "\"versusX\": {"));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain("versus"));
        }

        [Test]
        public void TheCommittedBallSyncBlockMatchesTheSendDefaultsOfTheEstimate()
        {
            object layout = ParseOk(text);
            object sync = layoutType.GetField("BallSync").GetValue(layout);
            Assert.AreEqual(VersusBallSyncMath.DefaultMinIntervalSeconds, (float)Field(sync, "MinIntervalSeconds"), 1e-6f);
            Assert.AreEqual(VersusBallSyncMath.DefaultHeartbeatSeconds, (float)Field(sync, "HeartbeatSeconds"), 1e-6f);
            Assert.AreEqual(VersusBallSyncMath.DefaultPositionToleranceM, (float)Field(sync, "PositionToleranceM"), 1e-6f);
            Assert.AreEqual(VersusBallSyncMath.DefaultVelocityToleranceMps, (float)Field(sync, "VelocityToleranceMps"), 1e-6f);
            Assert.GreaterOrEqual((float)Field(sync, "InterpolationDelaySeconds"), (float)Field(sync, "MinIntervalSeconds"));
            Assert.IsTrue((bool)Field(sync, "BounceEnabled"));
        }

        [Test]
        public void ALayoutWithoutTheBallSyncBlockKeepsTheDefaults()
        {
            int at = text.IndexOf("\"ballSync\"", StringComparison.Ordinal);
            Assert.GreaterOrEqual(at, 0, "the committed layout has the block");
            object layout = ParseOk(text.Replace("\"ballSync\"", "\"ballSyncX\""));
            object sync = layoutType.GetField("BallSync").GetValue(layout);
            Assert.AreEqual(VersusBallSyncMath.DefaultHeartbeatSeconds, (float)Field(sync, "HeartbeatSeconds"), 1e-6f);
        }

        [TestCase("\"minIntervalSeconds\": 0.1", "\"minIntervalSeconds\": 0.0", "minIntervalSeconds")]
        [TestCase("\"heartbeatSeconds\": 0.5", "\"heartbeatSeconds\": 0.05", "heartbeatSeconds")]
        [TestCase("\"staleSeconds\": 3.0", "\"staleSeconds\": 0.4", "staleSeconds")]
        [TestCase("\"restitution\": 0.6", "\"restitution\": 1.5", "restitution")]
        [TestCase("\"proxyColor\": \"#C9B48C\"", "\"proxyColor\": \"beige\"", "proxyColor")]
        [TestCase("\"interpolationDelaySeconds\": 0.15", "\"interpolationDelaySeconds\": 0.05", "interpolationDelaySeconds")]
        public void ABallSyncNumberThatContradictsTheOthersIsRefused(string from, string to, string word)
        {
            Assert.That(text, Does.Contain(from));
            List<string> errors = ParseFail(text.Replace(from, to));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain(word));
        }

        [Test]
        public void TheCommittedLedgerBlockIsSoundAndFitsTheIncrementRing()
        {
            object layout = ParseOk(text);
            object ledger = layoutType.GetField("Ledger").GetValue(layout);
            Assert.AreEqual(3f, (float)Field(ledger, "AnchorRadiusM"), 1e-6f);
            Assert.AreEqual(0.25f, (float)Field(ledger, "ClaimBatchSeconds"), 1e-6f);
            Assert.Greater((float)Field(ledger, "ResendSeconds"), (float)Field(ledger, "ClaimBatchSeconds"));
            Assert.LessOrEqual((int)Field(ledger, "SnapshotEveryCommits"), VersusLedgerMath.DeltaCapacity - 4,
                "a snapshot is published before the ring can be overrun");
            Assert.Less((float)Field(ledger, "HopToleranceSeconds"), VersusBankMath.HopIntervalSeconds);
        }

        [Test]
        public void ALayoutWithoutTheLedgerBlockKeepsTheDefaults()
        {
            Assert.GreaterOrEqual(text.IndexOf("\"ledger\"", StringComparison.Ordinal), 0, "the committed layout has the block");
            object layout = ParseOk(text.Replace("\"ledger\"", "\"ledgerX\""));
            object ledger = layoutType.GetField("Ledger").GetValue(layout);
            Assert.AreEqual(VersusAnchorMath.FlatRadiusM, (float)Field(ledger, "AnchorRadiusM"), 1e-6f);
            Assert.AreEqual(24, (int)Field(ledger, "SnapshotEveryCommits"));
        }

        [TestCase("\"resendSeconds\": 1.0", "\"resendSeconds\": 0.1", "resendSeconds")]
        [TestCase("\"snapshotEveryCommits\": 24", "\"snapshotEveryCommits\": 40", "snapshotEveryCommits")]
        [TestCase("\"anchorRadiusM\": 3.0", "\"anchorRadiusM\": 0.1", "anchorRadiusM")]
        [TestCase("\"hopToleranceSeconds\": 0.1", "\"hopToleranceSeconds\": 0.6", "hopToleranceSeconds")]
        [TestCase("\"alpha\": 0.28", "\"alpha\": 0.0", "alpha")]
        [TestCase("\"ringWidthM\": 0.5", "\"ringWidthM\": 5.0", "ringWidthM")]
        [TestCase("\"color\": \"#FFE08A\"", "\"color\": \"gold\"", "color")]
        public void ALedgerNumberThatContradictsTheOthersIsRefused(string from, string to, string word)
        {
            Assert.That(text, Does.Contain(from));
            List<string> errors = ParseFail(text.Replace(from, to));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain(word));
        }

        [Test]
        public void TheCommittedSpectateBlockIsTheDesignedCameraAndItsPictureKeepsTheRatio()
        {
            object layout = ParseOk(text);
            object spectate = layoutType.GetField("Spectate").GetValue(layout);
            Assert.AreEqual(896, (int)Field(spectate, "RenderWidthPx"));
            Assert.AreEqual(640, (int)Field(spectate, "RenderHeightPx"));
            Assert.AreEqual(20f, (float)Field(spectate, "RenderFps"), 1e-6f);
            // The picture's height is the width at the RenderTexture's ratio, and fits the 1860 mm picture area of the board.
            float height = (float)spectate.GetType().GetProperty("PictureHeightMm").GetValue(spectate, null);
            Assert.AreEqual(2600f * 640f / 896f, height, 1e-2f);
            Assert.LessOrEqual(height, 1860f);
        }

        [Test]
        public void ALayoutWithoutTheSpectateBlockKeepsTheDefaults()
        {
            Assert.GreaterOrEqual(text.IndexOf("\"spectate\"", StringComparison.Ordinal), 0, "the committed layout has the block");
            object layout = ParseOk(text.Replace("\"spectate\"", "\"spectateX\""));
            object spectate = layoutType.GetField("Spectate").GetValue(layout);
            Assert.AreEqual(20f, (float)Field(spectate, "RenderFps"), 1e-6f);
            Assert.AreEqual(896, (int)Field(spectate, "RenderWidthPx"));
        }

        [TestCase("\"renderFps\": 20.0", "\"renderFps\": 0.0", "renderFps")]
        [TestCase("\"renderFps\": 20.0", "\"renderFps\": 90.0", "renderFps")]
        [TestCase("\"renderWidthPx\": 896", "\"renderWidthPx\": 64", "renderWidthPx")]
        [TestCase("\"markerMinMm\": 110.0", "\"markerMinMm\": 900.0", "markerMinMm")]
        [TestCase("\"followFieldOfView\": 60.0", "\"followFieldOfView\": 5.0", "followFieldOfView")]
        [TestCase("\"birdMinHalfM\": 14.0", "\"birdMinHalfM\": 0.0", "birdMinHalfM")]
        public void ASpectateNumberOutOfRangeIsRefused(string from, string to, string word)
        {
            Assert.That(text, Does.Contain(from));
            List<string> errors = ParseFail(text.Replace(from, to));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain(word));
        }

        [Test]
        public void TheCommittedShowBlockPutsEightPillarsInFrontOfTheBlackboard()
        {
            object layout = ParseOk(text);
            object show = layoutType.GetField("Show").GetValue(layout);
            object centre = Field(show, "RowCentre");
            Assert.AreEqual(-5.6f, (float)Field(centre, "x"), 1e-4f, "centred on the blackboard (x -5.6)");
            Assert.AreEqual(2.9f, (float)Field(centre, "z"), 1e-4f, "the row at z 2.9 (1204-5)");
            Assert.AreEqual(0.5f, (float)Field(show, "PitchManyM"), 1e-6f);
            Assert.AreEqual(0.9f, (float)Field(show, "PitchFewM"), 1e-6f);
            Assert.AreEqual(4, (int)Field(show, "FewMax"));
            Assert.AreEqual(VersusShowMath.DefaultOpeningHeightM, (float)Field(show, "OpeningHeightM"), 1e-6f);
            Assert.AreEqual(VersusShowMath.DefaultMaxHeightM, (float)Field(show, "MaxHeightM"), 1e-6f);
            Assert.AreEqual(VersusShowMath.DefaultWinnerBumpM, (float)Field(show, "WinnerBumpM"), 1e-6f);
            Assert.AreEqual(VersusShowMath.DefaultBallDiameterM, (float)Field(show, "BallDiameterM"), 1e-6f);
            // The committed numbers are the defaults, and they keep the tallest thing out of the blackboard's sight lines.
            Assert.AreEqual(VersusShowMath.DefaultMaxHeightM, (float)Field(show, "MaxHeightM"), 1e-6f);
            Assert.AreEqual(VersusShowMath.DefaultFinalSpanM, (float)Field(show, "FinalSpanM"), 1e-6f);
            // Eight pillars are narrower than the 4 m board, and the row stands in front of it.
            float width = 7 * (float)Field(show, "PitchManyM") + (float)Field(show, "PillarWidthM");
            Assert.LessOrEqual(width, 4.0f);
            object north = Field(Field(Field(layout, "North"), "Board"), "Center");
            Assert.Less((float)Field(centre, "z"), (float)Field(north, "z"));
        }

        [Test]
        public void ALayoutWithoutTheShowBlockKeepsTheDesignNumbers()
        {
            Assert.GreaterOrEqual(text.IndexOf("\"show\"", StringComparison.Ordinal), 0, "the committed layout has the block");
            object layout = ParseOk(text.Replace("\"show\"", "\"showX\""));
            object show = layoutType.GetField("Show").GetValue(layout);
            Assert.AreEqual(VersusShowMath.DefaultPitchManyM, (float)Field(show, "PitchManyM"), 1e-6f);
            Assert.AreEqual(VersusShowMath.DefaultFinalSpanM, (float)Field(show, "FinalSpanM"), 1e-6f);
        }

        [TestCase("\"pitchManyM\": 0.5", "\"pitchManyM\": 0.3", "pitchManyM")]
        [TestCase("\"pitchFewM\": 0.9", "\"pitchFewM\": 0.4", "pitchFewM")]
        [TestCase("\"fewMax\": 4", "\"fewMax\": 9", "fewMax")]
        [TestCase("\"maxHeightM\": 0.98", "\"maxHeightM\": 3.0", "maxHeightM")]
        [TestCase("\"maxHeightM\": 0.98", "\"maxHeightM\": 1.3", "bonus rows")]
        [TestCase("\"heightM\": 1.8", "\"heightM\": 2.4", "show's text")]
        [TestCase("\"openingHeightM\": 0.4", "\"openingHeightM\": 1.5", "openingHeightM")]
        [TestCase("\"rowCentre\": [-5.6, 0.0, 2.9]", "\"rowCentre\": [-5.6, 2.9]", "rowCentre")]
        [TestCase("\"plate\": [0.6, 0.26]", "\"plate\": [0.6, 0.5]", "plate")]
        [TestCase("\"alpha\": 0.35", "\"alpha\": 0.0", "beam.alpha")]
        public void AShowNumberThatContradictsTheOthersIsRefused(string from, string to, string word)
        {
            Assert.That(text, Does.Contain(from));
            List<string> errors = ParseFail(text.Replace(from, to));
            Assert.That(string.Join(" | ", errors.ToArray()), Does.Contain(word));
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
