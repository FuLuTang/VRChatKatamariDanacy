using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRCKatamari.BallMotor;
using VRCKatamari.BallPresentation;
using VRCKatamari.Editor.BallPresentation;
using VRCKatamari.Hub;
using VRCKatamari.Pickup;
using VRCKatamari.Versus;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The ball pool of the versus round (VERSUS_MODE B3): <c>VersusBalls</c> at the scene root with the
    /// pool manager and eight ball objects <c>VersusBall_0..7</c> (the sync behaviour and the attached-props
    /// behaviour, a drawn ball with a core skin and ten stand-in boxes). Built here once, never instantiated at
    /// run time; the object of index k is roster cell k of the round.
    /// </summary>
    internal static partial class VersusAssembler
    {
        public const string BallsName = "VersusBalls";
        public const string BallPrefix = "VersusBall_";
        public const string DisplayName = "Display";
        public const string CoreName = "Core";
        public const string ProxyPrefix = "Proxy_";
        private const string ProxyMaterialName = "VersusRemoteProxy";

        // One display skin per slot, so the eight remote balls can be told apart: the n-th available core skin.
        private static void AssembleBalls(VersusLayout layout, VersusMatch match, VersusLocalFlow flow,
            LevelSwitchHost levelSwitch, List<int> hubIndices, Scene scene, HubAssembler.Counters c,
            List<string> lines)
        {
            // The local ball's motor and the maps' pickup hosts are the level switch's own.
            var switchSo = new SerializedObject(levelSwitch);
            KatamariBallMotor motor = ObjectField(switchSo, "motor") as KatamariBallMotor;
            if (motor == null)
            {
                c.Problems.Add("versus balls: the level switch has no motor to read the local ball from");
                return;
            }
            Object[] pickups = MapPickupHosts(levelSwitch, hubIndices, c, "versus balls");

            BallView view = CoreSkinAssembler.FindBallView(scene);
            var skinObjects = new List<GameObject>();
            var skinNumbers = new List<int>();
            if (view != null)
            {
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
            if (skinObjects.Count == 0)
                c.Notes.Add("versus balls: no core skin in the scene; the remote balls are plain white spheres");

            Transform root = HubAssembler.EnsureChild(null, BallsName, c);
            root.position = Vector3.zero;
            root.rotation = Quaternion.identity;
            root.localScale = Vector3.one;

            Material proxyMaterial = FindProxyMaterial(root);
            if (proxyMaterial == null)
            {
                Shader shader = Shader.Find("Standard");
                if (shader == null) { c.Problems.Add("versus balls: the Standard shader is not in the project"); return; }
                proxyMaterial = new Material(shader) { name = ProxyMaterialName };
            }
            proxyMaterial.color = layout.BallSync.ProxyColor;

            var syncs = new Object[VersusMatchMath.MaxPlayers];
            var propsBehaviours = new Object[VersusMatchMath.MaxPlayers];
            for (int cell = 0; cell < VersusMatchMath.MaxPlayers; cell++)
            {
                Transform ball = HubAssembler.EnsureChild(root, BallPrefix + cell, c);
                ball.localPosition = Vector3.zero;
                ball.localRotation = Quaternion.identity;
                ball.localScale = Vector3.one;

                Transform display = HubAssembler.EnsureChild(ball, DisplayName, c);
                display.localPosition = Vector3.zero;
                display.localRotation = Quaternion.identity;
                display.localScale = Vector3.one;
                Transform core = HubAssembler.EnsureChild(display, CoreName, c);
                core.localPosition = Vector3.zero;
                core.localRotation = Quaternion.identity;
                BuildSkin(core, cell, skinObjects, skinNumbers, c);

                var proxies = new Object[VersusBallAttachMath.MaxEntries];
                for (int p = 0; p < proxies.Length; p++) proxies[p] = BuildProxy(display, p, proxyMaterial, c);
                display.gameObject.SetActive(false);

                VersusBallSync sync = ball.GetComponent<VersusBallSync>();
                if (sync == null) sync = HubAssembler.AddUdon<VersusBallSync>(ball.gameObject, c);
                VersusBallProps props = ball.GetComponent<VersusBallProps>();
                if (props == null) props = HubAssembler.AddUdon<VersusBallProps>(ball.gameObject, c);
                if (sync == null || props == null) return;
                syncs[cell] = sync;
                propsBehaviours[cell] = props;

                VersusLayout.BallSyncSpec spec = layout.BallSync;
                var syncSo = new SerializedObject(sync);
                HubAssembler.SetInt(syncSo, "cell", cell, c);
                HubAssembler.SetObject(syncSo, "match", match, c);
                HubAssembler.SetObject(syncSo, "flow", flow, c);
                HubAssembler.SetObject(syncSo, "motor", motor, c);
                HubAssembler.SetObject(syncSo, "displayRoot", display, c);
                HubAssembler.SetObject(syncSo, "coreMesh", core, c);
                HubAssembler.SetFloat(syncSo, "minIntervalSeconds", spec.MinIntervalSeconds, c);
                HubAssembler.SetFloat(syncSo, "heartbeatSeconds", spec.HeartbeatSeconds, c);
                HubAssembler.SetFloat(syncSo, "positionToleranceM", spec.PositionToleranceM, c);
                HubAssembler.SetFloat(syncSo, "velocityToleranceMps", spec.VelocityToleranceMps, c);
                HubAssembler.SetFloat(syncSo, "interpolationDelaySeconds", spec.InterpolationDelaySeconds, c);
                HubAssembler.SetFloat(syncSo, "maxExtrapolateSeconds", spec.MaxExtrapolateSeconds, c);
                HubAssembler.SetFloat(syncSo, "snapDistanceM", spec.SnapDistanceM, c);
                HubAssembler.SetFloat(syncSo, "staleSeconds", spec.StaleSeconds, c);
                syncSo.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(sync);

                var propsSo = new SerializedObject(props);
                HubAssembler.SetObject(propsSo, "ball", sync, c);
                HubAssembler.SetObject(propsSo, "match", match, c);
                HubAssembler.SetObject(propsSo, "motor", motor, c);
                HubAssembler.SetObjectArray(propsSo, "mapPickupHosts", pickups, c);
                HubAssembler.SetObjectArray(propsSo, "proxies", proxies, c);
                HubAssembler.SetFloat(propsSo, "sendIntervalSeconds", spec.PropsSendSeconds, c);
                propsSo.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(props);
            }

            VersusBallPool pool = root.GetComponent<VersusBallPool>();
            if (pool == null) pool = HubAssembler.AddUdon<VersusBallPool>(root.gameObject, c);
            if (pool == null) return;
            var poolSo = new SerializedObject(pool);
            HubAssembler.SetObject(poolSo, "match", match, c);
            HubAssembler.SetObject(poolSo, "flow", flow, c);
            HubAssembler.SetObject(poolSo, "motor", motor, c);
            HubAssembler.SetObjectArray(poolSo, "balls", syncs, c);
            HubAssembler.SetObjectArray(poolSo, "props", propsBehaviours, c);
            HubAssembler.SetBool(poolSo, "bounceEnabled", layout.BallSync.BounceEnabled, c);
            HubAssembler.SetFloat(poolSo, "restitution", layout.BallSync.BounceRestitution, c);
            HubAssembler.SetFloat(poolSo, "separationGain", layout.BallSync.BounceSeparationGain, c);
            HubAssembler.SetFloat(poolSo, "maxDeltaMps", layout.BallSync.BounceMaxDeltaMps, c);
            HubAssembler.SetFloat(poolSo, "logIntervalSeconds", layout.BallSync.LogIntervalSeconds, c);
            poolSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(pool);

            lines.Add("versus: ball pool " + BallsName + " with " + VersusMatchMath.MaxPlayers + " balls, skins "
                + (skinNumbers.Count == 0 ? "none (white spheres)" : string.Join(",", skinNumbers.ConvertAll(n => n.ToString()).ToArray()))
                + ", " + VersusBallAttachMath.MaxEntries + " prop stand-ins each, pickup hosts "
                + CountNonNull(pickups) + "/" + pickups.Length + ", payload " + VersusBallSyncMath.PayloadBytes + " B");
        }

        // The pickup host of every map row of the arbiter, in the row order: the level switch's own (by hub index).
        // A row without one is a note: the versus code that needs a host for that map says so itself.
        private static Object[] MapPickupHosts(LevelSwitchHost levelSwitch, List<int> hubIndices,
            HubAssembler.Counters c, string who)
        {
            var switchSo = new SerializedObject(levelSwitch);
            var pickups = new Object[hubIndices.Count];
            SerializedProperty hosts = switchSo.FindProperty("pickupHosts");
            for (int i = 0; i < hubIndices.Count; i++)
            {
                if (hosts != null && hubIndices[i] >= 0 && hubIndices[i] < hosts.arraySize)
                    pickups[i] = hosts.GetArrayElementAtIndex(hubIndices[i]).objectReferenceValue as PickupFieldHost;
                if (pickups[i] == null)
                    c.Notes.Add(who + ": map row " + i + " has no pickup host");
            }
            return pickups;
        }

        // The drawn ball: a copy of the n-th core skin (cell n), or a unit sphere when the scene has no skin.
        private static void BuildSkin(Transform core, int cell, List<GameObject> skinObjects, List<int> skinNumbers,
            HubAssembler.Counters c)
        {
            for (int i = core.childCount - 1; i >= 0; i--)
            {
                Undo.DestroyObjectImmediate(core.GetChild(i).gameObject);
            }
            GameObject made;
            if (skinObjects.Count > 0)
            {
                int pick = cell % skinObjects.Count;
                made = Object.Instantiate(skinObjects[pick], core, false);
                made.name = "Skin_" + skinNumbers[pick].ToString("00");
                made.SetActive(true);
                MeshRenderer renderer = made.GetComponent<MeshRenderer>();
                if (renderer != null) renderer.enabled = true;
            }
            else
            {
                made = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                made.name = "Skin_sphere";
                made.transform.SetParent(core, false);
            }
            // Visual only: no collider, no behaviour copied from the local ball's skin.
            foreach (Collider collider in made.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
            Undo.RegisterCreatedObjectUndo(made, "Create remote ball skin");
            c.Created++;
        }

        private static Transform BuildProxy(Transform display, int index, Material material, HubAssembler.Counters c)
        {
            string name = ProxyPrefix + index;
            Transform proxy = display.Find(name);
            if (proxy == null)
            {
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = name;
                Collider collider = cube.GetComponent<Collider>();
                if (collider != null) Object.DestroyImmediate(collider);
                Undo.RegisterCreatedObjectUndo(cube, "Create " + name);
                cube.transform.SetParent(display, false);
                proxy = cube.transform;
                c.Created++;
            }
            proxy.localPosition = Vector3.zero;
            proxy.localRotation = Quaternion.identity;
            proxy.localScale = Vector3.one * 0.1f;
            MeshRenderer renderer = proxy.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            proxy.gameObject.SetActive(false);
            return proxy;
        }

        // The material the stand-ins already share, so a re-run changes its colour instead of making another.
        private static Material FindProxyMaterial(Transform root)
        {
            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i].transform.name.StartsWith(ProxyPrefix) && renderers[i].sharedMaterial != null
                    && renderers[i].sharedMaterial.name == ProxyMaterialName) return renderers[i].sharedMaterial;
            }
            return null;
        }

        private static Object ObjectField(SerializedObject so, string field)
        {
            SerializedProperty property = so.FindProperty(field);
            return property == null ? null : property.objectReferenceValue;
        }

        private static int CountNonNull(Object[] items)
        {
            int count = 0;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] != null) count++;
            }
            return count;
        }

        /// <summary>Checks the ball pool's Udon variables and its shape after CopyProxyToUdon.</summary>
        private static void VerifyBalls(VersusMatch match, HubAssembler.Counters c)
        {
            VersusBallPool pool = HubAssembler.FindOptional<VersusBallPool>();
            if (pool == null)
            {
                c.Problems.Add("versus: the ball pool '" + BallsName + "' is missing");
                return;
            }
            // Only the serialized fields are named: the synced variables are private run-time state and
            // UdonSharp exports no editor variable for them.
            HubAssembler.VerifyTable(pool, new[]
            {
                "match", "flow", "motor", "balls", "props", "bounceEnabled", "restitution", "separationGain",
                "maxDeltaMps", "logIntervalSeconds"
            }, c);
            // Inactive ones too: nothing in the pool is switched off except the drawn ball.
            VersusBallSync[] syncs = Object.FindObjectsOfType<VersusBallSync>(true);
            VersusBallProps[] props = Object.FindObjectsOfType<VersusBallProps>(true);
            for (int i = 0; i < syncs.Length; i++)
            {
                HubAssembler.VerifyTable(syncs[i], new[]
                {
                    "cell", "match", "flow", "motor", "displayRoot", "coreMesh", "minIntervalSeconds", "heartbeatSeconds",
                    "positionToleranceM", "velocityToleranceMps", "ownershipGraceSeconds", "interpolationDelaySeconds",
                    "maxExtrapolateSeconds", "snapDistanceM", "staleSeconds"
                }, c);
            }
            for (int i = 0; i < props.Length; i++)
            {
                HubAssembler.VerifyTable(props[i], new[]
                {
                    "ball", "match", "motor", "mapPickupHosts", "proxies", "checkIntervalSeconds", "sendIntervalSeconds",
                    "minProxySizeM", "maxProxySizeM"
                }, c);
            }
            if (syncs.Length != VersusMatchMath.MaxPlayers || props.Length != VersusMatchMath.MaxPlayers)
                c.Problems.Add("versus: expected " + VersusMatchMath.MaxPlayers + " ball sync and props behaviours,"
                    + " found " + syncs.Length + " and " + props.Length);
            var cells = new bool[VersusMatchMath.MaxPlayers];
            var serialized = new List<string>();
            for (int i = 0; i < syncs.Length; i++)
            {
                var so = new SerializedObject(syncs[i]);
                int cell = so.FindProperty("cell").intValue;
                if (cell < 0 || cell >= cells.Length || cells[cell])
                    serialized.Add(syncs[i].name + " cell=" + cell);
                else cells[cell] = true;
                if (so.FindProperty("displayRoot").objectReferenceValue == null || so.FindProperty("coreMesh").objectReferenceValue == null)
                    c.Problems.Add("versus: ball '" + syncs[i].name + "' has no drawn ball wired");
            }
            if (serialized.Count > 0)
                c.Problems.Add("versus: ball cells are not 0-7 once each: " + string.Join(", ", serialized.ToArray()));
            // Stand-ins: ten per drawn ball, found by name among all objects, inactive ones included.
            int proxies = 0;
            Transform[] all = GameObject.Find(BallsName) == null ? new Transform[0]
                : GameObject.Find(BallsName).GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].name.StartsWith(ProxyPrefix)) proxies++;
            }
            int expected = VersusMatchMath.MaxPlayers * VersusBallAttachMath.MaxEntries;
            if (proxies != expected)
                c.Problems.Add("versus: expected " + expected + " prop stand-ins (" + VersusBallAttachMath.MaxEntries
                    + " per ball), found " + proxies);
        }
    }
}
