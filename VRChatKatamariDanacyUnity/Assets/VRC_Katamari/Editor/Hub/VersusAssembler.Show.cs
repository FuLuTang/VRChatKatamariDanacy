using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRCKatamari.BallPresentation;
using VRCKatamari.Editor.BallPresentation;
using VRCKatamari.Hub;
using VRCKatamari.Versus;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The result show of the versus round (VERSUS_MODE B5, part B): the eight pillars in front of the north-wall
    /// blackboard and everything that plays on them, built here, never at run time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One scene root, <c>VersusResultShow</c>, rebuilt on every run at <c>versus.show.rowCentre</c> (hub-local, like
    /// the boards): the <see cref="VersusResultShow"/> behaviour on it (always active, so it can notice a show
    /// start), and under it the switched-off <c>Stage</c>: per roster cell a slot-coloured pillar (a cube without a
    /// collider), a stand-in ball (a copy of the cell's core skin, the same one the remote balls use; never the
    /// reference game's), a name plate and a value bubble (small world-space canvases in millimetres, like the
    /// boards), a light beam (a translucent open cone, <c>Sprites/Default</c>); and one confetti particle system.
    /// </para>
    /// <para>
    /// The blackboard's show group (<c>VersusNorthBoard/Show</c>, 1204-4 states 5-8) is added to the north board
    /// built just before, in its upper half only; <see cref="VersusNorthDisplay"/> switches it, the show writes it.
    /// </para>
    /// </remarks>
    internal static partial class VersusAssembler
    {
        public const string ShowName = "VersusResultShow";
        private const string ShowStageName = "Stage";
        private const string ShowBoardGroupName = "Show";

        private static readonly Color PlatePaper = Hex("#F5EEDD");
        // The smallest name on a plate (canvas mm; 85 is the full size): about half of it, still legible from the landing spots.
        private const float PlateNameMinSizeMm = 42f;
        private static readonly Color BannerPill = Hex("#4A4C43");

        private static void AssembleShow(Scene scene, Kit kit, VersusLayout layout, Transform center, VersusMatch match,
            HubAssembler.Counters c, List<string> lines)
        {
            VersusLayout.ShowSpec spec = layout.Show;
            DestroyBoard(scene, ShowName, c);

            var rootGo = new GameObject(ShowName);
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            Undo.RegisterCreatedObjectUndo(rootGo, "Create " + ShowName);
            c.Created++;
            Transform root = rootGo.transform;
            root.position = center.position + spec.RowCentre;
            root.rotation = Quaternion.identity;
            root.localScale = Vector3.one;
            var show = HubAssembler.AddUdon<VersusResultShow>(rootGo, c);
            if (show == null) return;

            var stageGo = new GameObject(ShowStageName);
            Undo.RegisterCreatedObjectUndo(stageGo, "Create show stage");
            Transform stage = stageGo.transform;
            stage.SetParent(root, false);
            c.Created++;

            // ---- materials and meshes (scene objects, like the bank beams) ----
            Shader standard = Shader.Find("Standard");
            if (standard == null) { c.Problems.Add("versus show: the Standard shader is not in the project"); return; }
            Material beamMaterial = BeamMaterial("VersusShowBeam", spec.BeamColor, spec.BeamAlpha);
            if (beamMaterial == null) { c.Problems.Add("versus show: the Sprites/Default shader is not in the project"); return; }
            Mesh cone = BuildConeMesh(spec.BeamBottomRadiusM, spec.BeamTopRadiusM, spec.BeamHeightM, 24);

            var skinObjects = new List<GameObject>();
            var skinNumbers = new List<int>();
            CollectSkins(scene, skinObjects, skinNumbers);
            if (skinObjects.Count == 0) c.Notes.Add("versus show: no core skin in the scene; the stand-in balls are plain spheres");

            // Plates are as wide as the narrow pitch allows, so eight never overlap.
            float plateW = Mathf.Min(spec.PlateM.x, spec.PitchManyM - 0.04f);
            float plateMmW = plateW * 1000f;
            float plateMmH = spec.PlateM.y * 1000f;
            float bubbleMmW = spec.BubbleM.x * 1000f;
            float bubbleMmH = spec.BubbleM.y * 1000f;

            var pillars = new Object[VersusMatchMath.MaxPlayers];
            var balls = new Object[VersusMatchMath.MaxPlayers];
            var plates = new Object[VersusMatchMath.MaxPlayers];
            var plateNames = new Object[VersusMatchMath.MaxPlayers];
            var plateScores = new Object[VersusMatchMath.MaxPlayers];
            var bubbles = new Object[VersusMatchMath.MaxPlayers];
            var bubbleBacks = new Object[VersusMatchMath.MaxPlayers];
            var bubbleTexts = new Object[VersusMatchMath.MaxPlayers];
            var beams = new Object[VersusMatchMath.MaxPlayers];
            for (int cell = 0; cell < VersusMatchMath.MaxPlayers; cell++)
            {
                float x = VersusShowMath.PillarOffset(cell, VersusMatchMath.MaxPlayers, spec.PitchManyM);
                Color slot = layout.SlotColors[cell];

                GameObject pillar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pillar.name = "Pillar_" + cell;
                Object.DestroyImmediate(pillar.GetComponent<Collider>());
                pillar.transform.SetParent(stage, false);
                pillar.transform.localScale = new Vector3(spec.PillarWidthM, spec.OpeningHeightM, spec.PillarWidthM);
                pillar.transform.localPosition = new Vector3(x, spec.OpeningHeightM * 0.5f, 0f);
                var material = new Material(standard) { name = "VersusShowPillar_" + cell, color = slot };
                material.SetFloat("_Glossiness", 0.25f);
                pillar.GetComponent<MeshRenderer>().sharedMaterial = material;
                c.Created++;
                pillars[cell] = pillar.transform;

                var ball = new GameObject("Ball_" + cell);
                ball.transform.SetParent(stage, false);
                ball.transform.localPosition = new Vector3(x, spec.OpeningHeightM + spec.BallDiameterM * 0.5f, 0f);
                ball.transform.localScale = Vector3.one * spec.BallDiameterM;
                c.Created++;
                BuildSkin(ball.transform, cell, skinObjects, skinNumbers, c);
                balls[cell] = ball.transform;

                // The name plate on the floor in front of the pillar's foot, facing the players (south).
                RectTransform plate = SmallCanvas(stage, "Plate_" + cell, plateMmW, plateMmH,
                    new Vector3(x, 0.03f + spec.PlateM.y * 0.5f, -spec.PillarWidthM * 0.5f - 0.01f), c);
                Pic(kit, plate, "Bg", 0f, 0f, plateMmW, plateMmH, "HubRounded", PlatePaper, false);
                // A long name shrinks to PlateNameMinSizeMm and is cut with an ellipsis after that: it never leaves
                // its plate (the neighbour's plate is 4 cm away).
                TextMeshProUGUI nameText = Label(kit, plate, "Name", 10f, 10f, plateMmW - 20f, plateMmH * 0.5f - 10f, 85f, Ink,
                    TextAlignmentOptions.Midline, "");
                nameText.enableAutoSizing = true;
                nameText.fontSizeMax = 85f;
                nameText.fontSizeMin = PlateNameMinSizeMm;
                nameText.overflowMode = TextOverflowModes.Ellipsis;
                plateNames[cell] = nameText;
                plateScores[cell] = Label(kit, plate, "Score", 10f, plateMmH * 0.5f, plateMmW - 20f, plateMmH * 0.5f - 10f,
                    85f, Tomato, TextAlignmentOptions.Midline, "");
                plates[cell] = plate;

                RectTransform bubble = SmallCanvas(stage, "Bubble_" + cell, bubbleMmW, bubbleMmH,
                    new Vector3(x, spec.OpeningHeightM + spec.BallDiameterM + 0.04f + spec.BubbleM.y * 0.5f, -0.05f), c);
                bubbleBacks[cell] = Pic(kit, bubble, "Bg", 0f, 0f, bubbleMmW, bubbleMmH, "HubRounded", Color.white, false);
                bubbleTexts[cell] = Label(kit, bubble, "Value", 0f, 0f, bubbleMmW, bubbleMmH, 100f, Ink,
                    TextAlignmentOptions.Midline, "");
                bubble.gameObject.SetActive(false);
                bubbles[cell] = bubble;

                var beam = new GameObject("Beam_" + cell);
                beam.transform.SetParent(stage, false);
                // The cone stands on the floor: its top is the beam's height, whatever the pillar's (VersusShowMath.ClearTopM).
                beam.transform.localPosition = new Vector3(x, 0f, 0f);
                beam.AddComponent<MeshFilter>().sharedMesh = cone;
                SetBeamRenderer(beam.AddComponent<MeshRenderer>(), beamMaterial);
                beam.SetActive(false);
                c.Created++;
                beams[cell] = beam.transform;
            }

            ParticleSystem confetti = BuildConfetti(stage, layout.SlotColors, c);
            stageGo.SetActive(false);

            Board board = BuildShowBoard(scene, kit, layout, c);
            HubSettingsHost settings = HubAssembler.FindOptional<HubSettingsHost>();
            if (settings == null) c.Notes.Add("versus show: no HubSettingsHost; the low-effects setting is not read (full effects)");
            VersusLocalFlow flow = HubAssembler.FindOptional<VersusLocalFlow>();

            var so = new SerializedObject(show);
            HubAssembler.SetObject(so, "match", match, c);
            HubAssembler.SetObject(so, "flow", flow, c);
            HubAssembler.SetObject(so, "settings", settings, c);
            HubAssembler.SetObject(so, "stage", stageGo, c);
            SetColorArray(so, "slotColors", layout.SlotColors, c);
            HubAssembler.SetFloat(so, "pillarWidthM", spec.PillarWidthM, c);
            HubAssembler.SetFloat(so, "pitchManyM", spec.PitchManyM, c);
            HubAssembler.SetFloat(so, "pitchFewM", spec.PitchFewM, c);
            HubAssembler.SetInt(so, "fewMax", spec.FewMax, c);
            HubAssembler.SetFloat(so, "openingHeightM", spec.OpeningHeightM, c);
            HubAssembler.SetFloat(so, "finalSpanM", spec.FinalSpanM, c);
            HubAssembler.SetFloat(so, "maxHeightM", spec.MaxHeightM, c);
            HubAssembler.SetFloat(so, "winnerBumpM", spec.WinnerBumpM, c);
            HubAssembler.SetFloat(so, "ballDiameterM", spec.BallDiameterM, c);
            HubAssembler.SetFloat(so, "bubbleHeightM", spec.BubbleM.y, c);
            HubAssembler.SetObjectArray(so, "pillars", pillars, c);
            HubAssembler.SetObjectArray(so, "balls", balls, c);
            HubAssembler.SetObjectArray(so, "plates", plates, c);
            HubAssembler.SetObjectArray(so, "plateNames", plateNames, c);
            HubAssembler.SetObjectArray(so, "plateScores", plateScores, c);
            HubAssembler.SetObjectArray(so, "bubbles", bubbles, c);
            HubAssembler.SetObjectArray(so, "bubbleBacks", bubbleBacks, c);
            HubAssembler.SetObjectArray(so, "bubbleTexts", bubbleTexts, c);
            HubAssembler.SetObjectArray(so, "beams", beams, c);
            HubAssembler.SetObject(so, "confetti", confetti, c);
            if (board != null)
            {
                HubAssembler.SetObject(so, "boardTop", board.Top, c);
                HubAssembler.SetObject(so, "boardBanner", board.Banner, c);
                HubAssembler.SetObject(so, "boardSub", board.Sub, c);
                HubAssembler.SetObjectArray(so, "boardRows", board.Rows.ToArray(), c);
                HubAssembler.SetObjectArray(so, "boardGold", board.Gold.ToArray(), c);
                HubAssembler.SetObjectArray(so, "boardRank", board.Rank.ToArray(), c);
                HubAssembler.SetObjectArray(so, "boardDot", board.Dot.ToArray(), c);
                HubAssembler.SetObjectArray(so, "boardDotNumber", board.DotNumber.ToArray(), c);
                HubAssembler.SetObjectArray(so, "boardName", board.Name.ToArray(), c);
                HubAssembler.SetObjectArray(so, "boardValue", board.Value.ToArray(), c);
                HubAssembler.SetObjectArray(so, "boardBonus", board.Bonus.ToArray(), c);
                HubAssembler.SetFloat(so, "rowsTop", ShowRowsTop, c);
                HubAssembler.SetFloat(so, "rowsBottom", ShowRowsBottom, c);
                HubAssembler.SetFloat(so, "rowsLeft", ShowRowsLeft, c);
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(show);

            lines.Add("versus: result show at " + root.position + " (row centre " + spec.RowCentre + "), 8 pillars "
                + spec.PillarWidthM + " m, pitch " + spec.PitchManyM + "/" + spec.PitchFewM + " m (<= " + spec.FewMax
                + " players), heights " + spec.OpeningHeightM + "-" + spec.MaxHeightM + " m +" + spec.WinnerBumpM
                + ", balls " + (skinNumbers.Count == 0 ? "spheres" : "core skins") + ", low effects "
                + (settings == null ? "not wired" : "from the hub setting") + ", board show group "
                + (board == null ? "MISSING" : "built"));
        }

        // ------------------------------------------------------------ the blackboard's show group ---

        private const float ShowRowsTop = 460f;
        private const float ShowRowsBottom = 1500f;
        private const float ShowRowsLeft = 200f;

        private sealed class Board
        {
            public TextMeshProUGUI Top;
            public TextMeshProUGUI Banner;
            public TextMeshProUGUI Sub;
            public readonly List<Object> Rows = new List<Object>();
            public readonly List<Object> Gold = new List<Object>();
            public readonly List<Object> Rank = new List<Object>();
            public readonly List<Object> Dot = new List<Object>();
            public readonly List<Object> DotNumber = new List<Object>();
            public readonly List<Object> Name = new List<Object>();
            public readonly List<Object> Value = new List<Object>();
            public readonly List<Object> Bonus = new List<Object>();
        }

        // 1204-4 states 5-8, all above y 1500 mm: a small line, the banner (140 mm), the opening's sub line, and
        // eight rows the show fills in slot order (items) or rank order (final).
        private static Board BuildShowBoard(Scene scene, Kit kit, VersusLayout layout, HubAssembler.Counters c)
        {
            Transform northRoot = HubAssembler.FindRoot(scene, NorthBoardName);
            VersusNorthDisplay north = northRoot != null ? northRoot.GetComponent<VersusNorthDisplay>() : null;
            if (north == null)
            {
                c.Problems.Add("versus show: the north board '" + NorthBoardName + "' is missing; its show group was not built");
                return null;
            }
            TextAlignmentOptions mid = TextAlignmentOptions.Midline;
            var b = new Board();
            RectTransform group = Node(northRoot, ShowBoardGroupName, 0f, 0f, 4000f, 2250f);
            b.Top = Label(kit, group, "Top", 0f, 60f, 4000f, 90f, 80f, Chalk2, mid, "");
            Pic(kit, group, "BannerPill", 200f, 170f, 3600f, 220f, "HubRounded", BannerPill, false);
            b.Banner = Label(kit, group, "Banner", 200f, 170f, 3600f, 220f, 140f, Gold, mid, "");
            b.Sub = Label(kit, group, "Sub", 0f, 450f, 4000f, 110f, 100f, Chalk2, mid, "");
            for (int r = 0; r < VersusMatchMath.MaxPlayers; r++)
            {
                RectTransform row = Node(group, "Row" + r, ShowRowsLeft, ShowRowsTop + 210f * r, 3600f, 150f);
                Image gold = Pic(kit, row, "Gold", 0f, 0f, 3600f, 150f, "HubRounded", new Color(Gold.r, Gold.g, Gold.b, 0.3f), false);
                gold.gameObject.SetActive(false);
                b.Gold.Add(gold.gameObject);
                b.Rank.Add(Label(kit, row, "Rank", 0f, 0f, 200f, 150f, 130f, Chalk, mid, ""));
                b.Dot.Add(Pic(kit, row, "Dot", 240f, 10f, 130f, 130f, "HubRounded", Color.white, false));
                b.DotNumber.Add(Label(kit, row, "Number", 240f, 10f, 130f, 130f, 76f, Color.white, mid, ""));
                b.Name.Add(Label(kit, row, "Name", 420f, 10f, 1880f, 130f, 120f, Chalk, TextAlignmentOptions.MidlineLeft, ""));
                b.Value.Add(Label(kit, row, "Value", 2300f, 10f, 900f, 130f, 120f, Chalk, TextAlignmentOptions.MidlineRight, ""));
                b.Bonus.Add(Label(kit, row, "Bonus", 3260f, 10f, 330f, 130f, 110f, Gold, TextAlignmentOptions.MidlineLeft, ""));
                row.gameObject.SetActive(false);
                b.Rows.Add(row);
            }
            group.gameObject.SetActive(false);

            var so = new SerializedObject(north);
            HubAssembler.SetObject(so, "showGroup", group.gameObject, c);
            so.ApplyModifiedPropertiesWithoutUndo();
            return b;
        }

        // ------------------------------------------------------------ building blocks ---

        // A small world-space canvas in millimetres, centred on localPosition, facing south like the boards.
        private static RectTransform SmallCanvas(Transform parent, string name, float wMm, float hMm, Vector3 localPosition,
            HubAssembler.Counters c)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(wMm, hMm);
            rt.localPosition = localPosition;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one * 0.001f;
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 1f;
            scaler.referencePixelsPerUnit = 100f;
            c.Created++;
            return rt;
        }

        // The stand-in balls use the core skins the hub's own ball view has (the same discovery as the remote balls).
        private static void CollectSkins(Scene scene, List<GameObject> skinObjects, List<int> skinNumbers)
        {
            BallView view = CoreSkinAssembler.FindBallView(scene);
            if (view == null) return;
            var viewSo = new SerializedObject(view);
            SerializedProperty numbers = viewSo.FindProperty("skinNumbers");
            SerializedProperty renderers = viewSo.FindProperty("skinRenderers");
            for (int i = 0; numbers != null && renderers != null && i < numbers.arraySize && i < renderers.arraySize; i++)
            {
                var renderer = renderers.GetArrayElementAtIndex(i).objectReferenceValue as MeshRenderer;
                if (renderer == null) continue;
                skinObjects.Add(renderer.gameObject);
                skinNumbers.Add(numbers.GetArrayElementAtIndex(i).intValue);
            }
        }

        // An open truncated cone standing on y = 0 (Sprites/Default does not cull, so one side is enough).
        private static Mesh BuildConeMesh(float bottomRadius, float topRadius, float height, int segments)
        {
            var vertices = new Vector3[segments * 2];
            var triangles = new int[segments * 6];
            for (int i = 0; i < segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                vertices[i * 2] = new Vector3(cos * bottomRadius, 0f, sin * bottomRadius);
                vertices[i * 2 + 1] = new Vector3(cos * topRadius, height, sin * topRadius);
                int next = (i + 1) % segments;
                int at = i * 6;
                triangles[at] = i * 2;
                triangles[at + 1] = i * 2 + 1;
                triangles[at + 2] = next * 2;
                triangles[at + 3] = next * 2;
                triangles[at + 4] = i * 2 + 1;
                triangles[at + 5] = next * 2 + 1;
            }
            var mesh = new Mesh { name = "VersusShowBeam", vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // One burst of slot-coloured confetti, shot upward, falling under gravity; stopped until the show plays it.
        private static ParticleSystem BuildConfetti(Transform stage, List<Color> slotColors, HubAssembler.Counters c)
        {
            var go = new GameObject("Confetti");
            go.transform.SetParent(stage, false);
            go.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 1.5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 1.8f);
            // Low and wide: at gravity 0.6 x 9.8 and at most 1.6 m/s the rise is under 0.25 m, so the confetti stays below the
            // board's lowest line of writing (ClearTopM); the old 2.5-4.5 m/s fountain went up past the banner.
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.08f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 0.6f;
            main.maxParticles = 160;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var gradient = new Gradient();
            int keys = Mathf.Min(8, slotColors.Count);
            var colorKeys = new GradientColorKey[keys];
            for (int i = 0; i < keys; i++) colorKeys[i] = new GradientColorKey(slotColors[i], keys > 1 ? i / (float)(keys - 1) : 0f);
            gradient.SetKeys(colorKeys, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            var startColor = new ParticleSystem.MinMaxGradient(gradient) { mode = ParticleSystemGradientMode.RandomColor };
            main.startColor = startColor;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)120) });

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 55f;
            shape.radius = 0.12f;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Default-ParticleSystem.mat");
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            c.Created++;
            return ps;
        }

        // ------------------------------------------------------------ verify ---

        /// <summary>Checks the show objects' Udon variables after CopyProxyToUdon.</summary>
        private static void VerifyShow(VersusMatch match, HubAssembler.Counters c)
        {
            VersusResultShow[] shows = Object.FindObjectsOfType<VersusResultShow>(true);
            if (shows.Length != 1)
            {
                c.Problems.Add("versus show: expected 1 VersusResultShow, found " + shows.Length);
                if (shows.Length == 0) return;
            }
            VersusResultShow show = shows[0];
            string[] fields =
            {
                "match", "flow", "settings", "stage", "slotColors", "pillarWidthM", "pitchManyM", "pitchFewM", "fewMax",
                "openingHeightM", "finalSpanM", "maxHeightM", "winnerBumpM", "ballDiameterM", "bubbleHeightM", "pillars",
                "balls", "plates", "plateNames", "plateScores", "bubbles", "bubbleBacks", "bubbleTexts", "beams", "confetti",
                "boardTop", "boardBanner", "boardSub", "boardRows", "boardGold", "boardRank", "boardDot", "boardDotNumber",
                "boardName", "boardValue", "boardBonus", "rowsTop", "rowsBottom", "rowsLeft"
            };
            HubAssembler.VerifyTable(show, fields, c);

            // Every per-cell list holds eight wired objects; the required single references are set.
            var so = new SerializedObject(show);
            string[] lists =
            {
                "pillars", "balls", "plates", "plateNames", "plateScores", "bubbles", "bubbleBacks", "bubbleTexts", "beams",
                "boardRows", "boardGold", "boardRank", "boardDot", "boardDotNumber", "boardName", "boardValue", "boardBonus"
            };
            foreach (string list in lists)
            {
                SerializedProperty p = so.FindProperty(list);
                int wired = 0;
                for (int i = 0; p != null && i < p.arraySize; i++)
                {
                    if (p.GetArrayElementAtIndex(i).objectReferenceValue != null) wired++;
                }
                if (wired != VersusMatchMath.MaxPlayers)
                    c.Problems.Add("versus show: " + list + " has " + wired + "/" + VersusMatchMath.MaxPlayers + " objects");
            }
            foreach (string single in new[] { "match", "flow", "stage", "confetti", "boardTop", "boardBanner", "boardSub" })
            {
                SerializedProperty p = so.FindProperty(single);
                if (p == null || p.objectReferenceValue == null) c.Problems.Add("versus show: '" + single + "' is not wired");
            }
            if (so.FindProperty("settings") != null && so.FindProperty("settings").objectReferenceValue == null)
                c.Notes.Add("versus show: no settings host wired; low effects stay off");

            VersusNorthDisplay north = HubAssembler.FindOptional<VersusNorthDisplay>();
            if (north != null)
            {
                SerializedProperty group = new SerializedObject(north).FindProperty("showGroup");
                if (group == null || group.objectReferenceValue == null)
                    c.Problems.Add("versus show: the north board's showGroup is not wired");
            }
            int pillarCount = 0;
            foreach (Transform t in show.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("Pillar_")) pillarCount++;
                if (t.GetComponent<Collider>() != null) c.Problems.Add("versus show: '" + t.name + "' has a collider");
            }
            if (pillarCount != VersusMatchMath.MaxPlayers)
                c.Problems.Add("versus show: expected " + VersusMatchMath.MaxPlayers + " pillars, found " + pillarCount);
        }
    }
}
