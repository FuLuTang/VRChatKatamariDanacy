using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace VRCKatamari.Tests
{
    /// <summary>
    /// EditMode tests for the hall's baked lighting data (<c>HubLighting</c>, <c>HubLightmapBake</c>):
    /// the lights and probes derived from the committed layout, the hashes, the lightmap layout
    /// Blender reads, the result it writes back and the staleness rule.
    /// </summary>
    /// <remarks>Reflection, like the other editor-code tests (the Editor assembly is not referenced).</remarks>
    public class HubLightmapBakeTests
    {
        private Type layoutType, bakeType;

        [SetUp]
        public void SetUp()
        {
            layoutType = FindType("VRCKatamari.Editor.Hub.HubRoomLayout");
            bakeType = FindType("VRCKatamari.Editor.Hub.HubLightmapBake");
            Assert.IsNotNull(layoutType, "HubRoomLayout not loaded");
            Assert.IsNotNull(bakeType, "HubLightmapBake not loaded");
        }

        // ------------------------------------------------------------ committed layout

        private object CommittedLayout(out object sizes, out string layoutText)
        {
            string path = FindRepoFile("Tools/hubart/hub_layout.json");
            if (path == null) Assert.Ignore("Tools/hubart/hub_layout.json is not reachable from here");
            layoutText = File.ReadAllText(path);
            var errors = new List<string>();
            MethodInfo parse = layoutType.GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(parse, "HubRoomLayout.TryParse not found");
            object[] args = { layoutText, null, errors };
            Assert.IsTrue((bool)parse.Invoke(null, args), string.Join(" | ", errors.ToArray()));
            sizes = layoutType.GetMethod("ParsePropSizes", BindingFlags.Public | BindingFlags.Static).Invoke(null,
                new object[] { File.ReadAllText(Path.Combine(Path.GetDirectoryName(path), "hub_props.json")), errors });
            Assert.IsEmpty(errors, string.Join(" | ", errors.ToArray()));
            return args[1];
        }

        [Test]
        public void TheCommittedHallHasOneSunAndOneSkyPerWindowAndALightPerPendant()
        {
            object sizes;
            string text;
            object layout = CommittedLayout(out sizes, out text);
            object lighting = Field(layout, "Lighting");
            Assert.IsNotNull(lighting, "hall.lighting is parsed");
            Assert.AreEqual(0.6f, (float)Field(lighting, "AoStrength"), 1e-6f, "AO strength is set once, in the data");
            float unityScale = (float)Field(layout, "UnityLightScale");
            Assert.That(unityScale, Is.InRange(0.3f, 1.0f), "Unity's lights are scaled down to Blender's bake");

            var errors = new List<string>();
            var lights = (IList)bakeType.GetMethod("Lights").Invoke(null, new[] { layout, sizes, errors });
            Assert.IsEmpty(errors, string.Join(" | ", errors.ToArray()));
            int windows = 0;
            foreach (object p in (IList)Field(layout, "Props")) if (Field(p, "Kind").ToString() == "Window") windows++;
            int pendants = ((IList)Field(layout, "Pendants")).Count;
            Assert.AreEqual(6, windows);
            Assert.AreEqual(4, pendants);
            // one even fill under the ceiling of each zone (outer walls and the two partitions: 3)
            Assert.AreEqual(2 * windows + pendants + 3, lights.Count);
            Assert.AreEqual(2f, ((IDictionary)Field(lighting, "SurfaceScale"))["Hub_FloorWood"], "the floors bake at 2x");
            CollectionAssert.Contains((IEnumerable)Field(lighting, "NotOccluders"), "round-jute-rug");

            Vector2 half = (Vector2)Field(layout, "InnerHalf");
            foreach (object l in lights)
            {
                string name = (string)Field(l, "Name");
                Vector3 at = (Vector3)Field(l, "Position");
                Vector3 dir = (Vector3)Field(l, "Direction");
                float range = (float)Field(l, "RangeM");
                Assert.AreEqual(1f, dir.magnitude, 1e-4f, name + " direction is a unit vector");
                // No baked light reaches the level islands (~1200 m away) - nor even 20 m out.
                Assert.Less(at.magnitude + range, 20f, name + " reaches beyond the hall");
                if (name.StartsWith("Sun_", StringComparison.Ordinal))
                {
                    bool outside = Math.Abs(at.z) > half.y || Math.Abs(at.x) > half.x;
                    Assert.IsTrue(outside, name + " stands outside the wall");
                    Assert.Less(dir.y, -0.1f, name + " shines down into the room");
                    Assert.Less(Vector3.Dot(dir, at), 0f, name + " shines towards the room");
                }
                if (name.StartsWith("Fill", StringComparison.Ordinal))
                {
                    Assert.AreEqual(-1f, dir.y, 1e-6f, name + " shines down");
                    Assert.Less(at.y, (float)Field(layout, "WallHeightM"), name + " hangs under the ceiling");
                }
                if (name.StartsWith("Sky_", StringComparison.Ordinal))
                {
                    Assert.Less(Vector3.Dot(dir, at), 0f, name + " faces into the room");
                    Vector2 area = (Vector2)Field(l, "AreaSize");
                    Assert.Greater(area.x * area.y, 0.5f, name + " fills its window");
                }
            }
        }

        [Test]
        public void ProbesStayInsideTheRoomAndOutOfEveryPlayerBox()
        {
            object sizes;
            string text;
            object layout = CommittedLayout(out sizes, out text);
            var errors = new List<string>();
            object boxes = layoutType.GetMethod("ColliderBoxes").Invoke(layout, new[] { sizes, errors });
            var probes = (IList)bakeType.GetMethod("ProbePositions").Invoke(null, new[] { layout, boxes });
            Vector2 half = (Vector2)Field(layout, "InnerHalf");
            Assert.Greater(probes.Count, 300, "a 1 m grid at four heights over the floor");
            Assert.Less(probes.Count, 1000);
            MethodInfo intersects = null;
            foreach (object b in (IList)boxes)
            {
                intersects = intersects ?? b.GetType().GetMethod("Intersects");
                foreach (object o in probes)
                {
                    var p = (Vector3)o;
                    Assert.IsFalse((bool)intersects.Invoke(b, new object[] { p - Vector3.one * 0.05f, p + Vector3.one * 0.05f }),
                        "probe " + p + " is inside " + Field(b, "Label"));
                }
            }
            foreach (object o in probes)
            {
                var p = (Vector3)o;
                Assert.LessOrEqual(Math.Abs(p.x), half.x - 0.29f);
                Assert.LessOrEqual(Math.Abs(p.z), half.y - 0.29f);
                // no probe in a pendant's near field (owner 2026-11-30: the lamps were dead white,
                // lit by a probe 0.26 m under their own light)
                foreach (Vector3 lamp in (List<Vector3>)Field(layout, "Pendants"))
                    Assert.GreaterOrEqual(Vector3.Distance(p, lamp), 0.8f, "probe " + p + " is next to the pendant at " + lamp);
            }
        }

        [Test]
        public void GuardProbesAreEachIslandsCornersAndCentre()
        {
            var islands = new List<KeyValuePair<Vector3, Vector3>>
            {
                new KeyValuePair<Vector3, Vector3>(new Vector3(-10f, 0f, -10f), new Vector3(10f, 5f, 10f)),
                new KeyValuePair<Vector3, Vector3>(new Vector3(100f, -1f, 0f), new Vector3(120f, 3f, 30f)),
            };
            var points = (IList)bakeType.GetMethod("GuardProbePositions").Invoke(null, new object[] { islands });
            Assert.AreEqual(18, points.Count);
            CollectionAssert.Contains(points, new Vector3(-10f, 0f, -10f));
            CollectionAssert.Contains(points, new Vector3(10f, 5f, 10f));
            CollectionAssert.Contains(points, new Vector3(110f, 1f, 15f));
        }

        // ------------------------------------------------------------ hashes

        [Test]
        public void TheInputHashFollowsTheHallNotTheBoardsAndIgnoresLineEndings()
        {
            MethodInfo hash = bakeType.GetMethod("InputHash");
            byte[] model = { 1, 2, 3 };
            string a = "{\"boards\": [{\"id\": \"Help\", \"text\": \"a\"}],\n \"hall\": {\"x\": [1, 2], \"s\": \"}{\"}\n}";
            string boardsChanged = a.Replace("\"a\"", "\"b\"");
            string hallChanged = a.Replace("[1, 2]", "[1, 3]");
            string crlf = a.Replace("\n", "\r\n");
            Func<string, string, byte[], string> h = (l, p, m) => (string)hash.Invoke(null, new object[] { l, p, m });
            string baseHash = h(a, "{}", model);
            Assert.AreEqual(baseHash, h(boardsChanged, "{}", model), "a board's text does not touch the lighting");
            Assert.AreEqual(baseHash, h(crlf, "{}", model), "a Windows checkout hashes like a Linux one");
            Assert.AreNotEqual(baseHash, h(hallChanged, "{}", model));
            Assert.AreNotEqual(baseHash, h(a, "{\"p\": 1}", model), "the props data is an input");
            Assert.AreNotEqual(baseHash, h(a, "{}", new byte[] { 1, 2, 4 }), "the room model is an input");

            MethodInfo value = bakeType.GetMethod("JsonValueText");
            Assert.AreEqual("{\"x\": [1, 2], \"s\": \"}{\"}", value.Invoke(null, new object[] { a, "hall" }),
                "braces inside strings do not end the block");
        }

        // ------------------------------------------------------------ layout + result

        private IList Placements(params object[] rows)
        {
            Type t = bakeType.GetNestedType("Placement");
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(t));
            for (int i = 0; i < rows.Length; i += 3)
            {
                object p = Activator.CreateInstance(t);
                t.GetField("Object").SetValue(p, rows[i]);
                t.GetField("LightmapIndex").SetValue(p, rows[i + 1]);
                t.GetField("ScaleOffset").SetValue(p, rows[i + 2]);
                list.Add(p);
            }
            return list;
        }

        [Test]
        public void TheUnityLightScaleIsNotABakeInput()
        {
            // Changing it must not invalidate a Blender lightmap: only Unity's placeholder bake uses it.
            MethodInfo hash = bakeType.GetMethod("InputHash");
            string a = "{\"unityLightScale\": {\"value\": 1.0}, \"hall\": {\"x\": 1}}";
            string b = a.Replace("1.0}", "0.62}");
            Assert.AreEqual(hash.Invoke(null, new object[] { a, "{}", new byte[0] }),
                hash.Invoke(null, new object[] { b, "{}", new byte[0] }));
        }

        [Test]
        public void TheWindowBackdropIsOutsideTheBakeInputs()
        {
            object sizes;
            string text;
            object layout = CommittedLayout(out sizes, out text);
            var meshes = (IList)Field(layout, "BackdropMeshes");
            var surfaces = (IDictionary)Field(layout, "Surfaces");
            var views = new HashSet<string>();
            foreach (object mesh in meshes)
            {
                string surface = (string)Field(mesh, "Surface");
                StringAssert.StartsWith("Hub_Backdrop", surface);
                views.Add((string)Field(mesh, "View"));
                Assert.IsTrue(surfaces.Contains(surface), surface);
            }
            CollectionAssert.AreEquivalent(new[] { "North", "South", "SouthSolo" }, views,
                "the north wall, the south wall's far layer, the solo window's own centre (depth_backdrop.md R6)");
            Assert.AreEqual(8, meshes.Count, "north: far, village, orchard, near; south: far; solo: village, orchard, near");
            // drawn back to front: the far layer opaque, the near depth mesh writes depth, then the
            // blended village (36 m) and orchard (18 m)
            Assert.AreEqual(2501, (int)Field(surfaces["Hub_Backdrop_Village"], "RenderQueue"));
            Assert.AreEqual(2502, (int)Field(surfaces["Hub_Backdrop_Orchard"], "RenderQueue"));
            // The backdrop lives outside "hall": changing it leaves the bake's input hash alone.
            string hallText = (string)bakeType.GetMethod("JsonValueText").Invoke(null, new object[] { text, "hall" });
            StringAssert.DoesNotContain("backdrop", hallText, "no backdrop field inside hall");
            MethodInfo hash = bakeType.GetMethod("InputHash");
            Assert.AreEqual(hash.Invoke(null, new object[] { text, "{}", new byte[0] }),
                hash.Invoke(null, new object[] { text.Replace("\"backdrop\"", "\"backdropRemoved\""), "{}", new byte[0] }));
        }

        [Test]
        public void TheLayoutHashIsOrderFreeButSeesEveryMove()
        {
            MethodInfo hash = bakeType.GetMethod("LayoutHash");
            var a = Placements("Wall", 0, new Vector4(0.5f, 0.5f, 0f, 0f), "Floor", 0, new Vector4(0.5f, 0.5f, 0.5f, 0f));
            var b = Placements("Floor", 0, new Vector4(0.5f, 0.5f, 0.5f, 0f), "Wall", 0, new Vector4(0.5f, 0.5f, 0f, 0f));
            var moved = Placements("Wall", 0, new Vector4(0.5f, 0.5f, 0f, 0.001f), "Floor", 0, new Vector4(0.5f, 0.5f, 0.5f, 0f));
            Assert.AreEqual(hash.Invoke(null, new object[] { a }), hash.Invoke(null, new object[] { b }));
            Assert.AreNotEqual(hash.Invoke(null, new object[] { a }), hash.Invoke(null, new object[] { moved }));
        }

        [Test]
        public void TheExportedLayoutIsJsonBlenderCanRead()
        {
            object sizes;
            string text;
            object layout = CommittedLayout(out sizes, out text);
            var errors = new List<string>();
            object lights = bakeType.GetMethod("Lights").Invoke(null, new[] { layout, sizes, errors });
            Type mapType = bakeType.GetNestedType("Lightmap");
            var maps = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(mapType));
            object map = Activator.CreateInstance(mapType);
            mapType.GetField("Index").SetValue(map, 0);
            mapType.GetField("File").SetValue(map, "D:\\x\\Lightmap-0_comp_light.exr");
            mapType.GetField("Width").SetValue(map, 1024);
            mapType.GetField("Height").SetValue(map, 1024);
            maps.Add(map);
            var placements = Placements("Hub_WallPlaster", 0, new Vector4(0.25f, 0.25f, 0.5f, 0.75f));
            Type probeType = bakeType.GetNestedType("ProbePoint");
            var probes = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(probeType));
            object probe = Activator.CreateInstance(probeType);
            probeType.GetField("Index").SetValue(probe, 7);
            probeType.GetField("Position").SetValue(probe, new Vector3(0.5f, 1.2f, -0.5f));
            probes.Add(probe);
            string json = (string)bakeType.GetMethod("LayoutJson").Invoke(null, new[]
            {
                "Assets/S.unity", (object)new Vector3(1200f, 0f, 0f), maps, placements, lights, Field(layout, "Lighting"), "abc", probes,
            });
            Type parser = FindType("VRCKatamari.Editor.LevelBuild.LevelJsonParser");
            object root = parser.GetMethod("ParseText", new[] { typeof(string) }).Invoke(null, new object[] { json });
            MethodInfo get = root.GetType().GetMethod("Get", new[] { typeof(string) });
            MethodInfo getString = root.GetType().GetMethod("GetString", new[] { typeof(string), typeof(string) });
            Assert.AreEqual("katamari.hub-lightmap-layout/1", getString.Invoke(root, new object[] { "schema", "" }));
            Assert.AreEqual("D:\\x\\Lightmap-0_comp_light.exr",
                getString.Invoke(At(get.Invoke(root, new object[] { "lightmaps" }), 0), new object[] { "file", "" }),
                "a Windows path survives the escaping");
            Assert.AreEqual(((IList)lights).Count, Count(get.Invoke(root, new object[] { "lights" })));
            Assert.AreEqual(1, Count(get.Invoke(root, new object[] { "placements" })));
            object probe0 = At(get.Invoke(root, new object[] { "probes" }), 0);
            Assert.AreEqual(7, (int)probe0.GetType().GetMethod("GetInt", new[] { typeof(string), typeof(int) }).Invoke(probe0, new object[] { "index", -1 }),
                "the hub probes Blender bakes, by their index in the scene's probe set");
            object ao = get.Invoke(root, new object[] { "ao" });
            Assert.AreEqual(0.6f, (float)ao.GetType().GetMethod("GetFloat", new[] { typeof(string), typeof(float) }).Invoke(ao, new object[] { "strength", 0f }), 1e-6f);
        }

        [Test]
        public void AResultCarriesTheBlenderProbesAndRefusesAProbeWithoutOneValuePerDirection()
        {
            var errors = new List<string>();
            string head = "{\"layoutHash\": \"a\", \"lightmaps\": [{\"index\": 0, \"file\": \"lightmap_0.exr\"}], "
                + "\"probeDirections\": [[0, 1, 0], [0, -1, 0]], \"probes\": [";
            object[] args = { head + "{\"index\": 3, \"position\": [0, 1.2, 0], \"light\": [[1.7, 1.6, 1.5], [0.7, 0.4, 0.1]]}]}", null, errors };
            Assert.IsTrue((bool)bakeType.GetMethod("TryParseResult").Invoke(null, args), string.Join(" | ", errors.ToArray()));
            var probes = (IList)Field(args[1], "Probes");
            Assert.AreEqual(1, probes.Count);
            Assert.AreEqual(3, (int)Field(probes[0], "Index"));
            Assert.AreEqual(1.6f, ((Color[])Field(probes[0], "Light"))[0].g, 1e-6f);
            Assert.AreEqual(2, ((IList)Field(args[1], "ProbeDirections")).Count);

            errors.Clear();
            object[] bad = { head + "{\"index\": 3, \"position\": [0, 1.2, 0], \"light\": [[1.7, 1.6, 1.5]]}]}", null, errors };
            Assert.IsFalse((bool)bakeType.GetMethod("TryParseResult").Invoke(null, bad), "one light value for two directions");
        }

        [Test]
        public void AResultIsWrittenBackOnlyForTheLayoutItWasBakedFor()
        {
            var errors = new List<string>();
            object[] args = { "{\"layoutHash\": \"aaa\", \"inputHash\": \"iii\", \"aoStrength\": 0.4, "
                + "\"lightmaps\": [{\"index\": 0, \"file\": \"lightmap_0.exr\"}]}", null, errors };
            Assert.IsTrue((bool)bakeType.GetMethod("TryParseResult").Invoke(null, args), string.Join(" | ", errors.ToArray()));
            object result = args[1];
            Assert.AreEqual(0.4f, (float)Field(result, "AoStrength"), 1e-6f);
            MethodInfo refusal = bakeType.GetMethod("ApplyRefusal");
            Assert.IsNull(refusal.Invoke(null, new object[] { result, new List<int> { 0 } }));
            StringAssert.Contains("does not have", (string)refusal.Invoke(null, new object[] { result, new List<int>() }));
            // no placements in the result: another packing cannot be remapped into
            object[] plan = { result, Packed("Wall", 0, 0.5f, 0.5f, 0f, 0f), 1024, 1024, null, 0f };
            StringAssert.Contains("another lightmap layout", (string)bakeType.GetMethod("PlanRemap").Invoke(null, plan));

            errors.Clear();
            object[] bad = { "{\"layoutHash\": \"a\", \"lightmaps\": [{\"index\": 0, \"file\": \"..\\\\x.exr\"}]}", null, errors };
            Assert.IsFalse((bool)bakeType.GetMethod("TryParseResult").Invoke(null, bad), "a path, not a plain file name, is refused");
        }

        // (object, lightmapIndex, scale x, scale y, offset x, offset y) rows
        private IList Packed(params object[] rows)
        {
            var triples = new List<object>();
            for (int i = 0; i < rows.Length; i += 6)
                triples.AddRange(new[] { rows[i], rows[i + 1], (object)new Vector4((float)rows[i + 2], (float)rows[i + 3], (float)rows[i + 4], (float)rows[i + 5]) });
            return Placements(triples.ToArray());
        }

        private object ResultWith(params object[] rows)
        {
            var sb = new System.Text.StringBuilder("{\"layoutHash\": \"");
            sb.Append((string)bakeType.GetMethod("LayoutHash").Invoke(null, new object[] { Packed(rows) }));
            sb.Append("\", \"inputHash\": \"i\", \"lightmaps\": [{\"index\": 0, \"file\": \"lightmap_0.exr\"}], \"placements\": [");
            for (int i = 0; i < rows.Length; i += 6)
            {
                sb.Append(i == 0 ? "" : ", ").Append("{\"object\": \"").Append(rows[i]).Append("\", \"lightmapIndex\": ").Append(rows[i + 1])
                    .Append(", \"scaleOffset\": [").Append(((float)rows[i + 2]).ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(", ").Append(((float)rows[i + 3]).ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(", ").Append(((float)rows[i + 4]).ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(", ").Append(((float)rows[i + 5]).ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append("]}");
            }
            sb.Append("]}");
            var errors = new List<string>();
            object[] args = { sb.ToString(), null, errors };
            Assert.IsTrue((bool)bakeType.GetMethod("TryParseResult").Invoke(null, args), string.Join(" | ", errors.ToArray()));
            return args[1];
        }

        private string Plan(object result, IList current, out IList moves, out float maxShift)
        {
            object[] args = { result, current, 1024, 1024, null, 0f };
            var refusal = (string)bakeType.GetMethod("PlanRemap").Invoke(null, args);
            moves = (IList)args[4];
            maxShift = (float)args[5];
            return refusal;
        }

        [Test]
        public void AResultIsRemappedOnlyWhenTheSameRectanglesMoved()
        {
            object result = ResultWith("Floor", 0, 0.25f, 0.25f, 0.5f, 0f, "Wall", 0, 0.5f, 0.5f, 0f, 0f);
            IList moves;
            float shift;
            Assert.IsNull(Plan(result, Packed("Wall", 0, 0.5f, 0.5f, 0f, 0f, "Floor", 0, 0.25f, 0.25f, 0.5f, 0f), out moves, out shift));
            Assert.AreEqual(0, moves.Count, "the same packing (any order): the files go back as they are");

            Assert.IsNull(Plan(result, Packed("Wall", 0, 0.5f, 0.5f, 0.5f, 0.5f, "Floor", 0, 0.25f, 0.25f, 0f, 0f), out moves, out shift));
            Assert.AreEqual(2, moves.Count, "both rectangles moved");
            Assert.AreEqual(Mathf.Sqrt(2f) * 512f, shift, 0.01f, "the wall moved 512 texels right and up");

            StringAssert.Contains("changed size", Plan(result, Packed("Wall", 0, 0.4f, 0.4f, 0f, 0f, "Floor", 0, 0.25f, 0.25f, 0.5f, 0f), out moves, out shift));
            StringAssert.Contains("moved from lightmap", Plan(result, Packed("Wall", 1, 0.5f, 0.5f, 0f, 0f, "Floor", 0, 0.25f, 0.25f, 0.5f, 0f), out moves, out shift));
            StringAssert.Contains("was not baked", Plan(result, Packed("Wall", 0, 0.5f, 0.5f, 0f, 0f, "Roof", 0, 0.25f, 0.25f, 0.5f, 0f), out moves, out shift));
            StringAssert.Contains("objects changed", Plan(result, Packed("Wall", 0, 0.5f, 0.5f, 0f, 0f), out moves, out shift));
        }

        [Test]
        public void ARemappedTexelReadsTheSamePointOfTheObjectsLightmapUv()
        {
            Type move = bakeType.GetNestedType("Move");
            object m = Activator.CreateInstance(move);
            move.GetField("Source").SetValue(m, new Vector4(0.25f, 0.25f, 0.5f, 0f));
            move.GetField("Dest").SetValue(m, new Vector4(0.25f, 0.25f, 0.1f, 0.6f));
            MethodInfo at = bakeType.GetMethod("SourceTexel");
            // the rectangle's first texel (centre 0.5) at x 102.4 -> 102 is 0.1 texel inside: same point at 512.1 + 0.4
            var s = (Vector2)at.Invoke(null, new object[] { m, 102, 614, 1024, 1024, 1024, 1024 });
            Assert.AreEqual(102.5f - 102.4f + 512f, s.x, 1e-3f, "shifted by the offsets' difference, in texels");
            Assert.AreEqual(614.5f - 614.4f + 0f, s.y, 1e-3f);
            // a source of twice the resolution reads twice the texel coordinate
            var s2 = (Vector2)at.Invoke(null, new object[] { m, 102, 614, 1024, 1024, 2048, 2048 });
            Assert.AreEqual(2f * s.x, s2.x, 1e-3f);

            MethodInfo texels = bakeType.GetMethod("DestTexels");
            var r = (int[])texels.Invoke(null, new object[] { new Vector4(0.25f, 0.25f, 0.1f, 0.6f), 1024, 1024, 2 });
            CollectionAssert.AreEqual(new[] { 102 - 2, 614 - 2, 359 + 2, 871 + 2 }, r, "the rectangle's texels plus 2 of padding");
            var edge = (int[])texels.Invoke(null, new object[] { new Vector4(0.5f, 0.5f, -0.001f, 0.6f), 1024, 1024, 2 });
            Assert.AreEqual(0, edge[0], "clipped at the lightmap's edge");
            Assert.AreEqual(1024, edge[3], "clipped at the lightmap's edge");
        }

        [Test]
        public void RemappingMovesTheTexelsAndBlendsAcrossAFractionalShift()
        {
            Type move = bakeType.GetNestedType("Move");
            object m = Activator.CreateInstance(move);
            // a 4 x 4 lightmap: one 2 x 2 rectangle baked at (0, 0), packed now at (2, 2)
            move.GetField("Source").SetValue(m, new Vector4(0.5f, 0.5f, 0f, 0f));
            move.GetField("Dest").SetValue(m, new Vector4(0.5f, 0.5f, 0.5f, 0.5f));
            var moves = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(move));
            moves.Add(m);
            var source = new float[4 * 4 * 4];
            for (int y = 0; y < 2; y++)
                for (int x = 0; x < 2; x++)
                    source[(y * 4 + x) * 4] = 1f + x + 10f * y; // red = 1, 2, 11, 12
            var dest = new float[4 * 4 * 4];
            bakeType.GetMethod("Remap").Invoke(null, new object[] { source, 4, 4, dest, 4, 4, moves, 0 });
            Assert.AreEqual(1f, dest[(2 * 4 + 2) * 4], 1e-6f);
            Assert.AreEqual(2f, dest[(2 * 4 + 3) * 4], 1e-6f);
            Assert.AreEqual(11f, dest[(3 * 4 + 2) * 4], 1e-6f);
            Assert.AreEqual(12f, dest[(3 * 4 + 3) * 4], 1e-6f);
            Assert.AreEqual(0f, dest[0], "texels outside every rectangle stay as they were");

            // half a texel to the right: each texel is the mean of two neighbours
            move.GetField("Dest").SetValue(m, new Vector4(0.5f, 0.5f, 0.5f - 0.125f, 0.5f));
            moves[0] = m;
            dest = new float[4 * 4 * 4];
            bakeType.GetMethod("Remap").Invoke(null, new object[] { source, 4, 4, dest, 4, 4, moves, 0 });
            Assert.AreEqual(1.5f, dest[(2 * 4 + 2) * 4], 1e-5f, "between 1 and 2");
        }

        [Test]
        public void RemappingWritesOnlyEachObjectsOwnChartsWhereRectanglesOverlap()
        {
            // owner 2026-12-04: a remapped floor's edge was overwritten by the felt floor's
            // rectangle, which Unity had packed over the empty corner of the floor's rectangle.
            Type move = bakeType.GetNestedType("Move");
            var moves = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(move));
            // B: a square chart in the upper right quarter of an 8 x 8 lightmap, baked at x 8-11 of a 16 x 8 one
            object b = Activator.CreateInstance(move);
            move.GetField("Object").SetValue(b, "B");
            move.GetField("Source").SetValue(b, new Vector4(0.25f, 0.5f, 0.5f, 0f));
            move.GetField("Dest").SetValue(b, new Vector4(0.5f, 0.5f, 0.5f, 0.5f));
            move.GetField("Uv").SetValue(b, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
            move.GetField("Triangles").SetValue(b, new[] { 0, 1, 2, 0, 2, 3 });
            moves.Add(b);
            // A: the whole lightmap is its rectangle, but its chart is the lower-left triangle only
            object a = Activator.CreateInstance(move);
            move.GetField("Object").SetValue(a, "A");
            move.GetField("Source").SetValue(a, new Vector4(0.5f, 1f, 0f, 0f));
            move.GetField("Dest").SetValue(a, new Vector4(1f, 1f, 0f, 0f));
            move.GetField("Uv").SetValue(a, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1) });
            move.GetField("Triangles").SetValue(a, new[] { 0, 1, 2 });
            moves.Add(a);
            var source = new float[16 * 8 * 4];
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 16; x++)
                    source[(y * 16 + x) * 4] = x < 8 ? 1f : 2f; // A baked as 1, B as 2
            var dest = new float[8 * 8 * 4];
            bakeType.GetMethod("Remap").Invoke(null, new object[] { source, 16, 8, dest, 8, 8, moves, 0 });
            Assert.AreEqual(2f, dest[(6 * 8 + 6) * 4], 1e-5f, "B's texels inside A's rectangle stay B's");
            Assert.AreEqual(1f, dest[(1 * 8 + 1) * 4], 1e-5f, "A's chart is A's");
            // texel (7, 3): centre 2.1 texels beyond A's triangle, outside B's square
            Assert.AreEqual(0f, dest[(3 * 8 + 7) * 4], 1e-5f, "beyond A's chart and padding: untouched");

            var charts = (bool[])bakeType.GetMethod("ChartTexels").Invoke(null, new object[] { a, 8, 8, 0f });
            Assert.IsTrue(charts[0 * 8 + 0]);
            Assert.IsFalse(charts[7 * 8 + 7], "the triangle leaves the upper right corner out");
        }

        [Test]
        public void TheManifestRoundTripsAndFlagsStaleInputsOrAnotherAoStrength()
        {
            Type entryType = bakeType.GetNestedType("ManifestEntry");
            object entry = Activator.CreateInstance(entryType);
            entryType.GetField("Scene").SetValue(entry, "Assets/S.unity");
            entryType.GetField("InputHash").SetValue(entry, "h1");
            entryType.GetField("AoStrength").SetValue(entry, 0.6f);
            entryType.GetField("AppliedUtc").SetValue(entry, "2026-11-27T00:00:00Z");
            var map = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), entryType));
            map["Assets/S.unity"] = entry;
            string json = (string)bakeType.GetMethod("ManifestJson").Invoke(null, new object[] { map });
            var errors = new List<string>();
            var back = (IDictionary)bakeType.GetMethod("ParseManifest").Invoke(null, new object[] { json, errors });
            Assert.IsEmpty(errors);
            object again = back["Assets/S.unity"];
            Assert.AreEqual("h1", Field(again, "InputHash"));

            MethodInfo stale = bakeType.GetMethod("Staleness");
            Assert.IsNull(stale.Invoke(null, new object[] { again, "h1", 0.6f }));
            StringAssert.Contains("stale", (string)stale.Invoke(null, new object[] { again, "h2", 0.6f }));
            StringAssert.Contains("ao.strength", (string)stale.Invoke(null, new object[] { again, "h1", 0.4f }));
        }

        [Test]
        public void BadLightingValuesAreRefused()
        {
            Type lighting = FindType("VRCKatamari.Editor.Hub.HubLighting");
            Type parser = FindType("VRCKatamari.Editor.LevelBuild.LevelJsonParser");
            MethodInfo parse = lighting.GetMethod("TryParse");
            Func<string, List<string>> run = j =>
            {
                var errors = new List<string>();
                object node = parser.GetMethod("ParseText", new[] { typeof(string) }).Invoke(null, new object[] { j });
                parse.Invoke(null, new[] { node, null, errors });
                return errors;
            };
            Assert.IsEmpty(run("{\"ao\": {\"strength\": 0.8}}"));
            StringAssert.Contains("ao.strength", string.Join(" | ", run("{\"ao\": {\"strength\": 1.5}}").ToArray()));
            StringAssert.Contains("maxSize", string.Join(" | ", run("{\"lightmap\": {\"maxSize\": 1000}}").ToArray()));
            StringAssert.Contains("heightsM", string.Join(" | ", run("{\"probes\": {\"heightsM\": []}}").ToArray()));
        }

        // ------------------------------------------------------------ helpers

        private static object At(object node, int i)
        {
            return node.GetType().GetMethod("At").Invoke(node, new object[] { i });
        }

        private static int Count(object node)
        {
            return (int)node.GetType().GetProperty("Count").GetValue(node, null);
        }

        private static object Field(object owner, string name)
        {
            Assert.IsNotNull(owner, "reading '" + name + "' of null");
            FieldInfo f = owner.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(f, owner.GetType().Name + "." + name + " not found");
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
