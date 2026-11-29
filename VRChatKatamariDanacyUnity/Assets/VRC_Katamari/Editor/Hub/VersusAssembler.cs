using System.Collections.Generic;
using TMPro;
using UdonSharp;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRCKatamari.Hub;
using VRCKatamari.Versus;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// Builds the versus round's scene objects in the hub's west (versus) area from
    /// <c>Tools/hubart/hub_layout.json</c> (<see cref="VersusLayout"/>): the join zone's trigger
    /// carrying the arbiter and the local flow, and the temporary status board above it. Nothing
    /// is placed by hand; run it again and it rewrites the same objects.
    /// </summary>
    /// <remarks>
    /// Called by <see cref="AllMapsHubAssembler"/> after the hub is wired (it needs the
    /// launcher, the level switch and every island's spawn markers) and checked once the
    /// Udon variables are copied (<see cref="Verify"/>).
    /// </remarks>
    internal static class VersusAssembler
    {
        public const string ZoneName = "VersusJoinZone";
        public const string StatusName = "VersusStatus";
        private const string InteractText = "切换地图";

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
                hubIndices.Add(source.HubIndex);
                recommended.Add(spec.RecommendedMax);
                playable.Add(complete);
                lines.Add("versus: map " + spec.LevelId + " hubIndex=" + source.HubIndex
                    + " recommendedMax=" + spec.RecommendedMax + " spawnMarkers=" + found + "/"
                    + VersusSpawnMath.SlotCount + (complete ? "" : " (not playable)"));
            }
            if (levelIds.Count == 0)
            {
                c.Notes.Add("versus: no listed map is in this hub; the join zone was not built");
                return;
            }

            // ---- the zone: trigger + arbiter + local flow ----
            Transform zone = HubAssembler.EnsureChild(null, ZoneName, c);
            zone.position = center.position + layout.TriggerCentre;
            zone.rotation = Quaternion.identity;
            zone.localScale = Vector3.one;
            BoxCollider box = zone.GetComponent<BoxCollider>();
            if (box == null) box = zone.gameObject.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = Vector3.zero;
            box.size = new Vector3(layout.JoinSize.x, layout.TriggerHeightM, layout.JoinSize.y);

            VersusMatch match = zone.GetComponent<VersusMatch>();
            if (match == null) match = HubAssembler.AddUdon<VersusMatch>(zone.gameObject, c);
            VersusLocalFlow flow = zone.GetComponent<VersusLocalFlow>();
            if (flow == null) flow = HubAssembler.AddUdon<VersusLocalFlow>(zone.gameObject, c);
            if (match == null || flow == null) return;

            var matchSo = new SerializedObject(match);
            SerializedProperty half = matchSo.FindProperty("zoneHalfExtents");
            if (half == null) HubAssembler.Missing(matchSo, "zoneHalfExtents", c);
            else half.vector3Value = layout.TriggerHalfExtents;
            HubAssembler.SetStringArray(matchSo, "mapLevelIds", levelIds.ToArray(), c);
            HubAssembler.SetIntArray(matchSo, "mapHubIndices", hubIndices.ToArray(), c);
            HubAssembler.SetIntArray(matchSo, "mapRecommended", recommended.ToArray(), c);
            HubAssembler.SetBoolArray(matchSo, "mapPlayable", playable.ToArray(), c);
            HubAssembler.SetObjectArray(matchSo, "spawnMarkers", markers.ToArray(), c);
            matchSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(match);

            var flowSo = new SerializedObject(flow);
            HubAssembler.SetObject(flowSo, "match", match, c);
            HubAssembler.SetObject(flowSo, "launcher", launcher, c);
            HubAssembler.SetObject(flowSo, "levelSwitch", levelSwitch, c);
            flowSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(flow);

            // ---- the temporary status board ----
            Transform board = BuildBoard(layout, center, c);
            VersusStatusDisplay display = board.GetComponent<VersusStatusDisplay>();
            if (display == null) display = HubAssembler.AddUdon<VersusStatusDisplay>(board.gameObject, c);
            if (display == null) return;
            var displaySo = new SerializedObject(display);
            HubAssembler.SetObject(displaySo, "match", match, c);
            HubAssembler.SetObject(displaySo, "text", board.GetComponentInChildren<TextMeshProUGUI>(true), c);
            displaySo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(display);
            HubAssembler.SetInteractText(display, InteractText, c);

            HubAssembler.MarkDirty();
            lines.Add("versus: zone " + zone.position + " footprint " + layout.JoinSize.x + "x"
                + layout.JoinSize.y + " m, trigger " + layout.TriggerBottomM + ".."
                + (layout.TriggerBottomM + layout.TriggerHeightM) + " m above the floor, status board "
                + board.position + " maps=" + levelIds.Count);
        }

        /// <summary>Checks the Udon variables of the three behaviours after CopyProxyToUdon.</summary>
        internal static void Verify(HubAssembler.Counters c)
        {
            VersusMatch match = HubAssembler.FindOptional<VersusMatch>();
            if (match == null) return;
            HubAssembler.VerifyTable(match, new[]
            {
                "zoneHalfExtents", "mapLevelIds", "mapHubIndices", "mapRecommended", "mapPlayable",
                "spawnMarkers"
                // The synced match state (phase, roster, times…) is private run-time state: it is
                // not a serialized field, so CopyProxyToUdon never writes it and the editor table
                // has no entry for it until the program runs.
            }, c);
            VersusLocalFlow flow = HubAssembler.FindOptional<VersusLocalFlow>();
            if (flow != null) HubAssembler.VerifyTable(flow, new[] { "match", "launcher", "levelSwitch" }, c);
            VersusStatusDisplay display = HubAssembler.FindOptional<VersusStatusDisplay>();
            if (display != null) HubAssembler.VerifyTable(display, new[] { "match", "text" }, c);
        }

        private static MapSource Find(List<MapSource> sources, string levelId)
        {
            for (int i = 0; i < sources.Count; i++)
            {
                if (sources[i].LevelId == levelId) return sources[i];
            }
            return null;
        }

        // A world-space canvas (dark plate + one TMP text in the hub panel font) with a trigger
        // collider for the press. Its yaw is set at run time to face the viewer.
        private static Transform BuildBoard(VersusLayout layout, Transform center,
            HubAssembler.Counters c)
        {
            // The Canvas replaces the Transform with a RectTransform and destroys the old one, so
            // keep the GameObject and take its transform again afterwards.
            GameObject boardObject = HubAssembler.EnsureChild(null, StatusName, c).gameObject;
            Canvas canvas = boardObject.GetComponent<Canvas>();
            if (canvas == null) canvas = boardObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            Transform board = boardObject.transform;
            float scale = layout.CanvasMetresPerUnit;
            board.position = center.position + layout.StatusCentre;
            board.rotation = Quaternion.identity;
            board.localScale = new Vector3(scale, scale, scale);
            var rect = (RectTransform)board;
            rect.sizeDelta = layout.CanvasPx;

            BoxCollider press = board.GetComponent<BoxCollider>();
            if (press == null) press = board.gameObject.AddComponent<BoxCollider>();
            press.isTrigger = true;
            press.center = Vector3.zero;
            press.size = new Vector3(layout.CanvasPx.x, layout.CanvasPx.y, 40f);

            Transform plate = board.Find("Plate");
            if (plate == null)
            {
                var go = new GameObject("Plate", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                Undo.RegisterCreatedObjectUndo(go, "Create Plate");
                plate = go.transform;
                plate.SetParent(board, false);
                c.Created++;
            }
            Stretch((RectTransform)plate, 0f);
            Image image = plate.GetComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0.55f);
            image.raycastTarget = false;

            Transform label = board.Find("Text");
            if (label == null)
            {
                var go = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer),
                    typeof(TextMeshProUGUI));
                Undo.RegisterCreatedObjectUndo(go, "Create Text");
                label = go.transform;
                label.SetParent(board, false);
                c.Created++;
            }
            Stretch((RectTransform)label, 24f);
            TextMeshProUGUI text = label.GetComponent<TextMeshProUGUI>();
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(HubAssembler.PanelFontPath);
            if (font == null) c.Problems.Add("versus: no panel font asset at " + HubAssembler.PanelFontPath);
            else text.font = font;
            text.fontSize = layout.FontSize;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.color = Color.white;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Truncate;
            text.raycastTarget = false;
            text.text = VersusStatusText.Title;
            return board;
        }

        private static void Stretch(RectTransform rect, float margin)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(margin, margin);
            rect.offsetMax = new Vector2(-margin, -margin);
            rect.localScale = Vector3.one;
            rect.localRotation = Quaternion.identity;
        }
    }
}
