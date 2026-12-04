using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRCKatamari.BallMotor;
using VRCKatamari.Editor.Story;
using VRCKatamari.Hub;
using VRCKatamari.Riding;
using VRCKatamari.Versus;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The swallow, respawn and in-field forfeit objects of the versus round (VERSUS_MODE B5, part A): built here,
    /// never at run time.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description><see cref="VersusSwallowClient"/> on the round object, and the swallow wiring of the existing
    /// behaviours: the ledger gets the eight ball objects and the motor (the owner's positions), every
    /// <see cref="VersusBallSync"/> the ledger and a protection shell under its drawn ball, the pool the ledger.</description></item>
    /// <item><description><c>VersusOwnHalo</c> under <c>VersusBalls</c>: the local ball's protection shell.</description></item>
    /// <item><description>Two world-space canvases under the rider's <c>RidePanels</c> (they follow the view like the exit
    /// panel): <c>VersusSwallowPanel</c> (the swallow lines, straight ahead and up) and <c>VersusForfeitPanel</c> (the
    /// forfeit button, under the exit button). Both are rebuilt on every run.</description></item>
    /// </list>
    /// </remarks>
    internal static partial class VersusAssembler
    {
        public const string SwallowPanelName = "VersusSwallowPanel";
        public const string ForfeitPanelName = "VersusForfeitPanel";
        public const string ForfeitButtonName = "VersusForfeitButton";
        public const string ProtectHaloName = "ProtectHalo";
        public const string OwnHaloName = "VersusOwnHalo";
        private const string HaloMaterialName = "VersusProtectHalo";

        // The rider's panel layout (RideUxAssembler: 1.6 m from the eye, 1.4 mm per canvas unit; the exit panel is at
        // azimuth 24, elevation -8, 360 x 150 units).
        private const float RidePanelDistance = 1.6f;
        private const float RidePanelScale = 0.0014f;
        private const float SwallowAzimuth = 0f;
        private const float SwallowElevation = 16f;
        private static readonly Vector2 SwallowSize = new Vector2(900f, 200f);
        private const float ForfeitAzimuth = 24f;
        private const float ForfeitElevation = -17f;
        private static readonly Vector2 ForfeitSize = new Vector2(360f, 90f);
        private static readonly Color HaloColor = new Color(0.55f, 0.85f, 1f, 0.28f);

        private static void AssembleSwallow(VersusLayout layout, VersusMatch match, VersusLocalFlow flow, Transform round,
            List<MapSource> maps, HubAssembler.Counters c, List<string> lines)
        {
            VersusLedger ledger = round.GetComponent<VersusLedger>();
            LevelSwitchHost levelSwitch = HubAssembler.FindOptional<LevelSwitchHost>();
            KatamariBallMotor motor = levelSwitch != null
                ? ObjectField(new SerializedObject(levelSwitch), "motor") as KatamariBallMotor : null;
            UnityEngine.SceneManagement.Scene scene = round.gameObject.scene;
            Transform ballsRoot = HubAssembler.FindRoot(scene, BallsName);
            VersusBallPool pool = ballsRoot != null ? ballsRoot.GetComponent<VersusBallPool>() : null;
            if (ledger == null || motor == null || ballsRoot == null || pool == null)
            {
                c.Problems.Add("versus swallow: needs the ledger, the motor and the ball pool first (ledger="
                    + (ledger != null) + " motor=" + (motor != null) + " pool=" + (pool != null) + ")");
                return;
            }

            // ---- the eight ball objects: the ledger reads them, each gets the ledger and a protection shell ----
            Material haloMaterial = HaloMaterial();
            if (haloMaterial == null)
            {
                c.Problems.Add("versus swallow: no shader for the protection shell (Sprites/Default)");
                return;
            }
            var syncs = new Object[VersusMatchMath.MaxPlayers];
            int shells = 0;
            for (int cell = 0; cell < VersusMatchMath.MaxPlayers; cell++)
            {
                Transform ball = ballsRoot.Find(BallPrefix + cell);
                VersusBallSync sync = ball != null ? ball.GetComponent<VersusBallSync>() : null;
                Transform display = ball != null ? ball.Find(DisplayName) : null;
                if (sync == null || display == null)
                {
                    c.Problems.Add("versus swallow: ball object " + cell + " is missing");
                    continue;
                }
                syncs[cell] = sync;
                Transform halo = BuildHalo(display, ProtectHaloName, haloMaterial, c);
                shells++;
                var syncSo = new SerializedObject(sync);
                HubAssembler.SetObject(syncSo, "ledger", ledger, c);
                HubAssembler.SetObject(syncSo, "protectHalo", halo, c);
                syncSo.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(sync);
            }

            var ledgerSo = new SerializedObject(ledger);
            HubAssembler.SetObjectArray(ledgerSo, "balls", syncs, c);
            HubAssembler.SetObject(ledgerSo, "motor", motor, c);
            ledgerSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(ledger);

            var poolSo = new SerializedObject(pool);
            HubAssembler.SetObject(poolSo, "ledger", ledger, c);
            poolSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(pool);

            Transform ownHalo = BuildHalo(ballsRoot, OwnHaloName, haloMaterial, c);

            // ---- the panels in front of the rider ----
            Transform panels = FindRidePanels();
            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(HubAssembler.PanelFontPath);
            if (font == null) c.Problems.Add("versus swallow: no panel font asset at " + HubAssembler.PanelFontPath);
            GameObject swallowPanel = null;
            TextMeshProUGUI title = null;
            TextMeshProUGUI detail = null;
            GameObject forfeitPanel = null;
            if (panels == null)
            {
                c.Problems.Add("versus swallow: no " + RideUxAssembler.PanelRootName
                    + " in the scene (run the ride UX assembly first); no swallow text, no forfeit button");
            }
            else
            {
                swallowPanel = RebuildRideCanvas(panels, SwallowPanelName, SwallowSize, SwallowAzimuth, SwallowElevation, c);
                title = PanelText("Title", swallowPanel.transform, font, 64f, new Vector2(0f, 0.45f), new Vector2(1f, 1f));
                detail = PanelText("Detail", swallowPanel.transform, font, 40f, new Vector2(0f, 0f), new Vector2(1f, 0.45f));
                title.text = VersusSwallowMath.VictimLine("Player");
                detail.text = VersusSwallowMath.RespawnCountdownLine(6f);
                swallowPanel.SetActive(false);

                forfeitPanel = RebuildRideCanvas(panels, ForfeitPanelName, ForfeitSize, ForfeitAzimuth, ForfeitElevation, c);
            }

            // ---- the swallow client on the round object ----
            VersusSwallowClient client = round.GetComponent<VersusSwallowClient>();
            if (client == null) client = HubAssembler.AddUdon<VersusSwallowClient>(round.gameObject, c);
            if (client == null) return;
            var clientSo = new SerializedObject(client);
            HubAssembler.SetObject(clientSo, "match", match, c);
            HubAssembler.SetObject(clientSo, "ledger", ledger, c);
            HubAssembler.SetObject(clientSo, "flow", flow, c);
            HubAssembler.SetObject(clientSo, "motor", motor, c);
            HubAssembler.SetObjectArray(clientSo, "balls", syncs, c);
            HubAssembler.SetObject(clientSo, "textPanel", swallowPanel, c);
            HubAssembler.SetObject(clientSo, "titleText", title, c);
            HubAssembler.SetObject(clientSo, "detailText", detail, c);
            HubAssembler.SetObject(clientSo, "ownHalo", ownHalo, c);
            clientSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(client);

            // ---- the forfeit button ----
            string forfeitNote = "no forfeit button";
            if (forfeitPanel != null)
            {
                VersusForfeitButton button = BuildForfeitButton(forfeitPanel.transform, font, match, flow, c);
                if (button != null) forfeitNote = "forfeit button on " + ForfeitPanelName;
            }

            lines.Add("versus: swallow client on " + RoundName + ", " + shells + " ball protection shells + "
                + OwnHaloName + ", ledger reads " + CountNonNull(syncs) + " ball objects, " + forfeitNote
                + ", swallow ratio " + VersusSwallowMath.SwallowRatio + ", respawn " + VersusSwallowMath.RespawnDelaySeconds
                + " s, protection " + VersusSwallowMath.ProtectSeconds + " s, sync +88 B on the ledger");
        }

        private static Transform FindRidePanels()
        {
            Transform[] all = Object.FindObjectsOfType<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].name == RideUxAssembler.PanelRootName) return all[i];
            }
            return null;
        }

        private static Material HaloMaterial()
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) return null;
            var material = new Material(shader) { name = HaloMaterialName };
            material.color = HaloColor;
            return material;
        }

        // A unit sphere without collider or shadow, switched off; the behaviours scale and switch it at run time.
        private static Transform BuildHalo(Transform parent, string name, Material material, HubAssembler.Counters c)
        {
            Transform old = parent.Find(name);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = name;
            Object.DestroyImmediate(sphere.GetComponent<Collider>());
            Undo.RegisterCreatedObjectUndo(sphere, "Create " + name);
            sphere.transform.SetParent(parent, false);
            sphere.transform.localPosition = Vector3.zero;
            sphere.transform.localRotation = Quaternion.identity;
            sphere.transform.localScale = Vector3.one;
            MeshRenderer renderer = sphere.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            sphere.SetActive(false);
            c.Created++;
            return sphere.transform;
        }

        // A world-space canvas under RidePanels, placed like the rider's other panels (RideViewMath).
        private static GameObject RebuildRideCanvas(Transform panels, string name, Vector2 size, float azimuth,
            float elevation, HubAssembler.Counters c)
        {
            Transform old = panels.Find(name);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            go.layer = panels.gameObject.layer;
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            go.transform.SetParent(panels, false);
            var rect = (RectTransform)go.transform;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            rect.localPosition = RideViewMath.HudLocalPosition(RidePanelDistance, azimuth, elevation);
            rect.localRotation = RideViewMath.HudLocalRotation(azimuth, elevation);
            rect.localScale = new Vector3(RidePanelScale, RidePanelScale, RidePanelScale);
            c.Created++;
            return go;
        }

        private static TextMeshProUGUI PanelText(string name, Transform parent, TMP_FontAsset font, float size,
            Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.fontSize = size;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Chalk;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            return text;
        }

        // The button: its own object filling the panel, with a trigger collider and the behaviour; the plate and the label
        // are its child "Face", which the behaviour switches with the collider.
        private static VersusForfeitButton BuildForfeitButton(Transform panel, TMP_FontAsset font, VersusMatch match,
            VersusLocalFlow flow, HubAssembler.Counters c)
        {
            var go = new GameObject(ForfeitButtonName, typeof(RectTransform));
            go.layer = panel.gameObject.layer;
            go.transform.SetParent(panel, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(ForfeitSize.x, ForfeitSize.y, 40f);
            box.center = Vector3.zero;

            var face = new GameObject("Face", typeof(RectTransform));
            face.layer = go.layer;
            face.transform.SetParent(go.transform, false);
            var faceRect = (RectTransform)face.transform;
            faceRect.anchorMin = Vector2.zero;
            faceRect.anchorMax = Vector2.one;
            faceRect.offsetMin = Vector2.zero;
            faceRect.offsetMax = Vector2.zero;
            Image plate = face.AddComponent<Image>();
            plate.color = new Color(0.35f, 0.32f, 0.28f, 0.9f);
            plate.raycastTarget = false;
            TextMeshProUGUI label = PanelText("Label", face.transform, font, 34f, Vector2.zero, Vector2.one);
            label.text = VersusSwallowMath.ForfeitIdleLabel;
            c.Created += 2;

            VersusForfeitButton button = HubAssembler.AddUdon<VersusForfeitButton>(go, c);
            if (button == null) return null;
            BallRideStation ride = HubAssembler.FindOptional<BallRideStation>();
            if (ride == null) c.Notes.Add("versus swallow: no BallRideStation; the forfeit button cannot ignore dash charges");
            var so = new SerializedObject(button);
            HubAssembler.SetObject(so, "match", match, c);
            HubAssembler.SetObject(so, "flow", flow, c);
            HubAssembler.SetObject(so, "ride", ride, c);
            HubAssembler.SetObject(so, "face", face, c);
            HubAssembler.SetObject(so, "pressCollider", box, c);
            HubAssembler.SetObject(so, "label", label, c);
            so.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(button);
            HubAssembler.SetInteractText(button, VersusSwallowMath.ForfeitIdleLabel, c);
            face.SetActive(false);
            box.enabled = false;
            return button;
        }

        /// <summary>Checks the swallow objects' Udon variables after CopyProxyToUdon.</summary>
        private static void VerifySwallow(VersusMatch match, HubAssembler.Counters c)
        {
            VersusSwallowClient[] clients = Object.FindObjectsOfType<VersusSwallowClient>(true);
            VersusForfeitButton[] buttons = Object.FindObjectsOfType<VersusForfeitButton>(true);
            if (clients.Length != 1 || buttons.Length != 1)
            {
                c.Problems.Add("versus: expected one swallow client and one forfeit button, found " + clients.Length + ", "
                    + buttons.Length);
            }
            if (clients.Length > 0)
            {
                HubAssembler.VerifyTable(clients[0], new[]
                {
                    "match", "ledger", "flow", "motor", "balls", "textPanel", "titleText", "detailText", "ownHalo",
                    "swallowerLineSeconds", "haloScale"
                }, c);
            }
            if (buttons.Length > 0)
            {
                HubAssembler.VerifyTable(buttons[0], new[]
                {
                    "match", "flow", "ride", "face", "pressCollider", "label", "confirmSeconds"
                }, c);
            }
            // The fields this part added to the B3/B4 behaviours.
            VersusLedger[] ledgers = Object.FindObjectsOfType<VersusLedger>(true);
            if (ledgers.Length == 1) HubAssembler.VerifyTable(ledgers[0], new[] { "balls", "motor" }, c);
            VersusBallPool[] pools = Object.FindObjectsOfType<VersusBallPool>(true);
            if (pools.Length == 1) HubAssembler.VerifyTable(pools[0], new[] { "ledger" }, c);
            VersusBallSync[] syncs = Object.FindObjectsOfType<VersusBallSync>(true);
            int withShell = 0;
            for (int i = 0; i < syncs.Length; i++)
            {
                HubAssembler.VerifyTable(syncs[i], new[] { "ledger", "protectHalo", "protectHaloScale" }, c);
                var so = new SerializedObject(syncs[i]);
                SerializedProperty halo = so.FindProperty("protectHalo");
                if (halo != null && halo.objectReferenceValue != null) withShell++;
            }
            if (withShell != syncs.Length)
                c.Problems.Add("versus: " + withShell + " of " + syncs.Length + " ball objects have a protection shell");
        }
    }
}
