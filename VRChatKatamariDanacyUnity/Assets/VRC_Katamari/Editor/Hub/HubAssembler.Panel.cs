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
using VRCKatamari.Story.Hub;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The south-wall panel ("two-page book", Docs/Design/StoryMode/HUB_PANEL_PREFAB.md): one
    /// 5200 x 2600 mm interactable canvas with a how-to-play page and a settings page, built
    /// here in code (no prefab) every time the hub is assembled. Coordinates are canvas
    /// millimetres from the top-left, as in the approved design drawings.
    /// </summary>
    public static partial class HubAssembler
    {
        public const string SouthPanelName = "HubBoard_Panel";
        public const string SouthPanelBoardId = "Panel";
        public const string PanelFxName = "HubPanelFx";
        public const string PanelPagerName = "HubPanelPager";
        internal const string PanelFontPath = "Assets/VRC_Katamari/Art/Hub/Fonts/HubPanelSans SDF.asset";
        private const string SpriteFolder = "Assets/VRC_Katamari/Art/Hub/Sprites/";
        private const string PanelSpriteFolder = "Assets/VRC_Katamari/Art/Hub/Panel/";
        private const float PanelW = 5200f;
        private const float PanelH = 2600f;

        /// <summary>Expected counts of the south panel's controls, from the settings kinds (for the read-back).</summary>
        internal static int ExpectedPanelSettingButtons()
        {
            int n = 3; // language segments
            for (int id = 0; id < HubSettingsMath.Count; id++)
            {
                int kind = HubPanelMath.Kind(id);
                if (id == HubSettingsMath.Language) continue;
                if (kind == HubPanelMath.KindSegment) n += HubPanelMath.OptionCount(id);
                else if (kind == HubPanelMath.KindSwitch) n += 1;
                else n += 2;
            }
            return n;
        }

        internal const int ExpectedPagePlatformButtons = 4;

        // ---- colours (HUB_PANEL_PREFAB.md) ----
        private static readonly Color Ink = Hex("#3D3F3B");
        private static readonly Color Sub = Hex("#6A645A");
        private static readonly Color Walnut = Hex("#6A4E36");
        private static readonly Color Paper = Hex("#ECE3CF");
        private static readonly Color Plaster = Hex("#E4DED0");
        private static readonly Color Oat = Hex("#E2D8C2");
        private static readonly Color Oat2 = Hex("#EEE9DE");
        private static readonly Color Tomato = Hex("#D9503C");
        private static readonly Color GoldInk = Hex("#9A7714");
        private static readonly Color GoldLine = Hex("#B8901F");
        private static readonly Color Gold = Hex("#E8C14C");
        private static readonly Color Sage = Hex("#88A27E");
        private static readonly Color White = Color.white;

        private static Color Hex(string hex)
        {
            Color c;
            ColorUtility.TryParseHtmlString(hex, out c);
            return c;
        }

        /// <summary>Builds helpers and the lists the display and pager need.</summary>
        private sealed class PanelBuilder
        {
            public Counters C;
            public TMP_FontAsset Font;
            public Transform Root;
            public HubSettingsHost Settings;
            public HubPanelFx Fx;
            public HubPanelPager Pager;
            public readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();
            public readonly List<string> MissingSprites = new List<string>();

            public readonly List<TextMeshProUGUI> StaticTexts = new List<TextMeshProUGUI>();
            public readonly List<int> StaticKeys = new List<int>();

            // Display tables, indexed by setting id (option views: id * MaxOptions + option).
            public readonly TextMeshProUGUI[] Labels = new TextMeshProUGUI[HubSettingsMath.Count];
            public readonly TextMeshProUGUI[] Descs = new TextMeshProUGUI[HubSettingsMath.Count];
            public readonly TextMeshProUGUI[] Values = new TextMeshProUGUI[HubSettingsMath.Count];
            public readonly RectTransform[] MeterFills = new RectTransform[HubSettingsMath.Count];
            public readonly float[] MeterWidths = new float[HubSettingsMath.Count];
            public readonly GameObject[] OptionViews = new GameObject[HubSettingsMath.Count * HubPanelMath.MaxOptions];
            public readonly Image[] Flashes = new Image[HubSettingsMath.Count];

            public GameObject[] PageGroupObjects = new GameObject[HubPanelMath.PageCount];
            public CanvasGroup[] PageGroups = new CanvasGroup[HubPanelMath.PageCount];
            public GameObject[] TabSelected = new GameObject[HubPanelMath.PageCount];
            public GameObject[] PlatformGroups = new GameObject[2];
            public GameObject[] PlatformSelected = new GameObject[2];
            public GameObject MoveTankBox, MoveSimpleBox;
            public TextMeshProUGUI MoveTankHeading, MoveSimpleHeading;
            public GameObject ResetArmedView;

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

            // A child covering the whole panel canvas, so children use canvas coordinates.
            public RectTransform Group(Transform parent, string name)
            {
                var go = new GameObject(name, typeof(RectTransform));
                go.layer = 0;
                go.transform.SetParent(parent, false);
                var rt = (RectTransform)go.transform;
                rt.sizeDelta = new Vector2(PanelW, PanelH);
                rt.anchoredPosition = Vector2.zero;
                return rt;
            }

            // Top-left canvas rectangle (x, y down, w, h) -> centre-anchored RectTransform in a full-size group.
            public RectTransform Node(Transform parent, string name, float x, float y, float w, float h)
            {
                var go = new GameObject(name, typeof(RectTransform));
                go.layer = 0;
                go.transform.SetParent(parent, false);
                var rt = (RectTransform)go.transform;
                rt.sizeDelta = new Vector2(w, h);
                rt.anchoredPosition = new Vector2(x + w / 2f - PanelW / 2f, PanelH / 2f - (y + h / 2f));
                return rt;
            }

            // Centre-relative rectangle inside a button or another small parent.
            public RectTransform Child(Transform parent, string name, float cx, float cy, float w, float h)
            {
                var go = new GameObject(name, typeof(RectTransform));
                go.layer = 0;
                go.transform.SetParent(parent, false);
                var rt = (RectTransform)go.transform;
                rt.sizeDelta = new Vector2(w, h);
                rt.anchoredPosition = new Vector2(cx, cy);
                return rt;
            }

            public Image Img(RectTransform rt, string spriteName, Color color, bool sliced, float multiplier,
                bool raycast)
            {
                var image = rt.gameObject.AddComponent<Image>();
                image.sprite = Sprite(spriteName);
                image.color = color;
                image.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
                image.pixelsPerUnitMultiplier = multiplier;
                image.raycastTarget = raycast;
                return image;
            }

            // A tinted rounded block (HubRounded); radius in mm.
            public Image Block(Transform parent, string name, float x, float y, float w, float h, Color color,
                float radius)
            {
                return Img(Node(parent, name, x, y, w, h), "HubRounded", color, true, 48f / Mathf.Max(1f, radius), false);
            }

            public Image Pic(Transform parent, string name, float x, float y, float w, float h, string sprite)
            {
                return Img(Node(parent, name, x, y, w, h), sprite, White, false, 1f, false);
            }

            public TextMeshProUGUI Text(RectTransform rt, string literal, int key, float size, Color color,
                TextAlignmentOptions align)
            {
                var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
                t.font = Font;
                t.fontSize = size;
                t.color = color;
                t.alignment = align;
                t.enableAutoSizing = false;
                t.enableWordWrapping = true;
                t.overflowMode = TextOverflowModes.Overflow;
                t.richText = false;
                t.raycastTarget = false;
                t.margin = Vector4.zero;
                t.lineSpacing = 0f;
                if (key >= 0)
                {
                    t.text = HubPanelTextMath.Text(key, HubSettingsMath.LangZh);
                    StaticTexts.Add(t);
                    StaticKeys.Add(key);
                }
                else t.text = literal ?? "";
                return t;
            }

            // Text in canvas coordinates; single line is vertically centred on a row of height size * 1.3.
            public TextMeshProUGUI T(Transform parent, string name, float x, float y, float w, float size, string literal,
                int key, Color color, TextAlignmentOptions align, int lines = 1)
            {
                float h = size * 1.3f * lines;
                RectTransform rt = Node(parent, name, x, y, w, h);
                return Text(rt, literal, key, size, color, align);
            }

            // Label centred in a button / child space.
            public TextMeshProUGUI L(Transform parent, string name, float cx, float cy, float w, float h, string literal,
                int key, float size, Color color)
            {
                return Text(Child(parent, name, cx, cy, w, h), literal, key, size, color, TextAlignmentOptions.Center);
            }

            public GameObject UdonButtonParts(RectTransform rt, string spriteBase, bool hasStates, float multiplier,
                out Button button)
            {
                Image image = Img(rt, spriteBase + (hasStates ? "_Normal" : ""), White, true, multiplier, true);
                button = rt.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                if (hasStates)
                {
                    button.transition = Selectable.Transition.SpriteSwap;
                    button.spriteState = new SpriteState
                    {
                        highlightedSprite = Sprite(spriteBase + "_Highlighted"),
                        pressedSprite = Sprite(spriteBase + "_Pressed"),
                        selectedSprite = Sprite(spriteBase + "_Normal"),
                        disabledSprite = Sprite(spriteBase + "_Disabled"),
                    };
                }
                return rt.gameObject;
            }

            // Binds onClick to SendCustomEvent("Press") on the proxy's backing UdonBehaviour.
            public void BindPress(Button button, UdonSharpBehaviour proxy)
            {
                UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(proxy);
                if (backing == null)
                {
                    C.Problems.Add(proxy.name + ": no backing UdonBehaviour to bind onClick to");
                    return;
                }
                button.onClick = new Button.ButtonClickedEvent();
                UnityEventTools.AddStringPersistentListener(button.onClick,
                    new UnityAction<string>(backing.SendCustomEvent), PressEvent);
            }

            // A button with a HubSettingButton behaviour.
            public Button SettingButton(RectTransform rt, string spriteBase, bool states, float multiplier, int id,
                int delta, int setValue)
            {
                Button button;
                UdonButtonParts(rt, spriteBase, states, multiplier, out button);
                var proxy = AddUdon<HubSettingButton>(rt.gameObject, C);
                if (proxy == null) return button;
                var so = new SerializedObject(proxy);
                SetObject(so, "settings", Settings, C);
                SetObject(so, "fx", Fx, C);
                so.FindProperty("settingId").intValue = id;
                so.FindProperty("delta").intValue = delta;
                so.FindProperty("setValue").intValue = setValue;
                so.ApplyModifiedPropertiesWithoutUndo();
                BindPress(button, proxy);
                return button;
            }

            public Button PageButton(RectTransform rt, string spriteBase, bool states, int kind, int value)
            {
                Button button;
                UdonButtonParts(rt, spriteBase, states, 1f, out button);
                var proxy = AddUdon<HubPanelPageButton>(rt.gameObject, C);
                if (proxy == null) return button;
                var so = new SerializedObject(proxy);
                SetObject(so, "pager", Pager, C);
                SetObject(so, "fx", Fx, C);
                so.FindProperty("kind").intValue = kind;
                so.FindProperty("value").intValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
                BindPress(button, proxy);
                return button;
            }

            // Segment option k of setting `id`: plain button + selected overlay with the same label.
            public void Segment(Transform parent, string name, float x, float y, float w, float h, int id, int option,
                string literal, int key, float size)
            {
                RectTransform rt = Node(parent, name, x, y, w, h);
                SettingButton(rt, "HubButtonPlain", true, 1f, id, 1, option);
                L(rt, "Label", 0, 0, w, h, literal, key, size, Ink);
                RectTransform sel = Child(rt, "Selected", 0, 0, w, h);
                Img(sel, "HubButtonSelected_Normal", White, true, 1f, false);
                L(sel, "Label", 0, 0, w, h, literal, key, size, Paper);
                OptionViews[id * HubPanelMath.MaxOptions + option] = sel.gameObject;
            }
        }

        // ------------------------------------------------------------ entry ---

        /// <summary>
        /// Builds the south panel in the active scene (replacing a previous one), wires it to the
        /// settings store, record book and display, and returns its root. A missing sprite or
        /// font is a PROBLEM that names it; the structure is still built.
        /// </summary>
        internal static Transform AssembleSouthPanel(HubRoomLayout layout, Transform center,
            HubSettingsHost settings, HubRecordBook records, HubPanelDisplay display, Counters c)
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform old = FindRoot(scene, SouthPanelName);
            if (old != null)
            {
                Undo.DestroyObjectImmediate(old.gameObject);
                c.Changed++;
            }

            HubRoomLayout.Board board;
            if (layout == null || !layout.Boards.TryGetValue(SouthPanelBoardId, out board))
            {
                board = new HubRoomLayout.Board
                {
                    Id = SouthPanelBoardId, Center = new Vector3(0f, 1.7f, -3.82f), YawDeg = 180f,
                    Size = new Vector2(5.2f, 2.6f), Frame = "Hub_FrameWood",
                };
                c.Notes.Add("hub_layout.json has no '" + SouthPanelBoardId + "' board; the south panel uses the built-in"
                    + " position (0, 1.7, -3.82) facing north");
            }

            var b = new PanelBuilder { C = c, Settings = settings };
            b.Font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(PanelFontPath);
            if (b.Font == null) c.Problems.Add("no panel font asset at " + PanelFontPath);

            b.Fx = FindOptional<HubPanelFx>();
            if (b.Fx == null) b.Fx = AddUdon<HubPanelFx>(FindOrCreateRoot(PanelFxName, c), c);
            b.Pager = FindOptional<HubPanelPager>();
            if (b.Pager == null) b.Pager = AddUdon<HubPanelPager>(FindOrCreateRoot(PanelPagerName, c), c);

            // Root canvas.
            var rootGo = new GameObject(SouthPanelName, typeof(RectTransform));
            rootGo.layer = 0;
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            Undo.RegisterCreatedObjectUndo(rootGo, "Create " + SouthPanelName);
            c.Created++;
            var root = (RectTransform)rootGo.transform;
            root.sizeDelta = new Vector2(PanelW, PanelH);
            Vector3 position = (center != null ? center.position : Vector3.zero)
                + (layout != null ? layout.CanvasCenter(board) : board.Point(0f, 0f, 0.06f));
            root.position = position;
            root.rotation = board.Rotation;
            float scale = layout != null ? layout.CanvasMetresPerUnit : 0.001f;
            root.localScale = Vector3.one * scale;
            b.Root = root;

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
            box.size = new Vector3(PanelW, PanelH, 20f);
            b.Img(root, "HubRounded", Plaster, true, 2f, false);

            BuildTopBar(b);
            BuildHowPage(b);
            BuildSettingsPage(b);
            WirePanel(b, records, display);

            if (b.MissingSprites.Count > 0)
            {
                c.Problems.Add("south panel sprites missing: " + string.Join(", ", b.MissingSprites.ToArray())
                    + " (run Tools/hubart/build_hub_panel_art.py and let Unity import Art/Hub/Panel)");
            }
            return root;
        }

        // ------------------------------------------------------------ pieces ---

        private static string[] LanguageNames = { "简体中文", "English", "日本語" };

        private static void BuildTopBar(PanelBuilder b)
        {
            Transform root = b.Root;
            // Page body first so the tabs overlap its top edge.
            b.Block(root, "Sheet", 60, 260, 5080, 2290, Paper, 46);
            for (int page = 0; page < HubPanelMath.PageCount; page++)
            {
                RectTransform rt = b.Node(root, page == 0 ? "TabHow" : "TabSettings", 60 + page * 1190, 60, 1150, 200);
                b.PageButton(rt, "HubTab", true, HubPanelPageButton.KindPage, page);
                int key = page == 0 ? HubPanelTextMath.TitleHelp : HubPanelTextMath.TitleSettings;
                b.L(rt, "Label", 0, 0, 1150, 200, null, key, 110, Sub);
                RectTransform sel = b.Child(rt, "Selected", 0, 0, 1150, 200);
                b.Img(sel, "HubTab_Selected", White, true, 1f, false);
                b.L(sel, "Label", 0, 0, 1150, 200, null, key, 110, Ink);
                b.TabSelected[page] = sel.gameObject;
            }
            b.Pic(root, "Globe", 3500, 100, 140, 140, "HubPic_Globe");
            float bw = (1470f - 80f) / 3f;
            for (int k = 0; k < 3; k++)
            {
                b.Segment(root, "Lang" + k, 3670 + k * (bw + 40f), 90, bw, 160, HubSettingsMath.Language, k,
                    LanguageNames[k], -1, 70);
            }
        }

        // Page container with a CanvasGroup; hidden pages are inactive (no stray ray hits).
        private static RectTransform BuildPage(PanelBuilder b, int page, string name)
        {
            RectTransform group = b.Group(b.Root, name);
            b.PageGroups[page] = group.gameObject.AddComponent<CanvasGroup>();
            b.PageGroupObjects[page] = group.gameObject;
            return group;
        }

        private static void Line(PanelBuilder b, Transform parent, float x, float y, float w, float h, Color color)
        {
            b.Block(parent, "Line", x, y, w, h, color, Mathf.Min(w, h) / 2f);
        }

        private static void Dot(PanelBuilder b, Transform parent, float x, float y, Color color)
        {
            b.Block(parent, "Dot", x - 18f, y - 18f, 36f, 36f, color, 18f);
        }

        // Elbow lead line, as in the drawings: dot, horizontal to ex, vertical to ty, horizontal to tx.
        private static void Elbow(PanelBuilder b, Transform parent, float dx, float dy, float ex, float ty, float tx,
            Color color)
        {
            Dot(b, parent, dx, dy, color);
            if (Mathf.Abs(ex - dx) > 0.5f) Line(b, parent, Mathf.Min(dx, ex), dy - 4f, Mathf.Abs(ex - dx), 8f, color);
            if (Mathf.Abs(ty - dy) > 0.5f) Line(b, parent, ex - 4f, Mathf.Min(dy, ty), 8f, Mathf.Abs(ty - dy) + 1f, color);
            Line(b, parent, Mathf.Min(ex, tx), ty - 4f, Mathf.Abs(tx - ex), 8f, color);
        }

        private static void StepDisc(PanelBuilder b, Transform parent, float x, float y, string number, float d)
        {
            b.Block(parent, "Disc" + number, x, y, d, d, Walnut, d / 2f);
            b.L(parent, "Number" + number, x + d / 2f - PanelW / 2f, PanelH / 2f - (y + d / 2f), d, d, number, -1, 68, Paper);
        }

        private static void BuildHowPage(PanelBuilder b)
        {
            RectTransform page = BuildPage(b, HubPanelMath.PageHow, "PageHow");
            int[] titles = { HubPanelTextMath.Rule1Title, HubPanelTextMath.Rule2Title, HubPanelTextMath.Rule3Title,
                HubPanelTextMath.Rule4Title };
            int[] bodies = { HubPanelTextMath.Rule1Body, HubPanelTextMath.Rule2Body, HubPanelTextMath.Rule3Body,
                HubPanelTextMath.Rule4Body };
            string[] pics = { "HubPic_RuleStick", "HubPic_RuleGrow", "HubPic_RuleTimer", "HubPic_RuleReturn" };
            for (int i = 0; i < 4; i++)
            {
                float x = 120f + i * 1270f;
                b.Block(page, "RuleCard" + i, x, 330, 1150, 420, Oat, 34);
                b.Pic(page, "RulePic" + i, x + 275f, 340, 600, 400, pics[i]);
                StepDisc(b, page, x + 24f, 350, (i + 1).ToString(), 106);
                b.T(page, "RuleTitle" + i, x, 780, 1150, 92, null, titles[i], Ink, TextAlignmentOptions.Left);
                b.T(page, "RuleBody" + i, x, 900, 1150, 66, null, bodies[i], Ink, TextAlignmentOptions.TopLeft, 2);
                if (i < 3) b.T(page, "RuleArrow" + i, x + 1180f, 500, 60, 60, "▶", -1, Sub, TextAlignmentOptions.Center);
            }
            Line(b, page, 120, 1130, 4960, 8, Hex("#D8CBAE"));

            b.T(page, "ControlsTitle", 120, 1180, 600, 110, null, HubPanelTextMath.Controls, Walnut,
                TextAlignmentOptions.Left);
            const float sx = 740f;
            for (int p = 0; p < 2; p++)
            {
                RectTransform rt = b.Node(page, p == 0 ? "PlatformVr" : "PlatformDesktop", sx + p * 520f, 1180, 480, 150);
                b.PageButton(rt, "HubButtonPlain", true, HubPanelPageButton.KindPlatform, p);
                string icon = p == 0 ? "HubPic_IconVr" : "HubPic_IconDesk";
                int key = p == 0 ? HubPanelTextMath.PlatformVr : HubPanelTextMath.PlatformDesktop;
                PlatformFace(b, rt, "Face", icon, key, Ink);
                RectTransform sel = b.Child(rt, "Selected", 0, 0, 480, 150);
                b.Img(sel, "HubButtonSelected_Normal", White, true, 1f, false);
                PlatformFace(b, sel, "Face", icon + "On", key, Paper);
                b.PlatformSelected[p] = sel.gameObject;
            }
            b.T(page, "PlatformAuto", sx + 1060f, 1180, 1000, 66, null, HubPanelTextMath.PlatformAuto, Sub,
                TextAlignmentOptions.Left);

            BuildDashBox(b, page);
            b.T(page, "Respawn", 120, 2440, 2200, 66, null, HubPanelTextMath.Respawn, Sub, TextAlignmentOptions.Left);

            // The two controls pictures; the pager shows one.
            RectTransform vr = b.Group(page, "ControlsVr");
            BuildVrDiagram(b, vr);
            RectTransform desk = b.Group(page, "ControlsDesktop");
            BuildDeskDiagram(b, desk);
            b.PlatformGroups[0] = vr.gameObject;
            b.PlatformGroups[1] = desk.gameObject;
            // The dash step 1 text depends on the platform: inside each group.
            b.T(vr, "Dash1Vr", 4290, 1360 + 60, 750, 72, null, HubPanelTextMath.Dash1Vr, Ink,
                TextAlignmentOptions.TopLeft, 2);
            b.T(desk, "Dash1Desk", 4290, 1360 + 60, 750, 72, null, HubPanelTextMath.Dash1Desk, Ink,
                TextAlignmentOptions.TopLeft, 2);
        }

        private static void PlatformFace(PanelBuilder b, Transform parent, string name, string icon, int key, Color text)
        {
            RectTransform face = b.Child(parent, name, 0, 0, 480, 150);
            b.Img(b.Child(face, "Icon", -170, 0, 100, 100), icon, White, false, 1f, false);
            b.L(face, "Label", 50, 0, 340, 150, null, key, 80, text);
        }

        private static void BuildDashBox(PanelBuilder b, Transform page)
        {
            b.Block(page, "DashBox", 3720, 1180, 1360, 1340, Oat2, 34);
            b.T(page, "DashTitle", 3770, 1210, 800, 110, null, HubPanelTextMath.DashTitle, Walnut, TextAlignmentOptions.Left);
            string[] pics = { "HubPic_DashHold", "HubPic_DashSpin", "HubPic_DashGo" };
            for (int s = 0; s < 3; s++)
            {
                float sy = 1360f + s * 340f;
                StepDisc(b, page, 3760, sy + 95f, (s + 1).ToString(), 106);
                b.Pic(page, "DashPic" + s, 3880, sy, 380, 285, pics[s]);
                if (s == 0) continue;
                int key = s == 1 ? HubPanelTextMath.Dash2 : HubPanelTextMath.Dash3;
                b.T(page, "DashText" + s, 4290, sy + 60f, 750, 72, null, key, Ink, TextAlignmentOptions.TopLeft, 2);
            }
            b.T(page, "DashNote", 3770, 2390, 1260, 66, null, HubPanelTextMath.DashNote, Sub, TextAlignmentOptions.Left);
        }

        private static void BuildVrDiagram(PanelBuilder b, Transform g)
        {
            const float sc = 1.25f, cy = 1460f, lx = 900f, rx = 1660f, w = 500f;
            b.Pic(g, "HandLeft", lx, cy, w, 700, "HubPic_VrLeft");
            b.Pic(g, "HandRight", rx, cy, w, 700, "HubPic_VrRight");
            b.T(g, "LeftHandName", lx, cy + 740f, w, 66, null, HubPanelTextMath.LeftHand, Sub, TextAlignmentOptions.Center);
            b.T(g, "RightHandName", rx, cy + 740f, w, 66, null, HubPanelTextMath.RightHand, Sub, TextAlignmentOptions.Center);

            // Left hand: the trigger (dash) and the stick (move), labels to the left.
            float tx = lx + (400f - 200f) * sc, ty = cy + 8f * sc;
            Elbow(b, g, tx, ty, tx, cy - 30f, 800f, Tomato);
            b.T(g, "LeftTrigger", 100, cy - 110f, 670, 80, null, HubPanelTextMath.LeftTrigger, Tomato, TextAlignmentOptions.Right);
            b.T(g, "LeftTriggerNote", 100, cy - 20f, 670, 66, null, HubPanelTextMath.LeftTriggerNote, Ink, TextAlignmentOptions.Right);
            float kx = lx + (400f - 274f) * sc, ky = cy + 112f * sc;
            Elbow(b, g, kx, ky, kx, ky, 800f, Sub);
            b.T(g, "LeftStick", 100, ky + 20f, 670, 80, null, HubPanelTextMath.LeftStick, Walnut, TextAlignmentOptions.Right);
            b.T(g, "LeftStickNote", 100, ky + 110f, 670, 66, null, HubPanelTextMath.LeftStickNote, Ink, TextAlignmentOptions.Right);

            // Right hand: the trigger (point and select), the stick (move) and Jump (hold to get off).
            const float l2 = 2440f;
            tx = rx + 200f * sc; ty = cy + 8f * sc;
            Elbow(b, g, tx, ty, tx, cy - 30f, l2, Sub);
            b.T(g, "RightTrigger", l2 + 30f, cy - 110f, 1200, 80, null, HubPanelTextMath.RightTrigger, Walnut, TextAlignmentOptions.Left);
            b.T(g, "RightTriggerNote", l2 + 30f, cy - 20f, 1200, 66, null, HubPanelTextMath.RightTriggerNote, Ink, TextAlignmentOptions.Left);
            kx = rx + 274f * sc; ky = cy + 112f * sc;
            Elbow(b, g, kx, ky, kx, ky, l2, Sub);
            b.T(g, "RightStick", l2 + 30f, ky - 50f, 1200, 80, null, HubPanelTextMath.RightStick, Walnut, TextAlignmentOptions.Left);
            b.T(g, "RightStickNote", l2 + 30f, ky + 40f, 1200, 66, null, HubPanelTextMath.RightStickNote, Ink, TextAlignmentOptions.Left);
            float jx = rx + 176f * sc, jy = cy + 170f * sc;
            Elbow(b, g, jx, jy, jx, cy + 400f, l2, GoldLine);
            b.T(g, "Jump", l2 + 30f, cy + 330f, 1200, 80, "Jump", -1, GoldInk, TextAlignmentOptions.Left);
            b.T(g, "JumpNote", l2 + 30f, cy + 420f, 1200, 66, null, HubPanelTextMath.JumpNote, Ink, TextAlignmentOptions.Left);

            // Move boxes (the setting "VR controls" picks one).
            const float by = 1990f;
            b.MoveTankBox = MoveBox(b, g, "MoveTank", by, true, out b.MoveTankHeading);
            b.MoveSimpleBox = MoveBox(b, g, "MoveSimple", by, false, out b.MoveSimpleHeading);
        }

        private static GameObject MoveBox(PanelBuilder b, Transform g, string name, float by, bool tank,
            out TextMeshProUGUI heading)
        {
            RectTransform box = b.Group(g, name);
            b.Block(box, "Back", 2440, by, 1200, 530, Oat2, 30);
            heading = b.T(box, "Heading", 2480, by + 16f, 1120, 76, "", -1, Walnut, TextAlignmentOptions.Left);
            if (tank)
            {
                b.Pic(box, "PicA", 2460, by + 110f, 240, 138, "HubPic_StickBoth");
                b.T(box, "TextA", 2720, by + 145f, 900, 68, null, HubPanelTextMath.TankA, Ink, TextAlignmentOptions.Left);
                b.Pic(box, "PicB", 2460, by + 270f, 240, 138, "HubPic_StickTurn");
                b.T(box, "TextB", 2720, by + 305f, 900, 68, null, HubPanelTextMath.TankB, Ink, TextAlignmentOptions.Left);
                b.T(box, "Hint", 2480, by + 430f, 1120, 66, null, HubPanelTextMath.ModeHintTank, Sub, TextAlignmentOptions.Left);
            }
            else
            {
                b.Pic(box, "Pic", 2460, by + 190f, 240, 138, "HubPic_StickSimple");
                b.T(box, "TextA", 2720, by + 145f, 900, 68, null, HubPanelTextMath.SimpleA, Ink, TextAlignmentOptions.Left);
                b.T(box, "TextB", 2720, by + 305f, 900, 68, null, HubPanelTextMath.SimpleB, Ink, TextAlignmentOptions.Left);
                b.T(box, "Hint", 2480, by + 430f, 1120, 66, null, HubPanelTextMath.ModeHintSimple, Sub, TextAlignmentOptions.Left);
            }
            return box.gameObject;
        }

        private static void KeyCap(PanelBuilder b, Transform g, string name, float x, float y, float w, float h,
            string literal, int key, float size, bool hot)
        {
            RectTransform rt = b.Node(g, name, x, y, w, h);
            b.Img(rt, hot ? "HubKeycap_Hot" : "HubKeycap_Normal", White, true, 1f, false);
            b.L(rt, "Label", 0, 6, w, h, literal, key, size, hot ? Paper : Ink);
        }

        private static void BuildDeskDiagram(PanelBuilder b, Transform g)
        {
            const float kx = 260f, ky = 1400f, k = 220f, gap = 30f;
            KeyCap(b, g, "KeyW", kx + k + gap, ky, k, k, "W", -1, 120, false);
            KeyCap(b, g, "KeyA", kx, ky + k + gap, k, k, "A", -1, 120, false);
            KeyCap(b, g, "KeyS", kx + k + gap, ky + k + gap, k, k, "S", -1, 120, false);
            KeyCap(b, g, "KeyD", kx + 2f * (k + gap), ky + k + gap, k, k, "D", -1, 120, false);
            KeyCap(b, g, "KeyShift", kx, ky + 2f * (k + gap) + 10f, 470, 190, "Shift", -1, 96, true);
            KeyCap(b, g, "KeySpace", kx, ky + 2f * (k + gap) + 240f, 720, 170, null, HubPanelTextMath.KeySpace, 84, false);
            b.Pic(g, "Mouse", 1120, ky + 230f, 330, 482, "HubPic_Mouse");
            string[] names = { "W / S", "A / D", "Shift", null, null };
            int[] nameKeys = { -1, -1, -1, HubPanelTextMath.KeySpace, HubPanelTextMath.KeyClick };
            int[] notes = { HubPanelTextMath.DeskRoll, HubPanelTextMath.DeskTurn, HubPanelTextMath.DeskDashNote,
                HubPanelTextMath.DeskSpaceNote, HubPanelTextMath.DeskClickNote };
            for (int r = 0; r < 5; r++)
            {
                float ry = ky + 10f + r * 215f;
                bool hot = r == 2 || r == 4;
                b.T(g, "RowKey" + r, 1620, ry, 640, 90, names[r], nameKeys[r], hot ? Tomato : Walnut, TextAlignmentOptions.Left);
                b.T(g, "RowNote" + r, 2280, ry + 6f, 1340, 80, null, notes[r], Ink, TextAlignmentOptions.Left);
                if (r < 4) Line(b, g, 1620, ry + 170f, 1980, 6, Hex("#E1D5BB"));
            }
        }

        // ------------------------------------------------------------ settings page ---

        private const float Cw = 1580f;
        private static readonly float[] ColX = { 120f, 1810f, 3500f };

        private static void BuildSettingsPage(PanelBuilder b)
        {
            RectTransform page = BuildPage(b, HubPanelMath.PageSettings, "PageSettings");
            float[] ys = { 330f, 330f, 330f };

            GroupHead(b, page, 0, ref ys[0], HubPanelTextMath.GroupVr);
            SegmentRow(b, page, 0, ref ys[0], HubSettingsMath.ControlMode,
                new[] { HubPanelTextMath.Tank, HubPanelTextMath.Simple });
            SwitchRow(b, page, 0, ref ys[0], HubSettingsMath.SwapHands);
            StepperRow(b, page, 0, ref ys[0], HubSettingsMath.Deadzone);
            StepperRow(b, page, 0, ref ys[0], HubSettingsMath.TurnSensitivity);
            SegmentRow(b, page, 0, ref ys[0], HubSettingsMath.Haptics,
                new[] { HubPanelTextMath.HapticsOff, HubPanelTextMath.HapticsWeak, HubPanelTextMath.HapticsNormal });

            GroupHead(b, page, 1, ref ys[1], HubPanelTextMath.GroupSound);
            StepperRow(b, page, 1, ref ys[1], HubSettingsMath.MusicVolume);
            StepperRow(b, page, 1, ref ys[1], HubSettingsMath.EffectsVolume);
            StepperRow(b, page, 1, ref ys[1], HubSettingsMath.VoiceVolume);
            ys[1] += 20f;
            GroupHead(b, page, 1, ref ys[1], HubPanelTextMath.GroupBall);
            StepperRow(b, page, 1, ref ys[1], HubSettingsMath.BallSkin);

            GroupHead(b, page, 2, ref ys[2], HubPanelTextMath.GroupDisplay);
            int[] toggles = { HubSettingsMath.PushCue, HubSettingsMath.CatchName, HubSettingsMath.CollisionWireframe,
                HubSettingsMath.ReduceAutoRotate, HubSettingsMath.LowEffects };
            for (int i = 0; i < toggles.Length; i++) SwitchRow(b, page, 2, ref ys[2], toggles[i]);

            b.T(page, "Hint", 1810, 2350, 1600, 66, null, HubPanelTextMath.Hint, Sub, TextAlignmentOptions.Left)
                .rectTransform.sizeDelta = new Vector2(1600f, 170f);
            RectTransform reset = b.Node(page, "Reset", 4400, 2350, 680, 170);
            Button resetButton;
            b.UdonButtonParts(reset, "HubButtonPlain", true, 1f, out resetButton);
            var proxy = AddUdon<HubSettingsResetButton>(reset.gameObject, b.C);
            b.L(reset, "Label", 0, 0, 680, 170, null, HubPanelTextMath.Reset, 72, Ink);
            RectTransform armed = b.Child(reset, "Armed", 0, 0, 680, 170);
            b.Img(armed, "HubButtonWarn_Normal", White, true, 1f, false);
            b.L(armed, "Label", 0, 0, 680, 170, null, HubPanelTextMath.ResetAgain, 72, Hex("#6A3B1F"));
            armed.gameObject.SetActive(false);
            b.ResetArmedView = armed.gameObject;
            if (proxy != null)
            {
                var so = new SerializedObject(proxy);
                SetObject(so, "settings", b.Settings, b.C);
                SetObject(so, "armedView", armed.gameObject, b.C);
                SetObject(so, "fx", b.Fx, b.C);
                so.ApplyModifiedPropertiesWithoutUndo();
                b.BindPress(resetButton, proxy);
            }
        }

        private static void GroupHead(PanelBuilder b, Transform page, int col, ref float y, int key)
        {
            b.T(page, "Group" + key, ColX[col], y, Cw, 76, null, key, Walnut, TextAlignmentOptions.Left);
            Line(b, page, ColX[col], y + 96f, Cw, 8, Hex("#CFC2A5"));
            y += 150f;
        }

        private static void RowLabel(PanelBuilder b, Transform page, int col, ref float y, int id, bool desc)
        {
            b.Labels[id] = b.T(page, "Label" + id, ColX[col], y, Cw, 72, "", -1, Ink, TextAlignmentOptions.Left);
            y += 96f;
            if (!desc) return;
            b.Descs[id] = b.T(page, "Desc" + id, ColX[col], y - 4f, Cw, 66, "", -1, Sub, TextAlignmentOptions.TopLeft, 2);
            y += 172f;
        }

        private static bool HasDesc(int id)
        {
            return id == HubSettingsMath.Deadzone || id == HubSettingsMath.LowEffects
                || id == HubSettingsMath.ReduceAutoRotate;
        }

        private static void SegmentRow(PanelBuilder b, Transform page, int col, ref float y, int id, int[] optionKeys)
        {
            RowLabel(b, page, col, ref y, id, false);
            int n = optionKeys.Length;
            float w = (Cw - 40f * (n - 1)) / n;
            for (int k = 0; k < n; k++)
            {
                b.Segment(page, "Seg" + id + "_" + k, ColX[col] + k * (w + 40f), y, w, 170, id, k, null, optionKeys[k], 76);
            }
            y += 170f + 60f;
        }

        private static void StepperRow(PanelBuilder b, Transform page, int col, ref float y, int id)
        {
            RowLabel(b, page, col, ref y, id, HasDesc(id));
            float x = ColX[col];
            const float bw = 200f, h = 170f;
            RectTransform less = b.Node(page, "Less" + id, x, y, bw, h);
            b.SettingButton(less, "HubButtonPlain", true, 1f, id, -1, -1);
            b.L(less, "Arrow", 0, 0, bw, h, "◀", -1, 66, Ink);
            RectTransform more = b.Node(page, "More" + id, x + Cw - bw, y, bw, h);
            b.SettingButton(more, "HubButtonPlain", true, 1f, id, 1, -1);
            b.L(more, "Arrow", 0, 0, bw, h, "▶", -1, 66, Ink);

            float ix = x + bw + 20f, iw = Cw - 2f * bw - 40f;
            bool meter = HubPanelMath.MeterFraction(id, HubSettingsMath.Default(id)) >= 0f;
            float vw = meter ? 260f : iw;
            Image flash = b.Block(page, "Flash" + id, ix, y + 8f, vw, h - 16f, new Color(Gold.r, Gold.g, Gold.b, 0f), 30f);
            b.Flashes[id] = flash;
            b.Values[id] = b.T(page, "Value" + id, ix, y + h / 2f - 55f, vw, 84, "", -1, Ink, TextAlignmentOptions.Center);
            if (!meter) { y += h + 60f; return; }
            float mx = ix + vw + 10f, mw = iw - vw - 20f;
            b.Block(page, "Track" + id, mx, y + h / 2f - 26f, mw, 52, Hex("#E3D8BF"), 26f);
            Image fill = b.Block(page, "Fill" + id, mx + 8f, y + h / 2f - 18f, mw - 16f, 36, Sage, 18f);
            // Left-anchored so changing the width grows it to the right.
            RectTransform fr = fill.rectTransform;
            fr.anchorMin = fr.anchorMax = new Vector2(0.5f, 0.5f);
            fr.pivot = new Vector2(0f, 0.5f);
            fr.anchoredPosition = new Vector2(mx + 8f - PanelW / 2f, PanelH / 2f - (y + h / 2f));
            b.MeterFills[id] = fr;
            b.MeterWidths[id] = mw - 16f;
            float def = HubPanelMath.DefaultMeterFraction(id);
            b.Pic(page, "Notch" + id, mx + 8f + (mw - 16f) * def - 18f, y + h / 2f + 30f, 36, 26, "HubNotch");
            y += h + 60f;
        }

        private static void SwitchRow(PanelBuilder b, Transform page, int col, ref float y, int id)
        {
            bool desc = HasDesc(id);
            float h = desc ? 310f : 190f;
            float x = ColX[col];
            RectTransform row = b.Node(page, "Switch" + id, x, y, Cw, h);
            b.SettingButton(row, "HubCard", true, 1f, id, 1, -1);
            b.Labels[id] = b.Text(b.Child(row, "Label", -Cw / 2f + 40f + (Cw - 420f) / 2f, desc ? h / 2f - 18f - 43f : 0f,
                Cw - 420f, 86f), "", -1, 72, Ink, TextAlignmentOptions.Left);
            if (desc)
            {
                b.Descs[id] = b.Text(b.Child(row, "Desc", -Cw / 2f + 40f + (Cw - 420f) / 2f, h / 2f - 18f - 86f - 80f,
                    Cw - 420f, 160f), "", -1, 66, Sub, TextAlignmentOptions.TopLeft);
            }
            float tcx = Cw / 2f - 36f - 150f;
            for (int on = 0; on < 2; on++)
            {
                RectTransform view = b.Child(row, on == 0 ? "Off" : "On", tcx, 0, 300, 116);
                b.Img(view, on == 0 ? "HubSwitchTrack_Off" : "HubSwitchTrack_On", White, false, 1f, false);
                float knobX = on == 0 ? -150f + 14f + 44f : 150f - 14f - 44f;
                b.Img(b.Child(view, "Knob", knobX, 0, 88, 88), "HubSwitchKnob", White, false, 1f, false);
                b.L(view, "Word", on == 0 ? 55f : -55f, 0, 170, 84, null,
                    on == 0 ? HubPanelTextMath.Off : HubPanelTextMath.On, 66, on == 0 ? Ink : Hex("#FBF6EA"));
                b.OptionViews[id * HubPanelMath.MaxOptions + on] = view.gameObject;
            }
            y += h + 50f;
        }

        // ------------------------------------------------------------ wiring ---

        private static void WirePanel(PanelBuilder b, HubRecordBook records, HubPanelDisplay display)
        {
            Counters c = b.C;
            if (b.Fx != null)
            {
                var so = new SerializedObject(b.Fx);
                SetObject(so, "settings", b.Settings, c);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            if (b.Pager != null)
            {
                var so = new SerializedObject(b.Pager);
                SetObject(so, "records", records, c);
                SetObject(so, "fx", b.Fx, c);
                SetObjectArray(so, "pageGroups", b.PageGroups, c);
                SetObjectArray(so, "tabSelected", b.TabSelected, c);
                SetObjectArray(so, "platformGroups", b.PlatformGroups, c);
                SetObjectArray(so, "platformSelected", b.PlatformSelected, c);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            if (display == null) return;
            var d = new SerializedObject(display);
            SetObject(d, "pager", b.Pager, c);
            SetObject(d, "fx", b.Fx, c);
            SetObjectArray(d, "staticTexts", b.StaticTexts.ToArray(), c);
            SetIntArray(d, "staticTextKeys", b.StaticKeys.ToArray(), c);
            SetObject(d, "moveTankBox", b.MoveTankBox, c);
            SetObject(d, "moveSimpleBox", b.MoveSimpleBox, c);
            SetObject(d, "moveTankHeading", b.MoveTankHeading, c);
            SetObject(d, "moveSimpleHeading", b.MoveSimpleHeading, c);
            SetObjectArray(d, "settingLabelTexts", b.Labels, c);
            SetObjectArray(d, "settingDescTexts", b.Descs, c);
            SetObjectArray(d, "settingValueTexts", b.Values, c);
            SetObjectArray(d, "settingMeterFills", b.MeterFills, c);
            SetFloatArray(d, "settingMeterWidths", b.MeterWidths, c);
            SetObjectArray(d, "settingOptionViews", b.OptionViews, c);
            SetObjectArray(d, "settingFlashes", b.Flashes, c);
            d.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(display);
            if (b.Pager != null) c.Proxies.Add(b.Pager);
            if (b.Fx != null) c.Proxies.Add(b.Fx);
        }

        // ------------------------------------------------------------ read-back ---

        /// <summary>
        /// The south panel's contract: canvas rules (<see cref="BoardCanvasProblem"/>), every button
        /// (<see cref="PanelButtonProblem"/>), the controls counts, sprites from the panel families.
        /// </summary>
        internal static void VerifySouthPanel(Counters c)
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform root = FindRoot(scene, SouthPanelName);
            if (root == null)
            {
                c.Problems.Add(SouthPanelName + ": missing");
                return;
            }
            string problem = BoardCanvasProblem(root.gameObject);
            if (problem != null) c.Problems.Add(SouthPanelName + ": " + problem);
            CheckPanelSprites(root, c);

            var settingButtons = root.GetComponentsInChildren<HubSettingButton>(true);
            if (settingButtons.Length != ExpectedPanelSettingButtons())
                c.Problems.Add("south panel: expected " + ExpectedPanelSettingButtons() + " setting buttons, found " + settingButtons.Length);
            var pageButtons = root.GetComponentsInChildren<HubPanelPageButton>(true);
            if (pageButtons.Length != ExpectedPagePlatformButtons)
                c.Problems.Add("south panel: expected " + ExpectedPagePlatformButtons + " tab/platform buttons, found " + pageButtons.Length);
            var resets = root.GetComponentsInChildren<HubSettingsResetButton>(true);
            if (resets.Length != 1) c.Problems.Add("south panel: expected 1 reset button, found " + resets.Length);

            var all = new List<UdonSharpBehaviour>();
            all.AddRange(settingButtons);
            all.AddRange(pageButtons);
            all.AddRange(resets);
            for (int i = 0; i < all.Count; i++)
            {
                string p = PanelButtonProblem(all[i]);
                if (p != null) c.Problems.Add(all[i].name + ": " + p);
            }
            // (id, setValue/delta) coverage: language 3 values, segments one button per option, steppers both arrows.
            var covered = new HashSet<string>();
            for (int i = 0; i < settingButtons.Length; i++)
            {
                var so = new SerializedObject(settingButtons[i]);
                covered.Add(so.FindProperty("settingId").intValue + ":" + so.FindProperty("setValue").intValue
                    + ":" + so.FindProperty("delta").intValue);
            }
            for (int id = 0; id < HubSettingsMath.Count; id++)
            {
                int kind = HubPanelMath.Kind(id);
                if (kind == HubPanelMath.KindSegment)
                {
                    for (int k = 0; k < HubPanelMath.OptionCount(id); k++)
                        if (!covered.Contains(id + ":" + k + ":1")) c.Problems.Add("south panel: no button sets setting " + id + " to " + k);
                }
                else if (kind == HubPanelMath.KindSwitch)
                {
                    if (!covered.Contains(id + ":-1:1")) c.Problems.Add("south panel: no switch for setting " + id);
                }
                else
                {
                    if (!covered.Contains(id + ":-1:-1") || !covered.Contains(id + ":-1:1"))
                        c.Problems.Add("south panel: setting " + id + " lacks an arrow");
                }
            }
        }
    }
}
