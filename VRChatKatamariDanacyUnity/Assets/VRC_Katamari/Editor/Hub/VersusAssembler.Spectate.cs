using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRCKatamari.Hub;
using VRCKatamari.Versus;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The local spectator of the versus round (VERSUS_MODE B6): <c>VersusSpectate</c> at the scene root with its one
    /// camera <c>SpectateCamera</c> (disabled, rendering into the RenderTexture asset
    /// <see cref="RenderTexturePath"/>, which is created once and kept so its GUID stays). The picture on the north
    /// board and the buttons of the west board are built with the boards (<c>BuildNorthBoard</c>, <c>BuildWestBoard</c>)
    /// and wired to this behaviour there.
    /// </summary>
    internal static partial class VersusAssembler
    {
        public const string SpectateName = "VersusSpectate";
        public const string SpectateCameraName = "SpectateCamera";
        public const string RenderTextureFolder = "Assets/VRC_Katamari/Art/Hub/Versus";
        public const string RenderTexturePath = RenderTextureFolder + "/RT_VersusSpectate.renderTexture";

        // The camera draws everything but these layers: UI (5), Player (9), PlayerLocal (10), MirrorReflection (11).
        private const int SpectateExcludedLayers = (1 << 5) | (1 << 9) | (1 << 10) | (1 << 11);

        // The camera's own behaviour, its RenderTexture and the references that do not depend on the boards. Null (with a
        // problem listed) when something it needs is missing; the boards are then built without a spectator.
        private static VersusSpectate AssembleSpectate(VersusLayout layout, VersusMatch match, VersusLocalFlow flow,
            LevelSwitchHost levelSwitch, List<int> hubIndices, Scene scene, HubAssembler.Counters c, List<string> lines)
        {
            VersusLayout.SpectateSpec spec = layout.Spectate;
            Transform roundRoot = HubAssembler.FindRoot(scene, RoundName);
            VersusLedgerClient ledgerClient = roundRoot != null ? roundRoot.GetComponent<VersusLedgerClient>() : null;
            Transform ballsRoot = HubAssembler.FindRoot(scene, BallsName);
            if (ledgerClient == null || ballsRoot == null)
            {
                c.Problems.Add("versus spectate: the ledger client or the ball pool is missing; the spectator was not built");
                return null;
            }

            RenderTexture texture = EnsureSpectateTexture(spec, c);
            if (texture == null) return null;

            Transform root = HubAssembler.EnsureChild(null, SpectateName, c);
            root.position = Vector3.zero;
            root.rotation = Quaternion.identity;
            root.localScale = Vector3.one;
            Transform cameraTransform = HubAssembler.EnsureChild(root, SpectateCameraName, c);
            Camera camera = cameraTransform.GetComponent<Camera>();
            if (camera == null) camera = Undo.AddComponent<Camera>(cameraTransform.gameObject);
            ConfigureSpectateCamera(camera, texture);

            VersusSpectate spectate = root.GetComponent<VersusSpectate>();
            if (spectate == null) spectate = HubAssembler.AddUdon<VersusSpectate>(root.gameObject, c);
            if (spectate == null) return null;

            // The eight ball objects by cell, and each one knows the spectator (a spectator draws the remote balls).
            var balls = new Object[VersusMatchMath.MaxPlayers];
            for (int cell = 0; cell < balls.Length; cell++)
            {
                Transform ball = ballsRoot.Find(BallPrefix + cell);
                VersusBallSync sync = ball != null ? ball.GetComponent<VersusBallSync>() : null;
                balls[cell] = sync;
                if (sync == null)
                {
                    c.Problems.Add("versus spectate: " + BallPrefix + cell + " has no VersusBallSync");
                    continue;
                }
                var syncSo = new SerializedObject(sync);
                HubAssembler.SetObject(syncSo, "spectate", spectate, c);
                syncSo.ApplyModifiedPropertiesWithoutUndo();
                if (!c.Proxies.Contains(sync)) c.Proxies.Add(sync);
            }

            // The playable area of each map row's island (the level switch's own boxes, by hub index).
            var centres = new Vector3[hubIndices.Count];
            var halves = new Vector3[hubIndices.Count];
            var switchSo = new SerializedObject(levelSwitch);
            SerializedProperty boxCentres = switchSo.FindProperty("islandCenters");
            SerializedProperty boxHalves = switchSo.FindProperty("islandHalfExtents");
            int boxed = 0;
            for (int i = 0; i < hubIndices.Count; i++)
            {
                int hub = hubIndices[i];
                if (boxCentres != null && boxHalves != null && hub >= 0 && hub < boxCentres.arraySize && hub < boxHalves.arraySize)
                {
                    centres[i] = boxCentres.GetArrayElementAtIndex(hub).vector3Value;
                    halves[i] = boxHalves.GetArrayElementAtIndex(hub).vector3Value;
                    boxed++;
                }
                else
                {
                    c.Notes.Add("versus spectate: map row " + i + " has no island box; its bird's-eye frame is a 200 m square");
                    centres[i] = Vector3.zero;
                    halves[i] = new Vector3(100f, 20f, 100f);
                }
            }

            var so = new SerializedObject(spectate);
            HubAssembler.SetObject(so, "match", match, c);
            HubAssembler.SetObject(so, "flow", flow, c);
            HubAssembler.SetObject(so, "levelSwitch", levelSwitch, c);
            HubAssembler.SetObject(so, "ledgerClient", ledgerClient, c);
            HubAssembler.SetObjectArray(so, "balls", balls, c);
            HubAssembler.SetObject(so, "viewCamera", camera, c);
            SetVector3Array(so, "mapArenaCentres", centres, c);
            SetVector3Array(so, "mapArenaHalves", halves, c);
            HubAssembler.SetFloat(so, "viewWidthMm", spec.PictureWidthMm, c);
            HubAssembler.SetFloat(so, "viewHeightMm", spec.PictureHeightMm, c);
            HubAssembler.SetFloat(so, "markerMinMm", spec.MarkerMinMm, c);
            HubAssembler.SetFloat(so, "markerMaxMm", spec.MarkerMaxMm, c);
            HubAssembler.SetFloat(so, "renderFps", spec.RenderFps, c);
            HubAssembler.SetBool(so, "birdFitArena", spec.BirdFitArena, c);
            HubAssembler.SetFloat(so, "birdMarginM", spec.BirdMarginM, c);
            HubAssembler.SetFloat(so, "birdMinHalfM", spec.BirdMinHalfM, c);
            HubAssembler.SetFloat(so, "birdClearanceM", spec.BirdClearanceM, c);
            HubAssembler.SetFloat(so, "birdHalfLifeSeconds", spec.BirdHalfLifeSeconds, c);
            HubAssembler.SetFloat(so, "followBackRadii", spec.FollowBackRadii, c);
            HubAssembler.SetFloat(so, "followUpRadii", spec.FollowUpRadii, c);
            HubAssembler.SetFloat(so, "followAimLiftRadii", spec.FollowAimLiftRadii, c);
            HubAssembler.SetFloat(so, "followFieldOfView", spec.FollowFieldOfView, c);
            HubAssembler.SetFloat(so, "followMinSpeedMps", spec.FollowMinSpeedMps, c);
            HubAssembler.SetFloat(so, "followHeadingHalfLifeSeconds", spec.FollowHeadingHalfLifeSeconds, c);
            HubAssembler.SetFloat(so, "followPoseHalfLifeSeconds", spec.FollowPoseHalfLifeSeconds, c);
            HubAssembler.SetFloat(so, "logIntervalSeconds", spec.LogIntervalSeconds, c);
            so.ApplyModifiedPropertiesWithoutUndo();
            if (!c.Proxies.Contains(spectate)) c.Proxies.Add(spectate);

            lines.Add("versus: spectator " + SpectateName + " camera " + texture.width + "x" + texture.height + " at "
                + spec.RenderFps + " fps, island boxes " + boxed + "/" + hubIndices.Count + ", RenderTexture "
                + RenderTexturePath);
            return spectate;
        }

        // The RenderTexture asset: created once, resized in place when the layout's size changes (the GUID stays).
        private static RenderTexture EnsureSpectateTexture(VersusLayout.SpectateSpec spec, HubAssembler.Counters c)
        {
            var texture = AssetDatabase.LoadAssetAtPath<RenderTexture>(RenderTexturePath);
            if (texture == null)
            {
                if (!AssetDatabase.IsValidFolder(RenderTextureFolder))
                    AssetDatabase.CreateFolder("Assets/VRC_Katamari/Art/Hub", "Versus");
                texture = new RenderTexture(spec.RenderWidthPx, spec.RenderHeightPx, 16, RenderTextureFormat.ARGB32);
                texture.name = "RT_VersusSpectate";
                texture.antiAliasing = 1;
                texture.useMipMap = false;
                texture.autoGenerateMips = false;
                texture.filterMode = FilterMode.Bilinear;
                texture.wrapMode = TextureWrapMode.Clamp;
                AssetDatabase.CreateAsset(texture, RenderTexturePath);
                AssetDatabase.SaveAssets();
                c.Created++;
                texture = AssetDatabase.LoadAssetAtPath<RenderTexture>(RenderTexturePath);
                if (texture == null)
                {
                    c.Problems.Add("versus spectate: the RenderTexture asset could not be created at " + RenderTexturePath);
                    return null;
                }
                return texture;
            }
            if (texture.width != spec.RenderWidthPx || texture.height != spec.RenderHeightPx)
            {
                texture.Release();
                texture.width = spec.RenderWidthPx;
                texture.height = spec.RenderHeightPx;
                EditorUtility.SetDirty(texture);
                AssetDatabase.SaveAssets();
                c.Changed++;
            }
            return texture;
        }

        // Disabled (rendered by hand), no AudioListener, no stereo, no MSAA/HDR/occlusion culling: the cheapest second view.
        private static void ConfigureSpectateCamera(Camera camera, RenderTexture texture)
        {
            camera.enabled = false;
            camera.tag = "Untagged";
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.backgroundColor = new Color(0.16f, 0.17f, 0.15f, 1f);
            camera.cullingMask = ~SpectateExcludedLayers;
            camera.orthographic = false;
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 300f;
            camera.depth = -50f;
            camera.targetTexture = texture;
            camera.stereoTargetEye = StereoTargetEyeMask.None;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.allowDynamicResolution = false;
            camera.useOcclusionCulling = false;
            camera.renderingPath = RenderingPath.UsePlayerSettings;
            AudioListener listener = camera.GetComponent<AudioListener>();
            if (listener != null) Object.DestroyImmediate(listener);
            EditorUtility.SetDirty(camera);
        }

        private static bool SetVector3Array(SerializedObject so, string field, Vector3[] values, HubAssembler.Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                c.Problems.Add("versus spectate: no serialized field '" + field + "' on " + so.targetObject.name);
                return false;
            }
            bool same = property.arraySize == values.Length;
            for (int i = 0; same && i < values.Length; i++)
                same = property.GetArrayElementAtIndex(i).vector3Value == values[i];
            if (same) return false;
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).vector3Value = values[i];
            c.Changed++;
            return true;
        }

        /// <summary>Checks the spectator's Udon variables and that its camera is the disabled, textured one.</summary>
        private static void VerifySpectate(HubAssembler.Counters c)
        {
            VersusSpectate[] all = Object.FindObjectsOfType<VersusSpectate>(true);
            if (all.Length != 1)
            {
                c.Problems.Add("versus spectate: expected 1 VersusSpectate, found " + all.Length);
                return;
            }
            VersusSpectate spectate = all[0];
            HubAssembler.VerifyTable(spectate, new[]
            {
                "match", "flow", "levelSwitch", "ledgerClient", "balls", "viewCamera", "mapArenaCentres", "mapArenaHalves",
                "markerGroup", "markerRects", "markerObjects", "viewWidthMm", "viewHeightMm", "renderFps"
            }, c);
            Camera[] cameras = Object.FindObjectsOfType<Camera>(true);
            int spectator = 0;
            for (int i = 0; i < cameras.Length; i++)
            {
                if (cameras[i].name != SpectateCameraName) continue;
                spectator++;
                if (cameras[i].enabled) c.Problems.Add("versus spectate: the spectator camera is saved enabled (it renders by hand while watching)");
                if (cameras[i].targetTexture == null) c.Problems.Add("versus spectate: the spectator camera has no Target Texture");
                if (cameras[i].GetComponent<AudioListener>() != null) c.Problems.Add("versus spectate: the spectator camera has an AudioListener");
            }
            if (spectator != 1) c.Problems.Add("versus spectate: expected 1 '" + SpectateCameraName + "', found " + spectator);
        }
    }
}
