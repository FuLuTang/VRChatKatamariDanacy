using System.Collections.Generic;
using TMPro;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;
using VRCKatamari.Hub;
using VRCKatamari.Versus;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// Builds the versus round's scene objects from <c>Tools/hubart/hub_layout.json</c>
    /// (<see cref="VersusLayout"/>): the arbiter with the local flow (<c>VersusRound</c>) and the
    /// temporary display on the west-wall board (<c>VersusBoard</c>): a world-space canvas with
    /// VRC_UiShape, the join, give-up and start buttons, one vote button per map, and the status,
    /// count and roster texts. The standing points of the way back (<c>VersusReturnSpot_n</c>, one per
    /// roster cell) are plain empty transforms under <c>VersusRound</c>. Nothing is placed by hand; the board is destroyed and rebuilt on every
    /// run, the round object is kept.
    /// </summary>
    /// <remarks>
    /// Called by <see cref="AllMapsHubAssembler"/> after the hub is wired (it needs the
    /// launcher, the level switch and every island's spawn markers) and checked once the
    /// Udon variables are copied (<see cref="Verify"/>). The display is a stand-in: the formal
    /// panel (panel-design) replaces <c>VersusBoard</c> and calls the same three
    /// <see cref="VersusMatch"/> methods and reads the same getters.
    /// </remarks>
    internal static class VersusAssembler
    {
        public const string RoundName = "VersusRound";
        public const string BoardName = "VersusBoard";
        public const string ReturnPointPrefix = "VersusReturnSpot_";

        private static readonly Color Paper = Hex("#ECE3CF");
        private static readonly Color Ink = Hex("#3A2E22");
        private static readonly Color Sage = Hex("#88A27E");
        private static readonly Color SageHover = Hex("#A6BE9C");
        private static readonly Color SagePressed = Hex("#6B8662");
        private static readonly Color Oat = Hex("#E2D8C2");
        private static readonly Color OatHover = Hex("#F1E7CF");
        private static readonly Color Disabled = new Color(0.62f, 0.6f, 0.56f, 0.7f);

        private static Color Hex(string hex)
        {
            Color c;
            ColorUtility.TryParseHtmlString(hex, out c);
            return c;
        }

        /// <summary>One level of the hub as the assembler knows it.</summary>
        internal sealed class MapSource
        {
            public string LevelId;
            public int HubIndex;
            public Transform Shell;
            public bool IsVersus;
        }

        internal static void Assemble(Scene scene, List<MapSource> sources,
            HubAssembler.Counters c, List<string> lines)
        {
            var errors = new List<string>();
            VersusLayout layout;
            if (!VersusLayout.TryLoad(out layout, errors))
            {
                c.Problems.AddRange(errors);
                return;
            }

            Transform center = HubAssembler.FindRoot(scene, HubAssembler.HubCenterName);
            if (center == null)
            {
                c.Problems.Add("versus: no " + HubAssembler.HubCenterName + " in the scene");
                return;
            }
            HubLevelLauncher launcher = HubAssembler.FindOptional<HubLevelLauncher>();
            LevelSwitchHost levelSwitch = HubAssembler.FindOptional<LevelSwitchHost>();
            if (launcher == null || levelSwitch == null)
            {
                c.Problems.Add("versus: the hub needs its HubLevelLauncher and LevelSwitchHost first");
                return;
            }

            // ---- the maps ----
            var levelIds = new List<string>();
            var labels = new List<string>();
            var hubIndices = new List<int>();
            var recommended = new List<int>();
            var playable = new List<bool>();
            var markers = new List<Object>();
            for (int i = 0; i < layout.Maps.Count; i++)
            {
                VersusLayout.MapSpec spec = layout.Maps[i];
                MapSource source = Find(sources, spec.LevelId);
                if (source == null)
                {
                    c.Notes.Add("versus: map '" + spec.LevelId + "' is not a level of this hub; left out");
                    continue;
                }
                if (!source.IsVersus)
                {
                    c.Problems.Add("versus: map '" + spec.LevelId + "' is not a versus level");
                    continue;
                }
                int found = 0;
                for (int slot = 0; slot < VersusSpawnMath.SlotCount; slot++)
                {
                    Transform marker = AllMapsHubAssembler.FindVersusSpawn(source.Shell, slot);
                    markers.Add(marker);
                    if (marker != null) found++;
                }
                bool complete = found == VersusSpawnMath.SlotCount;
                levelIds.Add(spec.LevelId);
                labels.Add(spec.Label);
                hubIndices.Add(source.HubIndex);
                recommended.Add(spec.RecommendedMax);
                playable.Add(complete);
                lines.Add("versus: map " + spec.LevelId + " hubIndex=" + source.HubIndex
                    + " recommendedMax=" + spec.RecommendedMax + " spawnMarkers=" + found + "/"
                    + VersusSpawnMath.SlotCount + (complete ? "" : " (not playable)"));
            }
            if (levelIds.Count == 0)
            {
                c.Notes.Add("versus: no listed map is in this hub; the versus board was not built");
                return;
            }

            // ---- the arbiter and the local flow ----
            Transform round = HubAssembler.EnsureChild(null, RoundName, c);
            round.position = center.position + layout.CanvasCentre;
            round.rotation = Quaternion.identity;
            round.localScale = Vector3.one;

            VersusMatch match = round.GetComponent<VersusMatch>();
            if (match == null) match = HubAssembler.AddUdon<VersusMatch>(round.gameObject, c);
            VersusLocalFlow flow = round.GetComponent<VersusLocalFlow>();
            if (flow == null) flow = HubAssembler.AddUdon<VersusLocalFlow>(round.gameObject, c);
            if (match == null || flow == null) return;

            var matchSo = new SerializedObject(match);
            HubAssembler.SetStringArray(matchSo, "mapLevelIds", levelIds.ToArray(), c);
            HubAssembler.SetStringArray(matchSo, "mapLabels", labels.ToArray(), c);
            HubAssembler.SetIntArray(matchSo, "mapHubIndices", hubIndices.ToArray(), c);
            HubAssembler.SetIntArray(matchSo, "mapRecommended", recommended.ToArray(), c);
            HubAssembler.SetBoolArray(matchSo, "mapPlayable", playable.ToArray(), c);
            HubAssembler.SetObjectArray(matchSo, "spawnMarkers", markers.ToArray(), c);
            HubAssembler.SetObjectArray(matchSo, "returnPoints", BuildReturnPoints(layout, center, round, c), c);
            matchSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(match);

            var flowSo = new SerializedObject(flow);
            HubAssembler.SetObject(flowSo, "match", match, c);
            HubAssembler.SetObject(flowSo, "launcher", launcher, c);
            HubAssembler.SetObject(flowSo, "levelSwitch", levelSwitch, c);
            flowSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(flow);

            // ---- the display on the west-wall board ----
            Transform old = HubAssembler.FindRoot(scene, BoardName);
            if (old != null)
            {
                Undo.DestroyObjectImmediate(old.gameObject);
                c.Changed++;
            }
            BuildBoard(scene, layout, center, match, labels, c);

            HubAssembler.MarkDirty();
            lines.Add("versus: board " + layout.BoardId + " canvas " + layout.CanvasPx.x + "x" + layout.CanvasPx.y
                + " px at " + (center.position + layout.CanvasCentre) + ", maps=" + levelIds.Count
                + ", round object at " + round.position);
        }

        /// <summary>Checks the Udon variables of the behaviours after CopyProxyToUdon.</summary>
        internal static void Verify(HubAssembler.Counters c)
        {
            VersusMatch match = HubAssembler.FindOptional<VersusMatch>();
            if (match == null) return;
            HubAssembler.VerifyTable(match, new[]
            {
                "mapLevelIds", "mapLabels", "mapHubIndices", "mapRecommended", "mapPlayable",
                "spawnMarkers", "returnPoints"
                // The synced match state (phase, roster, votes, times…) is private run-time state:
                // not serialized, never written by CopyProxyToUdon, absent from the editor table.
            }, c);
            VersusLocalFlow flow = HubAssembler.FindOptional<VersusLocalFlow>();
            if (flow != null) HubAssembler.VerifyTable(flow, new[] { "match", "launcher", "levelSwitch" }, c);
            VersusBoardDisplay display = HubAssembler.FindOptional<VersusBoardDisplay>();
            if (display != null)
            {
                HubAssembler.VerifyTable(display, new[]
                {
                    "match", "statusText", "infoText", "rosterText", "mapTexts", "mapButtons",
                    "joinButton", "leaveButton", "startButton"
                }, c);
            }

            // Every button: the panel button contract (a raycast-target Image, VRC_UiShape canvas,
            // onClick = SendCustomEvent("Press") on its own behaviour) and its own variables.
            VersusBoardButton[] buttons = Object.FindObjectsOfType<VersusBoardButton>();
            int voteButtons = 0;
            for (int i = 0; i < buttons.Length; i++)
            {
                string problem = HubAssembler.PanelButtonProblem(buttons[i]);
                if (problem != null) c.Problems.Add("versus: button '" + buttons[i].name + "': " + problem);
                HubAssembler.VerifyTable(buttons[i], new[] { "match", "kind", "value" }, c);
                var so = new SerializedObject(buttons[i]);
                if (so.FindProperty("kind").intValue == VersusBoardButton.KindVote) voteButtons++;
            }
            int expected = 3 + (match.MapCount() > 0 ? match.MapCount() : 0);
            if (buttons.Length != expected)
                c.Problems.Add("versus: expected " + expected + " board buttons (join, give up, start, one per map), found "
                    + buttons.Length);
            GameObject board = GameObject.Find(BoardName);
            if (board != null)
            {
                string boardProblem = HubAssembler.BoardCanvasProblem(board);
                if (boardProblem != null) c.Problems.Add("versus: board canvas: " + boardProblem);
            }
            else c.Problems.Add("versus: the board '" + BoardName + "' is missing");
        }

        // The standing points of the way back, one empty child of the round object per roster cell
        // (rebuilt in place: the names are kept, the poses rewritten from the layout).
        private static Object[] BuildReturnPoints(VersusLayout layout, Transform center, Transform round,
            HubAssembler.Counters c)
        {
            var points = new Object[layout.ReturnPoints.Count];
            for (int slot = 0; slot < points.Length; slot++)
            {
                string name = ReturnPointPrefix + slot;
                Transform t = round.Find(name);
                if (t == null)
                {
                    var go = new GameObject(name);
                    Undo.RegisterCreatedObjectUndo(go, "Create " + name);
                    t = go.transform;
                    t.SetParent(round, false);
                    c.Created++;
                }
                t.position = center.position + layout.ReturnPoints[slot];
                t.rotation = Quaternion.Euler(0f, layout.ReturnYawDeg, 0f);
                points[slot] = t;
            }
            return points;
        }

        private static MapSource Find(List<MapSource> sources, string levelId)
        {
            for (int i = 0; i < sources.Count; i++)
            {
                if (sources[i].LevelId == levelId) return sources[i];
            }
            return null;
        }

        // ------------------------------------------------------------ the board ---

        private static void BuildBoard(Scene scene, VersusLayout layout, Transform center, VersusMatch match,
            List<string> labels, HubAssembler.Counters c)
        {
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(HubAssembler.PanelFontPath);
            if (font == null) c.Problems.Add("versus: no panel font asset at " + HubAssembler.PanelFontPath);

            // Root canvas (the same recipe as the hub's south panel: World Space, GraphicRaycaster,
            // VRCUiShape, a trigger BoxCollider as the hit box).
            Vector2 size = layout.CanvasPx;
            var rootGo = new GameObject(BoardName, typeof(RectTransform));
            rootGo.layer = 0;
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            Undo.RegisterCreatedObjectUndo(rootGo, "Create " + BoardName);
            c.Created++;
            var root = (RectTransform)rootGo.transform;
            root.sizeDelta = size;
            root.position = center.position + layout.CanvasCentre;
            root.rotation = layout.BoardRotation;
            root.localScale = Vector3.one * layout.CanvasMetresPerUnit;

            var canvas = rootGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var scaler = rootGo.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 1f;
            scaler.referencePixelsPerUnit = 100f;
            var raycaster = rootGo.AddComponent<GraphicRaycaster>();
            raycaster.ignoreReversedGraphics = true;
            var shape = rootGo.AddComponent<VRCUiShape>();
            var shapeSo = new SerializedObject(shape);
            SerializedProperty focus = shapeSo.FindProperty("AllowFocusView");
            if (focus != null)
            {
                focus.boolValue = true;
                shapeSo.ApplyModifiedPropertiesWithoutUndo();
            }
            var box = rootGo.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = Vector3.zero;
            box.size = new Vector3(size.x, size.y, 20f);

            // Plate: the board's paper (not a raycast target, so it never covers a button).
            var plate = Node(root, "Plate", size, 0f, 0f, size.x, size.y);
            var plateImage = plate.gameObject.AddComponent<Image>();
            plateImage.color = Paper;
            plateImage.raycastTarget = false;

            float f = layout.FontSize;
            const float m = 120f;
            float leftW = 2000f;

            TextMeshProUGUI status = MakeText(Node(root, "StatusText", size, m, m, leftW, 440f), font, f, Ink,
                TextAlignmentOptions.TopLeft, VersusStatusText.Title);
            TextMeshProUGUI info = MakeText(Node(root, "InfoText", size, m, 600f, leftW, 320f), font, f * 0.8f, Ink,
                TextAlignmentOptions.TopLeft, "");
            TextMeshProUGUI roster = MakeText(Node(root, "RosterText", size, 2300f, m, 1980f, 1280f), font, f * 0.8f,
                Ink, TextAlignmentOptions.TopLeft, "");
            roster.overflowMode = TextOverflowModes.Truncate;

            Button join = MakeBoardButton(root, size, "JoinButton", m, 1000f, 640f, 340f, VersusStatusText.JoinLabel,
                f * 1.3f, font, VersusBoardButton.KindJoin, 0, match, c);
            Button leave = MakeBoardButton(root, size, "LeaveButton", 800f, 1000f, 640f, 340f,
                VersusStatusText.LeaveLabel, f * 1.3f, font, VersusBoardButton.KindLeave, 0, match, c);
            Button start = MakeBoardButton(root, size, "StartButton", 1480f, 1000f, 640f, 340f,
                VersusStatusText.StartLabel, f * 1.3f, font, VersusBoardButton.KindStart, 0, match, c);

            var mapTexts = new List<Object>();
            var mapButtons = new List<Object>();
            for (int i = 0; i < labels.Count; i++)
            {
                float x = m + (i % 2) * 2100f;
                float y = 1500f + (i / 2) * 280f;
                TextMeshProUGUI label;
                Button b = MakeBoardButton(root, size, "MapButton" + i, x, y, 2000f, 240f, labels[i], f * 0.9f, font,
                    VersusBoardButton.KindVote, i, match, c, out label);
                mapButtons.Add(b);
                mapTexts.Add(label);
            }

            // The display behaviour on the canvas root.
            VersusBoardDisplay display = HubAssembler.AddUdon<VersusBoardDisplay>(rootGo, c);
            if (display == null) return;
            var so = new SerializedObject(display);
            HubAssembler.SetObject(so, "match", match, c);
            HubAssembler.SetObject(so, "statusText", status, c);
            HubAssembler.SetObject(so, "infoText", info, c);
            HubAssembler.SetObject(so, "rosterText", roster, c);
            HubAssembler.SetObjectArray(so, "mapTexts", mapTexts.ToArray(), c);
            HubAssembler.SetObjectArray(so, "mapButtons", mapButtons.ToArray(), c);
            HubAssembler.SetObject(so, "joinButton", join, c);
            HubAssembler.SetObject(so, "leaveButton", leave, c);
            HubAssembler.SetObject(so, "startButton", start, c);
            so.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(display);
        }

        // Top-left canvas rectangle (x, y down, w, h) -> centre-anchored RectTransform of a full-size canvas.
        private static RectTransform Node(Transform parent, string name, Vector2 canvas, float x, float y,
            float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 0;
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x + w / 2f - canvas.x / 2f, canvas.y / 2f - (y + h / 2f));
            return rt;
        }

        private static TextMeshProUGUI MakeText(RectTransform rt, TMP_FontAsset font, float size, Color color,
            TextAlignmentOptions align, string literal)
        {
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.font = font;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.enableAutoSizing = false;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Overflow;
            t.richText = false;
            t.raycastTarget = false;
            t.margin = Vector4.zero;
            t.text = literal;
            return t;
        }

        private static Button MakeBoardButton(RectTransform root, Vector2 canvas, string name, float x, float y,
            float w, float h, string label, float fontSize, TMP_FontAsset font, int kind, int value,
            VersusMatch match, HubAssembler.Counters c)
        {
            TextMeshProUGUI unused;
            return MakeBoardButton(root, canvas, name, x, y, w, h, label, fontSize, font, kind, value, match, c,
                out unused);
        }

        // A uGUI Button (raycast-target Image, no navigation) with a VersusBoardButton behaviour whose
        // persistent onClick is SendCustomEvent("Press"), and a centred label.
        private static Button MakeBoardButton(RectTransform root, Vector2 canvas, string name, float x, float y,
            float w, float h, string label, float fontSize, TMP_FontAsset font, int kind, int value,
            VersusMatch match, HubAssembler.Counters c, out TextMeshProUGUI labelText)
        {
            RectTransform rt = Node(root, name, canvas, x, y, w, h);
            var image = rt.gameObject.AddComponent<Image>();
            image.color = Color.white;
            image.raycastTarget = true;
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.transition = Selectable.Transition.ColorTint;
            bool vote = kind == VersusBoardButton.KindVote;
            button.colors = new ColorBlock
            {
                normalColor = vote ? Oat : Sage,
                highlightedColor = vote ? OatHover : SageHover,
                pressedColor = SagePressed,
                selectedColor = vote ? Oat : Sage,
                disabledColor = Disabled,
                colorMultiplier = 1f,
                fadeDuration = 0.08f,
            };

            RectTransform labelRt = Node(rt, "Label", new Vector2(w, h), 0f, 0f, w, h);
            labelText = MakeText(labelRt, font, fontSize, Ink, TextAlignmentOptions.Center, label);

            var proxy = HubAssembler.AddUdon<VersusBoardButton>(rt.gameObject, c);
            if (proxy == null) return button;
            var so = new SerializedObject(proxy);
            HubAssembler.SetObject(so, "match", match, c);
            HubAssembler.SetInt(so, "kind", kind, c);
            HubAssembler.SetInt(so, "value", value, c);
            so.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(proxy);

            UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(proxy);
            if (backing == null)
            {
                c.Problems.Add("versus: " + name + " has no backing UdonBehaviour to bind onClick to");
                return button;
            }
            button.onClick = new Button.ButtonClickedEvent();
            UnityEventTools.AddStringPersistentListener(button.onClick,
                new UnityAction<string>(backing.SendCustomEvent), HubAssembler.PressEvent);
            return button;
        }
    }
}
