using UdonSharp;
using UnityEngine;
using VRCKatamari.BallLayers;
using VRCKatamari.BallMotor;
using VRCKatamari.Core;
using VRCKatamari.Motion;
using VRCKatamari.Pickup;
using VRCKatamari.Riding;
using VRCKatamari.Story;
using VRC.SDKBase;

namespace VRCKatamari.Hub
{
    /// <summary>
    /// Makes one level "the active one" on the single ball motor of a multi-level scene:
    /// it swaps what the motor knows about the world (obstacles, terrain, ground, kind
    /// whitelist, start size) and puts the ball on that level's start. The hub launcher
    /// calls <see cref="TryActivate"/> before it moves the player.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why this exists. One scene holds several levels far apart on islands, but there is
    /// one motor, and the motor's tables are global: <c>ClearObstacles()</c> does not clear
    /// the terrain mesh, the prop proxies, the ground plane, the kind whitelist or the
    /// start size. So "switching level" is ten small steps in a fixed order (see
    /// <see cref="TryActivate"/>), and this behaviour is the one place that knows them.
    /// Only the active level is ever registered, which is what keeps the fixed-capacity
    /// tables (8 planes, 256 static OBBs, one terrain) sufficient.
    /// </para>
    /// <para>
    /// Data layout. UdonSharp cannot serialize nested arrays, so per-level lists are
    /// stored flat with a start/count pair per level (the same pattern as the motor's
    /// prop-proxy hulls). Every per-level array is indexed by level index, the same index
    /// the launcher's entry list and the round controller use. All arrays may be shorter
    /// or null: a missing entry means "this level has none of that".
    /// </para>
    /// <para>
    /// <see cref="Start"/> suspends every arena host's self-registration (a
    /// <c>LevelArenaHost</c> otherwise registers itself on its own <c>Update</c>, and a
    /// dozen of them would fill the plane table in the first frame). Nothing is
    /// registered until the first switch; until then the ball sits where the scene put it.
    /// </para>
    /// <para>
    /// Islands. Which island is switched on is decided by where the local player is, not by
    /// the interaction state machine (<see cref="IslandActivationMath"/>,
    /// <see cref="IslandPresenceMath"/>): a read of the player's position (the ball's, while
    /// riding) every <c>presenceIntervalSeconds</c> picks the island whose box holds it, all
    /// islands are off while the player is in the room, and the state machine only asks: a
    /// switch pins its island open until the player is seen in it, a spectator holds one open
    /// with <see cref="SetForcedLevel"/>. Leaving a level (<see cref="LeaveLevel"/>) is the one
    /// tail every way back to the room goes through: pickups reset, the motor's world dropped,
    /// no active level. Every client sees only its own island state; nothing here is synced.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class LevelSwitchHost : UdonSharpBehaviour
    {
        // ---- Switch failure codes (out value of TryActivate; 0 = success) ----
        public const int FailNone = 0;
        public const int FailNoMotor = 1;
        public const int FailMotorNotReady = 2;
        public const int FailLevelIndex = 3;
        public const int FailBallReset = 4;
        public const int FailIslandsNotReady = 5;

        [Header("Links")]
        [SerializeField] private KatamariBallMotor motor;

        // One slot per level, each may be null.
        [SerializeField] private PickupFieldHost[] pickupHosts;
        [SerializeField] private TerrainFieldHost[] terrainHosts;

        // The island shell of each level (null = that level is not switched on and off,
        // which is how a scene without island management behaves). Which one is on is
        // decided by IslandActivationMath: where the local player is, plus the pin and the
        // forced level below.
        [Header("Islands (optional; index = level index)")]
        [SerializeField] private GameObject[] islandRoots;

        // The playable area of each island, world metres: box centre and half extents, written
        // by the assembler from the island's renderers and colliders (the drawn backdrop is
        // not included). Missing or the wrong length = no position rule; a pinned island then
        // stays on until LeaveLevel.
        [SerializeField] private Vector3[] islandCenters;
        [SerializeField] private Vector3[] islandHalfExtents;

        // The ball's station: while the player is seated the ball's centre is the probe point.
        [SerializeField] private BallRideStation rideSeat;

        [Header("Island presence")]
        [Tooltip("How often the local player's position is read to decide which island is on.")]
        [SerializeField] private float presenceIntervalSeconds = 0.5f;
        [Tooltip("A point enters an island inside its box grown by this many metres (X and Z).")]
        [SerializeField] private float presenceEnterMarginM = 25f;
        [Tooltip("An island stays on until the point is this far outside its box (hysteresis); >= enter margin.")]
        [SerializeField] private float presenceStayMarginM = 100f;
        [SerializeField] private float presenceVerticalMarginM = 200f;
        [Tooltip("A move farther than this between two reads is a teleport: the old island is not held open.")]
        [SerializeField] private float presenceJumpMeters = 50f;
        [Tooltip("A started level keeps its island on this long while the player has not been seen in it.")]
        [SerializeField] private float entryPinSeconds = 10f;

        [Header("Per level (index = level index)")]
        [SerializeField] private string[] levelIds;
        [SerializeField] private float[] groundOffsets;

        // Arena hosts, flat. Level i owns arenaHosts[arenaStarts[i] .. +arenaCounts[i]],
        // registered in that order: the first one clears the table (put the frame/outer
        // walls first), the rest append with their surface ids offset.
        [Header("Arena hosts (flat)")]
        [SerializeField] private LevelArenaHost[] arenaHosts;
        [SerializeField] private int[] arenaStarts;
        [SerializeField] private int[] arenaCounts;

        // Kind whitelist per level, flat. A level with count 0 keeps the whitelist the
        // arena hosts set (a single arena host sends its own).
        [Header("Allowed kinds (flat; optional)")]
        [SerializeField] private string[] kindsFlat;
        [SerializeField] private int[] kindsStarts;
        [SerializeField] private int[] kindsCounts;

        // The ball's start per level, world metres (the island offset already added).
        // startVolumeMm3 <= 0 keeps the motor's current start size.
        [Header("Ball start")]
        [SerializeField] private Vector3[] startCenters;
        [SerializeField] private float[] startHeadingDegrees;
        [SerializeField] private long[] startVolumesMm3;

        // Metres above the ground plane the ball is lifted to when an authored start
        // centre would be below it.
        [SerializeField] private float groundLiftMeters = 0.02f;

        // -1 = no level has been activated yet, or the player left it (LeaveLevel).
        private int activeLevel = -1;
        private int switchCounter;
        private int lastFailure;
        private Vector3 lastStartTop;
        // One-shot start for the next switch (a versus spawn slot); see SetStartOverride.
        private bool startOverridden;
        private Vector3 startOverrideCenter;
        private float startOverrideHeading;
        // False from Start until the first island pass: islands are left on for two frames
        // so every behaviour inside runs its Start (an Udon behaviour on an object that was
        // never active has not initialised, and calling it is not safe), then the position
        // rule takes over.
        private bool islandsReady = true;

        // The three inputs of IslandActivationMath (-1 = none).
        private int presenceLevel = -1;
        private int pinnedLevel = -1;
        private float pinUntilSeconds;
        private int forcedLevel = -1;
        private bool hasProbe;
        private Vector3 lastProbe;
        private bool presenceLoopStarted;
        private bool warnedBounds;
        private string lastIslandSummary = "";

        private void Start()
        {
            // Every arena host of every level: none may register on its own.
            int suspended = 0;
            if (arenaHosts != null)
            {
                for (int i = 0; i < arenaHosts.Length; i++)
                {
                    if (arenaHosts[i] == null) continue;
                    arenaHosts[i].SuspendRegistration();
                    suspended = suspended + 1;
                }
            }

            // Islands: make sure each is on for its behaviours' Start, then hand them to the
            // position rule once those have run.
            int islands = 0;
            if (islandRoots != null)
            {
                for (int i = 0; i < islandRoots.Length; i++)
                {
                    if (islandRoots[i] == null) continue;
                    islandRoots[i].SetActive(true);
                    islands = islands + 1;
                }
            }
            if (islands > 0)
            {
                islandsReady = false;
                SendCustomEventDelayedFrames(nameof(FinishIslandStartup), 2);
            }
            Debug.Log("[switch] ready levels=" + LevelCount() + " arenaHosts=" + suspended
                + " islands=" + islands + " presenceBounds=" + BoundsReady());
        }

        /// <summary>
        /// The start-up pass is over: every island's behaviours have run Start, so from here
        /// the position rule decides which islands are on and the periodic read begins. Public
        /// only because it is a delayed custom event.
        /// </summary>
        public void FinishIslandStartup()
        {
            islandsReady = true;
            EvaluatePresence();
            if (!presenceLoopStarted)
            {
                presenceLoopStarted = true;
                SendCustomEventDelayedSeconds(nameof(PollPresence), PresenceInterval());
            }
        }

        /// <summary>The periodic position read. Public only because it is a delayed custom event.</summary>
        public void PollPresence()
        {
            EvaluatePresence();
            SendCustomEventDelayedSeconds(nameof(PollPresence), PresenceInterval());
        }

        /// <summary>One position read now (a delayed custom event; does not start another loop).</summary>
        public void PollPresenceOnce()
        {
            EvaluatePresence();
        }

        /// <summary>
        /// The player was just teleported (the hub launcher calls this right after the move):
        /// reads the position again a few frames later instead of waiting out the interval, so
        /// an island the player left is not held open for up to half a second.
        /// </summary>
        public void NotifyTeleported()
        {
            if (!islandsReady) return;
            SendCustomEventDelayedFrames(nameof(PollPresenceOnce), 6);
        }

        /// <summary>True once the start-up island pass is done (always true with no islands).</summary>
        public bool IsReady()
        {
            return islandsReady;
        }

        /// <summary>
        /// Holds island <paramref name="levelIndex"/> open regardless of where the local player
        /// is (a versus spectator watches the arena from the room, and the island must be loaded
        /// there). Replaces any earlier forced level; -1 or an out-of-range index clears it.
        /// Local to this client, like every island state.
        /// </summary>
        public void SetForcedLevel(int levelIndex)
        {
            if (levelIndex < 0 || levelIndex >= IslandCount()) levelIndex = -1;
            if (forcedLevel == levelIndex) return;
            forcedLevel = levelIndex;
            if (islandsReady) ApplyIslandStates();
        }

        /// <summary>Lets the position rule decide again for the island a spectator held open.</summary>
        public void ClearForcedLevel()
        {
            SetForcedLevel(-1);
        }

        public int GetForcedLevel()
        {
            return forcedLevel;
        }

        /// <summary>The island the local player was last read inside, -1 in the room.</summary>
        public int GetPresenceLevel()
        {
            return presenceLevel;
        }

        /// <summary>How many islands are switched on right now (the number the log reports).</summary>
        public int GetActiveIslandCount()
        {
            int n = 0;
            for (int i = 0; i < IslandCount(); i++)
            {
                if (islandRoots[i] != null && islandRoots[i].activeSelf) n = n + 1;
            }
            return n;
        }

        /// <summary>
        /// Asks for island <paramref name="levelIndex"/> to be on now and keeps it on until the
        /// player is read inside it or <c>entryPinSeconds</c> run out. The start flow needs it
        /// because the player is still in the room for the frames between the request and the
        /// teleport; the island's hosts must be awake before they are asked to register.
        /// </summary>
        public void PinIsland(int levelIndex)
        {
            if (levelIndex < 0 || levelIndex >= IslandCount()) return;
            pinnedLevel = levelIndex;
            pinUntilSeconds = Time.time + entryPinSeconds;
            SetIsland(levelIndex, true);
            if (islandsReady) ApplyIslandStates();
        }

        private float PresenceInterval()
        {
            if (!KatamariMath.IsFiniteFloat(presenceIntervalSeconds) || presenceIntervalSeconds < 0.1f)
            {
                return 0.5f;
            }
            return presenceIntervalSeconds;
        }

        private int IslandCount()
        {
            return islandRoots == null ? 0 : islandRoots.Length;
        }

        // The boxes exist for every island: the position rule can run.
        private bool BoundsReady()
        {
            int n = IslandCount();
            if (n <= 0) return false;
            return islandCenters != null && islandHalfExtents != null
                && islandCenters.Length == n && islandHalfExtents.Length == n;
        }

        private void SetIsland(int levelIndex, bool active)
        {
            if (islandRoots == null || levelIndex < 0 || levelIndex >= islandRoots.Length) return;
            GameObject root = islandRoots[levelIndex];
            if (root == null) return;
            if (root.activeSelf != active) root.SetActive(active);
        }

        // Reads the probe point (the ball while riding, the player otherwise), updates the
        // island the player is in, drops a pin that has done its job, and applies the result.
        private void EvaluatePresence()
        {
            if (!islandsReady) return;

            bool presenceKnown = BoundsReady();
            if (!presenceKnown && !warnedBounds && IslandCount() > 0)
            {
                warnedBounds = true;
                Debug.LogWarning("[switch] island boxes missing (centers=" + (islandCenters == null ? 0
                    : islandCenters.Length) + " halfExtents=" + (islandHalfExtents == null ? 0
                    : islandHalfExtents.Length) + " islands=" + IslandCount()
                    + "): the position rule is off, a started level's island stays on until it is left");
            }

            Vector3 probe;
            if (presenceKnown && TryReadProbe(out probe))
            {
                int current = IslandPresenceMath.CurrentForResolve(presenceLevel, hasProbe, lastProbe,
                    probe, presenceJumpMeters);
                presenceLevel = IslandPresenceMath.Resolve(probe, islandCenters, islandHalfExtents,
                    IslandCount(), current, presenceEnterMarginM, presenceStayMarginM,
                    presenceVerticalMarginM);
                lastProbe = probe;
                hasProbe = true;
                if (IslandActivationMath.ShouldDropPin(pinnedLevel, presenceLevel, true, Time.time,
                    pinUntilSeconds))
                {
                    if (presenceLevel != pinnedLevel)
                    {
                        Debug.LogWarning("[switch] pin on level " + pinnedLevel + " expired; the player"
                            + " was not read inside its island (probe=" + probe + ")");
                    }
                    pinnedLevel = -1;
                }
            }
            ApplyIslandStates();
        }

        private bool TryReadProbe(out Vector3 probe)
        {
            probe = Vector3.zero;
            VRCPlayerApi player = Networking.LocalPlayer;
            if (!Utilities.IsValid(player)) return false;
            Vector3 playerPosition = player.GetPosition();
            bool seated = rideSeat != null && rideSeat.IsLocalPlayerSeated();
            Vector3 ballCenter = playerPosition;
            if (seated && motor != null) ballCenter = motor.GetCenterWorld();
            probe = IslandPresenceMath.ProbePoint(seated, ballCenter, playerPosition);
            return true;
        }

        private void ApplyIslandStates()
        {
            for (int i = 0; i < IslandCount(); i++)
            {
                SetIsland(i, IslandActivationMath.ShouldBeActive(i, presenceLevel, pinnedLevel,
                    forcedLevel));
            }
            // One line per change, never per read: a poll that finds nothing new is silent.
            string summary = "active=" + GetActiveIslandCount() + " of " + IslandCount()
                + " presence=" + presenceLevel + " pinned=" + pinnedLevel + " forced=" + forcedLevel;
            if (summary != lastIslandSummary)
            {
                lastIslandSummary = summary;
                Debug.Log("[switch] islands " + summary);
            }
        }

        /// <summary>Number of levels this host knows (length of the id list).</summary>
        public int LevelCount()
        {
            return levelIds == null ? 0 : levelIds.Length;
        }

        /// <summary>
        /// The level whose world the motor holds: the one last activated successfully; -1 before the
        /// first switch and after <see cref="LeaveLevel"/>.
        /// </summary>
        public int GetActiveLevel()
        {
            return activeLevel;
        }

        /// <summary>
        /// Where a rider sits on the ball the last successful switch placed: the top of
        /// the ball at its start. The ball's own transform (and the station on it) is
        /// written by the motor on a later frame, so for the frames right after a switch
        /// this is the only correct "where is the seat" answer.
        /// </summary>
        public Vector3 GetLastStartTop()
        {
            return lastStartTop;
        }

        /// <summary>
        /// Makes the next <see cref="TryActivate"/> put the ball at this world centre and heading
        /// instead of the level's authored start (a versus round starts each player from their own
        /// spawn slot). It is used once: <see cref="TryActivate"/> clears it when it takes it.
        /// </summary>
        public void SetStartOverride(Vector3 center, float headingDegrees)
        {
            startOverridden = true;
            startOverrideCenter = center;
            startOverrideHeading = headingDegrees;
        }

        /// <summary>Drops a pending start override (the caller's start was refused before it was used).</summary>
        public void ClearStartOverride()
        {
            startOverridden = false;
        }

        /// <summary>True while a start override waits for the next switch.</summary>
        public bool HasStartOverride()
        {
            return startOverridden;
        }

        /// <summary>The <c>Fail*</c> code of the last <see cref="TryActivate"/>.</summary>
        public int GetLastFailure()
        {
            return lastFailure;
        }

        /// <summary>
        /// The one tail of leaving a level, run when the local player is back in the room, whichever
        /// way they came (result timeout, the return button, respawn, a versus round ending): the
        /// level's pickups are reset (absorbed props back under the island, the ball's proxy shell
        /// emptied), the motor forgets the level's world (obstacles, terrain, prop proxies), no
        /// level is active, and the island is handed back to the position rule, which switches it
        /// off because the player is in the room. The ball and its ledger stay as they were: the
        /// next <see cref="TryActivate"/> resets them.
        /// </summary>
        /// <returns>True when a level was loaded and has been released; false when none was.</returns>
        public bool LeaveLevel()
        {
            if (activeLevel < 0 && pinnedLevel < 0) return false;
            int leaving = activeLevel;
            if (leaving >= 0) ReleaseLevel(leaving);
            if (motor != null) motor.ClearWorld();
            activeLevel = -1;
            pinnedLevel = -1;
            Debug.Log("[switch] level left level=" + leaving + " obbs=" + MotorObbCount()
                + " terrainTris=" + MotorTerrainTriangleCount());
            // Re-read the position at once so the island goes off in this frame, not at the next
            // poll (the player has just been read arriving in the room).
            EvaluatePresence();
            return true;
        }

        // Wakes the level's island (its hosts are asked to reset, and a behaviour on an inactive
        // object is not guaranteed to run the call), stops collection and puts every absorbed
        // prop back. Shared by LeaveLevel and the switch to another level.
        private void ReleaseLevel(int levelIndex)
        {
            SetIsland(levelIndex, true);
            PickupFieldHost leaving = PickupAt(levelIndex);
            if (leaving != null)
            {
                leaving.SetCollecting(false);
                leaving.ResetField();
            }
        }

        private int MotorObbCount()
        {
            return motor == null ? 0 : motor.GetStaticObbCount();
        }

        private int MotorTerrainTriangleCount()
        {
            return motor == null ? 0 : motor.GetTerrainMeshTriangleCount();
        }

        /// <summary>
        /// Activates <paramref name="levelIndex"/>: the motor ends up knowing exactly that
        /// level's world and the ball stands on its start. Returns false with a
        /// <c>Fail*</c> code and changes nothing when it cannot start.
        /// </summary>
        /// <remarks>
        /// The order is the contract. The leaving level's pickups are reset first, so
        /// coming back finds them clean; the motor's world is dropped next
        /// (<see cref="KatamariBallMotor.ClearWorld"/>, because <c>ClearObstacles</c> alone
        /// leaves the terrain and prop proxies behind); the
        /// ground plane is set before the arenas (each arena sets it again with its own
        /// value); arenas register frame-first with growing surface-id offsets (the
        /// physics test field's sandbox order); the terrain, whitelist, size cap and start
        /// size follow; and the ball is reset and placed last, after the world it stands in
        /// exists. A level that is already active is switched again (re-registered and
        /// reset), so a caller that does not want that checks <see cref="GetActiveLevel"/>.
        /// </remarks>
        public bool TryActivate(int levelIndex, out int failure)
        {
            failure = FailNone;
            lastFailure = FailNone;

            // 1. The motor is up (the same readiness proof the arena hosts use).
            if (motor == null)
            {
                failure = FailNoMotor;
                lastFailure = failure;
                return false;
            }
            if (motor.GetSemanticDiameterWorldM() <= 0f)
            {
                failure = FailMotorNotReady;
                lastFailure = failure;
                return false;
            }
            if (levelIndex < 0 || levelIndex >= LevelCount())
            {
                failure = FailLevelIndex;
                lastFailure = failure;
                return false;
            }
            if (!islandsReady)
            {
                // The start-up pass has not finished: the islands' behaviours may not have
                // run Start yet, and calling them is not safe.
                failure = FailIslandsNotReady;
                lastFailure = failure;
                return false;
            }

            // Switch the target island on before anything is registered or asked of its
            // hosts. They already ran Start (the start-up pass), so the calls below are
            // valid. The pin keeps it on while the player is still in the room; the position
            // rule takes over once they are read inside it.
            PinIsland(levelIndex);

            // 2. Leave the previous level's pickups clean. Its island is switched off by the
            // position rule once the player is not in it; the reset runs first, so every
            // absorbed prop is back under the island before it goes (props riding the ball
            // live under the ball, outside the island, and would otherwise stay visible).
            if (activeLevel >= 0) ReleaseLevel(activeLevel);

            // 3. Everything the motor holds about the world.
            motor.ClearWorld();

            // 4. Ground plane first; an arena host sets it again with its own offset.
            float groundOffset = 0f;
            if (groundOffsets != null && levelIndex < groundOffsets.Length)
            {
                groundOffset = groundOffsets[levelIndex];
            }
            motor.SetGroundPlane(new Vector3(0f, 1f, 0f), groundOffset);

            // 5. Arena hosts: the first clears (already cleared above, so it is a no-op
            // clear), the rest append with ids offset by what came before.
            int boxes = 0;
            int ramps = 0;
            int hostsRegistered = 0;
            int arenaStart = StartOf(arenaStarts, levelIndex);
            int arenaCount = CountOf(arenaCounts, levelIndex);
            for (int i = 0; i < arenaCount; i++)
            {
                int slot = arenaStart + i;
                if (arenaHosts == null || slot < 0 || slot >= arenaHosts.Length) break;
                LevelArenaHost host = arenaHosts[slot];
                if (host == null) continue;
                host.Register(hostsRegistered == 0, boxes, ramps);
                boxes = boxes + host.GetRegisteredBoxCount();
                ramps = ramps + host.GetRegisteredRampCount();
                hostsRegistered = hostsRegistered + 1;
            }

            // 6. Terrain: the one terrain this level owns.
            bool terrainOk = true;
            TerrainFieldHost terrain = TerrainAt(levelIndex);
            if (terrain != null) terrainOk = terrain.RegisterTerrain();

            // 7. Kind whitelist (a union when several hosts contribute; each host already
            // sent its own, so this only overrides when the level declares one).
            int kindStart = StartOf(kindsStarts, levelIndex);
            int kindCount = CountOf(kindsCounts, levelIndex);
            if (kindCount > 0 && kindsFlat != null && kindStart >= 0
                && kindStart + kindCount <= kindsFlat.Length)
            {
                string[] kinds = new string[kindCount];
                for (int k = 0; k < kindCount; k++) kinds[k] = kindsFlat[kindStart + k];
                motor.SetAllowedKinds(kinds, kindCount);
            }

            // 8. The ball: level start size, then a fresh round id and position.
            if (startVolumesMm3 != null && levelIndex < startVolumesMm3.Length
                && startVolumesMm3[levelIndex] > 0L)
            {
                if (!motor.SetStartVolumeMm3(startVolumesMm3[levelIndex]))
                {
                    Debug.LogWarning("[switch] start volume " + startVolumesMm3[levelIndex]
                        + " refused for level " + levelIndex + "; keeping the current start size");
                }
            }

            Vector3 center = Vector3.zero;
            if (startCenters != null && levelIndex < startCenters.Length)
            {
                center = startCenters[levelIndex];
            }
            float heading = 0f;
            if (startHeadingDegrees != null && levelIndex < startHeadingDegrees.Length)
            {
                heading = startHeadingDegrees[levelIndex];
            }
            if (startOverridden)
            {
                center = startOverrideCenter;
                heading = startOverrideHeading;
                startOverridden = false;
            }

            switchCounter = switchCounter + 1;
            string levelId = levelIds[levelIndex];
            if (levelId == null) levelId = "level" + levelIndex;
            motor.SetAccWeightTable(WlkRunParamMath.AccWeightTableForLevel(levelId));
            int resetReason = -1;
            bool reset = motor.TryResetForNewRound(levelId + ":hub:" + switchCounter,
                center, heading, out resetReason);
            if (!reset)
            {
                // The world is already swapped; leave activeLevel alone so the caller can
                // retry the same switch.
                failure = FailBallReset;
                lastFailure = failure;
                Debug.LogWarning("[switch] level=" + levelId + " ball reset refused reason="
                    + resetReason);
                return false;
            }

            // Read the radius AFTER the reset (it re-derived the size), then lift the
            // centre if the authored one is below the ground plane.
            float radius = motor.GetCollisionRadiusWorldM();
            if (radius <= 0f) radius = 0.15f;
            float minCenterY = groundOffset + radius + groundLiftMeters;
            if (center.y < minCenterY) center.y = minCenterY;
            motor.TeleportTo(center);
            lastStartTop = new Vector3(center.x, center.y + radius, center.z);
            motor.SetMoveAxes(0f, 0f, 0f);

            // 9. The new level's pickups start clean.
            PickupFieldHost entering = PickupAt(levelIndex);
            if (entering != null) entering.ResetField();

            // 10. Done.
            activeLevel = levelIndex;
            Debug.Log("[switch] level=" + levelId
                + " index=" + levelIndex
                + " arenas=" + hostsRegistered
                + " boxes=" + boxes + " ramps=" + ramps
                + " obbs=" + motor.GetStaticObbCount() + "/" + motor.GetStaticObbCapacity()
                + " obbOverflow=" + motor.GetStaticObbOverflowCount()
                + " terrainTris=" + motor.GetTerrainMeshTriangleCount()
                + " gridCellM=" + motor.GetTerrainGridCellM()
                + " gridCells=" + motor.GetTerrainGridCellCount()
                + " terrainOk=" + terrainOk
                + " ground=" + groundOffset
                + " startDiameter=" + motor.GetStartDiameterWorldM()
                + " start=" + center
                + " heading=" + heading);
            return true;
        }

        private PickupFieldHost PickupAt(int levelIndex)
        {
            if (pickupHosts == null || levelIndex < 0 || levelIndex >= pickupHosts.Length)
            {
                return null;
            }
            return pickupHosts[levelIndex];
        }

        private TerrainFieldHost TerrainAt(int levelIndex)
        {
            if (terrainHosts == null || levelIndex < 0 || levelIndex >= terrainHosts.Length)
            {
                return null;
            }
            return terrainHosts[levelIndex];
        }

        private int StartOf(int[] starts, int levelIndex)
        {
            if (starts == null || levelIndex < 0 || levelIndex >= starts.Length) return 0;
            return starts[levelIndex];
        }

        private int CountOf(int[] counts, int levelIndex)
        {
            if (counts == null || levelIndex < 0 || levelIndex >= counts.Length) return 0;
            return counts[levelIndex];
        }
    }
}
