using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRCKatamari.Core;
using VRCKatamari.Riding;
using VRCKatamari.Story;

namespace VRCKatamari.Hub
{
    /// <summary>
    /// The room/level loop for one local player: a press in the room sends the player
    /// into a level and opens the round, a press on a "back to the room" button (the
    /// level's own, or the one on the result card) sends the player back, and while a
    /// round is running the player is kept in the level. A settled round does not move
    /// anyone: the player decides between "try again" (the round's own in-place retry)
    /// and going back to the room.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What this behaviour is, and what it is not. It is the only place that moves the
    /// player between the two islands and the only place that reacts to the round's
    /// state by moving anyone (HUB_LOOP_PLAN sections 2-5). It is not a second state
    /// machine: <see cref="StoryRoundController"/> keeps the only one, and this
    /// behaviour polls <c>GetState()</c> the same way the optional
    /// <see cref="StoryResultPresenter"/> does, for the same reason - the round must
    /// not know who is watching it, so the arrow points one way and there is no event
    /// to subscribe to. The cost is that a state change is acted on in the frame this
    /// behaviour notices it, which can be one frame after the round changed.
    /// </para>
    /// <para>
    /// Why the round is opened only after an observed arrival. The plan's first
    /// sequence (section 5) opens the round in the same call as the teleport. That is
    /// the one place this file deliberately differs, because the harder requirement is
    /// that Running implies "the player is in the level" (section 2): a teleport that
    /// silently does not move the player would otherwise start a clock nobody is
    /// standing under. So a start is a small two-phase transfer - teleport, then wait
    /// (<c>arrivalCheckFrames</c>) and measure (<c>GetPosition()</c> against the
    /// lifted entry point), and only then call the round. If the player never arrives
    /// within <c>arrivalTimeoutFrames</c>, the round is never opened, the state stays
    /// Idle/Result, and the press can simply be repeated. That is the plan's "log it,
    /// do not hide it" fallback, made safe.
    /// </para>
    /// <para>
    /// Why the seat is left first, on a later frame. A station can block a teleport
    /// (local creator library, <c>entities/world/udon/players/player-positions.md</c>,
    /// section 传送 API: "Stations can prevent it"; official docs
    /// <see href="https://creators.vrchat.com/worlds/udon/players/player-positions/#teleportto"/>
    /// say the same: "unless a Station does not allow it"), and the plan's order is
    /// settle -> exit the station -> teleport (section 5). The exit itself is the
    /// documented way out of a station that has Disable Station Exit on: the station page
    /// says "Prevents the player from exiting the station by moving or jumping. Use the
    /// <c>ExitStation</c> node to remove the player from the station"
    /// (<see href="https://creators.vrchat.com/worlds/components/vrc_station/"/>). Note
    /// that this move puts the player at the station's Station Exit Player Location first,
    /// which is why the return still measures the arrival at the room point afterwards. What is <em>not</em> known is whether
    /// the exit callback has landed by the time the next line runs, so the return is a
    /// three-phase transfer: request <c>ExitStation</c>, wait until the seat reports
    /// empty (or <c>exitStationTimeoutFrames</c>), then move on a frame after that. Every
    /// branch is logged with the path it took, including the timeout branch, so the
    /// first real test can tell "it worked" from "it worked anyway".
    /// </para>
    /// <para>
    /// The third transfer is the correction. Running is the one state where the level
    /// must contain the player, so if the player is outside the level island while the
    /// clock runs (a menu respawn lands at the world spawn, which is the room; falling
    /// out of the world does the same) this behaviour puts them back at the level entry,
    /// up to <c>holdAttemptLimit</c> times. It is not a fence: the radius is far larger
    /// than the island and far smaller than the room distance, so only respawn-class
    /// moves trip it. This is a deliberate difference from the plan's section 5
    /// ("a respawn in the level is tolerated; the clock keeps running"), because the
    /// section 2 invariant is the stronger requirement and the round cannot be ended
    /// early from outside.
    /// </para>
    /// <para>
    /// Leaving mid-round. Walking away from a running round is exactly what section 2
    /// forbids, so a return press while Running either aborts the round first
    /// (<c>AbortRound()</c>, when the level allows it) and then moves the player, or is
    /// refused with <see cref="HubLoopMath.ReasonRoundStillRunning"/> and a log line. The
    /// clock always ends the round otherwise, and the same button works again in
    /// Presenting/Result.
    /// </para>
    /// <para>
    /// Ownership, so no two behaviours write the same thing. This behaviour writes
    /// exactly one Text of its own (<c>statusText</c>, the room panel's prompt line) and
    /// never calls <c>SetActive</c> on anything: the round already owns the start prompt
    /// and the retry button's visibility, and the presenter owns the result card's, so a
    /// third writer would fight them. Button availability is expressed by refusing the
    /// press with a reason code, not by hiding the button - which also means a player in
    /// VR always sees something to press, and the console always says why it did nothing.
    /// </para>
    /// <para>
    /// Facts, not stars. The room panel does not repeat the settled measurement or the
    /// stars: the optional presenter already renders that on the card it owns, and it
    /// exposes no read-only getter for a second display to read (its fields are private
    /// and it only writes its own Text). The plan's section 6 rule - the room reads the
    /// round's frozen facts, never the motor's "now" - is kept here for everything this
    /// behaviour does print: <c>GetState</c>, <c>GetLevelId</c>, <c>GetAttemptNumber</c>.
    /// </para>
    /// <para>
    /// Single player, local only (<c>BehaviourSyncMode.None</c>): <c>TeleportTo</c> can
    /// only move the local player, and the plan's section 6.4 already scopes this loop to
    /// one player. Nothing here is synced, so two clients in one instance each run their
    /// own loop.
    /// </para>
    /// <para>
    /// Placement: this behaviour must live on an object that is never deactivated (the
    /// plan's section 6.3 warning applies to the round controller and to this one for the
    /// same reason - its Update is what moves the player back). It is not parented under
    /// the room or the level.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HubLevelLauncher : UdonSharpBehaviour
    {
        // ------------------------------------------------------------------ links

        // The only state machine. Read through public getters; started through
        // BeginRound()/RequestRetry(); never a second copy of its state here.
        [Header("Round")]
        [SerializeField] private StoryRoundController controller;
        [SerializeField] private StoryResultPresenter resultPresenter;

        // Optional. When wired, a start into a level that is not the active one first
        // switches the motor to that level (LevelSwitchHost.TryActivate) and the round
        // controller to that level's configuration (SelectLevel). Empty = a one-level
        // scene: no switch, exactly the previous behaviour.
        [SerializeField] private LevelSwitchHost levelSwitch;

        // One entry transform per level, index == the index a start button carries.
        // Level 0 is the ball's start; the arrays are the room panel's future "one row
        // per level", so adding a level is one more element, not a new code path.
        [Header("Places")]
        [SerializeField] private Transform[] levelEntries;
        [SerializeField] private string[] levelNames;
        [SerializeField] private Transform roomSpawn;

        // The seat to leave before any teleport, and the station to ask. Both are
        // optional: a scene with no ride still runs the loop, it just cannot exit a
        // seat, and then teleports anyway and says so.
        [Header("Ride (optional)")]
        [SerializeField] private VRC.SDK3.Components.VRCStation rideStation;
        [SerializeField] private BallRideStation rideSeat;

        // Owner decision 2026-11-16: the room flow seats the player on the ball, with no
        // click and no Station trigger. A negative flag, so an old scene instance that
        // predates the field reads as "seat on" instead of "off".
        [Header("Seat on start")]
        [SerializeField] private bool disableAutoSeat = false;
        // Frames a seat request may take before the launcher declares it failed.
        // UseStation is asynchronous and OnStationEntered can land a few frames later;
        // 30 frames is about half a second and matches the start's arrival budget.
        [SerializeField] private int seatCheckFrames = 30;

        // The room panel's prompt line. Written only on a state change.
        [Header("Room panel (optional)")]
        [SerializeField] private Text statusText;

        // ------------------------------------------------------------------ tuning

        // Metres added to a destination's Y. Same convention and default as the
        // teleport probe: a point on the floor surface starts the capsule inside the
        // floor collider and the client pushes the player back out.
        [Header("Arrival")]
        [SerializeField] private float arrivalLiftMeters = 0.1f;

        // A teleport counts as arrived within this distance. The plan's acceptance test
        // for the probe is 0.5 m; this is looser because a player who lands on a prop
        // or is nudged by a collider can settle a little off the mark.
        [SerializeField] private float arrivalToleranceMeters = 1f;

        // The level entry is used as the landing spot only while it is within this many
        // metres of the ball's seat; farther, the seat is used. Zero or less means the
        // default (a scene saved before the field existed deserializes it as 0).
        [SerializeField] private float entryTrustMeters = 12f;

        // Frames waited before the arrival is read: one frame applies the move, the
        // second lets the capsule depenetrate. Verified by the probe's two readings.
        [SerializeField] private int arrivalCheckFrames = 2;

        // Frames before a start that never arrived is refused. 30 frames is about half a
        // second at 60 fps - long enough for a slow client, short enough that a broken
        // press is answered while the player is still looking at the button.
        [SerializeField] private int arrivalTimeoutFrames = 30;

        // Frames to wait for the station exit to land before moving anyway.
        [SerializeField] private int exitStationTimeoutFrames = 10;

        // Minimum seconds between two accepted transfers. A press during the cooldown is
        // refused, not queued.
        [Header("Pacing")]
        [SerializeField] private float transferCooldownSeconds = 1f;

        // Puts the player back at the level entry when a round is Running and they are
        // outside the island. Turn it off only to observe that behaviour, not to fix it.
        [Header("Hold the player in the level while a round runs")]
        [SerializeField] private bool holdPlayerInLevel = true;

        // The island's radius around the level entry. Must exceed the island and stay
        // well below the room distance (the plan's provisional 1200 m).
        [SerializeField] private float levelAreaRadiusMeters = 200f;

        // Corrections per round. A broken teleport must not become a per-frame loop.
        [SerializeField] private int holdAttemptLimit = 3;

        // Seconds after a round opens before the containment correction may move anyone.
        // A start is teleport -> measure -> seat; a client that lands or respawns in that
        // window must not be pulled around while it settles.
        [SerializeField] private float holdGraceSeconds = 2.5f;

        // ------------------------------------------------------------------ state

        // -1 is "no state seen yet", so the first Update counts as a change and writes
        // the panel once (the presenter uses the same sentinel).
        [Header("Result flow")]
        [Tooltip("Seconds the complete result card remains before returning to the hub.")]
        [SerializeField] private float resultReturnSeconds = 8f;
        private bool returnRetryPending;
        private bool returnRecovering;
        private float nextReturnRetrySeconds;
        private bool forceReturnExit;
        private bool automaticReturnArmed;
        private float resultEnteredSeconds;
        private bool automaticReturnInFlight;
        private bool retryQueued;
        private bool retryWaitForExit;
        private int retryReadyFrame;
        private int lastState = -1;

        // Negative means "no transfer has happened yet". Time.time itself starts near
        // zero, so zero cannot be the sentinel.
        private float lastTransferSeconds = -1f;

        private bool startPending;
        private int startLevelIndex = -1;
        private int startMode = HubLoopMath.StartModeNone;
        private int startStateAtRequest = -1;
        private int startFramesWaited;
        private Vector3 startArrival;
        // The arrival is the ball's seat (not a floor entry): the player may fall before it counts.
        private bool startArrivalIsSeat;

        private bool returnPending;
        private int returnFramesWaited;
        private bool returnWaitingForExit;
        private bool returnTeleportIssued;
        private int returnFramesSinceTeleport;
        private Vector3 returnArrival;
        private Quaternion returnRotation = Quaternion.identity;

        // One-shot destination for the next return instead of the room point (the versus flow sends its
        // players to their standing points); see SetReturnOverride.
        private bool returnOverridden;
        private Vector3 returnOverridePosition;
        private Quaternion returnOverrideRotation = Quaternion.identity;

        // Which level the running round belongs to: the level area for the hold check
        // and the label on the room panel. -1 until a start has succeeded.
        private int activeLevelIndex = -1;

        private int holdAttempts;

        // Where this attempt's arrival is measured: the seat transform when auto-seat is
        // on and a station is wired, the level entry otherwise. Kept as a Transform so a
        // moving ball's seat keeps the hold radius centred on the rider.
        private Transform startArrivalPoint;
        private Transform activeLevelPoint;

        // Seat request window after a start and after a hold correction. UseStation is
        // asynchronous; a request that has not landed is retried at a fixed interval
        // inside the window, then reported once.
        private bool seatCheckPending;
        private int seatCheckFrame;
        private int seatAttempts;
        private int lastSeatRequestFrame;

        // Time.time when the current round opened; negative means no round yet.
        private float lastStartSeconds = -1f;

        private bool warnedMissingController;
        private bool warnedMissingRoomPoint;

        // Seat retries inside seatCheckFrames: two more attempts ten frames apart.
        private const int SeatRetryLimit = 3;
        private const int SeatRetryIntervalFrames = 10;

        // ------------------------------------------------------------------ lifecycle

        private void Start()
        {
            // Sanitised once, so a mistyped serialized number cannot make every press
            // refuse for a reason that has nothing to do with the loop.
            if (!KatamariMath.IsFiniteFloat(arrivalLiftMeters) || arrivalLiftMeters < 0f)
            {
                Debug.LogWarning("[hub] arrivalLiftMeters=" + arrivalLiftMeters
                    + " is not usable; using 0");
                arrivalLiftMeters = 0f;
            }
            if (!KatamariMath.IsFiniteFloat(arrivalToleranceMeters)
                || arrivalToleranceMeters < 0f)
            {
                Debug.LogWarning("[hub] arrivalToleranceMeters=" + arrivalToleranceMeters
                    + " is not usable; using 0.5");
                arrivalToleranceMeters = 0.5f;
            }
            if (arrivalCheckFrames < 1) arrivalCheckFrames = 1;
            if (arrivalTimeoutFrames < arrivalCheckFrames)
            {
                arrivalTimeoutFrames = arrivalCheckFrames;
            }
            if (exitStationTimeoutFrames < 1) exitStationTimeoutFrames = 1;
            if (!KatamariMath.IsFiniteFloat(entryTrustMeters) || entryTrustMeters <= 0f)
            {
                entryTrustMeters = HubLoopMath.DefaultEntryTrustMeters;
            }

            if (!KatamariMath.IsFiniteFloat(transferCooldownSeconds)
                || transferCooldownSeconds < 0f)
            {
                Debug.LogWarning("[hub] transferCooldownSeconds=" + transferCooldownSeconds
                    + " is not usable; using 0");
                transferCooldownSeconds = 0f;
            }

            if (!KatamariMath.IsFiniteFloat(levelAreaRadiusMeters)
                || levelAreaRadiusMeters <= 0f)
            {
                Debug.LogWarning("[hub] levelAreaRadiusMeters=" + levelAreaRadiusMeters
                    + " is not usable; holding the player in the level is off");
                holdPlayerInLevel = false;
            }
            if (holdAttemptLimit < 0) holdAttemptLimit = 0;
            // Both are safety values, and a scene saved before the fields existed can
            // deserialize them as zero. Treat zero as "use the default" rather than as an
            // instruction to disable the protection; the operator can still tune them.
            if (seatCheckFrames < 1) seatCheckFrames = 30;
            if (!KatamariMath.IsFiniteFloat(holdGraceSeconds) || holdGraceSeconds <= 0f)
            {
                Debug.LogWarning("[hub] holdGraceSeconds=" + holdGraceSeconds
                    + " is not usable; using 2.5");
                holdGraceSeconds = 2.5f;
            }

            if (controller == null)
            {
                warnedMissingController = true;
                Debug.LogWarning("[hub] no round controller is wired; the room/level loop is"
                    + " inert. The round itself is unaffected.");
            }
            if (roomSpawn == null)
            {
                warnedMissingRoomPoint = true;
                Debug.LogWarning("[hub] no room point is wired; a finished round cannot send"
                    + " the player back, and a return press is refused with reason="
                    + HubLoopMath.ReasonNoRoomPoint);
            }
            if (rideStation == null)
            {
                Debug.Log("[hub] no ride station is wired; no station exit is attempted"
                    + " before a return.");
            }

            Debug.Log("[hub] ready levels=" + LevelCount() + " state=" + StateText()
                + " holdInLevel=" + holdPlayerInLevel
                + " entryTrust=" + entryTrustMeters
                + " autoSeat=" + (!disableAutoSeat && rideStation != null && rideSeat != null)
                + " holdGrace=" + holdGraceSeconds
                + " lift=" + arrivalLiftMeters
                + " tolerance=" + arrivalToleranceMeters
                + " cooldown=" + transferCooldownSeconds);
        }

        /// <summary>Respawn is an explicit abandonment, never an out-of-level correction.</summary>
        public override void OnPlayerRespawn(VRCPlayerApi player)
        {
            if (player == null || !player.isLocal) return;
            if (controller != null && HubLoopMath.ShouldAbortForRespawn(controller.GetState()))
                controller.AbortRound();
            if (resultPresenter != null) resultPresenter.DismissForReturn();
            startPending = false;
            seatCheckPending = false;
            retryQueued = false;
            automaticReturnArmed = false;
            automaticReturnInFlight = false;
            returnPending = false;
            returnRetryPending = false;
            forceReturnExit = true;
            BeginReturn("respawn");
        }

        public void Update()
        {
            if (!KatamariMath.IsFiniteFloat(resultReturnSeconds) || resultReturnSeconds < 0f)
                resultReturnSeconds = 8f;
            if (controller == null)
            {
                if (!warnedMissingController)
                {
                    warnedMissingController = true;
                    Debug.LogWarning("[hub] no round controller is wired; the room/level loop"
                        + " is inert. The round itself is unaffected.");
                }
                return;
            }

            int state = controller.GetState();

            // The one-line answer to "did the scripted seat actually take?" is read on
            // later frames, because UseStation is asynchronous: success logs as soon as
            // OnStationEntered lands, and only a request still unanswered at the deadline
            // is a failure. Logged even while a transfer is pending, so a failed seat is
            // never swallowed by a later return.
            if (seatCheckPending)
            {
                bool seatedNow = rideSeat != null && rideSeat.IsLocalPlayerSeated();
                if (seatedNow)
                {
                    seatCheckPending = false;
                    Debug.Log("[hub] seat result seated=true frame=" + Time.frameCount
                        + " state=" + state);
                }
                else if (HubLoopMath.ShouldRetrySeat(seatedNow, seatAttempts, SeatRetryLimit,
                    Time.frameCount - lastSeatRequestFrame, SeatRetryIntervalFrames))
                {
                    // The first request can land while the player is still airborne from
                    // the arrival teleport. Asking again after a short fall/settle window
                    // is cheap and is the difference between "seated" and "standing next
                    // to the ball" on a slow client.
                    seatAttempts++;
                    lastSeatRequestFrame = Time.frameCount;
                    bool again = rideSeat != null && rideSeat.TrySeatLocalPlayer();
                    Debug.Log("[hub] seat retry attempt=" + seatAttempts
                        + " requested=" + again
                        + " frame=" + Time.frameCount);
                }
                else if (Time.frameCount >= seatCheckFrame)
                {
                    seatCheckPending = false;
                    Debug.LogWarning("[hub] seat result seated=false frame=" + Time.frameCount
                        + " attempts=" + seatAttempts
                        + " state=" + state + "; the station did not take the player within "
                        + seatCheckFrames + " frames. The round keeps running and the player"
                        + " can still click the ball (BallRideStation.Interact), but a client"
                        + " without station support cannot drive.");
                }
            }

            if (state != lastState)
            {
                lastState = state;
                // A state change during a start means the round moved without this
                // behaviour opening it (a sit-down, or a delayed Update order). The start
                // must not fire on top of it.
                if (startPending && state != startStateAtRequest)
                {
                    AbortStart(HubLoopMath.ReasonRoundStateChanged);
                }
                OnStateEntered(state);
            }

            if (retryQueued)
            {
                if (state != StoryRoundController.StateResult) retryQueued = false;
                else if (Time.frameCount >= retryReadyFrame
                    && (!retryWaitForExit || rideSeat == null || !rideSeat.IsLocalPlayerSeated())
                    && !HubLoopMath.IsCoolingDown(Time.time, lastTransferSeconds,
                        transferCooldownSeconds))
                {
                    retryQueued = false;
                    PressStart(activeLevelIndex);
                }
            }

            if (HubLoopMath.ShouldAutoReturn(state, automaticReturnArmed, retryQueued,
                startPending || returnPending, Time.time - resultEnteredSeconds,
                resultReturnSeconds))
            {
                automaticReturnArmed = false;
                automaticReturnInFlight = true;
                BeginReturn("result-timeout");
            }

            // One transfer at a time: a start and a return must never race for the player.
            if (startPending)
            {
                UpdateStart();
                return;
            }
            if (returnPending)
            {
                UpdateReturn();
                return;
            }

            if (holdPlayerInLevel) UpdateHoldInLevel(state);
        }

        // ------------------------------------------------------------------ entry points

        /// <summary>
        /// World-space press on a room "start" button: this is the seam the button
        /// behaviour calls, with the index the button carries.
        /// </summary>
        /// <remarks>
        /// Logs the refusal and nothing else. Refusing to move is the normal answer here
        /// (a second press while a transfer is in flight, a press during Running), so it
        /// is a warning with a reason code, not an error.
        /// </remarks>
        /// <summary>Result-card retry, including cancellation of an automatic return.</summary>
        public void PressRetryCurrentLevel()
        {
            if (controller == null || controller.GetState() != StoryRoundController.StateResult
                || activeLevelIndex < 0 || startPending) return;
            if (returnPending && !automaticReturnInFlight && !returnRecovering) return;
            automaticReturnArmed = false;
            retryWaitForExit = returnPending && (returnWaitingForExit || returnRecovering
                || (rideSeat != null && rideSeat.IsExitPending()));
            if (HubLoopMath.ShouldCancelReturnForRetry(controller.GetState(), true,
                automaticReturnInFlight || returnRecovering))
            {
                returnPending = false;
                returnWaitingForExit = false;
                returnRetryPending = false;
                returnRecovering = false;
                forceReturnExit = false;
                automaticReturnInFlight = false;
                SetReturnHint("");
                Debug.Log("[hub] automatic return cancelled by retry");
            }
            retryQueued = true;
            retryReadyFrame = Time.frameCount + 2;
        }

        public void PressStart(int levelIndex)
        {
            int reason;
            if (TryStartLevel(levelIndex, out reason)) return;

            Debug.LogWarning("[hub] start refused levelIndex=" + levelIndex
                + " reason=" + reason
                + " (" + HubLoopMath.DescribeReason(reason) + ")"
                + " state=" + StateText()
                + " startPending=" + startPending
                + " returnPending=" + returnPending);
        }

        /// <summary>
        /// Whether a press on a room "start" button may begin a transfer into
        /// <paramref name="levelIndex"/>, and does it if so.
        /// </summary>
        /// <remarks>
        /// Every check is <see cref="HubLoopMath"/>'s; this method adds the scene facts
        /// (is the controller wired, is there a player, is the entry slot filled, is the
        /// arrival point finite) and the arrival point itself. It returns as soon as the
        /// transfer is requested - the round is <em>not</em> open yet, that happens in
        /// <see cref="UpdateStart"/> once the player has been measured at the entry.
        /// </remarks>
        public bool TryStartLevel(int levelIndex, out int reason)
        {
            reason = HubLoopMath.ReasonNone;

            if (controller == null)
            {
                reason = HubLoopMath.ReasonNoController;
                return false;
            }

            VRCPlayerApi player = Networking.LocalPlayer;
            if (player == null)
            {
                reason = HubLoopMath.ReasonNoLocalPlayer;
                return false;
            }

            int state = controller.GetState();
            bool transferPending = startPending || returnPending;
            float nowSeconds = Time.time;

            if (!HubLoopMath.TryDecideStart(state, levelIndex, LevelCount(), transferPending,
                nowSeconds, lastTransferSeconds, transferCooldownSeconds, out reason))
            {
                return false;
            }

            int mode;
            if (!HubLoopMath.TryStartMode(state, out mode))
            {
                // Unreachable while TryDecideStart accepts the same state, kept so the
                // method is total: a future state constant cannot fall through.
                reason = HubLoopMath.ReasonStartNotInIdleOrResult;
                return false;
            }

            // Multi-level scene: make the requested level the active one before anything
            // is measured, so the seat (which follows the ball) and the entry are in the
            // new level. Only when the level changes: a retry of the same level goes
            // through the round's own reset.
            bool switchedThisPress = false;
            // A pending start override (a versus spawn slot) also forces the switch: the ball must
            // be put on that point even when this level is already the active one.
            if (levelSwitch != null && (levelSwitch.GetActiveLevel() != levelIndex
                || levelSwitch.HasStartOverride()))
            {
                int switchFailure;
                if (!levelSwitch.TryActivate(levelIndex, out switchFailure))
                {
                    Debug.LogWarning("[hub] level switch failed levelIndex=" + levelIndex
                        + " failure=" + switchFailure);
                    reason = HubLoopMath.ReasonLevelSwitchFailed;
                    return false;
                }
                if (!controller.SelectLevel(levelIndex))
                {
                    Debug.LogWarning("[hub] round controller refused SelectLevel levelIndex="
                        + levelIndex + " state=" + controller.GetState());
                    reason = HubLoopMath.ReasonLevelSwitchFailed;
                    return false;
                }
                // SelectLevel puts the round in Idle, so the start mode is Idle's.
                if (!HubLoopMath.TryStartMode(controller.GetState(), out mode))
                {
                    reason = HubLoopMath.ReasonStartNotInIdleOrResult;
                    return false;
                }
                state = controller.GetState();
                switchedThisPress = true;
            }

            // The level is still loaded (no trip to the room in between): hold its island open
            // for the transfer; the round's own reset runs below. After a trip to the room the
            // level is no longer active (LeaveLevel), so that start went through TryActivate.
            if (levelSwitch != null && !switchedThisPress) levelSwitch.PinIsland(levelIndex);

            // Where the player is sent (HubLoopMath.ChooseArrival). The level's authored
            // entry is its player start: on the floor, behind the ball, facing it, and it
            // does not move when a retry puts the ball back. It is trusted only while it is
            // near the ball's seat; an entry far from the ball is a wiring mistake (the
            // 2026-11-16 run had it in the void: the player fell and ClientSim respawned
            // them in the room), and then the seat is the destination. The station carries
            // the player from either point once the seat is taken.
            Transform entry = LevelEntry(levelIndex);
            bool seatAvailable = !disableAutoSeat && rideStation != null && rideSeat != null;
            // The seat's position, except right after a switch, when the station still
            // shows the previous level (HubLoopMath.SeatReferencePoint).
            Vector3 seatPoint = Vector3.zero;
            if (seatAvailable)
            {
                seatPoint = HubLoopMath.SeatReferencePoint(switchedThisPress,
                    rideStation.transform.position, levelSwitch != null
                        ? levelSwitch.GetLastStartTop() : rideStation.transform.position);
            }
            float entryToSeat = -1f;
            if (entry != null && seatAvailable)
            {
                entryToSeat = Vector3.Distance(entry.position, seatPoint);
            }
            int arrivalSource = HubLoopMath.ChooseArrival(seatAvailable, entry != null,
                entryToSeat, entryTrustMeters);

            Transform arrivalPoint = null;
            Vector3 arrivalWorld = Vector3.zero;
            Quaternion arrivalRotation = Quaternion.identity;
            if (arrivalSource == HubLoopMath.ArrivalEntry)
            {
                arrivalPoint = entry;
                arrivalWorld = entry.position;
                arrivalRotation = entry.rotation;
            }
            if (arrivalSource == HubLoopMath.ArrivalSeat)
            {
                arrivalPoint = rideStation.transform;
                arrivalWorld = seatPoint;
                arrivalRotation = rideStation.transform.rotation;
            }
            if (arrivalPoint == null)
            {
                reason = HubLoopMath.ReasonLevelEntryUnwired;
                return false;
            }

            Vector3 arrival;
            if (!HubLoopMath.TryLiftedPoint(arrivalWorld, arrivalLiftMeters, out arrival))
            {
                reason = HubLoopMath.ReasonPositionNotFinite;
                return false;
            }

            automaticReturnArmed = false;
            retryQueued = false;
            SetReturnHint("");

            // Stamped on the request, not on the arrival: two presses in the same frame
            // are already refused by startPending, and this covers the frames after.
            lastTransferSeconds = nowSeconds;
            startArrivalPoint = arrivalPoint;

            Vector3 position = player.GetPosition();
            bool arrivalIsSeat = arrivalSource == HubLoopMath.ArrivalSeat;
            if (HubLoopMath.HasArrived(position, arrival, arrivalToleranceMeters, arrivalIsSeat))
            {
                // Already at the entry (a player who walked there, or a start after a
                // move that did land). No transfer: the round opens on this frame.
                StartRound(levelIndex, mode, Vector3.Distance(position, arrival), 0,
                    "already-at-entry");
                return true;
            }

            startPending = true;
            startLevelIndex = levelIndex;
            startMode = mode;
            startStateAtRequest = state;
            startFramesWaited = 0;
            startArrival = arrival;
            startArrivalIsSeat = arrivalIsSeat;

            TeleportPlayer(arrival, arrivalRotation,
                "enter-level levelIndex=" + levelIndex
                + " name=" + LevelName(levelIndex)
                + " mode=" + mode
                + " state=" + state
                + " arrivalSource=" + (arrivalSource == HubLoopMath.ArrivalEntry ? "entry" : "seat")
                + " entryToSeat=" + entryToSeat);
            return true;
        }

        /// <summary>
        /// World-space press on a "back to the room" button: the seam the button
        /// behaviour calls. Logs the refusal with a reason code.
        /// </summary>
        public void PressReturnToRoom()
        {
            int reason;
            if (TryReturnToRoom(out reason)) return;

            Debug.LogWarning("[hub] return refused reason=" + reason
                + " (" + HubLoopMath.DescribeReason(reason) + ")"
                + " state=" + StateText()
                + " startPending=" + startPending
                + " returnPending=" + returnPending);
        }

        /// <summary>
        /// Whether a press on a "back to the room" button may send the player to the
        /// room, and does it if so.
        /// </summary>
        /// <remarks>
        /// In Running it is refused unless the current level allows giving up
        /// (<c>CanAbortRunning()</c>); then the round is aborted first and the player
        /// returns. Allowed in Idle, Presenting and Result; in Idle it is a plain "go to
        /// the room" press and is free because nothing is running.
        /// </remarks>
        public bool TryReturnToRoom(out int reason)
        {
            return TryReturnToRoomFor("button", out reason);
        }

        /// <summary>
        /// <see cref="TryReturnToRoom"/> with the name of who asks, which only labels the log
        /// lines (a press says "button", the versus flow says "versus"). A separate method and
        /// not an optional parameter, because UdonSharp's support for optional parameters is
        /// not relied on here.
        /// </summary>
        public bool TryReturnToRoomFor(string cause, out int reason)
        {
            reason = HubLoopMath.ReasonNone;

            if (controller == null)
            {
                reason = HubLoopMath.ReasonNoController;
                return false;
            }

            VRCPlayerApi player = Networking.LocalPlayer;
            if (player == null)
            {
                reason = HubLoopMath.ReasonNoLocalPlayer;
                return false;
            }

            bool transferPending = startPending || returnPending;
            float nowSeconds = Time.time;
            int returnState = controller.GetState();
            bool canAbort = returnState == StoryRoundController.StateRunning
                && controller.CanAbortRunning();
            if (!HubLoopMath.TryDecideReturn(returnState, transferPending,
                nowSeconds, lastTransferSeconds, transferCooldownSeconds, canAbort, out reason))
            {
                return false;
            }

            // A running round the level lets the player give up: end it first, so that
            // Running never coexists with the player being in the room.
            if (returnState == StoryRoundController.StateRunning)
            {
                if (!controller.AbortRound())
                {
                    reason = HubLoopMath.ReasonRoundStillRunning;
                    return false;
                }
                Debug.Log("[hub] round aborted by return cause=" + cause + " level=" + controller.GetLevelId());
            }

            automaticReturnArmed = false;
            automaticReturnInFlight = false;
            retryQueued = false;
            BeginReturn(cause);
            return true;
        }

        // ------------------------------------------------------------------ state entry

        private void OnStateEntered(int state)
        {
            WriteStatus(state);
            if (state == StoryRoundController.StateResult)
            {
                resultEnteredSeconds = Time.time;
                VRCPlayerApi local = Networking.LocalPlayer;
                bool alreadyHome = local != null && roomSpawn != null
                    && HubLoopMath.IsWithin(local.GetPosition(), roomSpawn.position, 2f);
                automaticReturnArmed = !alreadyHome && !controller.WasAborted()
                    && controller.GetGoalType() != StoryGoalType.F;
                Debug.Log("[hub] result return delay=" + resultReturnSeconds);
            }
            else automaticReturnArmed = false;

            Debug.Log("[hub] round state=" + state
                + " level=" + controller.GetLevelId()
                + " attempt=" + controller.GetAttemptNumber()
                + " activeLevelIndex=" + activeLevelIndex);
        }

        // ------------------------------------------------------------------ start transfer

        private void UpdateStart()
        {
            startFramesWaited++;
            if (startFramesWaited < arrivalCheckFrames) return;

            VRCPlayerApi player = Networking.LocalPlayer;
            if (player == null)
            {
                AbortStart(HubLoopMath.ReasonNoLocalPlayer);
                return;
            }

            Vector3 position = player.GetPosition();
            if (HubLoopMath.HasArrived(position, startArrival, arrivalToleranceMeters, startArrivalIsSeat))
            {
                int levelIndex = startLevelIndex;
                int mode = startMode;
                int frames = startFramesWaited;
                float distance = Vector3.Distance(position, startArrival);
                startPending = false;
                StartRound(levelIndex, mode, distance, frames, "arrived");
                return;
            }

            if (startFramesWaited < arrivalTimeoutFrames) return;

            // The teleport did not put the player at the entry. Opening the round now
            // would put a running clock over an empty level, which is the one thing this
            // loop exists to prevent, so the start is refused and the state is left
            // alone - the press can be repeated.
            AbortStart(HubLoopMath.ReasonArrivalNotReached);
        }

        /// <summary>
        /// Opens the round with the public call its state calls for, now that the player
        /// has been measured at the entry.
        /// </summary>
        /// <remarks>
        /// Result goes through <c>RequestRetry()</c> on purpose: that is the round's own
        /// "reset the ball to its captured pose, restore the props, begin" sequence, and
        /// a reset written here would be a second implementation that can drift from the
        /// one the retry button uses. If the round refuses that reset, the player is
        /// standing in the level while the round is still in Result - the exact
        /// disagreement the plan forbids - so the transfer is rolled back by sending the
        /// player to the room rather than leaving them there.
        /// </remarks>
        private void StartRound(int levelIndex, int mode, float distanceFromEntry,
            int framesWaited, string cause)
        {
            activeLevelIndex = levelIndex;
            activeLevelPoint = startArrivalPoint;
            if (activeLevelPoint == null) activeLevelPoint = LevelEntry(levelIndex);
            holdAttempts = 0;

            if (mode == HubLoopMath.StartModeResetThenBegin)
            {
                if (!controller.RequestRetry())
                {
                    Debug.LogWarning("[hub] start refused reason="
                        + HubLoopMath.ReasonRoundRefusedRestart
                        + " (" + HubLoopMath.DescribeReason(
                            HubLoopMath.ReasonRoundRefusedRestart) + ")"
                        + " levelIndex=" + levelIndex
                        + " state=" + controller.GetState()
                        + "; returning to the room so the round and the player agree");
                    BeginReturn("start-rolled-back");
                    return;
                }
            }
            else if (mode == HubLoopMath.StartModeBeginRound)
            {
                controller.BeginRound();
            }
            else
            {
                Debug.LogWarning("[hub] start refused reason="
                    + HubLoopMath.ReasonStartNotInIdleOrResult
                    + " (" + HubLoopMath.DescribeReason(
                        HubLoopMath.ReasonStartNotInIdleOrResult) + ")"
                    + " mode=" + mode);
                return;
            }

            Debug.Log("[hub] round started cause=" + cause
                + " levelIndex=" + levelIndex
                + " name=" + LevelName(levelIndex)
                + " mode=" + mode
                + " state=" + controller.GetState()
                + " distanceFromEntry=" + distanceFromEntry
                + " framesWaited=" + framesWaited);

            lastStartSeconds = Time.time;
            RequestSeat("started");
        }

        private void AbortStart(int reason)
        {
            if (!startPending) return;

            startPending = false;

            VRCPlayerApi player = Networking.LocalPlayer;
            string positionText = "unavailable";
            float distance = -1f;
            if (player != null)
            {
                Vector3 position = player.GetPosition();
                positionText = "" + position;
                distance = Vector3.Distance(position, startArrival);
            }

            Debug.LogWarning("[hub] start refused reason=" + reason
                + " (" + HubLoopMath.DescribeReason(reason) + ")"
                + " levelIndex=" + startLevelIndex
                + " state=" + StateText()
                + " framesWaited=" + startFramesWaited
                + " arrival=" + startArrival
                + " position=" + positionText
                + " distance=" + distance);
        }

        // ------------------------------------------------------------------ return transfer

        /// <summary>
        /// Starts a return transfer: leave the seat if the player is in it, then move to
        /// the room point on a later frame.
        /// </summary>
        /// <remarks>
        /// Called from three places - the settled round, the return button, and the
        /// rollback of a start the round refused - so "how a return happens" exists once.
        /// The cooldown is not consulted here: callers that are a press were already
        /// gated by <see cref="HubLoopMath.TryDecideReturn"/>, and the two corrective
        /// callers are one-shot by construction.
        /// </remarks>
        private void BeginReturn(string cause)
        {
            // An override belongs to this one return call, taken whether or not the call goes ahead.
            bool useOverride = returnOverridden;
            Vector3 destination = returnOverridePosition;
            Quaternion destinationRotation = returnOverrideRotation;
            returnOverridden = false;

            if (returnPending) return;
            // A seat whose answer is still in flight is irrelevant once the room flow
            // starts taking the player out; do not log a stale "seated=false" after it.
            seatCheckPending = false;

            if (!useOverride && roomSpawn != null)
            {
                destination = roomSpawn.position;
                destinationRotation = roomSpawn.rotation;
            }

            if (!useOverride && roomSpawn == null)
            {
                if (!warnedMissingRoomPoint)
                {
                    warnedMissingRoomPoint = true;
                    Debug.LogWarning("[hub] return skipped cause=" + cause
                        + " reason=" + HubLoopMath.ReasonNoRoomPoint
                        + " (" + HubLoopMath.DescribeReason(
                            HubLoopMath.ReasonNoRoomPoint) + "); wire the room point");
                }
                return;
            }

            Vector3 arrival;
            if (!HubLoopMath.TryLiftedPoint(destination, arrivalLiftMeters, out arrival))
            {
                Debug.LogWarning("[hub] return skipped cause=" + cause
                    + " reason=" + HubLoopMath.ReasonPositionNotFinite
                    + " (" + HubLoopMath.DescribeReason(
                        HubLoopMath.ReasonPositionNotFinite) + ")");
                return;
            }

            returnPending = true;
            returnFramesWaited = 0;
            returnWaitingForExit = false;
            returnTeleportIssued = false;
            returnRetryPending = false;
            returnRecovering = false;
            returnFramesSinceTeleport = 0;
            returnArrival = arrival;
            returnRotation = destinationRotation;
            lastTransferSeconds = Time.time;

            bool seatKnown = rideSeat != null;
            bool seated = false;
            if (seatKnown) seated = rideSeat.IsLocalPlayerSeated();

            if (seated || !seatKnown || forceReturnExit)
            {
                RequestReturnExit(cause);
                return;
            }

            Debug.Log("[hub] return queued cause=" + cause
                + " seated=" + seated
                + " seatKnown=" + seatKnown
                + " room=" + arrival);
        }

        private void RequestReturnExit(string cause)
        {
            VRCPlayerApi player = Networking.LocalPlayer;
            if (player == null) return;
            // Riding owns its one-second resend loop. Do not issue duplicate ExitStation
            // requests while that loop is already pending; only observe it here.
            bool requested = rideSeat != null
                && (rideSeat.IsExitPending() || rideSeat.RequestExit());
            if (!requested && rideStation != null)
            {
                rideStation.ExitStation(player);
                requested = true;
            }
            returnWaitingForExit = true;
            returnFramesWaited = 0;
            Debug.Log("[hub] return exit-station cause=" + cause + " requested=" + requested);
        }

        private void SetReturnHint(string hint)
        {
            if (resultPresenter != null) resultPresenter.SetNavigationHint(hint);
        }

        private void UpdateReturn()
        {
            if (returnRetryPending)
            {
                if (!HubLoopMath.ShouldRetryReturnExit(true, retryQueued, Time.time,
                    nextReturnRetrySeconds)) return;
                returnRetryPending = false;
                returnTeleportIssued = false;
                RequestReturnExit("exit-retry");
                return;
            }
            returnFramesWaited++;

            // Phase 1: leave the seat. The exit callback is what proves the seat is
            // empty; until it arrives the move is not issued.
            if (returnWaitingForExit)
            {
                bool seatKnown = rideSeat != null;
                bool seated = false;
                if (seatKnown) seated = rideSeat.IsLocalPlayerSeated();

                if (seatKnown && seated && returnFramesWaited < exitStationTimeoutFrames)
                {
                    return;
                }

                if (!seatKnown)
                {
                    // The exit was requested without a way to observe the seat. Two
                    // frames of separation still keep the move out of the exit's frame.
                    if (returnFramesWaited < 2) return;
                    Debug.Log("[hub] return: station exit requested, seat state unknown;"
                        + " moving after " + returnFramesWaited + " frames (unverified path)");
                }
                else if (seated)
                {
                    Debug.LogWarning("[hub] return waiting: still seated after "
                        + returnFramesWaited + " frames; retrying exit in 1 second");
                    SetReturnHint("请先下车，正在重试回大厅…");
                    returnWaitingForExit = false;
                    returnRetryPending = true;
                    returnRecovering = true;
                    nextReturnRetrySeconds = Time.time + 1f;
                    return;
                }
                else
                {
                    Debug.Log("[hub] return: left the station after "
                        + returnFramesWaited + " frames");
                }

                // Even a respawn with a stale false cache gets two frames after ExitStation.
                if (returnFramesWaited < 2) return;
                returnWaitingForExit = false;
                SetReturnHint("");
                // One more frame, whichever branch ran: the move never shares a frame
                // with the exit request. This is the cheap way to be right about an
                // ordering nobody here has measured yet.
                return;
            }

            VRCPlayerApi player = Networking.LocalPlayer;
            if (player == null)
            {
                Debug.LogWarning("[hub] return aborted reason=" + HubLoopMath.ReasonNoLocalPlayer
                    + " (" + HubLoopMath.DescribeReason(
                        HubLoopMath.ReasonNoLocalPlayer) + ")");
                returnPending = false;
                return;
            }

            // Phase 2: the move, once.
            if (!returnTeleportIssued)
            {
                Vector3 position = player.GetPosition();
                if (HubLoopMath.IsWithin(position, returnArrival, arrivalToleranceMeters))
                {
                    Debug.Log("[hub] return skipped: the local player already is at the room"
                        + " point; no teleport. frames=" + returnFramesWaited);
                    FinishReturn();
                    LeaveLevel();
                    return;
                }

                TeleportPlayer(returnArrival, returnRotation, "return-to-room");
                returnTeleportIssued = true;
                returnFramesSinceTeleport = 0;
                return;
            }

            // Phase 3: measure arrival before parking the island. A failed arrival
            // stays visibly pending and goes through the same one-second recovery check.
            returnFramesSinceTeleport++;
            if (returnFramesSinceTeleport < arrivalCheckFrames) return;

            Vector3 nowPosition = player.GetPosition();
            float distance = Vector3.Distance(nowPosition, returnArrival);
            if (HubLoopMath.IsWithin(nowPosition, returnArrival, arrivalToleranceMeters))
            {
                Debug.Log("[hub] return arrived frames=" + returnFramesWaited
                    + " distance=" + distance);
                FinishReturn();
                LeaveLevel();
            }
            else
            {
                Debug.LogWarning("[hub] return teleport did not reach the room point"
                    + " distance=" + distance + "; retrying exit/return in 1 second");
                SetReturnHint("请先下车，正在重试回大厅…");
                returnRetryPending = true;
                returnRecovering = true;
                nextReturnRetrySeconds = Time.time + 1f;
                forceReturnExit = true;
                return;
            }
            returnPending = false;
        }

        /// <summary>
        /// The one tail of leaving a level, run when the local player is back in the room
        /// whichever way they came (result timeout, the return button, respawn, a versus round
        /// ending, a rolled-back start): the switch host releases the level (pickups reset,
        /// the motor's world dropped, no active level, the island handed to the position
        /// rule) and the round goes back to Idle. Every return path ends in
        /// <see cref="UpdateReturn"/>'s two arrival branches, so this is called from nowhere else.
        /// </summary>
        private void LeaveLevel()
        {
            bool released = levelSwitch != null && levelSwitch.LeaveLevel();
            bool idle = controller != null && controller.ReturnToIdle();
            Debug.Log("[hub] level left released=" + released + " roundIdle=" + idle
                + " level=" + ActiveLevelLabel());
        }

        private void FinishReturn()
        {
            returnPending = false;
            returnRetryPending = false;
            returnRecovering = false;
            forceReturnExit = false;
            automaticReturnInFlight = false;
            automaticReturnArmed = false;
            retryQueued = false;
            retryWaitForExit = false;
            SetReturnHint("");
            // Arrival is the end of the transfer, not a new input cooldown. The panel
            // must accept the very first deliberate press after arrival.
            lastTransferSeconds = -1f;
        }

        /// <summary>
        /// Makes the next return (<see cref="TryReturnToRoom"/>) land at this point and facing instead of at
        /// the room point; used once, taken by <c>BeginReturn</c>. The versus flow sends each player to their
        /// standing point this way, so there is no stop at the hub spawn on the way. The same lift and the
        /// same arrival check as the room point apply.
        /// </summary>
        public void SetReturnOverride(Vector3 position, Quaternion rotation)
        {
            returnOverridden = true;
            returnOverridePosition = position;
            returnOverrideRotation = rotation;
        }

        /// <summary>Drops a pending return override (the caller's return was refused before it was used).</summary>
        public void ClearReturnOverride()
        {
            returnOverridden = false;
        }

        public bool IsStartPending() { return startPending; }
        public bool IsReturnPending() { return returnPending; }

        // ------------------------------------------------------------------ hold in level

        private void UpdateHoldInLevel(int state)
        {
            if (state != StoryRoundController.StateRunning) return;
            if (activeLevelIndex < 0) return;

            // The seat transform when auto-seat is on (it moves with the ball), the
            // hand-placed entry otherwise. Null only if the scene lost both.
            Transform entry = activeLevelPoint;
            if (entry == null) entry = LevelEntry(activeLevelIndex);
            if (entry == null) return;

            VRCPlayerApi player = Networking.LocalPlayer;
            if (player == null) return;

            // Seated is the strongest "in level" reading, and a client can report a seated
            // player's position in more than one place; ask the station instead of measuring
            // a point. The grace window covers the teleport/land/seat frames after a start.
            bool seated = rideSeat != null && rideSeat.IsLocalPlayerSeated();
            Vector3 position = player.GetPosition();
            bool inside = HubLoopMath.IsWithin(position, entry.position, levelAreaRadiusMeters);
            if (!HubLoopMath.ShouldHoldInLevelNow(state, inside, seated, Time.time,
                lastStartSeconds, holdGraceSeconds, holdAttempts, holdAttemptLimit))
            {
                return;
            }
            if (HubLoopMath.IsCoolingDown(Time.time, lastTransferSeconds, transferCooldownSeconds))
            {
                return;
            }

            Vector3 arrival;
            if (!HubLoopMath.TryLiftedPoint(entry.position, arrivalLiftMeters, out arrival))
            {
                return;
            }

            float distance = Vector3.Distance(position, arrival);
            holdAttempts++;
            lastTransferSeconds = Time.time;

            // Not verified after the fact: the next frame re-measures anyway, and the
            // attempt limit is what stops a loop if this keeps failing.
            TeleportPlayer(arrival, entry.rotation,
                "hold-in-level attempt=" + holdAttempts
                + " distanceFromLevel=" + distance);

            // The correction put the player back at the ball; asking the station to seat
            // again is what turns "back in the level" into "riding", and it is the same
            // one-shot path a start uses.
            RequestSeat("hold-in-level");

            if (holdAttempts >= holdAttemptLimit)
            {
                Debug.LogWarning("[hub] hold-in-level gave up after " + holdAttempts
                    + " attempts; the round keeps running and settles on its own");
            }
        }

        // ------------------------------------------------------------------ seat

        /// <summary>
        /// Asks the ball's station to seat the local player and arms the one-line result
        /// check. No-op when auto-seat is off or no station is wired.
        /// </summary>
        /// <remarks>
        /// This is the launcher's only seat call and it goes through
        /// <see cref="BallRideStation.TrySeatLocalPlayer"/>, which wraps the same
        /// <c>VRCStation.UseStation</c> the ball's Interact uses. It is called after a
        /// start opens the round and after a hold correction puts the player back at the
        /// ball; the result is read a few frames later because UseStation is asynchronous.
        /// The round is not delayed on the seat: a client that never seats is still a
        /// valid round (the player can click the ball), just not a drivable one.
        /// </remarks>
        private void RequestSeat(string cause)
        {
            if (disableAutoSeat || rideSeat == null) return;

            bool requested = rideSeat.TrySeatLocalPlayer();
            seatCheckPending = requested;
            seatCheckFrame = Time.frameCount + seatCheckFrames;
            seatAttempts = 1;
            lastSeatRequestFrame = Time.frameCount;
            Debug.Log("[hub] seat request cause=" + cause
                + " requested=" + requested
                + " seated=" + rideSeat.IsLocalPlayerSeated()
                + " frame=" + Time.frameCount);
        }

        // ------------------------------------------------------------------ teleport

        /// <summary>
        /// The single place a player is moved. One log line per call, carrying the cause.
        /// </summary>
        /// <remarks>
        /// Four arguments are passed explicitly: the documented form is
        /// <c>TeleportTo(Vector3, Quaternion, SceneDescriptorSpawnOrientation, bool)</c>,
        /// and naming the orientation behaviour avoids inheriting a future change to the
        /// <c>Default</c> meaning. <c>lerpOnRemote=false</c> is the honest choice for an
        /// instant hop between two islands - it also means the avatar's animation and IK
        /// are reset, which is what a move of more than 1 m or 45 degrees does anyway
        /// (official docs, TeleportTo). The rotation is the destination Transform's own,
        /// which is unit-length by construction - the SDK only fixed non-unit rotations
        /// passed to a teleport in 2026.2.3, and there is no reason to hand it a rotation
        /// built anywhere else.
        /// <para>
        /// No network update is involved: every call comes from <c>Interact</c>, a button
        /// method, or this behaviour's <c>Update</c>, never from a deserialization
        /// callback. That is what the official warning ("do not teleport players during
        /// network updates ... delay the teleport by one frame") is about, so no
        /// <c>SendCustomEventDelayedFrames</c> shim is added here; the multi-frame
        /// transfers above already keep the move out of the frame that changed the state.
        /// </para>
        /// </remarks>
        private void TeleportPlayer(Vector3 arrival, Quaternion rotation, string cause)
        {
            VRCPlayerApi player = Networking.LocalPlayer;
            if (player == null)
            {
                Debug.LogWarning("[hub] teleport skipped cause=" + cause
                    + " reason=" + HubLoopMath.ReasonNoLocalPlayer
                    + " (" + HubLoopMath.DescribeReason(
                        HubLoopMath.ReasonNoLocalPlayer) + ")");
                return;
            }

            Vector3 before = player.GetPosition();
            player.TeleportTo(arrival, rotation,
                VRC_SceneDescriptor.SpawnOrientation.AlignPlayerWithSpawnPoint, false);
            // The island the player now stands on is read again a few frames from now.
            if (levelSwitch != null) levelSwitch.NotifyTeleported();
            Debug.Log("[hub] teleport cause=" + cause
                + " from=" + before
                + " arrival=" + arrival);
        }

        // ------------------------------------------------------------------ panel

        private void WriteStatus(int state)
        {
            if (statusText == null) return;

            if (state == StoryRoundController.StateIdle)
            {
                if (LevelCount() == 1)
                {
                    statusText.text = "按开始进入：" + LevelName(0);
                    return;
                }
                statusText.text = "按开始进入关卡（共 " + LevelCount() + " 关）";
                return;
            }
            if (state == StoryRoundController.StateRunning)
            {
                statusText.text = "本局进行中";
                return;
            }
            if (state == StoryRoundController.StatePresenting)
            {
                statusText.text = "结算中";
                return;
            }
            if (state == StoryRoundController.StateResult)
            {
                // The measured number and the stars are the presenter's card, not this
                // line: the same fact printed twice is the second copy section 6 forbids.
                statusText.text = "上一局已结算：" + ActiveLevelLabel() + "，按开始再来一局";
                return;
            }
            statusText.text = "";
        }

        // ------------------------------------------------------------------ small helpers

        private int LevelCount()
        {
            if (levelEntries == null) return 0;
            return levelEntries.Length;
        }

        private Transform LevelEntry(int levelIndex)
        {
            if (levelEntries == null) return null;
            if (levelIndex < 0) return null;
            if (levelIndex >= levelEntries.Length) return null;
            return levelEntries[levelIndex];
        }

        /// <summary>The display name of level <paramref name="levelIndex"/> (never empty).</summary>
        public string GetLevelName(int levelIndex)
        {
            return LevelName(levelIndex);
        }

        private string LevelName(int levelIndex)
        {
            if (levelNames == null) return "level-" + levelIndex;
            if (levelIndex < 0) return "level-" + levelIndex;
            if (levelIndex >= levelNames.Length) return "level-" + levelIndex;
            if (levelNames[levelIndex] == null) return "level-" + levelIndex;
            if (levelNames[levelIndex].Length == 0) return "level-" + levelIndex;
            return levelNames[levelIndex];
        }

        private string ActiveLevelLabel()
        {
            if (activeLevelIndex >= 0) return LevelName(activeLevelIndex);
            return controller.GetLevelId();
        }

        private string StateText()
        {
            if (controller == null) return "none";
            return "" + controller.GetState();
        }
    }
}
