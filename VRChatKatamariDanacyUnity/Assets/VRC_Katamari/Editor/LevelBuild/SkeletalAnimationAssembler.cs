using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRCKatamari.Pickup;

namespace VRCKatamari.Editor.LevelBuild
{
    /// <summary>
    /// Gives the reference level's skeletal props an ordinary <c>Animator</c> (owner D-11: one
    /// per instance, shared controller per type, no vertex-animation texture).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Input (all under <c>Assets/_RefUnlicensed/Animation/</c>, git-ignored, copied there by the
    /// operator from the output of <c>Tools/levelbuild/blender/skinned_glb_to_fbx.py</c>):
    /// <c>skinned_defs.json</c> (def to type, clip seconds) and <c>type_N/type_N.fbx</c>
    /// (armature, skinned meshes, one take per original clip, named after the original state:
    /// <see cref="SkeletalStateMath"/>).
    /// </para>
    /// <para>
    /// Per type: the FBX is imported Generic with every take looping, and one
    /// <c>AnimatorController</c> is created (parameters <c>Moving</c>, <c>Panic</c>; states
    /// <c>idle</c> default, <c>walk</c> while <c>Moving</c>, <c>escape</c> from any state on
    /// <c>Panic</c>; and, for each of <c>rampage</c>, <c>chase</c>, <c>special</c> the FBX has, a
    /// state with no transition, kept for when their triggers are known). Per prop whose def is a skinned
    /// type: a child <c>Skin</c> (the FBX instance) carrying the Animator, aligned to the static
    /// model by mesh-bounds centre, the static renderers switched off (kept in place; the pickup sync
    /// measures only them and skips the <c>Skin</c> subtree). <see cref="MotionHost"/> then starts each
    /// Animator at its phase, sets <c>Moving</c>/<c>Panic</c> and disables the component when the prop
    /// is culled. Each skin's Animator is set to <c>CullUpdateTransforms</c> and each
    /// <c>SkinnedMeshRenderer</c>'s <c>skinnedMotionVectors</c> to false (see
    /// <see cref="AssemblePropSkin"/>): an offscreen crab stops writing bone transforms, and
    /// the renderer no longer keeps a motion-vector variant for a world with no post-processing.
    /// </para>
    /// <para>
    /// Source tracking: each type's stamp (SHA-256 of the FBX bytes and of <c>skinned_defs.json</c>) is
    /// kept in the FBX importer's <c>userData</c>. A stamp that differs from the files on disk means the
    /// source changed: the clip settings are re-read from the file (take ranges included), the
    /// controller's states are re-wired to the re-imported clips (a controller whose states no longer
    /// match the FBX's takes is rebuilt inside the same asset, so its GUID stays), and every existing <c>Skin</c> of the
    /// type is rebuilt. A <c>Skin</c> is also rebuilt when its mesh is gone, it instances another asset,
    /// or it has drifted off the static model's bounds centre. A rebuild first checks the <c>Skin</c>
    /// subtree for a <c>MonoBehaviour</c> (an <c>UdonBehaviour</c> included); if one exists nothing is
    /// destroyed and the run reports a problem. After the re-import every clip's length is compared with
    /// the seconds in <c>skinned_defs.json</c> (<c>[anim_clip]</c>). A skeletal FBX instance anywhere
    /// under a prop other than <c>Skin</c> (<c>[anim_stray]</c>) is reported as a problem and never
    /// deleted: its renderers widen the prop's measured bounds. A missing idle/walk/escape take, or a
    /// take that is no original state (<see cref="IsOriginalStateTake"/>), is an <c>[anim_problem]</c>.
    /// </para>
    /// <para>
    /// The take names are the original states: REROLL's per-type controllers match the PS2 slots on
    /// clip length, state speed and frozen poses for all 18 types (MOTION_HOST, skeletal section).
    /// When to switch idle/walk/escape is our behaviour model, PROVISIONAL; the original's triggers for
    /// rampage/chase/special live in the native simulation and are not known. Idempotent: with unchanged sources a second
    /// run prints <c>+0 ~0 -0</c>. The skin/static fit is logged as <c>[anim_fit]</c> for every skin on
    /// every run.
    /// </para>
    /// </remarks>
    public static class SkeletalAnimationAssembler
    {
        public const string MenuPath = "VRC Katamari/Level/Assemble Skeletal Animation (reference)";
        public const string AnimationRoot = "Assets/_RefUnlicensed/Animation";
        public const string SkinChildName = "Skin";
        public const string MovingParameter = "Moving";
        public const string PanicParameter = "Panic";
        /// <summary>The state <see cref="PanicParameter"/> enters: the original's Escape.</summary>
        public const string PanicState = SkeletalStateMath.Escape;
        /// <summary>States every type must have: idle (default), walk, and the panic state.</summary>
        public static readonly string[] RequiredStates = { SkeletalStateMath.Idle, SkeletalStateMath.Walk, PanicState };
        /// <summary>Original states installed when the FBX has them, with no transition into them yet.</summary>
        public static readonly string[] SpareStates = { SkeletalStateMath.Rampage, SkeletalStateMath.Chase, SkeletalStateMath.Special };
        /// <summary>A skin whose size differs from the static model by more than this is reported.</summary>
        public const float FitTolerance = 0.25f;
        /// <summary>A skin whose bounds centre is further than this (metres) from the static model's is realigned.</summary>
        public const float AlignTolerance = 0.0005f;
        /// <summary>A clip whose length differs from <c>skinned_defs.json</c> by more than this (seconds) is reported.</summary>
        public const float ClipLengthTolerance = 0.002f;

