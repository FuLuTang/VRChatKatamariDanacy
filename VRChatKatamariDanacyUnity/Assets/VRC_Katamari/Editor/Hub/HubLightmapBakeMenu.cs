using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VRCKatamari.Editor.LevelBuild;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The hall's baked lighting in the scene: Unity places it, Blender fills it (owner/Lead
    /// 2026-11-27, <c>.work/notes/reports/hub_blender_bake.md</c>).
    /// <list type="number">
    /// <item>The assembler (<see cref="AssembleRoomLighting"/>) builds the Baked lights, probes and
    /// reflection probes from <c>hall.lighting</c>, marks the room model lightmap-static and the
    /// props probe-lit, and reports stale lighting.</item>
    /// <item>The operator runs Unity's Generate Lighting once at low samples: Unity allocates the
    /// lightmap (and bakes the probes).</item>
    /// <item><b>Export Lightmap Layout</b> writes where each room renderer sits in the lightmap,
    /// with the lights, to <c>.work/hub_bake/lightmap_layout.json</c>.</item>
    /// <item><c>Tools/hubart/bake_hub_lightmap.py</c> bakes in Blender into that layout.</item>
    /// <item><b>Apply Blender Lightmap</b> copies Blender's EXR over Unity's lightmap file (same
    /// asset, same GUID), rebakes the hall's reflection probes only, and records the inputs in
    /// <c>Tools/hubart/hub_bake_manifest.json</c>.</item>
    /// </list>
    /// <b>Check Lighting Outside The Hub</b> lists anything a bake could change away from the hall
    /// and prints a fingerprint to compare before and after.
    /// </summary>
    public static class HubLightmapBakeMenu
    {
        private const string MenuRoot = "VRC Katamari/Hub/Lighting/";
        public const string LightingSettingsPath = "Assets/VRC_Katamari/Art/Hub/Lighting/HubLighting.lighting";
        public const string ManifestRepoPath = "Tools/hubart/hub_bake_manifest.json";
        public const string BakeFolderRepoPath = ".work/hub_bake";
        public const string ResultRepoPath = ".work/hub_bake/out/current/hub_lightmap_result.json";
        public const string ProbesName = "HubLightProbes";
        public const string GuardProbesName = "HubGuardProbes";
        public const string ReflectionProbesName = "HubReflectionProbes";

        /// <summary>
        /// Anything farther than this from the hub centre is a level island, not the hall. The
        /// hall's window backdrop stands up to about 70 m out; the nearest island is over 1000 m away.
        /// </summary>
        public const float HubRadiusM = 150f;

        // ------------------------------------------------------------ assembly ---

        /// <summary>
        /// Builds the hall's baked lighting from <c>hall.lighting</c> under <c>HubRoomLights</c>
        /// (rebuilt on every run): the Baked lights (<see cref="HubLightmapBake.Lights"/>), the
        /// light probes, the guard probes on each island, one Baked box reflection probe per zone;
        /// marks the room model's renderers lightmap-static and the
        /// props as probe-lit occluders, both on the Environment layer; sets the hall's lighting
        /// settings asset; reports stale lighting. Returns false when the hall has no lighting.
        /// </summary>
        internal static bool AssembleRoomLighting(HubRoomLayout layout, Transform center, Transform lightsRoot,
            HubAssembler.Counters c)
        {
            if (layout.Lighting == null) return false;
            HubLighting g = layout.Lighting;
            for (int i = lightsRoot.childCount - 1; i >= 0; i--)
            {
                Undo.DestroyObjectImmediate(lightsRoot.GetChild(i).gameObject);
            }
            lightsRoot.position = center.position;
            lightsRoot.rotation = Quaternion.identity;

            var errors = new List<string>();
            Dictionary<string, Vector3> sizes = LoadPropSizes(errors);
            List<HubLightmapBake.BakeLight> lights = HubLightmapBake.Lights(layout, sizes, errors);
            foreach (HubLightmapBake.BakeLight spec in lights) CreateLight(lightsRoot, spec, layout.UnityLightScale);

            List<HubRoomLayout.ColliderBox> boxes = layout.ColliderBoxes(sizes, errors);
            List<Vector3> probes = HubLightmapBake.ProbePositions(layout, boxes);
            var probeGo = new GameObject(ProbesName, typeof(LightProbeGroup));
            Undo.RegisterCreatedObjectUndo(probeGo, "Hub light probes");
            probeGo.transform.SetParent(lightsRoot, false);
            probeGo.GetComponent<LightProbeGroup>().probePositions = probes.ToArray();

            List<KeyValuePair<Vector3, Vector3>> islands = IslandBounds(center.position);
            List<Vector3> guards = HubLightmapBake.GuardProbePositions(islands);
            if (guards.Count > 0)
            {
                var guardGo = new GameObject(GuardProbesName, typeof(LightProbeGroup));
                Undo.RegisterCreatedObjectUndo(guardGo, "Hub guard probes");
                guardGo.transform.SetParent(lightsRoot, false);
                guardGo.transform.position = Vector3.zero; // world positions
                guardGo.GetComponent<LightProbeGroup>().probePositions = guards.ToArray();
            }

            CreateReflectionProbes(layout, lightsRoot, g);
            for (int i = 0; i < errors.Count; i++) c.Problems.Add(errors[i]);

            int lightmapped = MarkRoomModel(g, c);
            int occluders = MarkProps(g);
            int suns = ExcludeHallFromSuns(c);
            EnsureLightingSettings(g, c);
            c.Created += lights.Count;
            c.Notes.Add("hub lighting: " + lights.Count + " baked lights, " + probes.Count + " light probes, "
                + guards.Count + " guard probes on " + islands.Count + " islands, " + lightmapped
                + " lightmapped room renderers, " + occluders + " probe-lit prop renderers, "
                + suns + " directional light(s) kept off the Environment layer");
            ReportStaleness(layout, c);
            return true;
        }

        private static void CreateLight(Transform root, HubLightmapBake.BakeLight spec, float unityScale)
        {
            var go = new GameObject(spec.Name, typeof(Light));
            Undo.RegisterCreatedObjectUndo(go, "Hub baked light");
            go.transform.SetParent(root, false);
            go.transform.localPosition = spec.Position;
            go.transform.localRotation = Quaternion.LookRotation(spec.Direction,
                Math.Abs(spec.Direction.y) > 0.99f ? Vector3.forward : Vector3.up);
            Light light = go.GetComponent<Light>();
            switch (spec.Kind)
            {
                case HubLightmapBake.LightKind.Spot:
                    light.type = LightType.Spot;
                    light.spotAngle = spec.SpotAngleDeg;
                    break;
                case HubLightmapBake.LightKind.Area:
                    light.type = LightType.Rectangle;
                    light.areaSize = spec.AreaSize;
                    break;
                default:
                    light.type = LightType.Point;
                    break;
            }
            light.lightmapBakeType = LightmapBakeType.Baked;
            light.color = spec.Color;
            light.intensity = spec.Intensity * unityScale;
            light.range = spec.RangeM;
            light.shadows = LightShadows.Soft;
            light.shadowRadius = spec.ShadowRadiusM;
        }

        // Unity's box probes: one per zone (left of the first partition, between them, right).
        private static void CreateReflectionProbes(HubRoomLayout layout, Transform root, HubLighting g)
        {
            var holder = new GameObject(ReflectionProbesName);
            Undo.RegisterCreatedObjectUndo(holder, "Hub reflection probes");
            holder.transform.SetParent(root, false);
            float hx = layout.InnerHalf.x, hz = layout.InnerHalf.y, h = layout.WallHeightM;
            var edges = new List<float> { -hx };
            edges.AddRange(layout.PartitionX);
            edges.Add(hx);
            edges.Sort();
            for (int i = 0; i + 1 < edges.Count; i++)
            {
                float x0 = edges[i], x1 = edges[i + 1];
                var go = new GameObject("Reflection" + i.ToString(CultureInfo.InvariantCulture), typeof(ReflectionProbe));
                Undo.RegisterCreatedObjectUndo(go, "Hub reflection probe");
                go.transform.SetParent(holder.transform, false);
                go.transform.localPosition = new Vector3((x0 + x1) / 2f, 1.6f, 0f);
                ReflectionProbe probe = go.GetComponent<ReflectionProbe>();
                probe.mode = ReflectionProbeMode.Baked;
                probe.boxProjection = true;
                probe.resolution = g.ReflectionResolution;
                probe.size = new Vector3(x1 - x0, h, 2f * hz);
                probe.center = new Vector3(0f, h / 2f - 1.6f, 0f);
            }
        }

        // The room model: lightmap-static and on the Environment layer (the window backdrop is a
        // separate model and never part of the bake).
        private static int MarkRoomModel(HubLighting g, HubAssembler.Counters c)
        {
            Transform art = HubAssembler.FindRoot(SceneManager.GetActiveScene(), HubAssembler.RoomArtName);
            if (art == null) return 0;
            int env = LayerMask.NameToLayer("Environment");
            if (env < 0) c.Problems.Add("the Environment layer is missing; the hall stays on its current layer");
            int count = 0;
            foreach (MeshRenderer r in art.GetComponentsInChildren<MeshRenderer>(true))
            {
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.BatchingStatic
                    | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.ContributeGI);
                r.receiveGI = ReceiveGI.Lightmaps;
                if (env >= 0) r.gameObject.layer = env;
                // Scale In Lightmap per surface (the floors denser, hall.lighting.lightmap.surfaceScale).
                float scale;
                string surface = r.sharedMaterial != null ? r.sharedMaterial.name : "";
                if (!g.SurfaceScale.TryGetValue(surface, out scale)) scale = 1f;
                var so = new SerializedObject(r);
                SerializedProperty sp = so.FindProperty("m_ScaleInLightmap");
                if (sp != null && !Mathf.Approximately(sp.floatValue, scale))
                {
                    sp.floatValue = scale;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                count++;
            }
            return count;
        }

        /// <summary>
        /// The realtime directional lights (the islands' sun: the base scene's, and any an island
        /// brought) stop lighting the Environment layer, which holds only the hall, so the hall is
        /// lit by its baked lights alone. The All-Maps assembly copies the base scene over its
        /// output on every run, which is why this is the assembler's job and not a manual edit.
        /// Returns how many lights it found.
        /// </summary>
        internal static int ExcludeHallFromSuns(HubAssembler.Counters c)
        {
            int env = LayerMask.NameToLayer("Environment");
            if (env < 0) return 0;
            int count = 0;
            foreach (Light light in UnityEngine.Object.FindObjectsOfType<Light>(true))
            {
                if (light.type != LightType.Directional || light.lightmapBakeType == LightmapBakeType.Baked) continue;
                count++;
                int mask = light.cullingMask & ~(1 << env);
                if (light.cullingMask == mask) continue;
                Undo.RecordObject(light, "Keep the sun off the hall");
                light.cullingMask = mask;
                c.Changed++;
            }
            return count;
        }

        /// <summary>
        /// Read-back of the hall's baked-lighting setup (with hall.lighting only): every realtime
        /// directional light skips the Environment layer, the room model is lightmap-static on
        /// that layer, the hall's baked lights exist, and the scene uses
        /// the hall's lighting settings asset.
        /// </summary>
        internal static void VerifyRoomLighting(HubAssembler.Counters c)
        {
            HubRoomLayout layout;
            if (!HubRoomLayout.TryLoad(out layout, new List<string>()) || layout.Lighting == null) return;
            int env = LayerMask.NameToLayer("Environment");
            if (env < 0)
            {
                c.Problems.Add("hub lighting: the Environment layer is missing");
                return;
            }
            foreach (Light light in UnityEngine.Object.FindObjectsOfType<Light>(true))
            {
                if (light.type == LightType.Directional && light.lightmapBakeType != LightmapBakeType.Baked
                    && (light.cullingMask & (1 << env)) != 0)
                {
                    c.Problems.Add("hub lighting: the directional light '" + light.name + "' lights the Environment layer"
                        + " (culling mask " + light.cullingMask + "): the hall would be lit twice");
                }
            }
            Scene scene = SceneManager.GetActiveScene();
            Transform lights = HubAssembler.FindRoot(scene, HubAssembler.RoomLightsName);
            int baked = 0;
            if (lights != null)
            {
                foreach (Light l in lights.GetComponentsInChildren<Light>(true))
                    if (l.lightmapBakeType == LightmapBakeType.Baked) baked++;
            }
            if (baked == 0) c.Problems.Add("hub lighting: " + HubAssembler.RoomLightsName + " has no baked light");
            Transform art = HubAssembler.FindRoot(scene, HubAssembler.RoomArtName);
            if (art != null)
            {
                foreach (MeshRenderer r in art.GetComponentsInChildren<MeshRenderer>(true))
                {
                    bool gi = (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) != 0;
                    if (!gi || r.gameObject.layer != env)
                        c.Problems.Add("hub lighting: " + r.name + " is not set up for the bake (lightmap-static "
                            + gi + ", layer " + LayerMask.LayerToName(r.gameObject.layer) + ")");
                }
            }
            LightingSettings current;
            var wanted = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightingSettingsPath);
            if (!Lightmapping.TryGetLightingSettings(out current) || current != wanted)
                c.Problems.Add("hub lighting: the scene does not use " + LightingSettingsPath);
        }

        // Props: they occlude in the bake (shadows on the floor) but are lit by the probes.
        private static int MarkProps(HubLighting g)
        {
            Transform props = HubAssembler.FindRoot(SceneManager.GetActiveScene(), HubAssembler.RoomPropsName);
            if (props == null) return 0;
            int env = LayerMask.NameToLayer("Environment");
            int count = 0;
            foreach (MeshRenderer r in props.GetComponentsInChildren<MeshRenderer>(true))
            {
                // instance roots are "<Kind>_<NN>_<slug>" (AssembleRoomProps)
                Transform top = r.transform;
                while (top.parent != null && top.parent != props) top = top.parent;
                string[] parts = top.name.Split(new[] { '_' }, 3);
                bool occluder = !(parts.Length == 3 && g.NotOccluders.Contains(parts[2]));
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.BatchingStatic
                    | StaticEditorFlags.OccludeeStatic | (occluder ? StaticEditorFlags.ContributeGI : 0));
                r.receiveGI = ReceiveGI.LightProbes;
                r.lightProbeUsage = LightProbeUsage.BlendProbes;
                if (env >= 0) r.gameObject.layer = env;
                count++;
            }
            return count;
        }

        // The scene's lighting settings: one asset shared by the scenes that hold the hall.
        private static void EnsureLightingSettings(HubLighting g, HubAssembler.Counters c)
        {
            var settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightingSettingsPath);
            if (settings == null)
            {
                string folder = Path.GetDirectoryName(LightingSettingsPath).Replace('\\', '/');
                if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/VRC_Katamari/Art/Hub", "Lighting");
                settings = new LightingSettings { name = "HubLighting" };
                AssetDatabase.CreateAsset(settings, LightingSettingsPath);
                c.Created++;
            }
            settings.bakedGI = true;
            settings.realtimeGI = false;
            settings.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            settings.lightmapResolution = g.TexelsPerMetre;
            settings.lightmapMaxSize = g.MaxLightmapSize;
            settings.directionalityMode = LightmapsMode.NonDirectional;
            settings.maxBounces = g.Bounces;
            // The placeholder bake only allocates the lightmap and bakes the probes: few samples.
            settings.directSampleCount = 8;
            settings.indirectSampleCount = 32;
            settings.environmentSampleCount = 32;
            settings.ao = false; // Blender bakes the AO (hall.lighting.ao)
            settings.lightmapCompression = LightmapCompression.None;
            EditorUtility.SetDirty(settings);
            // The getter throws while the scene has no Lighting Settings Asset; TryGet does not.
            LightingSettings current;
            if (!Lightmapping.TryGetLightingSettings(out current) || current != settings)
            {
                Lightmapping.lightingSettings = settings;
                c.Changed++;
            }
        }

        // The level islands: one box per scene root whose renderers lie away from the hub.
        private static List<KeyValuePair<Vector3, Vector3>> IslandBounds(Vector3 hub)
        {
            var result = new List<KeyValuePair<Vector3, Vector3>>();
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                bool have = false;
                Bounds b = default(Bounds);
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (Vector3.Distance(r.bounds.center, hub) < HubRadiusM) continue;
                    if (!have) { b = r.bounds; have = true; }
                    else b.Encapsulate(r.bounds);
                }
                if (!have) continue;
                Vector3 lo = b.min, hi = b.max;
                hi.y = Math.Max(hi.y, lo.y + 4f);
                result.Add(new KeyValuePair<Vector3, Vector3>(lo, hi));
            }
            return result;
        }

        internal static Dictionary<string, Vector3> LoadPropSizes(List<string> errors)
        {
            string text = ReadRepoFile(HubPropMaterials.RepoRelativePath);
            if (text == null)
            {
                errors.Add(HubPropMaterials.RepoRelativePath + " was not found");
                return new Dictionary<string, Vector3>();
            }
            return HubRoomLayout.ParsePropSizes(text, errors);
        }

        private static string ReadRepoFile(string relative)
        {
            string root = LevelPaths.RepoRoot();
            if (string.IsNullOrEmpty(root)) return null;
            string path = Path.Combine(root, relative);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        // ------------------------------------------------------------ inputs + staleness ---

        /// <summary>The current input hash (layout hall block, props data, room model bytes), or null when a file is missing.</summary>
        internal static string CurrentInputHash(HubRoomLayout layout)
        {
            string root = LevelPaths.RepoRoot();
            if (string.IsNullOrEmpty(root)) return null;
            string layoutText = ReadRepoFile(HubRoomLayout.RepoRelativePath);
            string props = ReadRepoFile(HubPropMaterials.RepoRelativePath);
            string model = Path.Combine(root, "VRChatKatamariDanacyUnity", layout.ModelPath);
            if (layoutText == null || props == null || !File.Exists(model)) return null;
            return HubLightmapBake.InputHash(layoutText, props, File.ReadAllBytes(model));
        }

        private static void ReportStaleness(HubRoomLayout layout, HubAssembler.Counters c)
        {
            string scene = SceneManager.GetActiveScene().path;
            var errors = new List<string>();
            Dictionary<string, HubLightmapBake.ManifestEntry> manifest =
                HubLightmapBake.ParseManifest(ReadRepoFile(ManifestRepoPath), errors);
            for (int i = 0; i < errors.Count; i++) c.Problems.Add(errors[i]);
            HubLightmapBake.ManifestEntry entry;
            if (!manifest.TryGetValue(scene, out entry))
            {
                c.Notes.Add("hub lighting: no Blender lightmap applied in " + scene + " yet (bake: "
                    + MenuRoot + "Export Lightmap Layout, Tools/hubart/bake_hub_lightmap.py, " + MenuRoot + "Apply Blender Lightmap)");
                return;
            }
            string current = CurrentInputHash(layout);
            if (current == null)
            {
                c.Problems.Add("hub lighting: the bake inputs (layout, props, room model) cannot be read to check the baked lighting");
                return;
            }
            string stale = HubLightmapBake.Staleness(entry, current, layout.Lighting.AoStrength);
            if (stale != null) c.Problems.Add(stale);
        }

        // ------------------------------------------------------------ placements ---

        private static List<HubLightmapBake.Placement> RoomPlacements()
        {
            var list = new List<HubLightmapBake.Placement>();
            Transform art = HubAssembler.FindRoot(SceneManager.GetActiveScene(), HubAssembler.RoomArtName);
            if (art == null) return list;
            foreach (MeshRenderer r in art.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.lightmapIndex < 0 || r.lightmapIndex >= 0xFFFE) continue;
                list.Add(new HubLightmapBake.Placement
                {
                    Object = r.gameObject.name,
                    LightmapIndex = r.lightmapIndex,
                    ScaleOffset = r.lightmapScaleOffset,
                });
            }
            return list;
        }

        // ------------------------------------------------------------ menus ---

        /// <summary>
        /// Sets the hall's baked lights' intensities (hall.lighting x unityLightScale) on the lights
        /// already in the scene, by name, without assembling: the step before redoing only Unity's
        /// placeholder bake (probes) for the same Blender lightmap.
        /// </summary>
        [MenuItem(MenuRoot + "Update Unity Light Intensities")]
        public static void UpdateUnityLightIntensities()
        {
            var errors = new List<string>();
            HubRoomLayout layout;
            if (!HubRoomLayout.TryLoad(out layout, errors) || layout.Lighting == null)
            {
                Fail("update", errors.Count > 0 ? string.Join("; ", errors.ToArray()) : "the hub layout has no hall.lighting");
                return;
            }
            Transform root = HubAssembler.FindRoot(SceneManager.GetActiveScene(), HubAssembler.RoomLightsName);
            if (root == null)
            {
                Fail("update", "the scene has no " + HubAssembler.RoomLightsName + " (assemble the hub first)");
                return;
            }
            List<HubLightmapBake.BakeLight> specs = HubLightmapBake.Lights(layout, LoadPropSizes(errors), errors);
            int set = 0, missing = 0;
            foreach (HubLightmapBake.BakeLight spec in specs)
            {
                Transform t = root.Find(spec.Name);
                Light light = t != null ? t.GetComponent<Light>() : null;
                if (light == null) { missing++; continue; }
                Undo.RecordObject(light, "Hub light intensity");
                light.intensity = spec.Intensity * layout.UnityLightScale;
                set++;
            }
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            if (missing > 0)
                Fail("update", missing + " of " + specs.Count + " lights are not in the scene (the light list changed: assemble instead)");
            Debug.Log("[hub-bake] set " + set + " light intensities at x" + layout.UnityLightScale.ToString("0.###", CultureInfo.InvariantCulture)
                + " (unityLightScale); now Generate Lighting, then Apply Blender Lightmap, then save");
        }

        [MenuItem(MenuRoot + "Export Lightmap Layout")]
        public static void ExportLightmapLayout()
        {
            var errors = new List<string>();
            HubRoomLayout layout;
            if (!HubRoomLayout.TryLoad(out layout, errors) || layout.Lighting == null)
            {
                Fail("export", errors.Count > 0 ? string.Join("; ", errors.ToArray()) : "the hub layout has no hall.lighting");
                return;
            }
            Transform center = HubAssembler.FindRoot(SceneManager.GetActiveScene(), HubAssembler.HubCenterName);
            if (center == null)
            {
                Fail("export", "the scene has no " + HubAssembler.HubCenterName + " (assemble the hub first)");
                return;
            }
            List<HubLightmapBake.Placement> placements = RoomPlacements();
            if (placements.Count == 0)
            {
                Fail("export", "no room renderer has a lightmap: run Generate Lighting in the Lighting window first");
                return;
            }
            var maps = new List<HubLightmapBake.Lightmap>();
            LightmapData[] data = LightmapSettings.lightmaps;
            var used = new HashSet<int>();
            foreach (HubLightmapBake.Placement p in placements) used.Add(p.LightmapIndex);
            foreach (int index in used)
            {
                Texture2D tex = index < data.Length ? data[index].lightmapColor : null;
                string asset = tex != null ? AssetDatabase.GetAssetPath(tex) : null;
                if (string.IsNullOrEmpty(asset))
                {
                    Fail("export", "lightmap " + index + " has no texture asset (Generate Lighting again)");
                    return;
                }
                maps.Add(new HubLightmapBake.Lightmap
                {
                    Index = index,
                    File = Path.GetFullPath(asset),
                    Width = tex.width,
                    Height = tex.height,
                });
            }
            maps.Sort((a, b) => a.Index.CompareTo(b.Index));
            List<HubLightmapBake.BakeLight> lights = HubLightmapBake.Lights(layout, LoadPropSizes(errors), errors);
            string input = CurrentInputHash(layout);
            if (input == null || errors.Count > 0)
            {
                Fail("export", errors.Count > 0 ? string.Join("; ", errors.ToArray()) : "the bake inputs cannot be read");
                return;
            }
            string json = HubLightmapBake.LayoutJson(SceneManager.GetActiveScene().path, center.position, maps,
                placements, lights, layout.Lighting, input);
            string dir = Path.Combine(LevelPaths.RepoRoot(), BakeFolderRepoPath);
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "lightmap_layout.json");
            File.WriteAllText(file, json, new UTF8Encoding(false));
            Debug.Log("[hub-bake] exported " + placements.Count + " placements in " + maps.Count + " lightmap(s), "
                + lights.Count + " lights, layout " + HubLightmapBake.Short(HubLightmapBake.LayoutHash(placements))
                + ", inputs " + HubLightmapBake.Short(input) + " -> " + file);
        }

        [MenuItem(MenuRoot + "Apply Blender Lightmap")]
        public static void ApplyBlenderLightmap()
        {
            var errors = new List<string>();
            HubRoomLayout layout;
            if (!HubRoomLayout.TryLoad(out layout, errors) || layout.Lighting == null)
            {
                Fail("apply", errors.Count > 0 ? string.Join("; ", errors.ToArray()) : "the hub layout has no hall.lighting");
                return;
            }
            string resultPath = Path.Combine(LevelPaths.RepoRoot(), ResultRepoPath);
            if (!File.Exists(resultPath))
            {
                Fail("apply", "no Blender result at " + resultPath);
                return;
            }
            HubLightmapBake.BakeResult result;
            if (!HubLightmapBake.TryParseResult(File.ReadAllText(resultPath), out result, errors))
            {
                Fail("apply", string.Join("; ", errors.ToArray()));
                return;
            }
            List<HubLightmapBake.Placement> placements = RoomPlacements();
            LightmapData[] data = LightmapSettings.lightmaps;
            var indices = new List<int>();
            for (int i = 0; i < data.Length; i++) indices.Add(i);
            string refusal = HubLightmapBake.ApplyRefusal(result, indices);
            string input = CurrentInputHash(layout);
            if (refusal == null && result.InputHash != input)
                refusal = "the Blender lightmap was baked from inputs " + HubLightmapBake.Short(result.InputHash)
                    + " but the hall is now " + HubLightmapBake.Short(input) + ": export the layout again and rebake";
            List<HubLightmapBake.Move> moves = null;
            float maxShift = 0f;
            if (refusal == null)
            {
                Texture2D first = data.Length > 0 ? data[0].lightmapColor : null;
                refusal = HubLightmapBake.PlanRemap(result, placements, first != null ? first.width : 0,
                    first != null ? first.height : 0, out moves, out maxShift);
            }
            if (refusal != null)
            {
                Fail("apply", refusal);
                return;
            }

            string folder = Path.GetDirectoryName(resultPath);
            foreach (KeyValuePair<int, string> f in result.Files)
            {
                string source = Path.Combine(folder, f.Value);
                Texture2D tex = data[f.Key].lightmapColor;
                string asset = tex != null ? AssetDatabase.GetAssetPath(tex) : null;
                if (!File.Exists(source) || string.IsNullOrEmpty(asset))
                {
                    Fail("apply", "missing " + (File.Exists(source) ? "the lightmap asset " + f.Key : source));
                    return;
                }
                if (moves.Count == 0)
                {
                    // Same file, same GUID: the scene's lighting data keeps pointing at it.
                    File.Copy(source, Path.GetFullPath(asset), true);
                }
                else if (!WriteRemapped(source, f.Key, tex, asset, moves))
                {
                    return;
                }
                AssetDatabase.ImportAsset(asset, ImportAssetOptions.ForceUpdate);
                Debug.Log("[hub-bake] wrote " + f.Value + (moves.Count > 0 ? " (remapped)" : "") + " over " + asset);
            }
            if (moves.Count > 0)
            {
                Debug.Log("[hub-bake] remapped " + moves.Count + " object(s) from layout " + HubLightmapBake.Short(result.LayoutHash)
                    + " to the scene's " + HubLightmapBake.Short(HubLightmapBake.LayoutHash(placements)) + ", largest shift "
                    + maxShift.ToString("0.0", CultureInfo.InvariantCulture) + " texels (Unity packed the same rectangles elsewhere)");
            }

            int probes = RebakeReflectionProbes();
            string scene = SceneManager.GetActiveScene().path;
            var manifest = HubLightmapBake.ParseManifest(ReadRepoFile(ManifestRepoPath), errors);
            manifest[scene] = new HubLightmapBake.ManifestEntry
            {
                Scene = scene,
                InputHash = input,
                AoStrength = result.AoStrength,
                AppliedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            };
            File.WriteAllText(Path.Combine(LevelPaths.RepoRoot(), ManifestRepoPath), HubLightmapBake.ManifestJson(manifest),
                new UTF8Encoding(false));
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Debug.Log("[hub-bake] applied " + result.Files.Count + " lightmap(s), AO " + result.AoStrength.ToString("0.##", CultureInfo.InvariantCulture)
                + ", rebaked " + probes + " reflection probe(s); save the scene");
        }

        // Folder (under Assets, deleted again) where a Blender EXR is imported to read its texels:
        // Unity has no EXR decoder outside its texture importer.
        private const string RemapTempFolder = "Assets/HubLightmapRemapTemp";

        /// <summary>
        /// Writes the Blender lightmap at source over the scene's lightmap asset, every object's
        /// rectangle moved from where Blender baked it to where Unity packed it now
        /// (<see cref="HubLightmapBake.Remap"/>); texels outside every rectangle are black.
        /// </summary>
        private static bool WriteRemapped(string source, int index, Texture2D current, string asset, List<HubLightmapBake.Move> moves)
        {
            var mine = moves.FindAll(m => m.DestIndex == index);
            if (mine.Exists(m => m.SourceIndex != index))
            {
                Fail("apply", "an object changed lightmap: export the layout again and rebake");
                return false;
            }
            if (!AssetDatabase.IsValidFolder(RemapTempFolder)) AssetDatabase.CreateFolder("Assets", Path.GetFileName(RemapTempFolder));
            string temp = RemapTempFolder + "/blender_lightmap_" + index + ".exr";
            try
            {
                File.Copy(source, Path.GetFullPath(temp), true);
                AssetDatabase.ImportAsset(temp, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(temp);
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.isReadable = true;
                importer.mipmapEnabled = false;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.maxTextureSize = 8192;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
                var baked = AssetDatabase.LoadAssetAtPath<Texture2D>(temp);
                if (baked == null)
                {
                    Fail("apply", "could not read " + source);
                    return false;
                }
                int sw = baked.width, sh = baked.height, w = current.width, h = current.height;
                float[] src = Flatten(baked.GetPixels());
                var dest = new float[w * h * 4];
                HubLightmapBake.Remap(src, sw, sh, dest, w, h, mine, HubLightmapBake.RemapPaddingTexels);
                var output = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
                var colours = new Color[w * h];
                for (int i = 0; i < colours.Length; i++)
                    colours[i] = new Color(dest[i * 4], dest[i * 4 + 1], dest[i * 4 + 2], dest[i * 4 + 3]);
                output.SetPixels(colours);
                output.Apply(false);
                // half floats, as Unity's own lightmap files
                File.WriteAllBytes(Path.GetFullPath(asset), output.EncodeToEXR(Texture2D.EXRFlags.CompressZIP));
                UnityEngine.Object.DestroyImmediate(output);
                return true;
            }
            finally
            {
                AssetDatabase.DeleteAsset(RemapTempFolder);
            }
        }

        private static float[] Flatten(Color[] colours)
        {
            var px = new float[colours.Length * 4];
            for (int i = 0; i < colours.Length; i++)
            {
                px[i * 4] = colours[i].r;
                px[i * 4 + 1] = colours[i].g;
                px[i * 4 + 2] = colours[i].b;
                px[i * 4 + 3] = colours[i].a;
            }
            return px;
        }

        private static int RebakeReflectionProbes()
        {
            Transform lights = HubAssembler.FindRoot(SceneManager.GetActiveScene(), HubAssembler.RoomLightsName);
            if (lights == null) return 0;
            int count = 0;
            foreach (ReflectionProbe probe in lights.GetComponentsInChildren<ReflectionProbe>(true))
            {
                string path = probe.bakedTexture != null ? AssetDatabase.GetAssetPath(probe.bakedTexture) : null;
                if (string.IsNullOrEmpty(path))
                {
                    Debug.LogWarning("[hub-bake] " + probe.name + " has no baked texture (Generate Lighting first); skipped");
                    continue;
                }
                if (Lightmapping.BakeReflectionProbe(probe, path)) count++;
            }
            return count;
        }

        [MenuItem(MenuRoot + "Check Lighting Outside The Hub")]
        public static void CheckOutsideHub()
        {
            Transform center = HubAssembler.FindRoot(SceneManager.GetActiveScene(), HubAssembler.HubCenterName);
            Vector3 hub = center != null ? center.position : HubAssembler.HubCenterPosition;
            var lines = new List<string>();
            var report = new StringBuilder();
            int staticGi = 0, bakedLights = 0, probeGroups = 0, reflection = 0;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (Vector3.Distance(r.bounds.center, hub) < HubRadiusM) continue;
                    StaticEditorFlags f = GameObjectUtility.GetStaticEditorFlags(r.gameObject);
                    if ((f & StaticEditorFlags.ContributeGI) != 0)
                    {
                        staticGi++;
                        if (staticGi <= 20) report.AppendLine("  lightmap-static: " + PathOf(r.transform));
                    }
                    lines.Add("R|" + PathOf(r.transform) + "|" + (int)f + "|" + r.lightmapIndex + "|"
                        + r.lightmapScaleOffset.ToString("R") + "|" + r.lightProbeUsage + "|" + r.reflectionProbeUsage);
                }
                foreach (Light l in root.GetComponentsInChildren<Light>(true))
                {
                    // the hall's own lights are skipped; a directional light (the islands' sun)
                    // is listed wherever it stands
                    if (Vector3.Distance(l.transform.position, hub) < HubRadiusM && l.type != LightType.Directional) continue;
                    if (l.lightmapBakeType != LightmapBakeType.Realtime)
                    {
                        bakedLights++;
                        report.AppendLine("  baked/mixed light: " + PathOf(l.transform) + " (" + l.lightmapBakeType + ")");
                    }
                    lines.Add("L|" + PathOf(l.transform) + "|" + l.type + "|" + l.lightmapBakeType + "|" + l.color + "|"
                        + l.intensity.ToString("R") + "|" + l.shadows + "|" + l.cullingMask);
                }
                foreach (LightProbeGroup g in root.GetComponentsInChildren<LightProbeGroup>(true))
                {
                    if (g.name == ProbesName || g.name == GuardProbesName) continue;
                    probeGroups++;
                    report.AppendLine("  light probe group: " + PathOf(g.transform));
                }
                foreach (ReflectionProbe p in root.GetComponentsInChildren<ReflectionProbe>(true))
                {
                    if (Vector3.Distance(p.transform.position, hub) < HubRadiusM) continue;
                    reflection++;
                    report.AppendLine("  reflection probe: " + PathOf(p.transform));
                }
            }
            int env = LayerMask.NameToLayer("Environment");
            int envOutside = 0;
            if (env >= 0)
            {
                foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                {
                    foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r.gameObject.layer == env && Vector3.Distance(r.bounds.center, hub) >= HubRadiusM) envOutside++;
                    }
                }
            }
            lines.Add("A|" + RenderSettings.ambientMode + "|" + RenderSettings.ambientSkyColor + "|" + RenderSettings.ambientIntensity.ToString("R")
                + "|" + (RenderSettings.skybox != null ? RenderSettings.skybox.name : "-") + "|" + RenderSettings.fog);
            // The environment a bake may recompute: the ambient probe (every object without light
            // probes) and the default reflection. Printed apart from the fingerprint so a change
            // there is told from a change in the islands' own setup.
            SphericalHarmonicsL2 sh = RenderSettings.ambientProbe;
            var envText = new StringBuilder();
            for (int ch = 0; ch < 3; ch++)
                for (int k = 0; k < 9; k++) envText.Append(sh[ch, k].ToString("0.0000", CultureInfo.InvariantCulture)).Append(',');
            // The custom reflection is only read in Custom mode (its getter throws otherwise); the
            // text is the same as before (a name or "-"), so the environment hash keeps its value.
            envText.Append('|').Append(RenderSettings.defaultReflectionMode).Append('|')
                .Append(RenderSettings.defaultReflectionMode == DefaultReflectionMode.Custom
                    && RenderSettings.customReflectionTexture != null ? RenderSettings.customReflectionTexture.name : "-");
            string environment = HubLightmapBake.Sha256(Encoding.UTF8.GetBytes(envText.ToString()));
            report.AppendLine("  ambient probe L0 (r, g, b): " + sh[0, 0].ToString("0.0000", CultureInfo.InvariantCulture) + ", "
                + sh[1, 0].ToString("0.0000", CultureInfo.InvariantCulture) + ", " + sh[2, 0].ToString("0.0000", CultureInfo.InvariantCulture)
                + "; environment " + HubLightmapBake.Short(environment));
            lines.Sort(StringComparer.Ordinal);
            string fingerprint = HubLightmapBake.Sha256(Encoding.UTF8.GetBytes(string.Join("\n", lines.ToArray())));
            Debug.Log("[hub-bake] outside the hub (> " + HubRadiusM + " m): " + lines.Count + " entries; lightmap-static renderers "
                + staticGi + ", baked/mixed lights " + bakedLights + ", other light probe groups " + probeGroups
                + ", reflection probes " + reflection + ", renderers on the Environment layer " + envOutside
                + "; fingerprint " + fingerprint + "\n" + report);
        }

        private static string PathOf(Transform t)
        {
            var sb = new StringBuilder(t.name);
            for (Transform p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        private static void Fail(string what, string why)
        {
            Debug.LogError("[hub-bake] " + what + " refused: " + why);
        }
    }
}
