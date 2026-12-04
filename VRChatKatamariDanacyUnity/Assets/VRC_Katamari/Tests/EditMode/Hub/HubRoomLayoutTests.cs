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
    /// EditMode tests for the hub room layout (<c>Tools/hubart/hub_layout.json</c>, schema /3):
    /// surfaces (colour, smoothness, texture tiling), the textures' and panel sprites' import
    /// settings, and the refusals that name the entry; plus the committed file itself.
    /// </summary>
    /// <remarks>
    /// Reflection, like the other editor-code tests: <c>HubRoomLayout</c> and
    /// <c>HubTexturePostprocessor</c> live in <c>Assets/VRC_Katamari/Editor/Hub/</c>, which this
    /// assembly does not reference. JSON uses single quotes for readability.
    /// </remarks>
    public class HubRoomLayoutTests
    {
        private const string LayoutTypeName = "VRCKatamari.Editor.Hub.HubRoomLayout";
        private const string ImportTypeName = "VRCKatamari.Editor.Hub.HubTexturePostprocessor";

        private Type layoutType;

        [SetUp]
        public void SetUp()
        {
            layoutType = FindType(LayoutTypeName);
            Assert.IsNotNull(layoutType, LayoutTypeName + " not loaded");
        }

        [Test]
        public void ASurfaceWithATextureTilesOncePerItsMetres()
        {
            object layout = ParseOk(Minimal(
                "{'name':'Floor','rgb':[1,1,1],'smoothness':0.25,'texture':'Wood','metresPerTile':1.6}"));

            object floor = Entry(layout, "Surfaces", "Floor");
            Assert.AreEqual("Wood", Field(floor, "Texture"));
            Assert.AreEqual(0.25f, (float)Field(floor, "Smoothness"), 1e-6f);
            Vector2 tiling = (Vector2)Field(floor, "Tiling");
            Assert.AreEqual(0.625f, tiling.x, 1e-6f);
            Assert.AreEqual(0.625f, tiling.y, 1e-6f);
        }

        [Test]
        public void APlainColourSurfaceHasUnitTilingAndNoTexture()
        {
            object layout = ParseOk(Minimal("{'name':'Slate','rgb':[0.2,0.21,0.18],'smoothness':0.15}"));

            object slate = Entry(layout, "Surfaces", "Slate");
            Assert.AreEqual("", Field(slate, "Texture"));
            Assert.AreEqual(Vector2.one, (Vector2)Field(slate, "Tiling"));
            Color color = (Color)Field(slate, "Color");
            Assert.AreEqual(0.21f, color.g, 1e-6f);
        }

        [Test]
        public void ASurfaceNormalMapIsImportedAsANormalMapAndSharesTheTiling()
        {
            string textures = "'textures':[{'name':'Wood','file':'Assets/VRC_Katamari/Art/Hub/Textures/Wood.png','maxSize':1024,'anisoLevel':2},"
                + "{'name':'WoodN','file':'Assets/VRC_Katamari/Art/Hub/Textures/WoodN.png','maxSize':1024,'anisoLevel':2}],";
            string json = Minimal("{'name':'Floor','rgb':[1,1,1],'texture':'Wood','metresPerTile':1.6,'normal':'WoodN','normalScale':0.7}")
                .Replace("'textures':[{'name':'Wood','file':'Assets/VRC_Katamari/Art/Hub/Textures/Wood.png','maxSize':1024,'anisoLevel':2}],", textures);
            object layout = ParseOk(json);
            object floor = Entry(layout, "Surfaces", "Floor");
            Assert.AreEqual("WoodN", Field(floor, "Normal"));
            Assert.AreEqual(0.7f, (float)Field(floor, "NormalScale"), 1e-6f);
            Assert.IsTrue((bool)Field(Entry(layout, "Textures", "WoodN"), "IsNormalMap"));
            Assert.IsFalse((bool)Field(Entry(layout, "Textures", "Wood"), "IsNormalMap"));

            Type import = FindType(ImportTypeName);
            MethodInfo settings = import.GetMethod("Settings", BindingFlags.NonPublic | BindingFlags.Static);
            object normalPlan = settings.Invoke(null, new[] { Entry(layout, "Textures", "WoodN") });
            object colourPlan = settings.Invoke(null, new[] { Entry(layout, "Textures", "Wood") });
            Assert.IsTrue((bool)Field(normalPlan, "NormalMap"));
            Assert.IsFalse((bool)Field(colourPlan, "NormalMap"));
            Assert.AreEqual(TextureWrapMode.Repeat, (TextureWrapMode)Field(normalPlan, "Wrap"), "it tiles like its colour");
        }

        [Test]
        public void ASurfaceNormalMapMustBeAKnownTextureBesideAColourTexture()
        {
            AssertAnyContains(ParseFail(Minimal(
                "{'name':'Floor','rgb':[1,1,1],'texture':'Wood','metresPerTile':1,'normal':'Nope'}")), "'Nope'");
            AssertAnyContains(ParseFail(Minimal(
                "{'name':'Floor','rgb':[1,1,1],'normal':'Wood'}")), "no texture");
            AssertAnyContains(ParseFail(Minimal(
                "{'name':'Floor','rgb':[1,1,1],'texture':'Wood','metresPerTile':1,'normal':'Wood'}")), "both");
        }

        [Test]
        public void ASurfaceShaderMustBeOnTheListAndAPictureNeedsNoTiling()
        {
            object layout = ParseOk(Minimal(
                "{'name':'Sky','rgb':[1,1,1],'texture':'Wood','picture':true,'shader':'Unlit/Texture'}"));
            object sky = Entry(layout, "Surfaces", "Sky");
            Assert.AreEqual("Unlit/Texture", Field(sky, "Shader"));
            Assert.AreEqual(Vector2.one, (Vector2)Field(sky, "Tiling"), "laid once: no metre tiling");

            AssertAnyContains(ParseFail(Minimal("{'name':'Sky','rgb':[1,1,1],'shader':'Custom/Glow'}")), "Custom/Glow");
            AssertAnyContains(ParseFail(Minimal("{'name':'Sky','rgb':[1,1,1],'picture':true}")), "picture");
            Assert.AreEqual("", Field(Entry(ParseOk(Minimal("{'name':'Plain','rgb':[1,1,1]}")), "Surfaces", "Plain"), "Shader"),
                "no shader: the layout's own");
        }

        [Test]
        public void AClampedTextureIsImportedClamped()
        {
            string json = Minimal("{'name':'Floor','rgb':[1,1,1]}")
                .Replace("'anisoLevel':2}],", "'anisoLevel':2,'clamp':true}],");
            object layout = ParseOk(json);
            object spec = Entry(layout, "Textures", "Wood");
            Assert.IsTrue((bool)Field(spec, "Clamp"));
            MethodInfo settings = FindType(ImportTypeName).GetMethod("Settings", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.AreEqual(TextureWrapMode.Clamp, (TextureWrapMode)Field(settings.Invoke(null, new[] { spec }), "Wrap"));
        }

        [Test]
        public void ASurfaceNamingAnUnknownTextureOrNoTilingIsRefused()
        {
            AssertAnyContains(ParseFail(Minimal(
                "{'name':'Floor','rgb':[1,1,1],'texture':'Nope','metresPerTile':1}")), "'Nope'");
            AssertAnyContains(ParseFail(Minimal(
                "{'name':'Floor','rgb':[1,1,1],'texture':'Wood','metresPerTile':0}")), "metresPerTile");
        }

        [Test]
        public void ABoardFrameMustBeASurface()
        {
            List<string> errors = ParseFail(Minimal("{'name':'Frame','rgb':[1,1,1]}")
                .Replace("'frame':'Frame'", "'frame':'Hub_Pink'"));

            AssertAnyContains(errors, "Hub_Pink");
        }

        [Test]
        public void ATextureOutsideTheArtFolderOrWithAnOddSizeIsRefused()
        {
            AssertAnyContains(ParseFail(Minimal("{'name':'Frame','rgb':[1,1,1]}")
                .Replace("Assets/VRC_Katamari/Art/Hub/Textures/Wood.png", "Assets/Elsewhere/Wood.png")), "not a .png under");
            AssertAnyContains(ParseFail(Minimal("{'name':'Frame','rgb':[1,1,1]}")
                .Replace("'maxSize':1024", "'maxSize':1000")), "maxSize");
        }

        [Test]
        public void ASpriteNeedsAFourNumberBorder()
        {
            string sprites = "'sprites':[{'name':'Card','file':'Assets/VRC_Katamari/Art/Hub/Sprites/Card.png','maxSize':128}],";

            AssertAnyContains(ParseFail(Minimal("{'name':'Frame','rgb':[1,1,1]}", sprites)), "border[4]");
        }

        [Test]
        public void TheImportPlanRepeatsTexturesAndClampsSlicedSprites()
        {
            string sprites = "'sprites':[{'name':'Card','file':'Assets/VRC_Katamari/Art/Hub/Sprites/Card.png','maxSize':128,'border':[40,40,40,40]}],";
            object layout = ParseOk(Minimal("{'name':'Frame','rgb':[1,1,1]}", sprites));
            Type importType = FindType(ImportTypeName);
            Assert.IsNotNull(importType, ImportTypeName + " not loaded");
            MethodInfo settings = importType.GetMethod("Settings", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(settings, "HubTexturePostprocessor.Settings not found");

            object wood = settings.Invoke(null, new[] { FindByFile(layout, "Assets/VRC_Katamari/Art/Hub/Textures/Wood.png") });
            Assert.AreEqual(false, Field(wood, "Sprite"));
            Assert.AreEqual(true, Field(wood, "Mipmaps"));
            Assert.AreEqual(TextureWrapMode.Repeat, Field(wood, "Wrap"));
            Assert.AreEqual(1024, Field(wood, "MaxSize"));
            Assert.AreEqual(2, Field(wood, "AnisoLevel"));

            object card = settings.Invoke(null, new[] { FindByFile(layout, "Assets/VRC_Katamari/Art/Hub/Sprites/Card.png") });
            Assert.AreEqual(true, Field(card, "Sprite"));
            Assert.AreEqual(false, Field(card, "Mipmaps"));
            Assert.AreEqual(TextureWrapMode.Clamp, Field(card, "Wrap"));
            Assert.AreEqual(new Vector4(40, 40, 40, 40), Field(card, "Border"));

            Assert.IsNull(FindByFile(layout, "Assets/VRC_Katamari/Art/Hub/HubRoomArt.fbx"),
                "a file the layout does not name keeps its importer");
        }

        [Test]
        public void TheCommittedLayoutParsesAndEveryTextureAndSpriteFileExists()
        {
            string path = FindRepoFile("Tools/hubart/hub_layout.json");
            if (path == null) Assert.Ignore("Tools/hubart/hub_layout.json is not reachable from here");
            string unity = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path)));
            unity = Path.Combine(unity, "VRChatKatamariDanacyUnity");

            object layout = ParseOk(File.ReadAllText(path), false);

            // Layout B v2 (owner 2026-11-23); the south wall's how-to-play and settings became one big
            // panel (owner 2026-11-27); the two versus boards have a model frame and anchor only.
            CollectionAssert.AreEquivalent(new[] { "Levels", "Panel", "VersusMaps", "VersusStatus" },
                Keys(layout, "Boards"));
            object panel = Entry(layout, "Boards", "Panel");
            Vector3 pc = (Vector3)Field(panel, "Center");
            Vector2 ps = (Vector2)Field(panel, "Size");
            Assert.AreEqual(180f, (float)Field(panel, "YawDeg"), 1e-4f, "faces north into the room");
            Assert.Less(pc.z, -3.5f, "on the south wall, behind the spawn");
            Assert.AreEqual(new Vector2(5.2f, 2.6f), ps, "5.2 x 2.6 m (panel design F)");
            Assert.AreEqual(1.7f, pc.y, 1e-6f, "centred 1.7 m up");
            Assert.GreaterOrEqual(pc.y - ps.y / 2f - 0.12f, 0.25f, "its frame's bottom is at least 0.25 m off the floor");
            Assert.LessOrEqual(Math.Abs(pc.x) + ps.x / 2f + 0.12f, 3.05f, "inside the atrium's south wall");
            int textures = 0;
            foreach (DictionaryEntry pair in (IDictionary)Field(layout, "Textures"))
            {
                string file = (string)Field(pair.Value, "File");
                Assert.IsTrue(File.Exists(Path.Combine(unity, file)), file + " is missing");
                if (!(bool)Field(pair.Value, "IsSprite")) textures++;
            }
            Assert.AreEqual(16, textures, "six room textures (wood, ceiling plaster, terrazzo, felt, wall limewash, "
                + "wainscot), their six normal maps and the window backdrop's four pictures");
            Assert.IsTrue((bool)Field(Entry(layout, "Textures", "HubBackdrop_Village"), "Alpha"), "a layer's alpha is transparency");
            Assert.IsFalse((bool)Field(Entry(layout, "Textures", "HubBackdrop_Far"), "Alpha"), "the far layer is opaque");
            Assert.AreEqual("HubWall_Limewash", Field(Entry(layout, "Surfaces", "Hub_WallPlaster"), "Texture"));
            Assert.AreEqual("HubWall_Wainscot_N", Field(Entry(layout, "Surfaces", "Hub_Wainscot"), "Normal"));
            // The floors reflect no reflection probe (owner 2026-12-04: the north blackboard showed
            // as a dark slab on the versus floor); the glass and the walls still do.
            foreach (string floor in new[] { "Hub_Terrazzo", "Hub_FloorWood", "Hub_RugFelt" })
                Assert.IsFalse((bool)Field(Entry(layout, "Surfaces", floor), "Reflections"), floor);
            Assert.IsTrue((bool)Field(Entry(layout, "Surfaces", "Hub_WallPlaster"), "Reflections"));
            Assert.AreEqual("HubFloor_SageFelt_N", Field(Entry(layout, "Surfaces", "Hub_RugFelt"), "Normal"),
                "the felt is the owner's checker rug (option B) with its normal map");
            Assert.AreEqual("HubFloor_HoneyWood_N", Field(Entry(layout, "Surfaces", "Hub_FloorWood"), "Normal"));
            Assert.AreEqual(1f, (float)Field(Entry(layout, "Surfaces", "Hub_FloorWood"), "MetresPerTile"), 1e-6f,
                "wood floor tiles every 1.0 m (Lead 2026-11-27)");
            Assert.IsTrue((bool)Field(Entry(layout, "Textures", "HubWall_Plaster_N"), "IsNormalMap"));
            foreach (string name in new[] { "Hub_Backdrop_Far", "Hub_Backdrop_Village", "Hub_Backdrop_Orchard", "Hub_Backdrop_NearWall" })
            {
                object picture = Entry(layout, "Surfaces", name);
                StringAssert.StartsWith("Unlit/", (string)Field(picture, "Shader"), name + " ignores the room's lights");
                Assert.IsTrue((bool)Field(picture, "Picture"), name + " is laid once over its authored UVs");
                Assert.IsTrue((bool)Field(Entry(layout, "Textures", (string)Field(picture, "Texture")), "Clamp"), name + " clamps");
            }
            Assert.AreEqual("Unlit/Transparent Cutout", Field(Entry(layout, "Surfaces", "Hub_Backdrop_NearWall"), "Shader"),
                "the near depth mesh hides itself (wall in front of the trees): it writes depth");
            // Every textured surface's texture is a room texture, never a sprite (checked by the parser).
            Assert.GreaterOrEqual(Keys(layout, "Surfaces").Count, 4);
            // The six hub levels each have their own placeholder thumbnail colour.
            CollectionAssert.IsSubsetOf(
                new[] { "_ref_cancer", "story_01_bench_size", "physics_test_field", "terrain_contact_lab", "_ref_wlk_vs2", "_ref_vs00" },
                Keys(layout, "CardPreviewByLevel"));
        }

        [Test]
        public void TheCommittedHallPlacesEveryPropFromItsOwnFolder()
        {
            string path = FindRepoFile("Tools/hubart/hub_layout.json");
            if (path == null) Assert.Ignore("Tools/hubart/hub_layout.json is not reachable from here");
            string repo = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path)));
            string unity = Path.Combine(repo, "VRChatKatamariDanacyUnity");
            object layout = ParseOk(File.ReadAllText(path), false);

            // The count of placements equals the file's hall.props + windows with a prop + beams.
            string text = File.ReadAllText(path);
            var props = (IList)Field(layout, "Props");
            int furniture = 0, windows = 0, beams = 0;
            foreach (object p in props)
            {
                string kind = Field(p, "Kind").ToString();
                if (kind == "Prop") furniture++;
                else if (kind == "Window") windows++;
                else if (kind == "Beam") beams++;
            }
            Assert.AreEqual(JsonArrayCount(text, "hall", "props"), furniture, "one placement per hall.props entry");
            Assert.AreEqual(CountOccurrences(text, "\"prop\": \"fab-urban-arched-window\""), windows,
                "one placement per window with a prop");
            Assert.AreEqual(10, beams, "one placement per hall.beams.x");
            Assert.AreEqual(6, windows, "six windows (owner 2026-11-27: the solo north window removed)");

            // Every slug has its folder and model under Art/Hub/Props.
            MethodInfo modelPath = layoutType.GetMethod("PropModelPath", BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(modelPath, "HubRoomLayout.PropModelPath not found");
            var slugs = new HashSet<string>();
            foreach (object p in props) slugs.Add((string)Field(p, "Slug"));
            foreach (string slug in slugs)
            {
                string asset = (string)modelPath.Invoke(null, new object[] { slug });
                Assert.IsTrue(File.Exists(Path.Combine(unity, asset)), asset + " is missing");
            }
        }

        private const string HallSample = "'hall':{'innerHalf':[7.93,3.93],'wallThicknessM':0.3,"
            + "'windows':[{'wall':'north','centre':-2.1,'width':1.2,'sill':0.95,'prop':'win'}],"
            + "'beams':{'prop':'beam','x':[0.8],'crossSectionScale':[1.3,2.0],'bottomY':3.912},"
            + "'props':[{'slug':'sofa','pos':[5.7,0,3.5],'yawDeg':180,'scale':1},"
            + "{'slug':'crate','pos':[-6.4,0,2.85],'yawDeg':90,'scale':[1.3,0.6,1.5]}]},";

        [Test]
        public void APropPlacementCarriesTheLayoutsHubLocalNumbers()
        {
            object layout = ParseOk(Minimal("{'name':'Frame','rgb':[1,1,1]}", HallSample));
            var props = (IList)Field(layout, "Props");
            Assert.AreEqual(4, props.Count, "two props, one window, one beam");

            // Furniture: pos and scale as written, yaw in the boards' field.
            object crate = props[1];
            Assert.AreEqual("crate", Field(crate, "Slug"));
            Assert.AreEqual(new Vector3(-6.4f, 0f, 2.85f), (Vector3)Field(crate, "Position"));
            Assert.AreEqual(new Vector3(1.3f, 0.6f, 1.5f), (Vector3)Field(crate, "Scale"));
            Assert.AreEqual(90f, (float)Field(crate, "YawDeg"), 1e-6f);
            Assert.AreEqual(Vector3.one, (Vector3)Field(props[0], "Scale"), "a number scale is uniform");

            // A north window stands in the wall's middle (3.93 + 0.15), at its sill, facing south (180).
            object window = props[2];
            Assert.AreEqual("Window", Field(window, "Kind").ToString());
            Assert.AreEqual(new Vector3(-2.1f, 0.95f, 4.08f), (Vector3)Field(window, "Position"));
            Assert.AreEqual(180f, (float)Field(window, "YawDeg"), 1e-6f);
            Assert.AreEqual(1.2f, (float)Field(window, "FitWidth"), 1e-6f);

            // A beam sits at bottomY and spans the inner depth.
            object beam = props[3];
            Assert.AreEqual(new Vector3(0.8f, 3.912f, 0f), (Vector3)Field(beam, "Position"));
            Assert.AreEqual(7.86f, (float)Field(beam, "FitLength"), 1e-5f);
            Assert.AreEqual(new Vector3(1.3f, 2.0f, 1f), (Vector3)Field(beam, "Scale"));
        }

        [Test]
        public void APropTurnsByTheBoardsYawRule()
        {
            object layout = ParseOk(Minimal("{'name':'Frame','rgb':[1,1,1]}", HallSample));
            var props = (IList)Field(layout, "Props");
            MethodInfo yaw = layoutType.GetMethod("YawRotation", BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(yaw, "HubRoomLayout.YawRotation not found");

            // 90 turns +Z towards +X (Unity's left-handed yaw), for props and boards alike.
            Vector3 crateForward = (Quaternion)Field(props[1], "Rotation") * Vector3.forward;
            Assert.AreEqual(1f, crateForward.x, 1e-5f);
            Assert.AreEqual(0f, crateForward.z, 1e-5f);
            Vector3 sofaForward = (Quaternion)Field(props[0], "Rotation") * Vector3.forward;
            Assert.AreEqual(-1f, sofaForward.z, 1e-5f, "180 faces -Z");
            object board = Entry(layout, "Boards", "Panel");
            Quaternion rule = (Quaternion)yaw.Invoke(null, new object[] { (float)Field(board, "YawDeg") });
            Assert.AreEqual(0f, Quaternion.Angle(rule, (Quaternion)Field(board, "Rotation")), 1e-4f,
                "boards and props share YawRotation");
        }

        [Test]
        public void APropModelRootWithItsOwnRotationOrScaleIsReported()
        {
            Type assembler = FindType("VRCKatamari.Editor.Hub.HubAssembler");
            MethodInfo check = assembler.GetMethod("PropRootProblem", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(check, "HubAssembler.PropRootProblem not found");
            Func<Quaternion, Vector3, string> problem = (q, s) => (string)check.Invoke(null, new object[] { q, s });
            // Quaternions written out (no Quaternion.Euler: that is an engine call).
            float h = (float)Math.Sqrt(0.5);
            var identity = new Quaternion(0f, 0f, 0f, 1f);
            var minus90X = new Quaternion(-h, 0f, 0f, h);           // Blender Z-up export
            var tiny = new Quaternion(0.002f, 0f, 0f, 1f);          // ~0.23 deg: within tolerance
            var flipped = new Quaternion(0f, 0f, 0f, -1f);          // -identity: the same rotation

            Assert.IsNull(problem(identity, Vector3.one));
            Assert.IsNull(problem(tiny, new Vector3(1.0005f, 1f, 0.9995f)), "within the tolerances");
            Assert.IsNull(problem(flipped, Vector3.one), "q and -q are the same rotation");

            string turned = problem(minus90X, Vector3.one);
            Assert.IsNotNull(turned);
            StringAssert.Contains("90.0 deg", turned);

            string hundred = problem(identity, new Vector3(100f, 100f, 100f));
            Assert.IsNotNull(hundred);
            StringAssert.Contains("scale of (100, 100, 100)", hundred);

            string both = problem(minus90X, new Vector3(100f, 100f, 100f));
            StringAssert.Contains("deg", both);
            StringAssert.Contains("scale", both);
        }

        [Test]
        public void NothingHungOnAWallCoversAWindowOrAnotherHungItem()
        {
            string path = FindRepoFile("Tools/hubart/hub_layout.json");
            if (path == null) Assert.Ignore("Tools/hubart/hub_layout.json is not reachable from here");
            object layout = ParseOk(File.ReadAllText(path), false);
            var errors = new List<string>();
            MethodInfo parseSizes = layoutType.GetMethod("ParsePropSizes", BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(parseSizes, "HubRoomLayout.ParsePropSizes not found");
            object sizes = parseSizes.Invoke(null, new object[]
                { File.ReadAllText(Path.Combine(Path.GetDirectoryName(path), "hub_props.json")), errors });

            Type rectType = layoutType.GetNestedType("WallRect");
            Type listType = typeof(List<>).MakeGenericType(rectType);
            var hung = (IList)Activator.CreateInstance(listType);
            var openings = (IList)Activator.CreateInstance(listType);
            MethodInfo rects = layoutType.GetMethod("WallRects", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(rects, "HubRoomLayout.WallRects not found");
            rects.Invoke(layout, new object[] { sizes, hung, openings, errors });
            Assert.IsEmpty(errors, string.Join(" | ", errors.ToArray()));

            Assert.AreEqual(6, openings.Count, "the six windows");
            Assert.GreaterOrEqual(hung.Count, 7, "four paintings and the boards' frames (the south pair as one)");
            MethodInfo conflicts = layoutType.GetMethod("WallConflicts", BindingFlags.Public | BindingFlags.Static);
            var found = (List<string>)conflicts.Invoke(null, new object[] { hung, openings, 0.01f });
            Assert.IsEmpty(found, string.Join(" | ", found.ToArray()));
        }

        [Test]
        public void ThePlayerBoxesBlockTheWallsAndFurnitureButNotTheArchesTheSpawnOrThePanels()
        {
            string path = FindRepoFile("Tools/hubart/hub_layout.json");
            if (path == null) Assert.Ignore("Tools/hubart/hub_layout.json is not reachable from here");
            object layout = ParseOk(File.ReadAllText(path), false);
            var errors = new List<string>();
            object sizes = layoutType.GetMethod("ParsePropSizes", BindingFlags.Public | BindingFlags.Static).Invoke(null,
                new object[] { File.ReadAllText(Path.Combine(Path.GetDirectoryName(path), "hub_props.json")), errors });
            MethodInfo boxesOf = layoutType.GetMethod("ColliderBoxes", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(boxesOf, "HubRoomLayout.ColliderBoxes not found");
            var boxes = (IList)boxesOf.Invoke(layout, new object[] { sizes, errors });
            Assert.IsEmpty(errors, string.Join(" | ", errors.ToArray()));

            // Count: 4 walls + 2 partitions x (south, north, above the arch, rail) + the listed
            // furniture (bookcase, sofa, oak bench, chalkboard). No spectator benches and no fixed
            // podium (owner 2026-11-30: the podium is a dynamic result display after a round).
            Assert.AreEqual(4 + 2 * 4 + 4, boxes.Count, Labels(boxes));

            Vector2 half = (Vector2)Field(layout, "InnerHalf");
            Func<object, Vector3> min = b => (Vector3)Field(b, "Min");
            Func<object, Vector3> max = b => (Vector3)Field(b, "Max");
            Func<object, string> label = b => (string)Field(b, "Label");
            MethodInfo intersects = boxes[0].GetType().GetMethod("Intersects");
            Func<object, Vector3, Vector3, bool> hits = (b, lo, hi) => (bool)intersects.Invoke(b, new object[] { lo, hi });

            // The outer walls' inner faces are the hall's inner half-size.
            foreach (object b in boxes)
            {
                string l = label(b);
                if (l == "wall north") Assert.AreEqual(half.y, min(b).z, 1e-4f);
                if (l == "wall south") Assert.AreEqual(-half.y, max(b).z, 1e-4f);
                if (l == "wall west") Assert.AreEqual(-half.x, max(b).x, 1e-4f);
                if (l == "wall east") Assert.AreEqual(half.x, min(b).x, 1e-4f);
            }

            foreach (object bx in boxes)
                foreach (string gone in new[] { "empty-mall-bench", "wooden-crate", "gold-cup-trophy" })
                    StringAssert.DoesNotContain(gone, label(bx), "no spectator benches or fixed podium (owner 2026-11-30)");

            // No floor prop reaches into a partition or its rail (owner 2026-12-03: an atrium
            // houseplant's leaves went through the rail): its box, from its placement and size,
            // stays clear of every partition box.
            var propSizes = (Dictionary<string, Vector3>)sizes;
            foreach (object placement in (IList)Field(layout, "Props"))
            {
                if (Field(placement, "Kind").ToString() != "Prop") continue;
                string slug = (string)Field(placement, "Slug");
                var pos = (Vector3)Field(placement, "Position");
                if (pos.y > 2.5f) continue; // hung from the ceiling (pendants)
                Vector3 size = Vector3.Scale(propSizes[slug], (Vector3)Field(placement, "Scale"));
                float yaw = (float)Field(placement, "YawDeg") * Mathf.Deg2Rad;
                float c = Mathf.Abs(Mathf.Cos(yaw)), sn = Mathf.Abs(Mathf.Sin(yaw));
                var ext = new Vector3((size.x * c + size.z * sn) / 2f, size.y / 2f, (size.x * sn + size.z * c) / 2f);
                Vector3 centre = pos + new Vector3(0f, ext.y, 0f);
                foreach (object b in boxes)
                {
                    if (!label(b).StartsWith("partition", StringComparison.Ordinal)) continue;
                    Assert.IsFalse(hits(b, centre - ext + Vector3.one * 0.005f, centre + ext - Vector3.one * 0.005f),
                        slug + " at " + pos + " reaches into " + label(b));
                }
            }

            // Each arch's walkway (north of the rail, below the arch's top) is clear.
            float railZ1 = (float)Field(layout, "RailZ1");
            float archCentre = (float)Field(layout, "ArchCentreZ"), archWidth = (float)Field(layout, "ArchWidthM");
            float archTop = (float)Field(layout, "ArchSpringM") + archWidth / 2f;
            foreach (float x in (float[])Field(layout, "PartitionX"))
            {
                var lo = new Vector3(x - 0.6f, 0.01f, railZ1 + 0.01f);
                var hi = new Vector3(x + 0.6f, archTop - 0.01f, archCentre + archWidth / 2f - 0.01f);
                foreach (object b in boxes) Assert.IsFalse(hits(b, lo, hi), label(b) + " blocks the arch at x=" + x);
            }

            // Nothing within 1 m of the spawn (hub-local (0, 0, 0.8)).
            foreach (object b in boxes)
                Assert.IsFalse(hits(b, new Vector3(-1f, 0f, -0.2f), new Vector3(1f, 2f, 1.8f)), label(b) + " is at the spawn");

            // Nothing in the 0.5 m in front of a panel (the laser must reach it).
            var fronts = new List<KeyValuePair<string, Vector3[]>>();
            foreach (DictionaryEntry pair in (IDictionary)Field(layout, "Boards"))
            {
                string id = (string)pair.Key;
                Vector3 c = (Vector3)Field(pair.Value, "Center");
                Vector2 sz = (Vector2)Field(pair.Value, "Size");
                // Unity yaw about +Y written out (no Quaternion: an engine call): local -Z (towards
                // the reader) and local +X (across the board).
                double yaw = (float)Field(pair.Value, "YawDeg") * Math.PI / 180.0;
                var toReader = new Vector3(-(float)Math.Sin(yaw), 0f, -(float)Math.Cos(yaw));
                var across = new Vector3((float)Math.Cos(yaw), 0f, -(float)Math.Sin(yaw));
                Vector3 a = c + toReader * 0.02f - across * sz.x / 2f - Vector3.up * sz.y / 2f;
                Vector3 z = c + toReader * 0.5f + across * sz.x / 2f + Vector3.up * sz.y / 2f;
                fronts.Add(new KeyValuePair<string, Vector3[]>(id, new[] { Vector3.Min(a, z), Vector3.Max(a, z) }));
            }
            foreach (KeyValuePair<string, Vector3[]> f in fronts)
                foreach (object b in boxes)
                    Assert.IsFalse(hits(b, f.Value[0], f.Value[1]), label(b) + " stands in front of the " + f.Key + " board");
        }

        [Test]
        public void AFurnitureBoxIsItsPlacementTimesItsSize()
        {
            string hall = "'hall':{'innerHalf':[7.93,3.93],'wallThicknessM':0.3,'wallHeightM':4.2,"
                + "'partitions':{'x':[],'thicknessM':0.3},"
                + "'colliders':{'props':[{'slug':'bench','height':0.45},{'slug':'shelf'}]},"
                + "'props':[{'slug':'bench','pos':[1,0,2],'yawDeg':0,'scale':[2,1,1]},"
                + "{'slug':'shelf','pos':[-2,0,3],'yawDeg':90,'scale':1},"
                + "{'slug':'plant','pos':[0,0,0],'yawDeg':0,'scale':1}]},";
            object layout = ParseOk(Minimal("{'name':'Frame','rgb':[1,1,1]}", hall));
            var sizes = new Dictionary<string, Vector3>
            {
                { "bench", new Vector3(1f, 0.9f, 0.6f) },
                { "shelf", new Vector3(1.6f, 3f, 0.5f) },
                { "plant", new Vector3(1f, 1f, 1f) },
            };
            var errors = new List<string>();
            var boxes = (IList)layoutType.GetMethod("ColliderBoxes").Invoke(layout, new object[] { sizes, errors });
            Assert.IsEmpty(errors);
            Assert.AreEqual(4 + 2, boxes.Count, "four walls, the bench and the shelf; the plant is not listed");
            object bench = boxes[4], shelf = boxes[5];
            Assert.AreEqual(new Vector3(2f, 0.45f, 0.6f), (Vector3)Field(bench, "Size"), "scaled x, height capped");
            Assert.AreEqual(new Vector3(1f, 0.225f, 2f), (Vector3)Field(bench, "Center"));
            Vector3 shelfSize = (Vector3)Field(shelf, "Size");
            Assert.AreEqual(0.5f, shelfSize.x, 1e-5f, "turned 90: its depth runs along x");
            Assert.AreEqual(1.6f, shelfSize.z, 1e-5f);
            Assert.AreEqual(1.5f, ((Vector3)Field(shelf, "Center")).y, 1e-5f);
        }

        [Test]
        public void TheWainscotRunsUnderEverySillAndEveryHungItem()
        {
            string path = FindRepoFile("Tools/hubart/hub_layout.json");
            if (path == null) Assert.Ignore("Tools/hubart/hub_layout.json is not reachable from here");
            object layout = ParseOk(File.ReadAllText(path), false);
            float top = (float)Field(layout, "WainscotTopM");
            Assert.Greater(top, 0.5f, "the hall has a wainscot (owner 2026-11-27)");
            Assert.GreaterOrEqual((float)Field(layout, "LowestSillM"), top, "a window sill sits above the wainscot's cap");

            var errors = new List<string>();
            object sizes = layoutType.GetMethod("ParsePropSizes", BindingFlags.Public | BindingFlags.Static).Invoke(null,
                new object[] { File.ReadAllText(Path.Combine(Path.GetDirectoryName(path), "hub_props.json")), errors });
            var hung = new List<object>();
            var openings = new List<object>();
            Type rect = layoutType.GetNestedType("WallRect");
            IList hungList = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(rect));
            IList openList = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(rect));
            layoutType.GetMethod("WallRects").Invoke(layout, new object[] { sizes, hungList, openList, errors });
            Assert.IsEmpty(errors, string.Join(" | ", errors.ToArray()));
            foreach (object r in hungList)
            {
                string label = (string)Field(r, "Label");
                if (label.StartsWith("board", StringComparison.Ordinal) || label.Contains("frame")) continue;
                Assert.GreaterOrEqual((float)Field(r, "Y0"), top - 1e-3f, label + " hangs over the wainscot");
            }
        }

        [Test]
        public void AWallConflictIsAnOverlapOnTheSameWall()
        {
            Type rectType = layoutType.GetNestedType("WallRect");
            MethodInfo conflicts = layoutType.GetMethod("WallConflicts", BindingFlags.Public | BindingFlags.Static);
            Type listType = typeof(List<>).MakeGenericType(rectType);
            Func<string, string, float, float, float, float, object> rect = (label, wall, u0, u1, y0, y1) =>
                Activator.CreateInstance(rectType, label, wall, u0, u1, y0, y1);
            var hung = (IList)Activator.CreateInstance(listType);
            var openings = (IList)Activator.CreateInstance(listType);
            openings.Add(rect("window", "south", 5.0f, 6.2f, 0.95f, 2.9f));
            hung.Add(rect("painting on the window", "south", 5.2f, 6.0f, 1.55f, 2.14f));
            hung.Add(rect("painting beside it", "south", 6.6f, 7.4f, 1.55f, 2.14f));
            hung.Add(rect("same span, other wall", "north", 5.2f, 6.0f, 1.55f, 2.14f));
            hung.Add(rect("touching, within the margin", "south", 6.205f, 6.6f, 1.55f, 2.14f));

            var found = (List<string>)conflicts.Invoke(null, new object[] { hung, openings, 0.01f });
            Assert.AreEqual(1, found.Count, string.Join(" | ", found.ToArray()));
            StringAssert.Contains("painting on the window covers window on the south wall", found[0]);
        }

        [Test]
        public void AHallPropWithoutPositionIsRefusedWithItsSlug()
        {
            string hall = "'hall':{'props':[{'slug':'sofa','yawDeg':0}]},";
            AssertAnyContains(ParseFail(Minimal("{'name':'Frame','rgb':[1,1,1]}", hall)), "'sofa'");
        }

        [Test]
        public void AVersusCardShowsItsBadgeAndStripeAndAStoryCardItsNumber()
        {
            Type assembler = FindType("VRCKatamari.Editor.Hub.HubAssembler");
            Assert.IsNotNull(assembler, "HubAssembler not loaded");
            MethodInfo active = assembler.GetMethod("CardChildActive", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(active, "HubAssembler.CardChildActive not found");
            Func<string, bool, bool> on = (name, versus) => (bool)active.Invoke(null, new object[] { name, versus });

            foreach (string versusOnly in new[] { "VersusBadge", "VersusStrip", "VersusPill" })
            {
                Assert.IsTrue(on(versusOnly, true), versusOnly);
                Assert.IsFalse(on(versusOnly, false), versusOnly);
            }
            foreach (string storyOnly in new[] { "StoryStrip", "NumberDisc", "Number", "StartPill" })
            {
                Assert.IsFalse(on(storyOnly, true), storyOnly);
                Assert.IsTrue(on(storyOnly, false), storyOnly);
            }

            Assert.IsTrue(on("Name", true), "other card children are not the look's business");
        }

        [Test]
        public void ACardPreviewColourIsTheLevelsOwnElseItsModesDefault()
        {
            string previews = "'cardPreviews':{'story':[0.1,0.2,0.3],'versus':[0.4,0.5,0.6],"
                + "'levels':{'_ref_cancer':[0.8,0.7,0.6]}},";
            object layout = ParseOk(Minimal("{'name':'Frame','rgb':[1,1,1]}", previews));
            MethodInfo pick = layoutType.GetMethod("CardPreviewColor", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(pick, "HubRoomLayout.CardPreviewColor not found");
            Func<string, bool, Color> colour = (id, versus) => (Color)pick.Invoke(layout, new object[] { id, versus });

            Assert.AreEqual(0.8f, colour("_ref_cancer", false).r, 1e-6f);
            Assert.AreEqual(0.8f, colour("_ref_cancer", true).r, 1e-6f, "a level's own colour wins over the mode");
            Assert.AreEqual(0.1f, colour("lab", false).r, 1e-6f);
            Assert.AreEqual(0.4f, colour("vs", true).r, 1e-6f);
            Assert.AreEqual(0.1f, colour(null, false).r, 1e-6f);
        }

        [Test]
        public void OnlyOurHubSpritesCountAsTheNewPanelLook()
        {
            Type assembler = FindType("VRCKatamari.Editor.Hub.HubAssembler");
            MethodInfo isPanel = assembler.GetMethod("IsPanelSprite", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(isPanel, "HubAssembler.IsPanelSprite not found");
            Func<string, bool> ok = name => (bool)isPanel.Invoke(null, new object[] { name });

            Assert.IsTrue(ok("HubRounded"));
            Assert.IsTrue(ok("HubButtonPlain_Pressed"));
            Assert.IsFalse(ok("UISprite"), "Unity's built-in sprite is the old look");
            Assert.IsFalse(ok(""), "no sprite is the old look");
            Assert.IsFalse(ok(null));
        }

        // ------------------------------------------------------------------ helpers

        private static string Minimal(string surface, string sprites = "")
        {
            return ("{'schema':'katamari.hub-layout/3','canvasMetresPerUnit':0.001,'canvasDepthM':0.06,"
                + "'model':{'fbx':'Assets/X.fbx','rootName':'HubRoomArt'},'shader':'Standard',"
                + "'textures':[{'name':'Wood','file':'Assets/VRC_Katamari/Art/Hub/Textures/Wood.png','maxSize':1024,'anisoLevel':2}],"
                + sprites
                + "'surfaces':[" + surface + "],"
                + "'boards':["
                + "{'id':'Levels','center':[0,1.5,3.8],'yawDeg':0,'size':[6.4,2.7],'frame':'Frame'},"
                + "{'id':'Panel','center':[0,1.7,-3.8],'yawDeg':180,'size':[5.2,2.6],'frame':'Frame'}],"
                + "'lampsLocal':[[0,2.6,0.4]]}")
                .Replace("'frame':'Frame'", surface.Contains("'Frame'") ? "'frame':'Frame'" : "'frame':'" + FirstName(surface) + "'");
        }

        // The length of root[outer][inner] (a JSON array), through the editor's own parser.
        private static int JsonArrayCount(string json, string outer, string inner)
        {
            Type parser = FindType("VRCKatamari.Editor.LevelBuild.LevelJsonParser");
            Assert.IsNotNull(parser, "LevelJsonParser not loaded");
            object root = parser.GetMethod("ParseText", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { json });
            MethodInfo get = root.GetType().GetMethod("Get", new[] { typeof(string) });
            object node = get.Invoke(get.Invoke(root, new object[] { outer }), new object[] { inner });
            return (int)node.GetType().GetProperty("Count").GetValue(node, null);
        }

        private static string Labels(IList boxes)
        {
            var names = new List<string>();
            foreach (object b in boxes) names.Add((string)Field(b, "Label"));
            return string.Join(", ", names.ToArray());
        }

        private static int CountOccurrences(string text, string fragment)
        {
            int n = 0;
            for (int at = text.IndexOf(fragment, StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(fragment, at + fragment.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        private static string FirstName(string surface)
        {
            int at = surface.IndexOf("'name':'", StringComparison.Ordinal) + 8;
            return surface.Substring(at, surface.IndexOf('\'', at) - at);
        }

        private object ParseOk(string json, bool quotes = true)
        {
            var errors = new List<string>();
            object[] args = { quotes ? json.Replace('\'', '"') : json, null, errors };
            bool ok = (bool)Invoke("TryParse", args);
            Assert.IsTrue(ok, "expected the layout to parse, errors: " + string.Join(" | ", errors.ToArray()));
            Assert.IsNotNull(args[1]);
            return args[1];
        }

        private List<string> ParseFail(string json)
        {
            var errors = new List<string>();
            object[] args = { json.Replace('\'', '"'), null, errors };
            bool ok = (bool)Invoke("TryParse", args);
            Assert.IsFalse(ok, "expected the layout to be refused");
            Assert.Greater(errors.Count, 0, "a refusal must say why");
            return errors;
        }

        private object FindByFile(object layout, string file)
        {
            MethodInfo method = layoutType.GetMethod("FindTextureByFile", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(method, "HubRoomLayout.FindTextureByFile not found");
            return method.Invoke(layout, new object[] { file });
        }

        private object Invoke(string name, object[] args)
        {
            MethodInfo method = layoutType.GetMethod(name, BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(method, "HubRoomLayout." + name + " not found");
            return method.Invoke(null, args);
        }

        private static object Entry(object layout, string dictionary, string key)
        {
            var map = (IDictionary)Field(layout, dictionary);
            Assert.IsTrue(map.Contains(key), dictionary + " has no '" + key + "'");
            return map[key];
        }

        private static List<string> Keys(object layout, string dictionary)
        {
            var keys = new List<string>();
            foreach (object k in ((IDictionary)Field(layout, dictionary)).Keys) keys.Add((string)k);
            return keys;
        }

        private static void AssertAnyContains(List<string> errors, string fragment)
        {
            for (int i = 0; i < errors.Count; i++)
            {
                if (errors[i].Contains(fragment)) return;
            }
            Assert.Fail("no error contains '" + fragment + "'. Errors: " + string.Join(" | ", errors.ToArray()));
        }

        private static object Field(object owner, string name)
        {
            Assert.IsNotNull(owner, "reading '" + name + "' of null");
            Type type = owner.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            FieldInfo field = type.GetField(name, flags);
            if (field != null) return field.GetValue(owner);
            PropertyInfo property = type.GetProperty(name, flags);
            Assert.IsNotNull(property, type.Name + "." + name + " not found");
            return property.GetValue(owner, null);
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
                Type type = assembly.GetType(fullName, false);
                if (type != null) return type;
            }
            return null;
        }
    }
}