        public sealed class Result
        {
            public int Created;
            public int Updated;
            public int Removed;
            public int Skipped;
            public int RemovedStructureSkins;
            private readonly List<string> problemLines = new List<string>();
            public int Problems => problemLines.Count;
            public IReadOnlyList<string> ProblemLines => problemLines;
            public readonly List<string> Lines = new List<string>();

            public void Problem(string itemId, string reason)
            {
                problemLines.Add("[anim_problem] " + itemId + ": " + reason);
            }

            public string Headline()
            {
                return "[anim] +" + Created + " ~" + Updated + " -" + Removed + " skip=" + Skipped + " problems=" + Problems +
                    " structureSkinsRemoved=" + RemovedStructureSkins;
            }
        }

        /// <summary>What one skeletal type needs across the run: its FBX, its source stamp and its controller.</summary>
        private sealed class TypeSource
        {
            public string Type;
            public string Fbx;
            public string Stamp;
            public bool SourceChanged;
            public bool RebuildBlocked;
            public AnimatorController Controller;
        }

        [MenuItem(MenuPath)]
        public static void Run()
        {
            Result result = Assemble();
            foreach (string problem in result.ProblemLines) Debug.LogError(problem);
            Debug.Log(result.Headline());
            // Keep successful reads available without burying the problems in a truncated entry.
            const int linesPerEntry = 25;
            for (int i = 0; i < result.Lines.Count; i += linesPerEntry)
                Debug.Log(string.Join("\n", result.Lines.GetRange(i, Math.Min(linesPerEntry, result.Lines.Count - i))));
        }

        public static Result Assemble()
        {
            var result = new Result();
            string defsPath = AnimationRoot + "/skinned_defs.json";
            if (!File.Exists(defsPath))
            {
                result.Problem(defsPath, "missing skeletal manifest");
                return result;
            }

            byte[] defsBytes = File.ReadAllBytes(defsPath);
            Dictionary<string, Dictionary<string, float>> secondsOfType;
            Dictionary<string, string> typeOfDef = ReadDefs(Encoding.UTF8.GetString(defsBytes), defsPath, result, out secondsOfType);
            var sources = new Dictionary<string, TypeSource>(StringComparer.Ordinal);
            foreach (string type in new HashSet<string>(typeOfDef.Values))
            {
                string fbx = AnimationRoot + "/" + type + "/" + type + ".fbx";
                if (!File.Exists(fbx))
                {
                    result.Problem(type, "missing FBX: " + fbx);
                    continue;
                }
                var source = new TypeSource();
                source.Type = type;
                source.Fbx = fbx;
                source.Stamp = SourceStamp(File.ReadAllBytes(fbx), defsBytes);
                source.SourceChanged = ConfigureImporter(fbx, source.Stamp, result);
                source.Controller = EnsureController(type, fbx, result);
                Dictionary<string, float> seconds;
                if (secondsOfType.TryGetValue(type, out seconds)) CheckClipLengths(type, fbx, seconds, result);
                if (source.Controller != null) sources[type] = source;
            }

            GameObject content = GameObject.Find("LevelContent");
            if (content == null)
            {
                result.Problem("LevelContent", "not found in the open scene; controllers were prepared, no props were touched");
                return result;
            }

            foreach (Transform prop in FindSkeletalProps(content.transform, typeOfDef))
            {
                string type = typeOfDef[DefOfItem(prop.name)];
                if (sources.TryGetValue(type, out TypeSource source)) AssemblePropSkin(prop, source, result);
                else result.Problem(HierarchyPath(prop), "no usable skeletal source " + type);
            }
            RemoveMisplacedStructureSkins(content.transform, typeOfDef, sources, result);
            // The static model is now switched off and the Skin is what is drawn: the prop's
            // LODGroup has to hold the Skin's renderers, or the skin would never be culled.
            foreach (Transform props in ManagedRoots(content.transform, PlacementImporter.PropsFolderName))
            {
                PropScreenCull.Result lod = PropScreenCull.Apply(props);
                if (lod.Writes > 0) result.Lines.Add(lod.Summary());
            }
            foreach (TypeSource source in sources.Values)
            {
                if (source.RebuildBlocked) ForgetStamp(source, result);
            }
            if (result.Created > 0 || result.Removed > 0 || result.Updated > 0) EditorUtility.SetDirty(content);
            result.Lines.Add("next: re-run the level import so MotionHost's rowAnimators column picks the new Animators up");
            return result;
        }

        private static IEnumerable<Transform> ManagedRoots(Transform content, string folderName)
        {
            for (int i = 0; i < content.childCount; i++)
            {
                Transform folder = content.GetChild(i).Find(folderName);
                if (folder != null) yield return folder;
            }
        }

