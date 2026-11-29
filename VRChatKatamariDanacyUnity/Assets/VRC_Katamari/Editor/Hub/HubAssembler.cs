using System;
using System.Collections.Generic;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;
using VRCKatamari.Editor.LevelBuild;
using VRCKatamari.BallMotor;
using VRCKatamari.Hub;
using VRCKatamari.Input;
using VRCKatamari.Pickup;
using VRCKatamari.Riding;
using VRCKatamari.Story;
using VRCKatamari.Story.Hub;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// Puts the hub - room, wall level panel, start/return wiring and the result card's
    /// return button - into the open scene from the level list, and can be run again without
    /// changing anything it already did.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why it is an assembler and not a scene edit. The reference scene
    /// (<c>Assets/_RefUnlicensed/Scenes/RefCancer.unity</c>) is git-ignored, so nothing
    /// done to it by hand survives a fresh copy, and the formal scene (StoryMode) needs the
    /// same hub. One routine builds both: it reads the level list
    /// (<c>Docs/Design/StoryMode/hub_levels.json</c>), keeps the entries the open scene can
    /// play, and makes the scene match. Every object it owns is found by type or by name
    /// before it is created, so a second run reports <c>+0 ~0</c> and a scene that already
    /// has a hub (StoryMode) is adopted, not duplicated.
    /// </para>
    /// <para>
    /// What it does, in order:
    /// </para>
    /// <list type="number">
    /// <item><description>Resolves the level list against the scene (which levels are
    /// present, where the player lands in each).</description></item>
    /// <item><description>Imports the hub room document (<c>hub</c>, an arena cell under
    /// <c>LevelContent/hub</c>) after making sure the cell has its inert
    /// <see cref="PickupFieldHost"/>.</description></item>
    /// <item><description>Anchors: <c>HubCenter</c> and <c>HubSpawn</c>; the scene
    /// descriptor's <c>spawns</c> is pointed at <c>HubSpawn</c>, so the player is born in
    /// the room and a level's own spawn is only where a start sends them.</description></item>
    /// <item><description>One Interact button per offered level on a wall panel; buttons no longer offered are removed.</description></item>
    /// <item><description><c>HubRoom</c> (<see cref="HubRoomHost"/>) with a world-space
    /// prompt line, and <c>HubLevel</c> (<see cref="HubLevelLauncher"/>) with the compact
    /// entry/name lists; a return button next to the first level's entry.</description></item>
    /// <item><description>Not the result card: its "再来一次" / "回大厅" buttons are part of the
    /// result card prefab, placed and wired by RideUxAssembler (HUB_PANEL_PREFAB.md, 结算卡).</description></item>
    /// <item><description>The round controller: <c>startOnLoad</c> off (the hub opens the
    /// round), and for a level whose list entry says so, the level id, clock, target and
    /// kill plane from that level's placement document.</description></item>
    /// </list>
    /// <para>
    /// Order matters once: importing a level that declares <c>meta.playerStart</c> points the
    /// scene descriptor's <c>spawns</c> at that level's spawn marker. Run this assembler
    /// after the last level import; it puts <c>spawns</c> back on <c>HubSpawn</c>, and the
    /// report says when it had to.
    /// </para>
    /// <para>
    /// Nothing is saved. New behaviours need their UdonSharp program asset; a field added
    /// to an existing behaviour is missing from the existing instances' variable tables
    /// until the scene is saved and reopened (Labs/README.md); the run ends with a read-back
    /// that names any such field, and the remedy is compile, save, reopen, run again.
    /// </para>
    /// </remarks>
    public static partial class HubAssembler
    {
        public const string MenuPath = "VRC Katamari/Hub/Assemble Hub";

        public const string HubLevelId = "hub";
        public const string HubCenterName = "HubCenter";
        public const string HubSpawnName = "HubSpawn";
        public const string HubRoomName = "HubRoom";
        public const string HubLevelName = "HubLevel";
        public const string ReturnButtonName = "HubReturnButton";

        // The room is built around this point (the hub document's coordinates).
        internal static readonly Vector3 HubCenterPosition = new Vector3(1200f, 0f, 0f);
        internal static readonly Vector3 HubSpawnPosition = new Vector3(1200f, 0.1f, 0.8f);

        private const float InteractProximity = 5f;

        internal sealed class Counters
        {
            public int Created;
            public int Changed;
            public readonly List<string> Problems = new List<string>();
            public readonly List<string> Notes = new List<string>();
            public readonly List<Component> Proxies = new List<Component>();
        }

        [MenuItem(MenuPath, false, 405)]
        public static void Assemble()
        {
            Debug.Log(AssembleOpenScene());
        }

        /// <summary>
        /// Runs the assembly on the active scene and returns the report (also what the menu
        /// logs). Safe to call repeatedly.
        /// </summary>
        public static string AssembleOpenScene()
        {
            var c = new Counters();
            HubRunOutcome outcome = Run(c, null);
            if (!outcome.Completed) return Finish(c, outcome.Headline);

            CopyAllToUdon(c);
            VerifyTables(outcome.Launcher, outcome.Host, c);
            return Finish(c, outcome.Headline);
        }

        /// <summary>What a <see cref="Run"/> found and built, for the caller's own follow-up.</summary>
        internal sealed class HubRunOutcome
        {
            /// <summary>False when the run stopped early; <see cref="Headline"/> then says why.</summary>
            public bool Completed;
            public string Headline;
            public HubLevelLauncher Launcher;
            public HubRoomHost Host;
            public StoryRoundController Round;
            public List<HubLevelCatalog.Resolved> Offered;
        }

        /// <summary>
        /// One level's settings as the round controller and the result card store them
        /// (parallel arrays, one slot per level). Supplied by the all-maps assembler, which
        /// reads them from each level's source scene and placement document.
        /// </summary>
        internal sealed class HubLevelPlan
        {
            public string LevelId;
            public int GoalType;
            public float TargetDiameterM;
            public int TargetCount;
            public float TimeLimitSeconds;
            public bool KillEnabled;
            public float KillPlaneY;
            public string CountKind;
            public PickupFieldHost PickupHost;
            public bool AllowAbort;
            public bool HasStars;
        }

        /// <summary>
        /// Switches the run to a multi-level hub scene: the levels are the ones listed in
        /// <see cref="LevelOrder"/> (the button order), their round/result tables come from
        /// <see cref="Plans"/>, and the caller finishes the Udon sync (it owns more proxies
        /// than this assembler does). Null options = the single-level behaviour.
        /// </summary>
        internal sealed class HubAssembleOptions
        {
            public string[] LevelOrder;
            public Dictionary<string, HubLevelPlan> Plans;
            /// <summary>Each level's ball start, world metres (return buttons stand beside it).</summary>
            public Dictionary<string, Vector3> StartCenters;
            /// <summary>The room geometry was imported by the caller before the levels moved.</summary>
            public bool SkipRoomGeometry;
        }

        /// <summary>
        /// The assembly proper, without the final proxy copy and table check, so a caller that
        /// adds more behaviours can do both once for everything.
        /// </summary>
        internal static HubRunOutcome Run(Counters c, HubAssembleOptions options)
        {
            var outcome = new HubRunOutcome();
            bool hub = options != null;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                outcome.Headline = "stopped: exit Play Mode first; the assembly writes scene data";
                return outcome;
            }

            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
            {
                outcome.Headline = "stopped: there is no loaded active scene";
                return outcome;
            }

            var catalogErrors = new List<string>();
            HubLevelCatalog.CatalogFile catalog;
            if (!HubLevelCatalog.TryLoad(out catalog, catalogErrors))
            {
                for (int i = 0; i < catalogErrors.Count; i++) c.Problems.Add(catalogErrors[i]);
                outcome.Headline = "stopped: the level list is unusable";
                return outcome;
            }

            HubLevelCatalog.Resolved[] resolved = HubLevelCatalog.ResolveAgainst(catalog, scene);
            List<HubLevelCatalog.Resolved> offered = hub
                ? OfferedInOrder(resolved, options.LevelOrder, c)
                : HubLevelCatalog.Offered(resolved);
            ReportResolution(scene, resolved, c);
            if (offered.Count == 0)
            {
                outcome.Headline = "stopped: scene '" + scene.name + "' offers no level; import a"
                    + " level listed for it in " + HubLevelCatalog.RepoRelativePath;
                return outcome;
            }
            outcome.Offered = offered;

            StoryRoundController round = Single<StoryRoundController>(c);
            if (round == null)
            {
                outcome.Headline = "stopped: the scene needs exactly one round controller";
                return outcome;
            }
            outcome.Round = round;
            BallRideStation seat = FindOptional<BallRideStation>();
            VRC.SDK3.Components.VRCStation station = seat != null
                ? seat.GetComponent<VRC.SDK3.Components.VRCStation>() : null;

            try
            {
                UdonSharpProgramAsset.CompileAllCsPrograms(false, false);
            }
            catch (Exception exception)
            {
                c.Problems.Add("the UdonSharp compile step threw: " + exception.Message);
            }

            if (!hub || !options.SkipRoomGeometry) AssembleRoomGeometry(c);
            Transform center = EnsureAnchor(HubCenterName, HubCenterPosition, Quaternion.identity, c);
            Transform spawn = EnsureAnchor(HubSpawnName, HubSpawnPosition, Quaternion.identity, c);
            PlaceHubSpawn(spawn, c);
            AssembleSceneSpawn(spawn, c);

            HubLevelLauncher launcher = AssembleLauncher(round, offered, spawn, seat, station, hub, c);
            AssembleVrStickInput(round, c);
            if (hub) AssembleRoundTable(round, offered, options.Plans, c);
            else AssembleRound(round, offered, c);
            RoomParts room = AssembleRoom(offered, hub ? options.Plans : null, round, center,
                launcher, c);
            HubRoomHost host = AssembleRoomHost(launcher, round, center, room.LevelButtons,
                room.Prompt, room.Settings, c);
            if (hub)
            {
                AssembleReturnButtons(launcher, offered, options.StartCenters, c);
            }
            else
            {
                AssembleReturnButton(launcher, offered[0].EntryTransform, c);
            }
            var roundSo = new SerializedObject(round);
            if (SetObject(roundSo, "settings", room.Settings, c))
            {
                roundSo.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(round);
            }

            outcome.Launcher = launcher;
            outcome.Host = host;
            outcome.Completed = true;
            outcome.Headline = "scene '" + scene.name + "': " + offered.Count + " level(s) offered";
            return outcome;
        }

        // The offered levels in the order the hub lists them. A listed level the scene does not
        // offer is a PROBLEM: the hub's level order is the button order, so a hole would renumber
        // every button after it.
        private static List<HubLevelCatalog.Resolved> OfferedInOrder(
            HubLevelCatalog.Resolved[] resolved, string[] order, Counters c)
        {
            var list = new List<HubLevelCatalog.Resolved>();
            if (order == null) return list;
            for (int k = 0; k < order.Length; k++)
            {
                HubLevelCatalog.Resolved match = null;
                for (int i = 0; i < resolved.Length; i++)
                {
                    if (string.Equals(resolved[i].Entry.id, order[k])) match = resolved[i];
                }
                if (match == null || !match.Offered)
                {
                    c.Problems.Add("the hub lists level '" + order[k] + "' but the scene does not"
                        + " offer it (see the 'not offered' note)");
                    continue;
                }
                list.Add(match);
            }
            return list;
        }

        // ------------------------------------------------------------ level list ---

        internal static void ReportResolution(Scene scene, HubLevelCatalog.Resolved[] resolved,
            Counters c)
        {
            for (int i = 0; i < resolved.Length; i++)
            {
                HubLevelCatalog.Resolved r = resolved[i];
                string id = r.Entry.id;
                if (r.Offered)
                {
                    c.Notes.Add("offered: " + id + " ('" + r.Entry.name + "'), entry "
                        + Describe(r.EntryTransform));
                }
                else if (!r.SceneListed)
                {
                    c.Notes.Add("not offered: " + id + " is listed for scenes ["
                        + string.Join(", ", r.Entry.scenes) + "], not '" + scene.name + "'");
                }
                else
                {
                    c.Notes.Add("not offered: " + id + " is listed for this scene but the scene"
                        + " lacks " + (r.ContentPresent ? "" : "'" + r.Entry.content + "' ")
                        + (r.EntryTransform == null ? "'" + r.Entry.entry + "'" : "")
                        + " (import the level, then run this again)");
                }
            }
        }

        // ------------------------------------------------------------ room geometry ---

        // The room is the hub placement document, imported as an arena cell (HUB_ROOM 7.2):
        // the importer has one managed root per scene and the first level owns it. The cell
        // needs its own inert PickupFieldHost for the five decor props, so the host is added
        // first and the import runs second; a missing host would fail the import.
        internal static void AssembleRoomGeometry(Counters c)
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform content = FindRoot(scene, PlacementImporter.ManagedRootName);
            if (content == null)
            {
                var go = new GameObject(PlacementImporter.ManagedRootName);
                Undo.RegisterCreatedObjectUndo(go, "Create LevelContent");
                content = go.transform;
                c.Created++;
            }

            Transform hub = content.Find(HubLevelId);
            if (hub == null)
            {
                var go = new GameObject(HubLevelId);
                Undo.RegisterCreatedObjectUndo(go, "Create hub room folder");
                Undo.SetTransformParent(go.transform, content, "Create hub room folder");
                hub = go.transform;
                c.Created++;
            }

            PickupFieldHost decor = hub.GetComponentInChildren<PickupFieldHost>(true);
            if (decor == null)
            {
                var go = new GameObject("PickupField");
                Undo.RegisterCreatedObjectUndo(go, "Create hub pickup host");
                Undo.SetTransformParent(go.transform, hub, "Create hub pickup host");
                decor = AddUdon<PickupFieldHost>(go, c);
                if (decor == null) return;
                c.Notes.Add("added the room's inert PickupFieldHost (no motor: the five decor"
                    + " props only need the cell contract)");
            }

            var so = new SerializedObject(decor);
            bool changed = SetBool(so, "decorativeOnly", true, c);
            changed |= SetObject(so, "motor", null, c);
            if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(decor);

            var report = new PlacementImportReport();
            bool ok = PlacementImporter.RunImport(HubLevelId, report);
            report.Log();
            c.Notes.Add("hub room import: " + report.BuildSummary());
            if (!ok)
            {
                c.Problems.Add("the hub room import was not accepted (see the [level] lines)");
            }
        }

        internal static Transform EnsureAnchor(string name, Vector3 position, Quaternion rotation,
            Counters c)
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform existing = FindRoot(scene, name);
            if (existing != null)
            {
                if (Vector3.Distance(existing.position, position) > 0.05f)
                {
                    c.Notes.Add(name + " is at " + existing.position + ", not the room's "
                        + position + "; left where it is");
                }
                return existing;
            }

            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            go.transform.position = position;
            go.transform.rotation = rotation;
            c.Created++;
            return go.transform;
        }

        // The room's spawn is part of the room design (HUB_ROOM.md): 0.8 m north of the centre,
        // facing +Z, so the level board is about 3 m ahead - readable without walking. A base
        // scene built before the wall boards still has it at the old pad-era z=-2.8 (6.6 m from
        // the board), so the assembler moves it instead of leaving it. Only the Transform moves;
        // the scene descriptor's spawns keep pointing at the same object (AssembleSceneSpawn).
        internal static void PlaceHubSpawn(Transform spawn, Counters c)
        {
            if (Vector3.Distance(spawn.position, HubSpawnPosition) <= 1e-3f
                && Quaternion.Angle(spawn.rotation, Quaternion.identity) <= 0.01f) return;
            c.Notes.Add(HubSpawnName + " moved from " + spawn.position + " to the room's "
                + HubSpawnPosition + ", facing +Z (the level board)");
            Undo.RecordObject(spawn, "Place " + HubSpawnName);
            spawn.position = HubSpawnPosition;
            spawn.rotation = Quaternion.identity;
            c.Changed++;
            MarkDirty();
        }

        internal static void AssembleSceneSpawn(Transform spawn, Counters c)
        {
            VRC.SDKBase.VRC_SceneDescriptor[] descriptors =
                UnityEngine.Object.FindObjectsOfType<VRC.SDKBase.VRC_SceneDescriptor>();
            if (descriptors.Length != 1)
            {
                c.Problems.Add("expected exactly one VRC_SceneDescriptor, found "
                    + descriptors.Length + "; the spawn was not set");
                return;
            }

            VRC.SDKBase.VRC_SceneDescriptor descriptor = descriptors[0];
            Transform[] spawns = descriptor.spawns;
            bool already = spawns != null && spawns.Length == 1 && spawns[0] == spawn;
            if (!already)
            {
                string before = spawns != null && spawns.Length > 0 && spawns[0] != null
                    ? Describe(spawns[0]) : "none";
                Undo.RecordObject(descriptor, "Point the world spawn at the hub");
                descriptor.spawns = new[] { spawn };
                EditorUtility.SetDirty(descriptor);
                MarkDirty();
                c.Changed++;
                c.Notes.Add("world spawn moved from " + before + " to " + HubSpawnName
                    + " (a level import points it at that level's spawn; run this after the"
                    + " last import)");
            }

            var descriptorSo = new SerializedObject(descriptor);
            SetFloat(descriptorSo, "spawnRadius", 0f, c);
            SerializedProperty orientation = descriptorSo.FindProperty("spawnOrientation");
            if (orientation != null) orientation.enumValueIndex = 1; // AlignPlayerWithSpawnPoint
            descriptorSo.ApplyModifiedPropertiesWithoutUndo();
            MarkDirty();

            if (spawn.position.y < descriptor.RespawnHeightY + 1f)
            {
                c.Problems.Add("the room floor (y=" + spawn.position.y + ") is not above the"
                    + " scene's respawn height (y=" + descriptor.RespawnHeightY + "): a player"
                    + " born in the room would respawn at once. Lower RespawnHeightY below the"
                    + " room or raise the room");
            }
        }

        // ------------------------------------------------------------ launcher / host ---

        internal static HubLevelLauncher AssembleLauncher(StoryRoundController round,
            List<HubLevelCatalog.Resolved> offered, Transform spawn, BallRideStation seat,
            VRC.SDK3.Components.VRCStation station, bool hub, Counters c)
        {
            HubLevelLauncher launcher = FindOptional<HubLevelLauncher>();
            if (launcher == null)
            {
                GameObject go = FindOrCreateRoot(HubLevelName, c);
                launcher = AddUdon<HubLevelLauncher>(go, c);
                if (launcher == null) return null;
            }

            var entries = new Transform[offered.Count];
            var names = new string[offered.Count];
            for (int i = 0; i < offered.Count; i++)
            {
                entries[i] = offered[i].EntryTransform;
                names[i] = offered[i].Entry.name;
            }

            var so = new SerializedObject(launcher);
            bool changed = false;
            changed |= SetObject(so, "controller", round, c);
            changed |= SetObject(so, "resultPresenter", FindOptional<StoryResultPresenter>(), c);
            changed |= SetObject(so, "roomSpawn", spawn, c);
            changed |= SetObjectArray(so, "levelEntries", entries, c);
            changed |= SetStringArray(so, "levelNames", names, c);
            if (hub)
            {
                // A multi-level hub switches the motor's world before it starts a level.
                LevelSwitchHost levelSwitch = FindOptional<LevelSwitchHost>();
                if (levelSwitch == null)
                {
                    c.Problems.Add("a multi-level hub needs a LevelSwitchHost in the scene (the"
                        + " launcher would start a level without switching to its world)");
                }
                else
                {
                    changed |= SetObject(so, "levelSwitch", levelSwitch, c);
                }
            }
            if (seat != null && station != null)
            {
                changed |= SetObject(so, "rideSeat", seat, c);
                changed |= SetObject(so, "rideStation", station, c);
            }
            else
            {
                c.Notes.Add("no BallRideStation with a VRCStation: the launcher runs without a"
                    + " seat (no auto-seat, no station exit before a return)");
            }
            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(launcher);
            }
            return launcher;
        }

        internal static HubRoomHost AssembleRoomHost(HubLevelLauncher launcher,
            StoryRoundController round, Transform center, Transform[] buttons,
            TMPro.TextMeshProUGUI prompt, HubSettingsHost settings, Counters c)
        {
            HubRoomHost host = FindOptional<HubRoomHost>();
            if (host == null)
            {
                GameObject go = FindOrCreateRoot(HubRoomName, c);
                host = AddUdon<HubRoomHost>(go, c);
                if (host == null) return null;
            }

            var so = new SerializedObject(host);
            bool changed = false;
            changed |= SetObject(so, "launcher", launcher, c);
            changed |= SetObject(so, "controller", round, c);
            changed |= SetObject(so, "hubCenter", center, c);
            changed |= SetObjectArray(so, "levelButtons", buttons, c);
            if (prompt != null) changed |= SetObject(so, "promptText", prompt, c);
            changed |= SetObject(so, "settings", settings, c);
            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(host);
            }
            return host;
        }

        // ------------------------------------------------------------ return button ---

        // The manual way home if the automatic return after a round fails. One per scene,
        // next to the first level's entry; the launcher refuses it while a round runs.
        internal static void AssembleReturnButton(HubLevelLauncher launcher, Transform entry,
            Counters c)
        {
            HubReturnButton button = FindOptional<HubReturnButton>();
            if (button == null)
            {
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = ReturnButtonName;
                Undo.RegisterCreatedObjectUndo(cube, "Create " + ReturnButtonName);
                cube.transform.localScale = new Vector3(0.35f, 0.35f, 0.35f);
                cube.transform.position = entry.position + entry.right * 1.2f + Vector3.up * 1.0f;
                c.Created++;
                button = AddUdon<HubReturnButton>(cube, c);
                if (button == null) return;
                SetInteractText(button, HubReturnButton.Label, c);
            }

            var so = new SerializedObject(button);
            if (SetObject(so, "launcher", launcher, c))
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(button);
            }
        }

        // A multi-level hub: one return button per level, standing beside that level's
        // entry marker (or, with no marker, beside its ball start), so a free roam level -
        // which has no result card - always has its way out. Named HubReturnButton_<id>; the
        // base scene's single root HubReturnButton (the first level's old button) is adopted
        // for the first level instead of being left behind next to nothing.
        internal static void AssembleReturnButtons(HubLevelLauncher launcher,
            List<HubLevelCatalog.Resolved> offered, Dictionary<string, Vector3> startCenters,
            Counters c)
        {
            Scene scene = SceneManager.GetActiveScene();
            for (int k = 0; k < offered.Count; k++)
            {
                string id = offered[k].Entry.id;
                string name = ReturnButtonName + "_" + id;

                Vector3 anchor;
                Vector3 right = Vector3.right;
                Transform entry = offered[k].EntryTransform;
                Vector3 start;
                if (entry != null)
                {
                    anchor = entry.position;
                    right = entry.right;
                }
                else if (startCenters != null && startCenters.TryGetValue(id, out start))
                {
                    anchor = start;
                }
                else
                {
                    c.Problems.Add("level '" + id + "' has no entry marker and no start centre: its"
                        + " return button has nowhere to stand");
                    continue;
                }
                Vector3 position = anchor + right * 1.2f + Vector3.up * 1.0f;

                Transform existing = FindRoot(scene, name);
                if (existing == null && k == 0)
                {
                    Transform legacy = FindRoot(scene, ReturnButtonName);
                    if (legacy != null && legacy.GetComponent<HubReturnButton>() != null)
                    {
                        Undo.RecordObject(legacy.gameObject, "Rename the return button");
                        legacy.name = name;
                        existing = legacy;
                        c.Changed++;
                        c.Notes.Add("the base scene's '" + ReturnButtonName + "' is now the return"
                            + " button of '" + id + "'");
                    }
                }

                HubReturnButton button;
                if (existing == null)
                {
                    GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.name = name;
                    Undo.RegisterCreatedObjectUndo(cube, "Create " + name);
                    cube.transform.localScale = new Vector3(0.35f, 0.35f, 0.35f);
                    cube.transform.position = position;
                    c.Created++;
                    button = AddUdon<HubReturnButton>(cube, c);
                    if (button == null) continue;
                    SetInteractText(button, HubReturnButton.Label, c);
                }
                else
                {
                    button = existing.GetComponent<HubReturnButton>();
                    if (button == null)
                    {
                        c.Problems.Add("'" + name + "' exists without a HubReturnButton");
                        continue;
                    }
                    if (Vector3.Distance(existing.position, position) > 1e-3f)
                    {
                        Undo.RecordObject(existing, "Place " + name);
                        existing.position = position;
                        c.Changed++;
                        MarkDirty();
                    }
                }

                var so = new SerializedObject(button);
                if (SetObject(so, "launcher", launcher, c))
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                    c.Proxies.Add(button);
                }
            }
        }

        // ------------------------------------------------------------ round ---

        // The hub opens the round, so the round must not open itself at load. For a level
        // whose list entry says so, its clock, target and kill plane come from that level's
        // own placement document - one source, not a copy in the list. A scene can hold one
        // round controller, so only the first offered level configures it.
        internal static void AssembleRound(StoryRoundController round,
            List<HubLevelCatalog.Resolved> offered, Counters c)
        {
            var so = new SerializedObject(round);
            bool changed = SetBool(so, "startOnLoad", false, c);

            if (offered.Count > 1)
            {
                c.Problems.Add(offered.Count + " levels are offered in one scene, but this menu"
                    + " configures one: only '" + offered[0].Entry.id + "' would be, and a start"
                    + " on the others would play it with that level's clock. Several levels in"
                    + " one scene are assembled by VRC Katamari/Hub/Assemble All-Maps Hub");
            }

            HubLevelCatalog.LevelEntry first = offered[0].Entry;
            var plan = new HubLevelPlan
            {
                LevelId = first.id,
                GoalType = so.FindProperty("goalType").intValue,
                TargetDiameterM = so.FindProperty("targetDiameterM").floatValue,
                TargetCount = so.FindProperty("targetCount").intValue,
                CountKind = so.FindProperty("countGoalKind").stringValue,
                TimeLimitSeconds = so.FindProperty("timeLimitSeconds").floatValue,
                KillEnabled = so.FindProperty("killPlaneEnabled").boolValue,
                KillPlaneY = so.FindProperty("killPlaneY").floatValue,
                PickupHost = ReadObject<PickupFieldHost>(round, "pickupHost")
            };
            if (first.round != null && first.round.countDefinitions != null)
            {
                // The source controller may still reference the base level's field.
                Transform content = HubLevelCatalog.FindPath(round.gameObject.scene, first.content);
                PickupFieldHost[] fields = content == null ? new PickupFieldHost[0]
                    : content.GetComponentsInChildren<PickupFieldHost>(true);
                plan.PickupHost = fields.Length == 1 ? fields[0] : null;
            }
            ApplyRoundDefinition(first, plan, c);
            changed |= SetString(so, "levelId", plan.LevelId, c);
            changed |= SetInt(so, "goalType", plan.GoalType, c);
            changed |= SetFloat(so, "targetDiameterM", plan.TargetDiameterM, c);
            changed |= SetInt(so, "targetCount", plan.TargetCount, c);
            changed |= SetString(so, "countGoalKind", plan.CountKind ?? "", c);
            changed |= SetFloat(so, "timeLimitSeconds", plan.TimeLimitSeconds, c);
            changed |= SetBool(so, "killPlaneEnabled", plan.KillEnabled, c);
            changed |= SetFloat(so, "killPlaneY", plan.KillPlaneY, c);
            changed |= SetObject(so, "pickupHost", plan.PickupHost, c);

            StoryResultPresenter presenter = FindOptional<StoryResultPresenter>();
            if (presenter != null)
            {
                var pso = new SerializedObject(presenter);
                if (SetBool(pso, "hasStars", first.stars && !first.IsFreeRoam, c))
                {
                    pso.ApplyModifiedPropertiesWithoutUndo();
                    c.Proxies.Add(presenter);
                }
            }

            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(round);
            }
        }

        /// <summary>Name of the root object that carries the VR thumbstick adapter.</summary>
        internal const string VrStickInputName = "VrStickMoveInput";

        // The VR thumbstick adapter (Docs/Design/ControlIntent/README.md): one per scene, on its
        // own root object like DesktopMoveInput, driving the scene's one motor; the round
        // controller closes and opens its round gate next to the desktop adapter's. The ride
        // gate belongs to BallRideStation and is wired by the ride assembly, not here.
        internal static void AssembleVrStickInput(StoryRoundController round, Counters c)
        {
            KatamariBallMotor motor = Single<KatamariBallMotor>(c);
            if (motor == null) return;

            VrStickMoveInput[] existing = UnityEngine.Object.FindObjectsOfType<VrStickMoveInput>(true);
            if (existing.Length > 1)
            {
                c.Problems.Add("expected at most one VrStickMoveInput, found " + existing.Length
                    + "; it was not wired (two adapters would both write the motor's axes)");
                return;
            }
            VrStickMoveInput vr = existing.Length == 1 ? existing[0] : null;
            if (vr == null)
            {
                GameObject go = FindOrCreateRoot(VrStickInputName, c);
                vr = AddUdon<VrStickMoveInput>(go, c);
                if (vr == null) return;
            }

            var so = new SerializedObject(vr);
            if (SetObject(so, "motor", motor, c))
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(vr);
            }

            var roundSo = new SerializedObject(round);
            if (SetObject(roundSo, "vrInput", vr, c))
            {
                roundSo.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(round);
            }
        }

        /// <summary>A level's round settings as its placement document states them.</summary>
        internal sealed class PlacementRoundData
        {
            public bool HasTimeLimit;
            public float TimeLimitS;
            public bool HasTarget;
            public float TargetDiameterM;
            public bool HasKillPlane;
            public float KillPlaneY;
            public PlacementV2Prop[] Props;
        }

        /// <summary>
        /// Reads a level's round settings from its placement document. False (with a PROBLEM
        /// or note on <paramref name="c"/>) when there is nothing to read.
        /// </summary>
        internal static bool TryReadPlacementRound(string levelId, Counters c,
            out PlacementRoundData data)
        {
            data = null;
            string path;
            List<string> tried;
            if (!LevelPaths.TryResolvePlacementPath(levelId, out path, out tried))
            {
                c.Problems.Add("no placement document for '" + levelId + "', so its round"
                    + " settings were not applied. Searched: " + string.Join("; ", tried.ToArray()));
                return false;
            }

            string text;
            try
            {
                text = System.IO.File.ReadAllText(path);
            }
            catch (Exception exception)
            {
                c.Problems.Add("cannot read " + path + ": " + exception.Message);
                return false;
            }
            if (!PlacementV2Reader.LooksLikeV2(text))
            {
                c.Notes.Add("'" + levelId + "' has a v1 placement document: no round settings to"
                    + " read; the controller keeps its own");
                return false;
            }

            PlacementV2ReadResult read = PlacementV2Reader.Read(text);
            if (!read.Ok)
            {
                c.Problems.Add("the placement document of '" + levelId + "' did not parse: "
                    + (read.Errors.Count > 0 ? read.Errors[0] : "unknown error"));
                return false;
            }

            PlacementV2Meta meta = read.Document.Meta;
            var result = new PlacementRoundData();
            result.Props = read.Document.Props;
            result.HasTimeLimit = meta.HasTimeLimit && meta.TimeLimitS > 0f;
            result.TimeLimitS = meta.TimeLimitS;
            result.HasTarget = meta.Ball != null && meta.Ball.HasTargetDiameter
                && meta.Ball.TargetDiameterM > 0f;
            result.TargetDiameterM = meta.Ball != null ? meta.Ball.TargetDiameterM : 0f;
            PlacementV2Activity activity = read.Document.Activity;
            result.HasKillPlane = activity != null && activity.KillPlane != null;
            result.KillPlaneY = result.HasKillPlane ? activity.KillPlane.Y : 0f;

            c.Notes.Add("round settings of '" + levelId + "' read from its placement document:"
                + " clock " + (meta.HasTimeLimit ? meta.TimeLimitS + " s" : "unchanged")
                + ", target "
                + (meta.Ball != null && meta.Ball.HasTargetDiameter
                    ? meta.Ball.TargetDiameterM + " m" : "unchanged")
                + ", kill plane "
                + (activity != null && activity.KillPlane != null
                    ? "y=" + activity.KillPlane.Y : "unchanged"));
            data = result;
            return true;
        }

        // 源场景 -> placement -> 清单覆盖；单关和多关共用这条路径。
        internal static void ApplyRoundDefinition(HubLevelCatalog.LevelEntry level, HubLevelPlan plan, Counters c)
        {
            if (level.IsVersus)
            {
                // A versus map is timed: the round length is the versus rule's, there is nothing to clear.
                plan.GoalType = (int)StoryGoalType.V;
                plan.HasStars = false;
                plan.TimeLimitSeconds = VRCKatamari.Versus.VersusLevelRules.RoundSeconds;
                return;
            }
            if (level.IsFreeRoam)
            {
                plan.GoalType = (int)StoryGoalType.F;
                plan.HasStars = false;
                return;
            }

            HubLevelCatalog.RoundBlock rule = level.round;
            PlacementRoundData placement = null;
            if (level.roundFromPlacement || (rule != null && rule.countDefinitions != null))
                TryReadPlacementRound(level.id, c, out placement);
            if (level.roundFromPlacement && placement != null)
            {
                if (placement.HasTimeLimit) plan.TimeLimitSeconds = placement.TimeLimitS;
                if (placement.HasTarget)
                {
                    plan.GoalType = (int)StoryGoalType.A;
                    plan.TargetDiameterM = placement.TargetDiameterM;
                }
                if (placement.HasKillPlane)
                {
                    plan.KillEnabled = true;
                    plan.KillPlaneY = placement.KillPlaneY;
                }
            }
            if (rule != null)
            {
                if (rule.hasTimeLimit) plan.TimeLimitSeconds = rule.timeLimitSeconds;
                if (rule.hasTargetDiameter) plan.TargetDiameterM = rule.targetDiameterM;
                if (rule.clearType.HasValue) plan.GoalType = (int)rule.clearType.Value;
                if (rule.clearType == StoryGoalType.B)
                {
                    plan.TargetCount = rule.targetCount;
                    plan.CountKind = rule.countKind;
                    if (rule.countDefinitions != null && placement != null)
                        BakeObjectiveKinds(level.id, plan, placement.Props, rule.countDefinitions, c);
                    else if (rule.countDefinitions != null)
                        c.Problems.Add(level.id + ": no v2 placement data for the type B definition filter");
                }
                if (rule.hasKillPlaneY)
                {
                    plan.KillEnabled = true;
                    plan.KillPlaneY = rule.killPlaneY;
                }
            }
            if (!StoryRoundMath.IsSupportedGoal(plan.GoalType))
                c.Problems.Add(level.id + ": unsupported clear type " + plan.GoalType);
        }

        private static void BakeObjectiveKinds(string levelId, HubLevelPlan plan, PlacementV2Prop[] props,
            string[] definitions, Counters c)
        {
            if (plan.PickupHost == null)
            {
                c.Problems.Add(levelId + ": no unique pickup host for the type B definition filter");
                return;
            }
            var targets = new HashSet<string>(definitions, StringComparer.Ordinal);
            var matchedDefs = new HashSet<string>(StringComparer.Ordinal);
            var selectedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < props.Length; i++)
            {
                PlacementV2Prop prop = props[i];
                if (!prop.Absorbable || !targets.Contains(prop.Def)) continue;
                matchedDefs.Add(prop.Def);
                selectedIds.Add(prop.ItemId);
            }
            foreach (string def in definitions)
                if (!matchedDefs.Contains(def)) c.Problems.Add(levelId + ": no absorbable prop for def " + def);

            var so = new SerializedObject(plan.PickupHost);
            SerializedProperty ids = so.FindProperty("itemIds");
            if (ids == null || !ids.isArray)
            {
                c.Problems.Add(levelId + ": pickup host has no itemIds table");
                return;
            }
            var labels = new string[ids.arraySize];
            int matched = 0;
            for (int row = 0; row < labels.Length; row++)
            {
                string id = ids.GetArrayElementAtIndex(row).stringValue;
                if (selectedIds.Remove(id))
                {
                    labels[row] = plan.CountKind;
                    matched++;
                }
                else labels[row] = "";
            }
            foreach (string id in selectedIds)
                c.Problems.Add(levelId + ": objective itemId missing from pickup host: " + id);
            if (matched < plan.TargetCount)
                c.Problems.Add(levelId + ": type B has only " + matched + " matching pickup rows for target " + plan.TargetCount);
            if (SetStringArray(so, "objectiveKinds", labels, c)) so.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(plan.PickupHost);
            c.Notes.Add(levelId + ": objective kind=" + plan.CountKind + " rows=" + matched + "/" + labels.Length
                + " defs=" + matchedDefs.Count + "/" + definitions.Length);
        }

        // A multi-level hub: the round controller's per-level table and the result card's
        // per-level star table, one slot per offered level in button order. The controller's own
        // single-level fields stay as the base scene has them (SelectLevel copies a slot over
        // them). The star thresholds are the presenter's own single-level values copied into
        // every slot (a level without stars ignores them), so the table is complete and the
        // only per-level decision is whether the card draws stars.
        internal static void AssembleRoundTable(StoryRoundController round,
            List<HubLevelCatalog.Resolved> offered, Dictionary<string, HubLevelPlan> plans,
            Counters c)
        {
            int n = offered.Count;
            var ids = new string[n];
            var goals = new int[n];
            var diameters = new float[n];
            var counts = new int[n];
            var limits = new float[n];
            var killEnabled = new bool[n];
            var killY = new float[n];
            var kinds = new string[n];
            var hosts = new UnityEngine.Object[n];
            var abort = new bool[n];
            var hasStars = new bool[n];
            for (int i = 0; i < n; i++)
            {
                string id = offered[i].Entry.id;
                HubLevelPlan plan;
                if (plans == null || !plans.TryGetValue(id, out plan))
                {
                    c.Problems.Add("no round plan for level '" + id + "'");
                    plan = new HubLevelPlan { LevelId = id, CountKind = "", AllowAbort = false };
                }
                ids[i] = id;
                goals[i] = plan.GoalType;
                diameters[i] = plan.TargetDiameterM;
                counts[i] = plan.TargetCount;
                limits[i] = plan.TimeLimitSeconds;
                killEnabled[i] = plan.KillEnabled;
                killY[i] = plan.KillPlaneY;
                kinds[i] = plan.CountKind ?? "";
                hosts[i] = plan.PickupHost;
                abort[i] = plan.AllowAbort;
                hasStars[i] = plan.HasStars;
            }

            var so = new SerializedObject(round);
            bool changed = SetBool(so, "startOnLoad", false, c);
            // In the hub a round starts from the wall's level cards, not by clicking the ball,
            // so the round's Idle prompt ("点击球坐上去开始") is out of date: empty hides the line
            // (StoryRoundController.ApplyStateVisibility). Only the multi-level hub writes this;
            // the base StoryMode scene keeps its own prompt.
            changed |= SetString(so, "startPrompt", "", c);
            changed |= SetStringArray(so, "levelIds", ids, c);
            changed |= SetIntArray(so, "levelGoalTypes", goals, c);
            changed |= SetFloatArray(so, "levelTargetDiameters", diameters, c);
            changed |= SetIntArray(so, "levelTargetCounts", counts, c);
            changed |= SetFloatArray(so, "levelTimeLimits", limits, c);
            changed |= SetBoolArray(so, "levelKillEnabled", killEnabled, c);
            changed |= SetFloatArray(so, "levelKillY", killY, c);
            changed |= SetStringArray(so, "levelCountKinds", kinds, c);
            changed |= SetObjectArray(so, "levelPickupHosts", hosts, c);
            changed |= SetBoolArray(so, "levelAllowAbort", abort, c);
            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(round);
            }

            StoryResultPresenter presenter = FindOptional<StoryResultPresenter>();
            if (presenter == null)
            {
                c.Notes.Add("no StoryResultPresenter: the star table was not written");
                return;
            }
            var pso = new SerializedObject(presenter);
            SerializedProperty star1D = pso.FindProperty("star1DiameterM");
            SerializedProperty star1C = pso.FindProperty("star1Count");
            SerializedProperty star2D = pso.FindProperty("star2DiameterM");
            SerializedProperty star3D = pso.FindProperty("star3DiameterM");
            SerializedProperty star2C = pso.FindProperty("star2Count");
            SerializedProperty star3C = pso.FindProperty("star3Count");
            SerializedProperty band = pso.FindProperty("partialBand");
            if (star1D == null || star1C == null || star2D == null || star3D == null || star2C == null || star3C == null || band == null)
            {
                c.Problems.Add("StoryResultPresenter lacks one of its single-level star fields");
                return;
            }
            var s1d = new float[n];
            var s1c = new int[n];
            var s2d = new float[n];
            var s3d = new float[n];
            var s2c = new int[n];
            var s3c = new int[n];
            var bands = new float[n];
            for (int i = 0; i < n; i++)
            {
                s1d[i] = star1D.floatValue;
                s1c[i] = star1C.intValue;
                s2d[i] = star2D.floatValue;
                s3d[i] = star3D.floatValue;
                s2c[i] = star2C.intValue;
                s3c[i] = star3C.intValue;
                bands[i] = band.floatValue;
            }
            bool pchanged = SetBoolArray(pso, "levelHasStars", hasStars, c);
            pchanged |= SetFloatArray(pso, "levelStar1Diameters", s1d, c);
            pchanged |= SetIntArray(pso, "levelStar1Counts", s1c, c);
            pchanged |= SetFloatArray(pso, "levelStar2Diameters", s2d, c);
            pchanged |= SetFloatArray(pso, "levelStar3Diameters", s3d, c);
            pchanged |= SetIntArray(pso, "levelStar2Counts", s2c, c);
            pchanged |= SetIntArray(pso, "levelStar3Counts", s3c, c);
            pchanged |= SetFloatArray(pso, "levelPartialBands", bands, c);
            if (pchanged)
            {
                pso.ApplyModifiedPropertiesWithoutUndo();
                c.Proxies.Add(presenter);
            }
        }

        // ------------------------------------------------------------ udon plumbing ---

        internal static T AddUdon<T>(GameObject go, Counters c) where T : UdonSharpBehaviour
        {
            T added = UdonProgramAssets.AddComponent<T>(go, c.Problems, c.Notes);
            if (added == null) return null;
            c.Created++;
            c.Proxies.Add(added);
            return added;
        }

        // The click prompt and its reach are fields of the backing UdonBehaviour, not of the
        // U# proxy.
        internal static void SetInteractText(UdonSharpBehaviour proxy, string text, Counters c)
        {
            UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(proxy);
            if (backing == null)
            {
                c.Problems.Add(proxy.GetType().Name + " has no backing UdonBehaviour yet");
                return;
            }
            if (backing.interactText != text
                || !Mathf.Approximately(backing.proximity, InteractProximity))
            {
                backing.interactText = text;
                backing.proximity = InteractProximity;
                EditorUtility.SetDirty(backing);
                c.Changed++;
            }
        }

        // A table from an older build lacks the fields added since; CopyProxyToUdon would throw.
        internal static void NoteAddedVariables(UdonSharpBehaviour proxy, List<string> notes)
        {
            bool? dropped = UdonVariableAccess.RefreshStorageTypeCache(proxy);
            if (dropped == true)
                notes.Add("dropped U#'s stale field-type cache of " + proxy.GetType().Name + " (fields added since it was built)");
            List<string> added = UdonVariableAccess.EnsureProgramVariables(proxy);
            if (added == null || added.Count == 0) return;
            notes.Add("added " + added.Count + " missing variable(s) to the table of " + proxy.GetType().Name
                + " '" + proxy.name + "' (older scene copy): " + string.Join(", ", added.ToArray()));
        }

        internal static void CopyAllToUdon(Counters c)
        {
            var done = new HashSet<Component>();
            for (int i = 0; i < c.Proxies.Count; i++)
            {
                var proxy = c.Proxies[i] as UdonSharpBehaviour;
                if (proxy == null || !done.Add(proxy)) continue;
                try
                {
                    NoteAddedVariables(proxy, c.Notes);
                    UdonSharpEditorUtility.CopyProxyToUdon(proxy);
                }
                catch (Exception exception)
                {
                    c.Problems.Add("CopyProxyToUdon threw for " + proxy.GetType().Name + " on '"
                        + proxy.name + "': " + exception.Message + ". Compile, save the scene,"
                        + " reopen it and run the assembly again");
                }
            }
        }

        // Reads the instance variable table (a non-public field) for the fields this assembly
        // writes: a missing symbol means "save, reopen, run again".
        internal static void VerifyTables(HubLevelLauncher launcher, HubRoomHost host, Counters c)
        {
            if (launcher != null)
            {
                VerifyTable(launcher, new[] { "controller", "levelEntries", "levelNames",
                    "roomSpawn", "rideStation", "rideSeat", "entryTrustMeters", "resultReturnSeconds", "resultPresenter" }, c);
            }
            if (host != null)
            {
                VerifyTable(host, new[] { "launcher", "controller", "hubCenter", "levelButtons",
                    "promptText", "settings" }, c);
            }
            VerifyHubStartPrompt(c);
            StoryRetryButton[] retries = UnityEngine.Object.FindObjectsOfType<StoryRetryButton>(true);
            for (int i = 0; i < retries.Length; i++)
                VerifyTable(retries[i], new[] { "controller", "launcher" }, c);
            HubStartButton[] starts = UnityEngine.Object.FindObjectsOfType<HubStartButton>(true);
            for (int i = 0; i < starts.Length; i++)
            {
                VerifyTable(starts[i], new[] { "launcher", "levelIndex" }, c);
            }
            VerifyVrStickInput(c);
            VerifyRoomPickup(c);
            VerifyRoomTables(c);
        }

        private static void VerifyRoomPickup(Counters c)
        {
            Transform content = FindRoot(SceneManager.GetActiveScene(), PlacementImporter.ManagedRootName);
            Transform hub = content == null ? null : content.Find(HubLevelId);
            if (hub == null) return; // Assembly did not import a room.
            PickupFieldHost decor = hub.GetComponentInChildren<PickupFieldHost>(true);
            if (decor == null)
            {
                c.Problems.Add("the hub room has no decorative PickupFieldHost");
                return;
            }

            SerializedProperty flag = new SerializedObject(decor).FindProperty("decorativeOnly");
            object value;
            if (flag == null || !flag.boolValue || ReadObject<KatamariBallMotor>(decor, "motor") != null
                || !UdonVariableAccess.TryRead(decor, "decorativeOnly", out value)
                || !(value is bool) || !(bool)value)
            {
                c.Problems.Add("the hub room PickupFieldHost must have no motor and decorativeOnly=true"
                    + " in the proxy and Udon; compile, save, reopen and run the hub assembly again");
            }
        }

        // Read-back of the hub's empty round prompt, on the proxy and in the Udon table. Only a
        // scene with a per-level round table (the multi-level hub) is checked.
        internal static void VerifyHubStartPrompt(Counters c)
        {
            StoryRoundController[] rounds = UnityEngine.Object.FindObjectsOfType<StoryRoundController>();
            for (int i = 0; i < rounds.Length; i++)
            {
                var so = new SerializedObject(rounds[i]);
                SerializedProperty ids = so.FindProperty("levelIds");
                if (ids == null || ids.arraySize == 0) continue;
                VerifyTable(rounds[i], new[] { "startPrompt" }, c);
                SerializedProperty prompt = so.FindProperty("startPrompt");
                if (prompt != null && !string.IsNullOrEmpty(prompt.stringValue))
                {
                    c.Problems.Add("StoryRoundController.startPrompt is '" + prompt.stringValue
                        + "' in the hub; it should be empty (rounds start from the wall cards)");
                }
                object udon;
                if (UdonVariableAccess.TryRead(rounds[i], "startPrompt", out udon)
                    && !string.IsNullOrEmpty(udon as string))
                {
                    c.Problems.Add("StoryRoundController's Udon startPrompt is still '" + udon
                        + "'; copy the proxy to Udon (run the assembly again)");
                }
            }
        }

        // Read-back of the VR adapter wiring: both Udon tables carry the fields, and the
        // references point at the scene's motor, settings store and adapter.
        internal static void VerifyVrStickInput(Counters c)
        {
            VrStickMoveInput[] all = UnityEngine.Object.FindObjectsOfType<VrStickMoveInput>(true);
            if (all.Length != 1)
            {
                c.Problems.Add("expected exactly one VrStickMoveInput after assembly, found "
                    + all.Length + "; VR players would have no thumbstick drive");
                return;
            }
            VrStickMoveInput vr = all[0];
            VerifyTable(vr, new[] { "motor", "controlMode", "deadzone" }, c);
            KatamariBallMotor motor = FindOptional<KatamariBallMotor>();
            if (ReadObject<KatamariBallMotor>(vr, "motor") != motor || motor == null)
            {
                c.Problems.Add("VrStickMoveInput.motor does not point at the scene's motor");
            }
            HubSettingsHost settings = FindOptional<HubSettingsHost>();
            string settingsProblem = ReadVrStickSettingsWiringProblem(vr, settings);
            if (settingsProblem != null) c.Problems.Add(settingsProblem);

            StoryRoundController[] rounds = UnityEngine.Object.FindObjectsOfType<StoryRoundController>();
            for (int i = 0; i < rounds.Length; i++)
            {
                VerifyTable(rounds[i], new[] { "vrInput" }, c);
                if (ReadObject<VrStickMoveInput>(rounds[i], "vrInput") != vr)
                {
                    c.Problems.Add("StoryRoundController on '" + rounds[i].name + "' does not"
                        + " close the VR adapter's round gate (vrInput is not wired)");
                }
            }
        }

        internal static string ReadVrStickSettingsWiringProblem(VrStickMoveInput input,
            HubSettingsHost settings)
        {
            if (settings == null || ReadObject<HubSettingsHost>(input, "settings") != settings)
                return "VrStickMoveInput.settings does not point at the room's HubSettingsHost";

            UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(settings);
            object value;
            if (backing == null || !UdonVariableAccess.TryRead(input, "settings", out value)
                || (value as UdonBehaviour) != backing)
            {
                return "VrStickMoveInput.settings in the Udon table does not point at the room's"
                    + " settings behaviour; compile, save, reopen and run the hub assembly again";
            }
            return null;
        }

        // Reads the instance variable table back (UdonVariableAccess): a missing symbol means
        // "save, reopen, run again". A proxy with no backing behaviour is a problem too, not a skip.
        internal static void VerifyTable(UdonSharpBehaviour proxy, string[] names, Counters c)
        {
            List<string> missing = UdonVariableAccess.MissingNames(proxy, names);
            if (missing == null)
            {
                c.Problems.Add(proxy.GetType().Name + " on '" + proxy.name + "' has no backing"
                    + " UdonBehaviour, so its Udon variables could not be checked");
                return;
            }
            if (missing.Count > 0)
            {
                c.Problems.Add(proxy.GetType().Name + " on '" + proxy.name + "' lacks Udon"
                    + " variables: " + string.Join(", ", missing.ToArray())
                    + ". Save the scene, reopen it and run the assembly again");
            }
        }

        // ------------------------------------------------------------ scene plumbing ---

        internal static Transform FindRoot(Scene scene, string name)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (string.Equals(roots[i].name, name)) return roots[i].transform;
            }
            return null;
        }

        internal static Transform EnsureChild(Transform parent, string name, Counters c)
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform existing = parent == null ? FindRoot(scene, name) : parent.Find(name);
            if (existing != null) return existing;

            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            if (parent != null) Undo.SetTransformParent(go.transform, parent, "Create " + name);
            c.Created++;
            return go.transform;
        }

        internal static GameObject FindOrCreateRoot(string name, Counters c)
        {
            return EnsureChild(null, name, c).gameObject;
        }

        internal static void MarkDirty()
        {
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        internal static string Describe(Transform t)
        {
            if (t == null) return "none";
            Vector3 p = t.position;
            return t.name + " (" + p.x.ToString("0.##") + ", " + p.y.ToString("0.##") + ", "
                + p.z.ToString("0.##") + ")";
        }

        // ------------------------------------------------------------ serialized access ---

        internal static bool SetFloat(SerializedObject so, string field, float value, Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);
            if (Mathf.Approximately(property.floatValue, value)) return false;
            property.floatValue = value;
            c.Changed++;
            return true;
        }

        internal static bool SetBool(SerializedObject so, string field, bool value, Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);
            if (property.boolValue == value) return false;
            property.boolValue = value;
            c.Changed++;
            return true;
        }

        internal static bool SetInt(SerializedObject so, string field, int value, Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);
            if (property.intValue == value) return false;
            property.intValue = value;
            c.Changed++;
            return true;
        }

        internal static bool SetString(SerializedObject so, string field, string value, Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);
            if (string.Equals(property.stringValue, value)) return false;
            property.stringValue = value;
            c.Changed++;
            return true;
        }

        internal static bool SetObject(SerializedObject so, string field, UnityEngine.Object value,
            Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);
            if (SameReference(property, value)) return false;
            property.objectReferenceValue = value;
            c.Changed++;
            return true;
        }

        // A reference to a destroyed object reads back as null, so == would call it equal to a
        // null value and leave the dangling reference (the U# serializer then throws on it).
        // The instance id tells them apart: a missing reference keeps its id, a null one is 0.
        internal static bool SameReference(SerializedProperty property, UnityEngine.Object value)
        {
            int expected = value == null ? 0 : value.GetInstanceID();
            return property.objectReferenceInstanceIDValue == expected;
        }

        internal static bool SetObjectArray(SerializedObject so, string field,
            UnityEngine.Object[] values, Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);

            bool same = property.arraySize == values.Length;
            for (int i = 0; same && i < values.Length; i++)
            {
                same = SameReference(property.GetArrayElementAtIndex(i), values[i]);
            }
            if (same) return false;

            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
            c.Changed++;
            return true;
        }

        internal static bool SetStringArray(SerializedObject so, string field, string[] values,
            Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);

            bool same = property.arraySize == values.Length;
            for (int i = 0; same && i < values.Length; i++)
            {
                same = string.Equals(property.GetArrayElementAtIndex(i).stringValue, values[i]);
            }
            if (same) return false;

            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).stringValue = values[i];
            }
            c.Changed++;
            return true;
        }

        internal static bool SetIntArray(SerializedObject so, string field, int[] values, Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);
            bool same = property.arraySize == values.Length;
            for (int i = 0; same && i < values.Length; i++)
            {
                same = property.GetArrayElementAtIndex(i).intValue == values[i];
            }
            if (same) return false;
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).intValue = values[i];
            }
            c.Changed++;
            return true;
        }

        internal static bool SetLongArray(SerializedObject so, string field, long[] values,
            Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);
            bool same = property.arraySize == values.Length;
            for (int i = 0; same && i < values.Length; i++)
            {
                same = property.GetArrayElementAtIndex(i).longValue == values[i];
            }
            if (same) return false;
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).longValue = values[i];
            }
            c.Changed++;
            return true;
        }

        internal static bool SetFloatArray(SerializedObject so, string field, float[] values,
            Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);
            bool same = property.arraySize == values.Length;
            for (int i = 0; same && i < values.Length; i++)
            {
                same = Mathf.Approximately(property.GetArrayElementAtIndex(i).floatValue, values[i]);
            }
            if (same) return false;
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).floatValue = values[i];
            }
            c.Changed++;
            return true;
        }

        internal static bool SetBoolArray(SerializedObject so, string field, bool[] values,
            Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);
            bool same = property.arraySize == values.Length;
            for (int i = 0; same && i < values.Length; i++)
            {
                same = property.GetArrayElementAtIndex(i).boolValue == values[i];
            }
            if (same) return false;
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).boolValue = values[i];
            }
            c.Changed++;
            return true;
        }

        internal static bool SetVector3Array(SerializedObject so, string field, Vector3[] values,
            Counters c)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null) return Missing(so, field, c);
            bool same = property.arraySize == values.Length;
            for (int i = 0; same && i < values.Length; i++)
            {
                same = property.GetArrayElementAtIndex(i).vector3Value == values[i];
            }
            if (same) return false;
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).vector3Value = values[i];
            }
            c.Changed++;
            return true;
        }

        internal static bool Missing(SerializedObject so, string field, Counters c)
        {
            c.Problems.Add(so.targetObject.GetType().Name + "." + field
                + " is not a serialized field (renamed? the assembler reads the runtime's"
                + " field names)");
            return false;
        }

        internal static T ReadObject<T>(UnityEngine.Object owner, string field)
            where T : UnityEngine.Object
        {
            var so = new SerializedObject(owner);
            SerializedProperty property = so.FindProperty(field);
            return property == null ? null : property.objectReferenceValue as T;
        }

        internal static T Single<T>(Counters c) where T : UnityEngine.Object
        {
            T[] all = UnityEngine.Object.FindObjectsOfType<T>();
            if (all.Length != 1)
            {
                c.Problems.Add("expected exactly one " + typeof(T).Name + ", found " + all.Length);
                return null;
            }
            return all[0];
        }

        internal static T FindOptional<T>() where T : UnityEngine.Object
        {
            T[] all = UnityEngine.Object.FindObjectsOfType<T>();
            return all.Length == 0 ? null : all[0];
        }

        internal static string Finish(Counters c, string headline)
        {
            string text = "[hub-assemble] " + headline + ": +" + c.Created + " ~" + c.Changed
                + " problems=" + c.Problems.Count;
            for (int i = 0; i < c.Notes.Count; i++) text += "\n  note: " + c.Notes[i];
            for (int i = 0; i < c.Problems.Count; i++) text += "\n  PROBLEM: " + c.Problems[i];
            return text;
        }
    }
}
