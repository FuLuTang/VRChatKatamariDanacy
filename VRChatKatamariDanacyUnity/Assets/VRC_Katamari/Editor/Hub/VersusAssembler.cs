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
    /// (<see cref="VersusLayout"/>): the arbiter with the local flow (<c>VersusRound</c>, with the eight
    /// standing points of the way back), the signup and map-vote board on the west wall
    /// (<c>VersusBoard</c>) and the blackboard on the north wall (<c>VersusNorthBoard</c>). Nothing is
    /// placed by hand; both boards are destroyed and rebuilt on every run, the round object is kept.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The pictures are panel-design's 1204 final layouts (<c>.work/notes/reports/vs_panel_design.md</c>
    /// 1204-3 / 1204-4 / 1204-9), in canvas millimetres from the top-left like the hub's south panel. The
    /// west board is an interactable canvas (World Space, GraphicRaycaster, VRC_UiShape, a trigger
    /// BoxCollider): every button is a uGUI Button with a transparent raycast-target Image and one
    /// persistent onClick, <c>SendCustomEvent("Press")</c> on its own <c>VersusBoardButton</c>; the looks
    /// (card or dim card, tomato / oat / warn / grey button) are child skins that
    /// <c>VersusBoardDisplay</c> switches on and off. The north board is only looked at: no collider, no
    /// raycaster.
    /// </para>
    /// <para>
    /// Called by <see cref="AllMapsHubAssembler"/> after the hub is wired (it needs the launcher, the level
    /// switch and every island's spawn markers) and checked once the Udon variables are copied
    /// (<see cref="Verify"/>).
    /// </para>
    /// </remarks>
    internal static partial class VersusAssembler
    {
        public const string RoundName = "VersusRound";
        private const int MapRowCount = 8;
        public const string BoardName = "VersusBoard";
        public const string NorthBoardName = "VersusNorthBoard";
        public const string ReturnPointPrefix = "VersusReturnSpot_";

        private const string SpriteFolder = "Assets/VRC_Katamari/Art/Hub/Sprites/";
        private const string PanelSpriteFolder = "Assets/VRC_Katamari/Art/Hub/Panel/";

        // Palette of the 1204 final (vs.css).
        private static readonly Color Paper = Hex("#ECE3CF");
        private static readonly Color Plaster = Hex("#E4DED0");
        private static readonly Color Ink = Hex("#3D3F3B");
        private static readonly Color Sub = Hex("#6A645A");
        private static readonly Color Walnut = Hex("#6A4E36");
        private static readonly Color Tomato = Hex("#D9503C");
        private static readonly Color Gold = Hex("#E8C14C");
        private static readonly Color Amber = Hex("#B07A12");
        private static readonly Color Slate = Hex("#34362F");
        private static readonly Color Slate2 = Hex("#2A2C26");
        private static readonly Color Chalk = Hex("#E9E4D6");
        private static readonly Color Chalk2 = Hex("#A9A496");
        private static readonly Color Track = Hex("#DCD2BC");
        private static readonly Color TagOver = Hex("#F3D9A6");
        private static readonly Color TagOverInk = Hex("#6A3B1F");
        private static readonly Color Clear = new Color(1f, 1f, 1f, 0f);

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

        // What the building code shares: the font, the sprites, the problem list.
        private sealed class Kit
        {
            public HubAssembler.Counters C;
            public TMP_FontAsset Font;
            public readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();
            public readonly List<string> MissingSprites = new List<string>();

            public Sprite Sprite(string name)
            {
                Sprite s;
                if (Sprites.TryGetValue(name, out s)) return s;
                s = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteFolder + name + ".png");
                if (s == null) s = AssetDatabase.LoadAssetAtPath<Sprite>(PanelSpriteFolder + name + ".png");
                if (s == null && !MissingSprites.Contains(name)) MissingSprites.Add(name);
                Sprites[name] = s;
                return s;
            }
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

            // The ball diameter of a map row is the level's own start diameter (hub_levels.json).
            HubLevelCatalog.CatalogFile catalog;
            var catalogErrors = new List<string>();
            HubLevelCatalog.TryLoad(out catalog, catalogErrors);

            // ---- the maps ----
            var levelIds = new List<string>();
            var names = new List<string>();
            var hubIndices = new List<int>();
            var recommended = new List<int>();
            var diameters = new List<float>();
            var playable = new List<bool>();
            var mapSources = new List<MapSource>();
            var markers = new List<Object>();
            var thumbnails = new List<Color>();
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
                HubLevelCatalog.LevelEntry entry = HubLevelCatalog.FindLevel(catalog, spec.LevelId);
                float diameter = entry != null && entry.start != null ? entry.start.diameterM : 0f;
                levelIds.Add(spec.LevelId);
                mapSources.Add(source);
                names.Add(spec.Name);
                hubIndices.Add(source.HubIndex);
                recommended.Add(spec.RecommendedMax);
                diameters.Add(diameter);
                playable.Add(complete);
                thumbnails.Add(layout.Room.CardPreviewColor(spec.LevelId, true));
                lines.Add("versus: map " + spec.LevelId + " '" + spec.Name + "' hubIndex=" + source.HubIndex
                    + " recommendedMax=" + spec.RecommendedMax + " diameter=" + diameter + " m spawnMarkers="
                    + found + "/" + VersusSpawnMath.SlotCount + (complete ? "" : " (not playable)"));
            }
            if (levelIds.Count == 0)
            {
                c.Notes.Add("versus: no listed map is in this hub; the versus boards were not built");
                return;
            }

            // ---- the arbiter and the local flow ----
            Transform round = HubAssembler.EnsureChild(null, RoundName, c);
            round.position = center.position + layout.West.CanvasCentre;
            round.rotation = Quaternion.identity;
            round.localScale = Vector3.one;

            VersusMatch match = round.GetComponent<VersusMatch>();
            if (match == null) match = HubAssembler.AddUdon<VersusMatch>(round.gameObject, c);
            VersusLocalFlow flow = round.GetComponent<VersusLocalFlow>();
            if (flow == null) flow = HubAssembler.AddUdon<VersusLocalFlow>(round.gameObject, c);
            if (match == null || flow == null) return;

            var matchSo = new SerializedObject(match);
            HubAssembler.SetStringArray(matchSo, "mapLevelIds", levelIds.ToArray(), c);
            HubAssembler.SetStringArray(matchSo, "mapLabels", names.ToArray(), c);
            HubAssembler.SetFloatArray(matchSo, "mapDiameterM", diameters.ToArray(), c);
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

            // ---- the ball pool: the eight ball objects and the pool manager (B3) ----
            AssembleBalls(layout, match, flow, levelSwitch, hubIndices, scene, c, lines);

            // ---- the shared ledger, the bank zones and their beams (B4) ----
            AssembleLedger(layout, match, flow, levelSwitch, mapSources, hubIndices, round, c, lines);

            // ---- swallow, respawn and the in-field forfeit (B5 part A) ----
            AssembleSwallow(layout, match, flow, round, mapSources, c, lines);

            // ---- the two boards ----
            var kit = new Kit { C = c };
            kit.Font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(HubAssembler.PanelFontPath);
            if (kit.Font == null) c.Problems.Add("versus: no panel font asset at " + HubAssembler.PanelFontPath);

            // ---- the local spectator: its camera and RenderTexture; the boards below hold its buttons and picture (B6) ----
            VersusSpectate spectate = AssembleSpectate(layout, match, flow, levelSwitch, hubIndices, scene, c, lines);

            DestroyBoard(scene, BoardName, c);
            DestroyBoard(scene, NorthBoardName, c);
            BuildWestBoard(scene, kit, layout, center, match, names, thumbnails, spectate);
            BuildNorthBoard(scene, kit, layout, center, match, spectate);

            // ---- the result show in front of the north board (B5 part B) ----
            AssembleShow(scene, kit, layout, center, match, c, lines);
            if (kit.MissingSprites.Count > 0)
            {
                c.Problems.Add("versus: board sprites missing: " + string.Join(", ", kit.MissingSprites.ToArray())
                    + " (Art/Hub/Sprites and Art/Hub/Panel)");
            }

            HubAssembler.MarkDirty();
            lines.Add("versus: west board " + layout.West.Id + " " + layout.West.CanvasPx.x + "x" + layout.West.CanvasPx.y
                + " px, north board " + layout.North.Id + " " + layout.North.CanvasPx.x + "x" + layout.North.CanvasPx.y
                + " px, maps=" + levelIds.Count + ", 8 standing points, round object at " + round.position);
        }

        /// <summary>Checks the Udon variables and the button contract after CopyProxyToUdon.</summary>
        internal static void Verify(HubAssembler.Counters c)
        {
            VersusMatch match = HubAssembler.FindOptional<VersusMatch>();
            if (match == null) return;
            HubAssembler.VerifyTable(match, new[]
            {
                "mapLevelIds", "mapLabels", "mapDiameterM", "mapHubIndices", "mapRecommended", "mapPlayable",
                "spawnMarkers", "returnPoints", "ledger"
                // The synced match state (phase, roster, votes, scores, the last round…) is private
                // run-time state: UdonSharp exports no editor variable for it, so it is not checked here.
            }, c);
            VersusLocalFlow flow = HubAssembler.FindOptional<VersusLocalFlow>();
            if (flow != null) HubAssembler.VerifyTable(flow, new[] { "match", "launcher", "levelSwitch" }, c);
            VerifyBalls(match, c);
            VerifyLedger(match, c);
            VerifySwallow(match, c);
            VerifyShow(match, c);
            VerifySpectate(c);

            VersusBoardDisplay display = HubAssembler.FindOptional<VersusBoardDisplay>();
            if (display != null)
            {
                HubAssembler.VerifyTable(display, new[]
                {
                    "match", "slotColors", "leftTitle", "leftHint", "rowObjects", "rowSkinNormal", "rowSkinDim",
                    "rowFrame", "rowName", "rowDetail", "rowVotes", "rowMore", "rowTagBox", "rowTagBg",
                    "rowTagText", "rowTagLongBox", "rowTagLongText", "chipObjects", "chipImages", "chipNumbers",
                    "rowButtons", "rightTitle", "signupGroup", "noteText", "plainStatus", "headText", "subText",
                    "countdownGroup", "bigNumber", "countLine1", "countLine2", "countLine3", "barGroup", "barFill",
                    "barFillImage", "hintText", "slotObjects", "slotButtons", "slotLabels", "slotSkins",
                    "rosterGroup", "rosterHeader", "rosterRowBg", "rosterDot", "rosterNumber", "rosterName", "rosterTag",
                    "spectate", "spectateGroup", "spectateClock", "spectateOpenLabel", "spectateNote", "controlFrame",
                    "controlDim", "followObjects", "followDot", "followNumber", "followName", "followFrame", "followDim"
                }, c);
            }
            VersusNorthDisplay north = HubAssembler.FindOptional<VersusNorthDisplay>();
            if (north != null)
            {
                HubAssembler.VerifyTable(north, new[]
                {
                    "match", "slotColors", "idleGroup", "lastGroup", "playGroup", "showGroup", "spectate", "hintGroup",
                    "viewGroup", "viewLabel", "lastTitle", "lastAgo", "lastRows",
                    "lastDot", "lastDotNumber", "lastRank", "lastName", "lastScore", "awardTier", "awardItem",
                    "awardWinners", "playClock", "playFooter", "playRows", "playDot", "playDotNumber", "playName",
                    "playScore"
                }, c);
            }

            // Every button: the panel button contract (a raycast-target Image, VRC_UiShape canvas,
            // onClick = SendCustomEvent("Press") on its own behaviour) and its own variables.
            // Inactive ones too: the slots and the spectator view are hidden outside their phase.
            VersusBoardButton[] buttons = Object.FindObjectsOfType<VersusBoardButton>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                string problem = HubAssembler.PanelButtonProblem(buttons[i]);
                if (problem != null) c.Problems.Add("versus: button '" + buttons[i].name + "': " + problem);
                HubAssembler.VerifyTable(buttons[i], new[] { "match", "display", "spectate", "kind", "value" }, c);
            }
            // Eight map rows (the board always has eight; rows past the map list stay hidden), the two
            // signup slots, three spectator controls, eight follow-who buttons.
            int expected = MapRowCount + 2 + 3 + 8;
            if (buttons.Length != expected)
                c.Problems.Add("versus: expected " + expected + " board buttons (8 map rows, 2 slots, 3 spectator"
                    + " controls, 8 follow buttons), found " + buttons.Length);

            GameObject board = GameObject.Find(BoardName);
            if (board == null) c.Problems.Add("versus: the board '" + BoardName + "' is missing");
            else
            {
                string boardProblem = HubAssembler.BoardCanvasProblem(board);
                if (boardProblem != null) c.Problems.Add("versus: west board canvas: " + boardProblem);
            }
            GameObject northBoard = GameObject.Find(NorthBoardName);
            if (northBoard == null) c.Problems.Add("versus: the board '" + NorthBoardName + "' is missing");
            else
            {
                foreach (TMP_Text text in northBoard.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (text.raycastTarget) c.Problems.Add("versus: north board text '" + text.name + "' is a raycast target");
                    if (text.font == null) c.Problems.Add("versus: north board text '" + text.name + "' has no font asset");
                }
            }
        }

        private static MapSource Find(List<MapSource> sources, string levelId)
        {
            for (int i = 0; i < sources.Count; i++)
            {
                if (sources[i].LevelId == levelId) return sources[i];
            }
            return null;
        }

        private static void DestroyBoard(Scene scene, string name, HubAssembler.Counters c)
        {
            Transform old = HubAssembler.FindRoot(scene, name);
            if (old == null) return;
            Undo.DestroyObjectImmediate(old.gameObject);
            c.Changed++;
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

        // ------------------------------------------------------------ UI building blocks ---

        // A rectangle in canvas millimetres from the parent's top-left corner (y down).
        private static RectTransform Node(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 0;
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        private static Image Pic(Kit kit, Transform parent, string name, float x, float y, float w, float h,
            string sprite, Color color, bool raycast)
        {
            RectTransform rt = Node(parent, name, x, y, w, h);
            var image = rt.gameObject.AddComponent<Image>();
            if (sprite != null)
            {
                image.sprite = kit.Sprite(sprite);
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 1f;
            }
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private static TextMeshProUGUI Label(Kit kit, Transform parent, string name, float x, float y, float w, float h,
            float size, Color color, TextAlignmentOptions align, string literal)
        {
            RectTransform rt = Node(parent, name, x, y, w, h);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.font = kit.Font;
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

        // A uGUI Button: a transparent raycast-target Image (the hit box), no navigation, and a
        // VersusBoardButton behaviour whose persistent onClick is SendCustomEvent("Press").
        private static Button PressArea(Kit kit, RectTransform rt, VersusMatch match, VersusBoardDisplay display,
            int kind, int value, VersusSpectate spectate = null)
        {
            var image = rt.gameObject.AddComponent<Image>();
            image.color = Clear;
            image.raycastTarget = true;
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.transition = Selectable.Transition.None;

            var proxy = HubAssembler.AddUdon<VersusBoardButton>(rt.gameObject, kit.C);
            if (proxy == null) return button;
            var so = new SerializedObject(proxy);
            HubAssembler.SetObject(so, "match", match, kit.C);
            HubAssembler.SetObject(so, "display", display, kit.C);
            HubAssembler.SetObject(so, "spectate", spectate, kit.C);
            HubAssembler.SetInt(so, "kind", kind, kit.C);
            HubAssembler.SetInt(so, "value", value, kit.C);
            so.ApplyModifiedPropertiesWithoutUndo();
            kit.C.Proxies.Add(proxy);

            UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(proxy);
            if (backing == null)
            {
                kit.C.Problems.Add("versus: " + rt.name + " has no backing UdonBehaviour to bind onClick to");
                return button;
            }
            button.onClick = new Button.ButtonClickedEvent();
            UnityEventTools.AddStringPersistentListener(button.onClick,
                new UnityAction<string>(backing.SendCustomEvent), HubAssembler.PressEvent);
            return button;
        }

        private static RectTransform BoardRoot(Scene scene, Kit kit, string name, VersusLayout.BoardSpec spec,
            Transform center, float metresPerUnit, bool interactive)
        {
            var rootGo = new GameObject(name, typeof(RectTransform));
            rootGo.layer = 0;
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            Undo.RegisterCreatedObjectUndo(rootGo, "Create " + name);
            kit.C.Created++;
            var root = (RectTransform)rootGo.transform;
            root.sizeDelta = spec.CanvasPx;
            root.position = center.position + spec.CanvasCentre;
            root.rotation = spec.Rotation;
            root.localScale = Vector3.one * metresPerUnit;

            var canvas = rootGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var scaler = rootGo.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 1f;
            scaler.referencePixelsPerUnit = 100f;
            if (!interactive) return root;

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
            box.size = new Vector3(spec.CanvasPx.x, spec.CanvasPx.y, 20f);
            return root;
        }

        private static void SetColorArray(SerializedObject so, string field, List<Color> values, HubAssembler.Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                HubAssembler.Missing(so, field, c);
                return;
            }
            property.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++) property.GetArrayElementAtIndex(i).colorValue = values[i];
            c.Changed++;
        }

        // ------------------------------------------------------------ the west board ---

        private static void BuildWestBoard(Scene scene, Kit kit, VersusLayout layout, Transform center,
            VersusMatch match, List<string> names, List<Color> thumbnails, VersusSpectate spectate)
        {
            RectTransform root = BoardRoot(scene, kit, BoardName, layout.West, center, layout.CanvasMetresPerUnit, true);
            var display = HubAssembler.AddUdon<VersusBoardDisplay>(root.gameObject, kit.C);
            if (display == null) return;

            Pic(kit, root, "Plate", 0f, 0f, 4400f, 2500f, null, Plaster, false);

            // ---- left column: the map vote ----
            Pic(kit, root, "TitleBand", 80f, 40f, 2520f, 200f, "HubRounded", Walnut, false);
            TextMeshProUGUI leftTitle = Label(kit, root, "LeftTitle", 80f, 40f, 2520f, 200f, 140f, Paper,
                TextAlignmentOptions.Midline, VersusStatusText.TitleVote);
            TextMeshProUGUI leftHint = Label(kit, root, "LeftHint", 100f, 270f, 2500f, 76f, 76f, Sub,
                TextAlignmentOptions.MidlineLeft, "");

            int rows = MapRowCount;
            var rowObjects = new List<Object>();
            var rowSkinNormal = new List<Object>();
            var rowSkinDim = new List<Object>();
            var rowFrame = new List<Object>();
            var rowName = new List<Object>();
            var rowDetail = new List<Object>();
            var rowVotes = new List<Object>();
            var rowMore = new List<Object>();
            var rowTagBox = new List<Object>();
            var rowTagBg = new List<Object>();
            var rowTagText = new List<Object>();
            var rowTagLongBox = new List<Object>();
            var rowTagLongText = new List<Object>();
            var chipObjects = new List<Object>();
            var chipImages = new List<Object>();
            var chipNumbers = new List<Object>();
            var rowButtons = new List<Object>();
            for (int i = 0; i < rows; i++)
            {
                RectTransform row = Node(root, "MapRow" + i, 80f, 400f + 250f * i, 2520f, 200f);
                Image frame = Pic(kit, row, "Frame", -22f, -22f, 2564f, 244f, "HubRounded", Gold, false);
                Image skin = Pic(kit, row, "Card", 0f, 0f, 2520f, 200f, "HubCard_Normal", Color.white, false);
                Image skinDim = Pic(kit, row, "CardDim", 0f, 0f, 2520f, 200f, "HubCard_Disabled", Color.white, false);
                bool listed = i < names.Count;
                Color thumb = listed ? thumbnails[i] : Chalk2;
                Pic(kit, row, "Thumb", 14f, 14f, 300f, 172f, "HubRounded", thumb, false);
                // The 200 mm row: the name's glyphs sit in 25-95, the detail's in 114-160, 40 mm clear of the
                // bottom edge (the 66 mm text's line box is taller than its 66 mm rect, so the rect is
                // placed by where the glyphs land, not by the design's pixel boxes).
                TextMeshProUGUI nameText = Label(kit, row, "Name", 350f, 8f, 860f, 100f, 96f, Ink,
                    TextAlignmentOptions.MidlineLeft, listed ? names[i] : "");
                TextMeshProUGUI detail = Label(kit, row, "Detail", 350f, 104f, 900f, 66f, 66f, Sub,
                    TextAlignmentOptions.MidlineLeft, "");
                for (int k = 0; k < VersusBoardMath.MaxChips; k++)
                {
                    RectTransform chip = Node(row, "Chip" + k, 1240f + 112f * k, 47f, 106f, 106f);
                    var chipImage = chip.gameObject.AddComponent<Image>();
                    chipImage.sprite = kit.Sprite("HubRounded");
                    chipImage.type = Image.Type.Sliced;
                    chipImage.raycastTarget = false;
                    TextMeshProUGUI chipNumber = Label(kit, chip, "Number", 0f, 0f, 106f, 106f, 66f, Color.white,
                        TextAlignmentOptions.Midline, "");
                    chipObjects.Add(chip.gameObject);
                    chipImages.Add(chipImage);
                    chipNumbers.Add(chipNumber);
                }
                TextMeshProUGUI more = Label(kit, row, "More", 1800f, 60f, 100f, 66f, 66f, Sub,
                    TextAlignmentOptions.MidlineLeft, "");
                TextMeshProUGUI votes = Label(kit, row, "Votes", 1890f, 52f, 230f, 90f, 90f, Ink,
                    TextAlignmentOptions.MidlineRight, "");

                RectTransform tag = Node(row, "Tag", 2140f, 45f, 350f, 110f);
                Image tagBg = Pic(kit, tag, "Bg", 0f, 0f, 350f, 110f, "HubRounded", Walnut, false);
                TextMeshProUGUI tagText = Label(kit, tag, "Text", 0f, 0f, 350f, 110f, 76f, Paper,
                    TextAlignmentOptions.Midline, "");
                RectTransform tagLong = Node(row, "TagLong", 1260f, 45f, 1230f, 110f);
                Pic(kit, tagLong, "Bg", 0f, 0f, 1230f, 110f, "HubRounded", TagOver, false);
                TextMeshProUGUI tagLongText = Label(kit, tagLong, "Text", 0f, 0f, 1230f, 110f, 70f, TagOverInk,
                    TextAlignmentOptions.Midline, "");

                Button rowButton = PressArea(kit, row, match, display, VersusBoardButton.KindVote, i, spectate);
                rowObjects.Add(row.gameObject);
                rowSkinNormal.Add(skin.gameObject);
                rowSkinDim.Add(skinDim.gameObject);
                rowFrame.Add(frame.gameObject);
                rowName.Add(nameText);
                rowDetail.Add(detail);
                rowVotes.Add(votes);
                rowMore.Add(more);
                rowTagBox.Add(tag.gameObject);
                rowTagBg.Add(tagBg);
                rowTagText.Add(tagText);
                rowTagLongBox.Add(tagLong.gameObject);
                rowTagLongText.Add(tagLongText);
                rowButtons.Add(rowButton);
                frame.gameObject.SetActive(false);
                skinDim.gameObject.SetActive(false);
                tag.gameObject.SetActive(false);
                tagLong.gameObject.SetActive(false);
                row.gameObject.SetActive(listed);
            }

            // ---- right column ----
            const float panelX = 2700f;
            const float panelW = 1620f;
            const float x0 = panelX + 60f;
            const float w0 = panelW - 120f;
            Pic(kit, root, "SidePanel", panelX, 40f, panelW, 2420f, "HubRounded", Paper, false);
            TextMeshProUGUI rightTitle = Label(kit, root, "RightTitle", x0, 80f, w0, 120f, 110f, Walnut,
                TextAlignmentOptions.MidlineLeft, VersusStatusText.TitleSignup);

            // The signup group: status area, countdown, bar, the two button slots, the hint line.
            RectTransform signup = Node(root, "Signup", 0f, 0f, 4400f, 2500f);
            TextMeshProUGUI note = Label(kit, signup, "Note", x0, 215f, w0, 66f, 66f, Sub,
                TextAlignmentOptions.MidlineLeft, "");
            RectTransform plain = Node(signup, "PlainStatus", 0f, 0f, 4400f, 2500f);
            TextMeshProUGUI head = Label(kit, plain, "Head", x0, 275f, w0, 150f, 130f, Ink,
                TextAlignmentOptions.MidlineLeft, "");
            TextMeshProUGUI sub = Label(kit, plain, "Sub", x0, 440f, w0, 66f, 66f, Sub,
                TextAlignmentOptions.MidlineLeft, "");
            RectTransform count = Node(signup, "Countdown", 0f, 0f, 4400f, 2500f);
            TextMeshProUGUI bigNumber = Label(kit, count, "BigNumber", x0, 220f, 520f, 300f, 300f, Ink,
                TextAlignmentOptions.MidlineLeft, "");
            TextMeshProUGUI line1 = Label(kit, count, "Line1", x0 + 460f, 240f, w0 - 460f, 90f, 90f, Ink,
                TextAlignmentOptions.MidlineLeft, "");
            TextMeshProUGUI line2 = Label(kit, count, "Line2", x0 + 460f, 350f, w0 - 460f, 66f, 66f, Sub,
                TextAlignmentOptions.MidlineLeft, "");
            TextMeshProUGUI line3 = Label(kit, count, "Line3", x0 + 460f, 430f, w0 - 460f, 66f, 66f, Amber,
                TextAlignmentOptions.MidlineLeft, "");
            RectTransform bar = Node(signup, "Bar", 0f, 0f, 4400f, 2500f);
            Pic(kit, bar, "Track", x0, 560f, w0, 50f, "HubRounded", Track, false);
            Image fill = Pic(kit, bar, "Fill", x0, 560f, w0, 50f, "HubRounded", Gold, false);
            Pic(kit, bar, "LockTick", x0 + w0 * VersusBoardMath.BarLockTick() - 6f, 540f, 12f, 90f, null, Ink, false);
            TextMeshProUGUI hint = Label(kit, signup, "Hint", x0, 650f, w0, 70f, 70f, Sub,
                TextAlignmentOptions.MidlineLeft, "");

            var slotObjects = new List<Object>();
            var slotButtons = new List<Object>();
            var slotLabels = new List<Object>();
            var slotSkins = new List<Object>();
            string[] skinSprites = { "HubButtonGo_Normal", "HubButtonPlain_Normal", "HubButtonWarn_Normal", "HubButtonPlain_Disabled" };
            float[] slotY = { 540f, 790f };
            float[] slotH = { 200f, 190f };
            for (int s = 0; s < 2; s++)
            {
                RectTransform slot = Node(signup, s == 0 ? "MainSlot" : "SecondSlot", x0, slotY[s], w0, slotH[s]);
                for (int k = 0; k < 4; k++)
                {
                    Image skin = Pic(kit, slot, "Skin" + k, 0f, 0f, w0, slotH[s], skinSprites[k], Color.white, false);
                    slotSkins.Add(skin.gameObject);
                }
                TextMeshProUGUI label = Label(kit, slot, "Label", 0f, 0f, w0, slotH[s], s == 0 ? 100f : 90f, Ink,
                    TextAlignmentOptions.Midline, "");
                Button button = PressArea(kit, slot, match, display, VersusBoardButton.KindSlot, s, spectate);
                slotObjects.Add(slot.gameObject);
                slotButtons.Add(button);
                slotLabels.Add(label);
            }

            // The roster list.
            RectTransform rosterGroup = Node(root, "RosterList", 0f, 0f, 4400f, 2500f);
            TextMeshProUGUI rosterHeader = Label(kit, rosterGroup, "RosterHeader", x0, 1080f, w0, 76f, 70f, Sub,
                TextAlignmentOptions.MidlineLeft, "");
            var rosterRowBg = new List<Object>();
            var rosterDot = new List<Object>();
            var rosterNumber = new List<Object>();
            var rosterName = new List<Object>();
            var rosterTag = new List<Object>();
            for (int i = 0; i < 8; i++)
            {
                float y = 1190f + 160f * i;
                RectTransform rowNode = Node(rosterGroup, "Roster" + i, 0f, 0f, 4400f, 2500f);
                Image bg = Pic(kit, rowNode, "Mine", x0 - 20f, y - 14f, w0 + 40f, 146f, "HubRounded",
                    new Color(Gold.r, Gold.g, Gold.b, 0.28f), false);
                bg.enabled = false;
                Image dot = Pic(kit, rowNode, "Dot", x0, y, 90f, 90f, "HubRounded", Color.white, false);
                TextMeshProUGUI number = Label(kit, rowNode, "Number", x0, y, 90f, 90f, 60f, Color.white,
                    TextAlignmentOptions.Midline, "");
                TextMeshProUGUI nameText = Label(kit, rowNode, "Name", x0 + 120f, y + 6f, 1100f, 80f, 90f, Ink,
                    TextAlignmentOptions.MidlineLeft, "");
                TextMeshProUGUI you = Label(kit, rowNode, "You", x0 + w0 - 200f, y + 6f, 200f, 76f, 76f, Walnut,
                    TextAlignmentOptions.MidlineRight, "");
                rosterRowBg.Add(bg);
                rosterDot.Add(dot);
                rosterNumber.Add(number);
                rosterName.Add(nameText);
                rosterTag.Add(you);
            }

            // The spectator remote: the open / stop button, bird's-eye and follow, then the eight follow-who buttons. A gold
            // frame behind the control that is on; a grey skin over a control that cannot be pressed now.
            RectTransform remote = Node(root, "Spectate", 0f, 0f, 4400f, 2500f);
            TextMeshProUGUI clock = Label(kit, remote, "Clock", x0, 230f, w0, 76f, 76f, Ink,
                TextAlignmentOptions.MidlineLeft, "");
            var controlFrame = new List<Object>();
            var controlDim = new List<Object>();
            GameObject frameObject;
            GameObject dimObject;
            TextMeshProUGUI openLabel;
            TextMeshProUGUI unusedLabel;
            SpectateControl(kit, remote, match, display, spectate, "OpenButton", x0, 360f, w0, 190f,
                VersusStatusText.SpectateOpen, VersusBoardButton.KindSpectateOpen, 0, out frameObject, out dimObject, out openLabel);
            controlFrame.Add(frameObject);
            controlDim.Add(dimObject);
            SpectateControl(kit, remote, match, display, spectate, "BirdButton", x0, 600f, (w0 - 40f) / 2f, 180f,
                VersusStatusText.SpectateBird, VersusBoardButton.KindSpectateBird, 0, out frameObject, out dimObject, out unusedLabel);
            controlFrame.Add(frameObject);
            controlDim.Add(dimObject);
            SpectateControl(kit, remote, match, display, spectate, "FollowButton", x0 + (w0 + 40f) / 2f, 600f, (w0 - 40f) / 2f,
                180f, VersusStatusText.SpectateFollow, VersusBoardButton.KindSpectateFollow, 0, out frameObject, out dimObject, out unusedLabel);
            controlFrame.Add(frameObject);
            controlDim.Add(dimObject);
            Label(kit, remote, "FollowWho", x0, 830f, w0, 76f, 76f, Sub, TextAlignmentOptions.MidlineLeft,
                VersusStatusText.SpectateFollowWho);
            var followObjects = new List<Object>();
            var followDot = new List<Object>();
            var followNumber = new List<Object>();
            var followName = new List<Object>();
            var followFrame = new List<Object>();
            var followDim = new List<Object>();
            float bw = (w0 - 40f) / 2f;
            for (int j = 0; j < 8; j++)
            {
                RectTransform follow = Node(remote, "Follow" + j, x0 + (j % 2) * (bw + 40f), 940f + (j / 2) * 210f, bw, 170f);
                Image frame = Pic(kit, follow, "Frame", -SpectateFrameMm, -SpectateFrameMm, bw + 2f * SpectateFrameMm,
                    170f + 2f * SpectateFrameMm, "HubRounded", Gold, false);
                Pic(kit, follow, "Skin", 0f, 0f, bw, 170f, "HubButtonPlain_Normal", Color.white, false);
                Image dot = Pic(kit, follow, "Dot", 24f, 25f, 120f, 120f, "HubRounded", Color.white, false);
                TextMeshProUGUI number = Label(kit, follow, "Number", 24f, 25f, 120f, 120f, 72f, Color.white,
                    TextAlignmentOptions.Midline, "");
                TextMeshProUGUI who = Label(kit, follow, "Name", 170f, 44f, bw - 190f, 76f, 76f, Ink,
                    TextAlignmentOptions.MidlineLeft, "");
                Image dim = Pic(kit, follow, "SkinDim", 0f, 0f, bw, 170f, "HubButtonPlain_Disabled", new Color(1f, 1f, 1f, 0.75f), false);
                PressArea(kit, follow, match, display, VersusBoardButton.KindFollowWho, j, spectate);
                followObjects.Add(follow.gameObject);
                followDot.Add(dot);
                followNumber.Add(number);
                followName.Add(who);
                followFrame.Add(frame.gameObject);
                followDim.Add(dim.gameObject);
            }
            TextMeshProUGUI spectateNote = Label(kit, remote, "OnBoard", x0, 2340f, w0, 66f, 66f, Sub, TextAlignmentOptions.MidlineLeft,
                VersusStatusText.SpectateOnBoard);
            remote.gameObject.SetActive(false);

            // ---- the display behaviour ----
            var so = new SerializedObject(display);
            HubAssembler.SetObject(so, "match", match, kit.C);
            SetColorArray(so, "slotColors", layout.SlotColors, kit.C);
            HubAssembler.SetObject(so, "leftTitle", leftTitle, kit.C);
            HubAssembler.SetObject(so, "leftHint", leftHint, kit.C);
            HubAssembler.SetObjectArray(so, "rowObjects", rowObjects.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowSkinNormal", rowSkinNormal.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowSkinDim", rowSkinDim.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowFrame", rowFrame.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowName", rowName.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowDetail", rowDetail.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowVotes", rowVotes.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowMore", rowMore.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowTagBox", rowTagBox.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowTagBg", rowTagBg.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowTagText", rowTagText.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowTagLongBox", rowTagLongBox.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowTagLongText", rowTagLongText.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "chipObjects", chipObjects.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "chipImages", chipImages.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "chipNumbers", chipNumbers.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rowButtons", rowButtons.ToArray(), kit.C);
            HubAssembler.SetObject(so, "rightTitle", rightTitle, kit.C);
            HubAssembler.SetObject(so, "signupGroup", signup.gameObject, kit.C);
            HubAssembler.SetObject(so, "noteText", note, kit.C);
            HubAssembler.SetObject(so, "plainStatus", plain.gameObject, kit.C);
            HubAssembler.SetObject(so, "headText", head, kit.C);
            HubAssembler.SetObject(so, "subText", sub, kit.C);
            HubAssembler.SetObject(so, "countdownGroup", count.gameObject, kit.C);
            HubAssembler.SetObject(so, "bigNumber", bigNumber, kit.C);
            HubAssembler.SetObject(so, "countLine1", line1, kit.C);
            HubAssembler.SetObject(so, "countLine2", line2, kit.C);
            HubAssembler.SetObject(so, "countLine3", line3, kit.C);
            HubAssembler.SetObject(so, "barGroup", bar.gameObject, kit.C);
            HubAssembler.SetObject(so, "barFill", fill.rectTransform, kit.C);
            HubAssembler.SetObject(so, "barFillImage", fill, kit.C);
            HubAssembler.SetFloat(so, "barWidth", w0, kit.C);
            HubAssembler.SetObject(so, "hintText", hint, kit.C);
            HubAssembler.SetObjectArray(so, "slotObjects", slotObjects.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "slotButtons", slotButtons.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "slotLabels", slotLabels.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "slotSkins", slotSkins.ToArray(), kit.C);
            HubAssembler.SetObject(so, "rosterGroup", rosterGroup.gameObject, kit.C);
            HubAssembler.SetObject(so, "rosterHeader", rosterHeader, kit.C);
            HubAssembler.SetObjectArray(so, "rosterRowBg", rosterRowBg.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rosterDot", rosterDot.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rosterNumber", rosterNumber.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rosterName", rosterName.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "rosterTag", rosterTag.ToArray(), kit.C);
            HubAssembler.SetObject(so, "spectate", spectate, kit.C);
            HubAssembler.SetObject(so, "spectateGroup", remote.gameObject, kit.C);
            HubAssembler.SetObject(so, "spectateClock", clock, kit.C);
            HubAssembler.SetObject(so, "spectateOpenLabel", openLabel, kit.C);
            HubAssembler.SetObject(so, "spectateNote", spectateNote, kit.C);
            HubAssembler.SetObjectArray(so, "controlFrame", controlFrame.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "controlDim", controlDim.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "followFrame", followFrame.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "followDim", followDim.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "followObjects", followObjects.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "followDot", followDot.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "followNumber", followNumber.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "followName", followName.ToArray(), kit.C);
            so.ApplyModifiedPropertiesWithoutUndo();
            kit.C.Proxies.Add(display);
        }

        // Extra reach of the gold "on" frame behind a control, canvas millimetres (the gap between controls is 40).
        private const float SpectateFrameMm = 16f;

        // A spectator control: the gold frame behind, the card, a grey card over it, the label, the press area.
        private static void SpectateControl(Kit kit, Transform parent, VersusMatch match, VersusBoardDisplay display,
            VersusSpectate spectate, string name, float x, float y, float w, float h, string label, int kind, int value,
            out GameObject frame, out GameObject dim, out TextMeshProUGUI labelText)
        {
            RectTransform rt = Node(parent, name, x, y, w, h);
            Image frameImage = Pic(kit, rt, "Frame", -SpectateFrameMm, -SpectateFrameMm, w + 2f * SpectateFrameMm,
                h + 2f * SpectateFrameMm, "HubRounded", Gold, false);
            Pic(kit, rt, "Skin", 0f, 0f, w, h, "HubButtonPlain_Normal", Color.white, false);
            labelText = Label(kit, rt, "Label", 0f, 0f, w, h, 84f, Ink, TextAlignmentOptions.Midline, label);
            Image dimImage = Pic(kit, rt, "SkinDim", 0f, 0f, w, h, "HubButtonPlain_Disabled", new Color(1f, 1f, 1f, 0.75f), false);
            PressArea(kit, rt, match, display, kind, value, spectate);
            frame = frameImage.gameObject;
            dim = dimImage.gameObject;
        }

        // ------------------------------------------------------------ the north board ---

        private static void BuildNorthBoard(Scene scene, Kit kit, VersusLayout layout, Transform center,
            VersusMatch match, VersusSpectate spectate)
        {
            RectTransform root = BoardRoot(scene, kit, NorthBoardName, layout.North, center, layout.CanvasMetresPerUnit, false);
            var display = HubAssembler.AddUdon<VersusNorthDisplay>(root.gameObject, kit.C);
            if (display == null) return;
            TextAlignmentOptions d = TextAlignmentOptions.Midline;

            Pic(kit, root, "Plate", 0f, 0f, 4000f, 2250f, null, Slate, false);

            // Nothing yet: the hint to join.
            RectTransform idle = Node(root, "Idle", 0f, 0f, 4000f, 2250f);
            Label(kit, idle, "Title", 0f, 700f, 4000f, 200f, 200f, Chalk, d, VersusStatusText.NorthIdleTitle);
            Label(kit, idle, "Hint", 0f, 1000f, 4000f, 130f, 130f, Chalk2, d, VersusStatusText.NorthIdleHint);

            // The last round: ranking and the three bonuses.
            RectTransform last = Node(root, "Last", 0f, 0f, 4000f, 2250f);
            TextMeshProUGUI lastTitle = Label(kit, last, "Title", 160f, 100f, 2600f, 160f, 160f, Chalk,
                TextAlignmentOptions.MidlineLeft, "");
            TextMeshProUGUI lastAgo = Label(kit, last, "Ago", 2800f, 140f, 1040f, 90f, 90f, Chalk2,
                TextAlignmentOptions.MidlineRight, "");
            var lastRows = new List<Object>();
            var lastDot = new List<Object>();
            var lastDotNumber = new List<Object>();
            var lastRank = new List<Object>();
            var lastName = new List<Object>();
            var lastScore = new List<Object>();
            for (int r = 0; r < 8; r++)
            {
                RectTransform row = Node(last, "Row" + r, 160f, 340f + 220f * r, 3240f, 150f);
                TextMeshProUGUI rank = Label(kit, row, "Rank", 0f, 0f, 200f, 150f, 150f, Chalk, TextAlignmentOptions.Midline, "");
                Image dot = Pic(kit, row, "Dot", 240f, 5f, 140f, 140f, "HubRounded", Color.white, false);
                TextMeshProUGUI number = Label(kit, row, "Number", 240f, 5f, 140f, 140f, 84f, Color.white, d, "");
                TextMeshProUGUI nameText = Label(kit, row, "Name", 440f, 4f, 1900f, 130f, 130f, Chalk,
                    TextAlignmentOptions.MidlineLeft, "");
                TextMeshProUGUI score = Label(kit, row, "Score", 2340f, 4f, 900f, 130f, 130f, Chalk2,
                    TextAlignmentOptions.MidlineRight, "");
                lastRows.Add(row);
                lastDot.Add(dot);
                lastDotNumber.Add(number);
                lastRank.Add(rank);
                lastName.Add(nameText);
                lastScore.Add(score);
            }
            Pic(kit, last, "Divider", 160f, 1490f, 3680f, 6f, null, Hex("#4A4C43"), false);
            var awardTier = new List<Object>();
            var awardItem = new List<Object>();
            var awardWinners = new List<Object>();
            for (int k = 0; k < 3; k++)
            {
                float y = 1550f + 150f * k;
                awardTier.Add(Label(kit, last, "Tier" + k, 160f, y, 800f, 100f, 100f, Gold, TextAlignmentOptions.MidlineLeft, ""));
                awardItem.Add(Label(kit, last, "Item" + k, 1000f, y, 1100f, 100f, 100f, Chalk2, TextAlignmentOptions.MidlineLeft, ""));
                awardWinners.Add(Label(kit, last, "Winners" + k, 2150f, y, 1700f, 100f, 100f, Chalk, TextAlignmentOptions.MidlineLeft, ""));
            }
            last.gameObject.SetActive(false);

            // The running match: on the left the spectator picture when this client watches (state 3) or a hint (state 4),
            // clock and ranking on the right.
            RectTransform play = Node(root, "Play", 0f, 0f, 4000f, 2250f);
            Pic(kit, play, "ViewBox", 120f, 120f, 2600f, 1860f, "HubRounded", Slate2, false);
            RectTransform hint = Node(play, "Hint", 0f, 0f, 4000f, 2250f);
            Label(kit, hint, "Title", 120f, 640f, 2600f, 150f, 150f, Chalk, d, VersusStatusText.NorthPlayTitle);
            Label(kit, hint, "Hint1", 120f, 880f, 2600f, 100f, 100f, Chalk2, d, VersusStatusText.NorthPlayHint1);
            Label(kit, hint, "Hint2", 120f, 1010f, 2600f, 100f, 100f, Chalk2, d, VersusStatusText.NorthPlayHint2);
            Label(kit, hint, "Footer", 120f, 2040f, 2600f, 100f, 100f, Chalk2, TextAlignmentOptions.MidlineLeft,
                VersusStatusText.NorthPlayFooter);

            // The picture: a RawImage of the spectator camera's RenderTexture, centred in the 2600 x 1860 area at the
            // texture's ratio; the view label in its top-left corner; the eight player markers over it (bird's-eye only).
            RectTransform view = Node(play, "View", 0f, 0f, 4000f, 2250f);
            float pictureW = layout.Spectate.PictureWidthMm;
            float pictureH = layout.Spectate.PictureHeightMm;
            RectTransform picture = Node(view, "Picture", 120f, 120f + (1860f - pictureH) * 0.5f, pictureW, pictureH);
            var raw = picture.gameObject.AddComponent<RawImage>();
            raw.texture = AssetDatabase.LoadAssetAtPath<RenderTexture>(RenderTexturePath);
            raw.color = Color.white;
            raw.raycastTarget = false;
            Pic(kit, picture, "LabelBack", 30f, 30f, 1500f, 130f, "HubRounded", new Color(Slate2.r, Slate2.g, Slate2.b, 0.7f), false);
            TextMeshProUGUI viewLabel = Label(kit, picture, "ViewLabel", 70f, 30f, 1420f, 130f, 96f, Chalk,
                TextAlignmentOptions.MidlineLeft, "");
            RectTransform markerGroup = Node(picture, "Markers", 0f, 0f, pictureW, pictureH);
            var markerObjects = new List<Object>();
            var markerRects = new List<Object>();
            for (int m = 0; m < 8; m++)
            {
                Image dot = Pic(kit, markerGroup, "Marker" + m, 0f, 0f, layout.Spectate.MarkerMinMm, layout.Spectate.MarkerMinMm,
                    "HubRounded", layout.SlotColors[m], false);
                RectTransform dotRect = dot.rectTransform;
                dotRect.pivot = new Vector2(0.5f, 0.5f);
                dotRect.anchoredPosition = Vector2.zero;
                TextMeshProUGUI mark = Label(kit, dotRect, "Number", 0f, 0f, 100f, 100f, 70f, Color.white, d, "" + (m + 1));
                mark.rectTransform.anchorMin = Vector2.zero;
                mark.rectTransform.anchorMax = Vector2.one;
                mark.rectTransform.offsetMin = Vector2.zero;
                mark.rectTransform.offsetMax = Vector2.zero;
                markerObjects.Add(dot.gameObject);
                markerRects.Add(dotRect);
            }
            markerGroup.gameObject.SetActive(false);
            view.gameObject.SetActive(false);

            TextMeshProUGUI playClock = Label(kit, play, "Clock", 2840f, 120f, 1060f, 160f, 160f, Chalk,
                TextAlignmentOptions.MidlineLeft, "");
            TextMeshProUGUI playFooter = Label(kit, play, "RankNote", 2840f, 2040f, 1060f, 70f, 70f, Chalk2,
                TextAlignmentOptions.MidlineLeft, "");
            var playRows = new List<Object>();
            var playDot = new List<Object>();
            var playDotNumber = new List<Object>();
            var playName = new List<Object>();
            var playScore = new List<Object>();
            for (int r = 0; r < 8; r++)
            {
                RectTransform row = Node(play, "Row" + r, 2840f, 330f + 220f * r, 1060f, 130f);
                Image dot = Pic(kit, row, "Dot", 0f, 0f, 130f, 130f, "HubRounded", Color.white, false);
                TextMeshProUGUI number = Label(kit, row, "Number", 0f, 0f, 130f, 130f, 76f, Color.white, d, "");
                TextMeshProUGUI nameText = Label(kit, row, "Name", 170f, 15f, 520f, 90f, 90f, Chalk,
                    TextAlignmentOptions.MidlineLeft, "");
                TextMeshProUGUI score = Label(kit, row, "Score", 580f, 15f, 480f, 90f, 90f, Chalk2,
                    TextAlignmentOptions.MidlineRight, "");
                playRows.Add(row);
                playDot.Add(dot);
                playDotNumber.Add(number);
                playName.Add(nameText);
                playScore.Add(score);
            }
            play.gameObject.SetActive(false);

            var so = new SerializedObject(display);
            HubAssembler.SetObject(so, "match", match, kit.C);
            SetColorArray(so, "slotColors", layout.SlotColors, kit.C);
            HubAssembler.SetObject(so, "idleGroup", idle.gameObject, kit.C);
            HubAssembler.SetObject(so, "lastGroup", last.gameObject, kit.C);
            HubAssembler.SetObject(so, "playGroup", play.gameObject, kit.C);
            HubAssembler.SetObject(so, "spectate", spectate, kit.C);
            HubAssembler.SetObject(so, "hintGroup", hint.gameObject, kit.C);
            HubAssembler.SetObject(so, "viewGroup", view.gameObject, kit.C);
            HubAssembler.SetObject(so, "viewLabel", viewLabel, kit.C);
            HubAssembler.SetObject(so, "lastTitle", lastTitle, kit.C);
            HubAssembler.SetObject(so, "lastAgo", lastAgo, kit.C);
            HubAssembler.SetObjectArray(so, "lastRows", lastRows.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "lastDot", lastDot.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "lastDotNumber", lastDotNumber.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "lastRank", lastRank.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "lastName", lastName.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "lastScore", lastScore.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "awardTier", awardTier.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "awardItem", awardItem.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "awardWinners", awardWinners.ToArray(), kit.C);
            HubAssembler.SetObject(so, "playClock", playClock, kit.C);
            HubAssembler.SetObject(so, "playFooter", playFooter, kit.C);
            HubAssembler.SetObjectArray(so, "playRows", playRows.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "playDot", playDot.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "playDotNumber", playDotNumber.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "playName", playName.ToArray(), kit.C);
            HubAssembler.SetObjectArray(so, "playScore", playScore.ToArray(), kit.C);
            so.ApplyModifiedPropertiesWithoutUndo();
            kit.C.Proxies.Add(display);

            // The spectator places the markers; the picture's parts are built here, so it is wired here.
            if (spectate != null)
            {
                var spectateSo = new SerializedObject(spectate);
                HubAssembler.SetObject(spectateSo, "markerGroup", markerGroup.gameObject, kit.C);
                HubAssembler.SetObjectArray(spectateSo, "markerRects", markerRects.ToArray(), kit.C);
                HubAssembler.SetObjectArray(spectateSo, "markerObjects", markerObjects.ToArray(), kit.C);
                spectateSo.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