        public static IEnumerable<Transform> FindSkeletalProps(Transform content, IReadOnlyDictionary<string, string> typeOfDef)
        {
            foreach (Transform props in ManagedRoots(content, PlacementImporter.PropsFolderName))
            foreach (Transform candidate in props.GetComponentsInChildren<Transform>(true))
            {
                if (candidate != null && candidate != props && candidate.name != SkinChildName && candidate.GetComponent<Renderer>() != null &&
                    typeOfDef.ContainsKey(DefOfItem(candidate.name))) yield return candidate;
            }
        }

        private static void RemoveMisplacedStructureSkins(Transform content, Dictionary<string, string> typeOfDef,
            Dictionary<string, TypeSource> sources, Result result)
        {
            foreach (Transform structures in ManagedRoots(content, PlacementImporter.StructuresFolderName))
            foreach (Transform proxy in structures.GetComponentsInChildren<Transform>(true))
            {
                if (proxy == null || proxy == structures || proxy.GetComponent<Renderer>() == null ||
                    !typeOfDef.TryGetValue(DefOfItem(proxy.name), out string type)) continue;
                Transform skin = proxy.Find(SkinChildName);
                if (skin == null) continue;
                string path = HierarchyPath(skin);
                var animator = skin.GetComponent<Animator>();
                GameObject model = PrefabUtility.GetCorrespondingObjectFromSource(skin.gameObject);
                if (!sources.TryGetValue(type, out TypeSource source) || model == null ||
                    AssetDatabase.GetAssetPath(model) != source.Fbx || animator == null ||
                    animator.runtimeAnimatorController != source.Controller)
                {
                    result.Problem(path, "structure Skin does not match the manifest FBX and generated controller; left intact");
                    continue;
                }
                string blocker = FindScriptComponent(skin);
                if (blocker != null)
                {
                    result.Problem(path, "structure Skin contains " + blocker + "; left intact");
                    continue;
                }
                Undo.DestroyObjectImmediate(skin.gameObject);
                result.Removed++;
                result.RemovedStructureSkins++;
                result.Lines.Add("[anim_structure_cleanup] removed " + path);
            }
        }

        /// <summary>The def id of an item name: the item id without its <c>_NNN</c> suffix and any <c>@size=</c> tag.</summary>
        public static string DefOfItem(string objectName)
        {
            if (string.IsNullOrEmpty(objectName)) return "";
            string id = objectName;
            int at = id.IndexOf('@');
            if (at >= 0) id = id.Substring(0, at);
            int cut = id.LastIndexOf('_');
            if (cut <= 0 || cut == id.Length - 1) return id;
            for (int i = cut + 1; i < id.Length; i++)
            {
                if (id[i] < '0' || id[i] > '9') return id;
            }
            return id.Substring(0, cut);
        }

        /// <summary>
        /// The source stamp of one type: the first 8 bytes of the SHA-256 of the FBX and of
        /// <c>skinned_defs.json</c>, as hex. Equal stamps mean the same files were assembled.
        /// </summary>
        public static string SourceStamp(byte[] fbxBytes, byte[] defsBytes)
        {
            return "fbx=" + Hash16(fbxBytes) + ";defs=" + Hash16(defsBytes);
        }

        private static string Hash16(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes ?? new byte[0]);
                var text = new StringBuilder(16);
                for (int i = 0; i < 8; i++) text.Append(hash[i].ToString("x2"));
                return text.ToString();
            }
        }

        /// <summary>True when a clip's imported length is within <see cref="ClipLengthTolerance"/> of the source's seconds.</summary>
        public static bool ClipLengthMatches(float actualSeconds, float expectedSeconds)
        {
            return Mathf.Abs(actualSeconds - expectedSeconds) <= ClipLengthTolerance;
        }

        /// <summary>True for an object name of the exporter's FBX root, <c>type_</c> followed by digits.</summary>
        public static bool IsSkeletalInstanceName(string objectName)
        {
            const string prefix = "type_";
            if (string.IsNullOrEmpty(objectName) || objectName.Length <= prefix.Length ||
                !objectName.StartsWith(prefix, StringComparison.Ordinal)) return false;
            for (int i = prefix.Length; i < objectName.Length; i++)
            {
                if (objectName[i] < '0' || objectName[i] > '9') return false;
            }
            return true;
        }

        /// <summary>True when an asset path lies under <see cref="AnimationRoot"/>.</summary>
        public static bool IsUnderAnimationRoot(string assetPath)
        {
            return !string.IsNullOrEmpty(assetPath) &&
                   assetPath.StartsWith(AnimationRoot + "/", StringComparison.Ordinal);
        }

        private static Dictionary<string, string> ReadDefs(string text, string path, Result result,
                                                           out Dictionary<string, Dictionary<string, float>> secondsOfType)
        {
            // skinned_defs.json is {"defs": {def: type}, "types": [{type, clips:[{name, seconds}]}]};
            // JsonUtility cannot read a dictionary, so the small object is parsed with the project's own reader.
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            secondsOfType = new Dictionary<string, Dictionary<string, float>>(StringComparer.Ordinal);
            LevelJsonNode root = LevelJsonParser.ParseText(text);
            LevelJsonNode defs = root == null ? null : root.Get("defs");
            if (defs == null)
            {
                result.Problem(path, "missing defs object");
                return map;
            }
            string[] keys = defs.KeyArray();
            for (int i = 0; i < keys.Length; i++) map[keys[i]] = defs.GetString(keys[i]);

            LevelJsonNode types = root.Get("types");
            if (types != null && types.IsArray)
            {
                for (int i = 0; i < types.Count; i++)
                {
                    LevelJsonNode entry = types.At(i);
                    string type = entry == null ? "" : entry.GetString("type", "");
                    LevelJsonNode clips = entry == null ? null : entry.Get("clips");
                    if (string.IsNullOrEmpty(type) || clips == null || !clips.IsArray) continue;
                    var seconds = new Dictionary<string, float>(StringComparer.Ordinal);
                    for (int c = 0; c < clips.Count; c++)
                    {
                        LevelJsonNode clip = clips.At(c);
                        string name = clip == null ? "" : clip.GetString("name", "");
                        if (name.Length > 0) seconds[name] = clip.GetFloat("seconds", 0f);
                    }
                    secondsOfType[type] = seconds;
                }
            }
            return map;
        }

        /// <summary>
        /// Writes the import settings; true when the source changed since the last run (the stored
        /// stamp differs from <paramref name="stamp"/>), in which case the clip ranges are taken from
        /// the file again instead of the ones kept in the importer.
        /// </summary>
        private static bool ConfigureImporter(string fbx, string stamp, Result result)
        {
            var importer = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (importer == null)
            {
                result.Problem(fbx, "not importable as a model");
                return false;
            }

            bool sourceChanged = !string.Equals(importer.userData, stamp, StringComparison.Ordinal);
            if (sourceChanged)
            {
                AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceUpdate);
                importer = AssetImporter.GetAtPath(fbx) as ModelImporter;
            }

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (sourceChanged || clips == null || clips.Length == 0) clips = importer.defaultClipAnimations;
            bool needs = sourceChanged || importer.animationType != ModelImporterAnimationType.Generic ||
                         !importer.importAnimation || importer.clipAnimations == null ||
                         importer.clipAnimations.Length != clips.Length;
            for (int i = 0; i < clips.Length && !needs; i++) needs = !clips[i].loopTime;
            if (!needs) { result.Skipped++; return false; }
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.importAnimation = true;
            for (int i = 0; i < clips.Length; i++)
            {
                clips[i].loopTime = true;
                int bar = clips[i].name.LastIndexOf('|');
                if (bar >= 0) clips[i].name = clips[i].name.Substring(bar + 1);
            }
            importer.clipAnimations = clips;
            importer.userData = stamp;
            importer.SaveAndReimport();
            result.Updated++;
            result.Lines.Add("import settings written: " + fbx + " (" + clips.Length + " looping takes" +
                             (sourceChanged ? ", source changed: clip ranges re-read from the file" : "") + ")");
            return sourceChanged;
        }

        private static AnimationClip FindClip(string fbx, string name)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(fbx);
            for (int i = 0; i < assets.Length; i++)
            {
                var clip = assets[i] as AnimationClip;
                if (clip == null || clip.name.StartsWith("__preview__", StringComparison.Ordinal)) continue;
                string clipName = clip.name;
                int bar = clipName.LastIndexOf('|');
                if (bar >= 0) clipName = clipName.Substring(bar + 1);
                if (string.Equals(clipName, name, StringComparison.Ordinal)) return clip;
            }
            return null;
        }

        private static void CheckClipLengths(string type, string fbx, Dictionary<string, float> secondsOfClip, Result result)
        {
            var line = new StringBuilder("[anim_clip] " + type + ":");
            foreach (KeyValuePair<string, float> expected in secondsOfClip)
            {
                AnimationClip clip = FindClip(fbx, expected.Key);
                if (clip == null)
                {
                    result.Problem(type, "missing take " + expected.Key + " in " + fbx);
                    continue;
                }
                bool ok = ClipLengthMatches(clip.length, expected.Value);
                if (!ok) result.Problem(type, "take " + expected.Key + " is " + clip.length.ToString("0.0000") +
                    "s; expected " + expected.Value.ToString("0.0000") + "s from skinned_defs.json");
                line.Append(" " + expected.Key + " " + clip.length.ToString("0.0000") + "s/" +
                            expected.Value.ToString("0.0000") + "s" + (ok ? "" : " LENGTH DIFFERS FROM skinned_defs.json"));
            }
            result.Lines.Add(line.ToString());
        }

        private static AnimatorController EnsureController(string type, string fbx, Result result)
        {
            string path = AnimationRoot + "/" + type + ".controller";
            var clips = new Dictionary<string, AnimationClip>(StringComparer.Ordinal);
            var missing = new List<string>();
            foreach (string state in RequiredStates)
            {
                AnimationClip clip = FindClip(fbx, state);
                if (clip == null) missing.Add(state);
                else clips[state] = clip;
            }
            if (missing.Count > 0)
            {
                result.Problem(type, fbx + " lacks the take(s) " + string.Join("/", missing.ToArray()) +
                                 " (takes found: " + ListClips(fbx) + ")");
                return null;
            }
            foreach (string state in SpareStates)
            {
                AnimationClip clip = FindClip(fbx, state);
                if (clip != null) clips[state] = clip;
            }
            string unknown = UnknownTakes(fbx);
            if (unknown.Length > 0)
                result.Problem(type, fbx + " has take(s) that are no original state: " + unknown);

            var existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (existing != null)
            {
                string mismatch = ShapeMismatch(existing, clips);
                if (mismatch == null) RewireStates(existing, clips, result);
                else
                {
                    // Rebuilt inside the same asset, so its GUID and every Animator's reference stay.
                    ClearStates(existing);
                    BuildStates(existing, clips);
                    SaveController(existing);
                    result.Updated++;
                    result.Lines.Add("controller " + existing.name + ": states rebuilt (" + mismatch + ")");
                }
                return existing;
            }

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            BuildStates(controller, clips);
            SaveController(controller);
            result.Created++;
            result.Lines.Add("controller created: " + path);
            return controller;
        }

        private static void BuildStates(AnimatorController controller, Dictionary<string, AnimationClip> clips)
        {
            if (!HasParameter(controller, MovingParameter)) controller.AddParameter(MovingParameter, AnimatorControllerParameterType.Bool);
            if (!HasParameter(controller, PanicParameter)) controller.AddParameter(PanicParameter, AnimatorControllerParameterType.Bool);
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState idleState = machine.AddState(SkeletalStateMath.Idle);
            idleState.motion = clips[SkeletalStateMath.Idle];
            AnimatorState walkState = machine.AddState(SkeletalStateMath.Walk);
            walkState.motion = clips[SkeletalStateMath.Walk];
            AnimatorState panicState = machine.AddState(PanicState);
            panicState.motion = clips[PanicState];
            machine.defaultState = idleState;
            foreach (string state in SpareStates)
            {
                if (clips.ContainsKey(state)) machine.AddState(state).motion = clips[state];
            }

            AddTransition(idleState, walkState, MovingParameter, true);
            AddTransition(walkState, idleState, MovingParameter, false);
            AnimatorStateTransition toPanic = machine.AddAnyStateTransition(panicState);
            toPanic.hasExitTime = false;
            toPanic.duration = 0f;
            toPanic.canTransitionToSelf = false;
            toPanic.AddCondition(AnimatorConditionMode.If, 0f, PanicParameter);
        }

        private static void ClearStates(AnimatorController controller)
        {
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            foreach (AnimatorStateTransition transition in machine.anyStateTransitions) machine.RemoveAnyStateTransition(transition);
            foreach (ChildAnimatorState child in machine.states) machine.RemoveState(child.state);
        }

        private static void SaveController(AnimatorController controller)
        {
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
        }

        private static bool HasParameter(AnimatorController controller, string name)
        {
            foreach (AnimatorControllerParameter parameter in controller.parameters)
            {
                if (parameter.name == name) return true;
            }
            return false;
        }

        // Why an existing controller's state machine differs from what BuildStates makes for these
        // clips (e.g. a controller built before the takes were named after the original states), or null.
        private static string ShapeMismatch(AnimatorController controller, Dictionary<string, AnimationClip> clips)
        {
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (ChildAnimatorState child in machine.states) names.Add(child.state.name);
            var wanted = new HashSet<string>(clips.Keys, StringComparer.Ordinal);
            if (!names.SetEquals(wanted))
                return "states " + string.Join(",", new List<string>(names).ToArray()) + " != " + string.Join(",", new List<string>(wanted).ToArray());
            if (machine.defaultState == null || machine.defaultState.name != SkeletalStateMath.Idle) return "default state is not idle";
            AnimatorStateTransition[] any = machine.anyStateTransitions;
            if (any.Length != 1 || any[0].destinationState == null || any[0].destinationState.name != PanicState)
                return "the Panic transition does not lead to " + PanicState;
            return null;
        }

        // A controller of the expected shape keeps its structure; each state is pointed at the
        // clip the FBX has now (a re-imported FBX).
        private static void RewireStates(AnimatorController controller, Dictionary<string, AnimationClip> clips, Result result)
        {
            bool changed = false;
            ChildAnimatorState[] states = controller.layers[0].stateMachine.states;
            for (int i = 0; i < states.Length; i++)
            {
                AnimatorState state = states[i].state;
                AnimationClip wanted = clips[state.name];
                if (state.motion == wanted) continue;
                state.motion = wanted;
                changed = true;
                result.Lines.Add("controller " + controller.name + ": state " + state.name + " re-wired to " + wanted.name);
            }
            if (changed)
            {
                SaveController(controller);
                result.Updated++;
            }
            else
            {
                result.Skipped++;
            }
        }

        /// <summary>True for a take name that is one of the original states the controller can hold.</summary>
        public static bool IsOriginalStateTake(string takeName)
        {
            return Array.IndexOf(RequiredStates, takeName) >= 0 || Array.IndexOf(SpareStates, takeName) >= 0;
        }

        private static string UnknownTakes(string fbx)
        {
            var names = new List<string>();
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(fbx);
            for (int i = 0; i < assets.Length; i++)
            {
                var clip = assets[i] as AnimationClip;
                if (clip == null || clip.name.StartsWith("__preview__", StringComparison.Ordinal)) continue;
                string name = clip.name;
                int bar = name.LastIndexOf('|');
                if (bar >= 0) name = name.Substring(bar + 1);
                if (!IsOriginalStateTake(name)) names.Add(name);
            }
            return string.Join(",", names.ToArray());
        }

        private static void AddTransition(AnimatorState from, AnimatorState to, string parameter, bool value)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.duration = 0.1f;
            transition.AddCondition(value ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, parameter);
        }

        private static string ListClips(string fbx)
        {
            var names = new List<string>();
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(fbx);
            for (int i = 0; i < assets.Length; i++)
            {
                var clip = assets[i] as AnimationClip;
                if (clip != null) names.Add(clip.name);
            }
            return string.Join(",", names.ToArray());
        }

        private static void AssemblePropSkin(Transform prop, TypeSource source, Result result)
        {
            Transform skin = prop.Find(SkinChildName);
            List<Transform> strays = FindStrays(prop, skin);
            for (int i = 0; i < strays.Count; i++)
            {
                result.Problem(HierarchyPath(prop), "stray skeletal FBX " + HierarchyPath(strays[i]) + " outside " +
                                 SkinChildName + " (renderers " + CountEnabled(strays[i]) + "); its bounds widen the " +
                                 "prop's measured size; delete it by hand, it is not removed automatically");
            }

            if (skin != null)
            {
                string reason = source.SourceChanged ? "source files changed" : StaleReason(prop, skin, strays, source);
                if (reason != null)
                {
                    string blocker = FindScriptComponent(skin);
                    if (blocker != null)
                    {
                        result.Problem(HierarchyPath(prop), SkinChildName + " needs a rebuild (" + reason + ") but " +
                                         blocker + " is attached under it; nothing was destroyed");
                        source.RebuildBlocked = true;
                        return;
                    }
                    result.Lines.Add(prop.name + ": rebuilding " + SkinChildName + " (" + reason + ")");
                    // Replace the whole instance, so removed-object overrides on it are not copied.
                    Undo.DestroyObjectImmediate(skin.gameObject);
                    skin = null;
                    result.Removed++;
                }
            }

            bool created = skin == null;
            if (created)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(source.Fbx);
                if (prefab == null)
                {
                    result.Problem(HierarchyPath(prop), source.Fbx + " did not load as a model");
                    return;
                }
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, prop);
                Undo.RegisterCreatedObjectUndo(instance, "Assemble skeletal animation");
                instance.name = SkinChildName;
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;
                instance.transform.localScale = Vector3.one;
                skin = instance.transform;
                AlignToStatic(prop, skin, strays);
                result.Created++;
            }

            var animator = skin.GetComponent<Animator>();
            if (animator == null) animator = skin.gameObject.AddComponent<Animator>();
            if (animator.runtimeAnimatorController != source.Controller)
            {
                animator.runtimeAnimatorController = source.Controller;
                if (!created) result.Updated++;
            }
            else
            {
                result.Skipped++;
            }

            // Offscreen, the skin stops driving its bones. Measured on the assembled hub, all
            // 120 crab Animators were AlwaysAnimate: every frame, even 80 m away from the ball,
            // they retargeted and wrote their 5 bone transforms; their SkinnedMeshRenderers
            // also kept skinnedMotionVectors on, which makes each of them skin twice whenever a
            // camera asks for motion vectors (this world has no post-processing that does, so
            // the setting is simply not wanted here). CullUpdateTransforms still advances the
            // state machine and the clip time, so the pose is correct the frame the skin comes
            // back into view; CullCompletely would freeze the clip instead. Nothing at runtime
            // reads a bone: MotionHost drives the prop's own transform and enables/disables the
            // component, PickupFieldHost/PropFallHost read the prop root, and the editor-side
            // pickup sync measures the static model, not the pose.
            if (animator.cullingMode != AnimatorCullingMode.CullUpdateTransforms)
            {
                Undo.RecordObject(animator, "Assemble skeletal animation");
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                if (!created) result.Updated++;
            }
            SkinnedMeshRenderer[] skins = skin.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            ApplyStaticMaterial(prop, skin, strays, skins, created, result);
            for (int i = 0; i < skins.Length; i++)
            {
                if (!skins[i].skinnedMotionVectors) continue;
                Undo.RecordObject(skins[i], "Assemble skeletal animation");
                skins[i].skinnedMotionVectors = false;
                if (!created) result.Updated++;
            }

            ReportFit(prop, skin, strays, result);

            // The static visual stays (bounds, pickup sync) but is no longer drawn.
            Renderer[] renderers = prop.GetComponents<Renderer>();
            for (int i = 0; i < renderers.Length; i++) renderers[i].enabled = false;
            Renderer[] children = prop.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i].transform.IsChildOf(skin)) continue;
                children[i].enabled = false;
            }
        }

        // The extracted LOD1 UVs use the same atlas as the static LOD0 for these defs.
        // Reuse the shared material itself, not a copy of its shader/texture settings.
        private static void ApplyStaticMaterial(Transform prop, Transform skin, List<Transform> strays,
            SkinnedMeshRenderer[] skins, bool created, Result result)
        {
            var excluded = new List<Transform>(strays) { skin };
            var materials = new List<Material>();
            Renderer[] renderers = prop.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer renderer in renderers)
            {
                if (!IsUnder(renderer.transform, excluded)) materials.AddRange(renderer.sharedMaterials);
            }
            int index = SkeletalMaterialMath.SingleSourceIndex(materials, m => m != null && m.mainTexture != null);
            if (index < 0)
            {
                result.Problem(HierarchyPath(prop), "expected one distinct textured static material; left skin materials unchanged");
                return;
            }
            foreach (SkinnedMeshRenderer renderer in skins)
            {
                Material[] slots = renderer.sharedMaterials;
                if (slots.Length == 0 || renderer.sharedMesh == null || renderer.sharedMesh.subMeshCount != slots.Length)
                {
                    result.Problem(HierarchyPath(prop), renderer.name + " material slots do not match skin submeshes");
                    continue;
                }
                Material source = materials[index];
                bool changed = false;
                for (int i = 0; i < slots.Length; i++)
                {
                    if (slots[i] == source) continue;
                    slots[i] = source;
                    changed = true;
                }
                if (!changed) continue;
                Undo.RecordObject(renderer, "Apply skeletal material");
                renderer.sharedMaterials = slots;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                if (!created) result.Updated++;
            }
        }

        // A blocked rebuild must be retried: the stored stamp is cleared so the next run sees the source as changed.
        private static void ForgetStamp(TypeSource source, Result result)
        {
            var importer = AssetImporter.GetAtPath(source.Fbx) as ModelImporter;
            if (importer == null) return;
            importer.userData = "";
            importer.SaveAndReimport();
            result.Lines.Add(source.Type + ": stamp cleared so the next run rebuilds the skins that were left");
        }

        // Why an existing skin must be rebuilt although the source stamp matches, or null when it is fine.
        private static string StaleReason(Transform prop, Transform skin, List<Transform> strays, TypeSource source)
        {
            SkinnedMeshRenderer[] meshes = skin.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (meshes.Length == 0) return "it has no skinned mesh";
            for (int i = 0; i < meshes.Length; i++)
            {
                SkinnedMeshRenderer mesh = meshes[i];
                if (mesh.sharedMesh == null) return "its mesh reference is missing";
                if (mesh.rootBone == null) return "bones-missing: " + mesh.name + " has no rootBone";
                Transform[] bones = mesh.bones;
                if (bones == null || bones.Length == 0) return "bones-missing: " + mesh.name + " has no bones";
                for (int j = 0; j < bones.Length; j++)
                {
                    if (bones[j] == null) return "bones-missing: " + mesh.name + " has no bone at index " + j;
                }
            }
            GameObject fbxSource = PrefabUtility.GetCorrespondingObjectFromSource(skin.gameObject);
            string sourcePath = fbxSource == null ? "" : AssetDatabase.GetAssetPath(fbxSource);
            if (!string.Equals(sourcePath, source.Fbx, StringComparison.Ordinal)) return "it instances '" + sourcePath + "', not " + source.Fbx;
            Bounds staticBounds, skinBounds;
            if (TryFitBounds(prop, skin, strays, out staticBounds, out skinBounds) &&
                (staticBounds.center - skinBounds.center).magnitude > AlignTolerance)
            {
                return "its bounds centre is " + (staticBounds.center - skinBounds.center).magnitude.ToString("0.0000") +
                       " m off the static model's";
            }
            return null;
        }

        // A script component (UdonBehaviour included) under the skin, described for the report, or null.
        private static string FindScriptComponent(Transform skin)
        {
            Component[] components = skin.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] is MonoBehaviour)
                {
                    return components[i].GetType().Name + " on " + HierarchyPath(components[i].transform);
                }
            }
            return null;
        }

        // Skeletal FBX instances under the prop that are not the Skin: named like the exporter's root, or an
        // instance of an asset under the animation root.
        private static List<Transform> FindStrays(Transform prop, Transform skin)
        {
            var strays = new List<Transform>();
            Transform[] all = prop.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == prop || (skin != null && t.IsChildOf(skin))) continue;
                bool stray = IsSkeletalInstanceName(t.name);
                if (!stray)
                {
                    GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                    stray = source != null && IsUnderAnimationRoot(AssetDatabase.GetAssetPath(source));
                }
                if (!stray) continue;
                bool nested = false;
                for (int s = 0; s < strays.Count && !nested; s++) nested = t.IsChildOf(strays[s]);
                if (!nested) strays.Add(t);
            }
            return strays;
        }

        private static string CountEnabled(Transform root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            int enabled = 0;
            for (int i = 0; i < renderers.Length; i++) if (renderers[i].enabled) enabled++;
            return renderers.Length + ", enabled " + enabled;
        }

        private static string HierarchyPath(Transform t)
        {
            string path = t.name;
            for (Transform p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        // The skin is moved so its bounds centre sits on the static model's.
        private static void AlignToStatic(Transform prop, Transform skin, List<Transform> strays)
        {
            Bounds staticBounds, skinBounds;
            if (!TryFitBounds(prop, skin, strays, out staticBounds, out skinBounds)) return;
            skin.position += staticBounds.center - skinBounds.center;
        }

        // The size ratio per axis is the orientation/scale check (a 90 degree error swaps two axes). Both
        // sides are measured the same way: the mesh's own bounds (bind pose for a skinned mesh) carried
        // through the renderer's transform. SkinnedMeshRenderer.bounds is not used: it covers every clip
        // pose in the root bone's tilted frame and is always larger than the model.
        private static void ReportFit(Transform prop, Transform skin, List<Transform> strays, Result result)
        {
            Bounds staticBounds, skinBounds;
            if (!TryFitBounds(prop, skin, strays, out staticBounds, out skinBounds))
            {
                result.Problem(HierarchyPath(prop), "no static/skin bounds to compare");
                return;
            }
            Vector3 ratio = SizeRatio(staticBounds.size, skinBounds.size);
            bool fits = FitsTolerance(ratio);
            string detail = "skin/static size ratio (" + ratio.x.ToString("0.00") + ", " +
                            ratio.y.ToString("0.00") + ", " + ratio.z.ToString("0.00") + ")";
            if (!fits) result.Problem(HierarchyPath(prop), detail + " outside tolerance; check FBX axes and units");
            else result.Lines.Add("[anim_fit] " + prop.name + ": " + detail);
        }

        private static bool TryFitBounds(Transform prop, Transform skin, List<Transform> strays,
                                         out Bounds staticBounds, out Bounds skinBounds)
        {
            var excluded = new List<Transform>(strays);
            excluded.Add(skin);
            bool haveStatic = TryBounds(prop, excluded, out staticBounds);
            bool haveSkin = TryBounds(skin, null, out skinBounds);
            return haveStatic && haveSkin;
        }

        /// <summary>Per-axis <c>measured / reference</c>; an axis whose reference is degenerate reads 0.</summary>
        public static Vector3 SizeRatio(Vector3 reference, Vector3 measured)
        {
            return new Vector3(
                reference.x > 1e-6f ? measured.x / reference.x : 0f,
                reference.y > 1e-6f ? measured.y / reference.y : 0f,
                reference.z > 1e-6f ? measured.z / reference.z : 0f);
        }

        /// <summary>True when every axis of the ratio is within <see cref="FitTolerance"/> of 1.</summary>
        public static bool FitsTolerance(Vector3 ratio)
        {
            return Mathf.Abs(ratio.x - 1f) <= FitTolerance && Mathf.Abs(ratio.y - 1f) <= FitTolerance &&
                   Mathf.Abs(ratio.z - 1f) <= FitTolerance;
        }

        /// <summary>The world-space AABB of a mesh-local box carried through <paramref name="localToWorld"/> (8 corners).</summary>
        public static Bounds MeshBoundsInWorld(Bounds meshBounds, Matrix4x4 localToWorld)
        {
            Vector3 c = meshBounds.center;
            Vector3 e = meshBounds.extents;
            Vector3 first = localToWorld.MultiplyPoint3x4(c + new Vector3(-e.x, -e.y, -e.z));
            var result = new Bounds(first, Vector3.zero);
            for (int i = 1; i < 8; i++)
            {
                var sign = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
                result.Encapsulate(localToWorld.MultiplyPoint3x4(c + Vector3.Scale(e, sign)));
            }
            return result;
        }

        // Renderers under root, minus any subtree in excluded.
        private static bool TryBounds(Transform root, List<Transform> excluded, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (IsUnder(renderers[i].transform, excluded)) continue;
                Mesh mesh = SharedMeshOf(renderers[i]);
                if (mesh == null) continue;
                Bounds world = MeshBoundsInWorld(mesh.bounds, renderers[i].transform.localToWorldMatrix);
                if (!any) { bounds = world; any = true; }
                else bounds.Encapsulate(world);
            }
            return any;
        }

        private static bool IsUnder(Transform t, List<Transform> roots)
        {
            if (roots == null) return false;
            for (int i = 0; i < roots.Count; i++)
            {
                if (roots[i] != null && t.IsChildOf(roots[i])) return true;
            }
            return false;
        }

        private static Mesh SharedMeshOf(Renderer renderer)
        {
            var skinned = renderer as SkinnedMeshRenderer;
            if (skinned != null) return skinned.sharedMesh;
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }
    }

    public static class SkeletalMaterialMath
    {
        // Several renderers may repeat one material. Never pick a winner among distinct materials.
        public static int SingleSourceIndex<T>(IReadOnlyList<T> slots, Func<T, bool> usable)
        {
            if (slots == null || slots.Count == 0 || !usable(slots[0])) return -1;
            for (int i = 1; i < slots.Count; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(slots[0], slots[i])) return -1;
            }
            return 0;
        }
    }
}
