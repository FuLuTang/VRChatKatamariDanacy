using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRCKatamari.BallMotor;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// One player's ball as the other players see it (VERSUS_MODE sections 2.0 and 3.3): a Manual-sync object
    /// that the player who rides the ball owns and writes, and that everybody else reads and draws. Eight
    /// of them are built in the scene (<c>VersusBall_0..7</c>); the object of index k belongs to roster cell k
    /// of the round. It carries presentation only; nothing here decides collision, absorption or score.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Writing. At the go time the local flow puts the player into the round; from then on the player takes
    /// ownership of the object of their own roster cell (nobody else claims it, so there is no race), waits
    /// a moment (section 3.4: nothing is written in the gap after <c>SetOwner</c>) and writes from the motor
    /// when <see cref="VersusBallSyncMath.SendReason"/> says so. The payload is
    /// <see cref="VersusBallSyncMath.PayloadBytes"/> bytes: position, velocity, displayed diameter, rolling
    /// rotation, the server clock stamp and a flags byte. A send is skipped while <c>Networking.IsClogged</c>
    /// and tried again on the next frame. When the round ends (or the player is no longer in it) one last
    /// message clears the live flag.
    /// </para>
    /// <para>
    /// Reading. Every message goes into a short buffer stamped with the sender's server time; the ball is drawn
    /// a fixed delay in the past by <see cref="VersusBallInterpMath"/> (interpolated between messages, bounded
    /// extrapolation past the newest one) so it moves evenly whatever the arrival jitter. The ball is the
    /// skin the assembler put under <c>displayRoot</c>; its diameter is the sent one. It is drawn only while
    /// the local player is in the same round (<see cref="VersusBallPoolMath.ShowsRemote"/>), and not while the ledger
    /// has the cell waiting to respawn after being swallowed (B5: the life state is the ledger's, nothing extra is synced
    /// here); while the cell is protected after its respawn a translucent shell (<c>protectHalo</c>) is drawn round it.
    /// The newest message is kept readable whether drawn or not (<see cref="GetLatestPosition"/>): the ledger's owner
    /// judges swallows and picks respawn points from it.
    /// </para>
    /// <para>
    /// Measuring. <see cref="OnPostSerialization"/> counts every outgoing message and its byte count, and the
    /// counters are read by <see cref="VersusBallPool"/> which prints the throttled <c>[versus-sync]</c> line
    /// (the figures that replace the estimates of section 3.3).
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class VersusBallSync : UdonSharpBehaviour
    {
        [Header("Wiring (written by the assembler)")]
        [Tooltip("This object's roster cell, 0..7.")]
        [SerializeField] private int cell;
        [SerializeField] private VersusMatch match;
        [SerializeField] private VersusLocalFlow flow;
        [Tooltip("The local ball's motor: the source of what is sent.")]
        [SerializeField] private KatamariBallMotor motor;
        [Tooltip("The drawn remote ball: switched on only while it shows somebody else's ball.")]
        [SerializeField] private Transform displayRoot;
        [Tooltip("Scaled to the displayed diameter; the skin is its child.")]
        [SerializeField] private Transform coreMesh;
        [Tooltip("The shared ledger: the cell's life state (hidden while it waits to respawn).")]
        [SerializeField] private VersusLedger ledger;
        [Tooltip("The local spectator: a client that is not in the round still draws the remote balls while it watches.")]
        [SerializeField] private VersusSpectate spectate;
        [Tooltip("A translucent shell under displayRoot, shown while the cell is protected after a respawn.")]
        [SerializeField] private Transform protectHalo;
        [Tooltip("The shell's diameter as a multiple of the ball's.")]
        [SerializeField] private float protectHaloScale = 1.15f;

        [Header("Sending (VERSUS_MODE 3.3 defaults)")]
        [SerializeField] private float minIntervalSeconds = VersusBallSyncMath.DefaultMinIntervalSeconds;
        [SerializeField] private float heartbeatSeconds = VersusBallSyncMath.DefaultHeartbeatSeconds;
        [SerializeField] private float positionToleranceM = VersusBallSyncMath.DefaultPositionToleranceM;
        [SerializeField] private float velocityToleranceMps = VersusBallSyncMath.DefaultVelocityToleranceMps;
        [Tooltip("Seconds after taking ownership before the first write (the gap after SetOwner).")]
        [SerializeField] private float ownershipGraceSeconds = 0.1f;

        [Header("Drawing")]
        [Tooltip("How far in the past a remote ball is drawn; it must cover about one and a half sending intervals.")]
        [SerializeField] private float interpolationDelaySeconds = 0.15f;
        [Tooltip("How long past the newest message the ball keeps going before it stands still.")]
        [SerializeField] private float maxExtrapolateSeconds = 0.3f;
        [Tooltip("A jump longer than this between two messages is a respawn: drawn at the new place at once.")]
        [SerializeField] private float snapDistanceM = 8f;
        [SerializeField] private float staleSeconds = VersusBallPoolMath.DefaultStaleSeconds;

        // ---- Synced (the owner writes) ----
        [UdonSynced] private Vector3 syncPosition;
        [UdonSynced] private short syncVelocityX;
        [UdonSynced] private short syncVelocityY;
        [UdonSynced] private short syncVelocityZ;
        [UdonSynced] private ushort syncDiameter;
        [UdonSynced] private int syncRotation;
        [UdonSynced] private int syncStamp;
        [UdonSynced] private byte syncFlags;

        // ---- Owner-local ----
        private float ownerSince = -1f;
        private bool claimPending;
        private float claimTime;
        private bool wasWriting;
        private bool sentBefore;
        private float lastSendTime;
        private Vector3 lastSentPosition;
        private Vector3 lastSentVelocity;
        private int lastSentDiameter;
        private int lastSentFlags;
        private bool writingNow;

        // ---- Reader-local ----
        private float[] samples = new float[VersusBallInterpMath.Capacity * VersusBallInterpMath.Stride];
        private int sampleCount;
        private int baseStamp;
        private float lastReceived = -100f;
        private float[] drawn = new float[VersusBallInterpMath.OutStride];
        private bool showing;
        private int lastMode;
        private float newestVelocityX;
        private float newestVelocityZ;
        private bool wasStale;
        private bool haloOn;

        // ---- Statistics (read and reset by the pool) ----
        private int outMessages;
        private int outBytes;
        private int outMaxBytes;
        private int outFailures;
        private int clogSkips;
        private int[] reasonCounts = new int[7];
        private int inMessages;
        private int frames;
        private int extrapolatedFrames;
        private int heldFrames;
        private int totalOutMessages;
        private int totalOutBytes;

        private void Start()
        {
            if (displayRoot != null) displayRoot.gameObject.SetActive(false);
        }

        private void Update()
        {
            if (match == null || flow == null) return;
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;

            int phase = match.GetPhase();
            int cellId = match.GetRosterId(cell);
            bool inRound = flow.IsInRound();

            if (VersusBallPoolMath.IsMine(cellId, me.playerId))
            {
                UpdateOwnBall(me, phase, cellId, inRound);
                SetShowing(false);
                return;
            }

            // Somebody else's cell (or nobody's): this object is a picture of their ball.
            writingNow = false;
            bool watching = VersusBallPoolMath.WatchesRound(inRound, spectate != null && spectate.IsOpen());
            UpdateRemoteBall(me, phase, cellId, watching);
        }

        // ------------------------------------------------------------------ the local ball: send

        private void UpdateOwnBall(VRCPlayerApi me, int phase, int cellId, bool inRound)
        {
            bool isOwner = Networking.IsOwner(gameObject);
            if (VersusBallPoolMath.NeedsOwnership(cellId, me.playerId, isOwner, inRound))
            {
                ownerSince = -1f;
                if (!claimPending || Time.time - claimTime > 2f)
                {
                    claimPending = true;
                    claimTime = Time.time;
                    Networking.SetOwner(me, gameObject);
                    Debug.Log("[versus-sync] cell=" + cell + " claims its ball object");
                }
                return;
            }
            if (isOwner)
            {
                claimPending = false;
                if (ownerSince < 0f) ownerSince = Time.time;
            }
            else ownerSince = -1f;

            bool settled = isOwner && ownerSince >= 0f && Time.time - ownerSince >= ownershipGraceSeconds;
            bool mayWrite = settled && VersusBallPoolMath.MayWrite(cellId, me.playerId, isOwner, phase, inRound);
            writingNow = mayWrite;

            if (!mayWrite)
            {
                // The next round's first message goes out at once.
                sentBefore = false;
                if (wasWriting && settled)
                {
                    // The round is over for this ball: one last message so nobody keeps drawing it.
                    wasWriting = false;
                    syncFlags = 0;
                    RequestSerialization();
                }
                return;
            }
            if (motor == null) return;
            wasWriting = true;
            Send();
        }

        private void Send()
        {
            Vector3 position = motor.GetCenterWorld();
            Vector3 velocity = motor.GetPlanarVelocity();
            float diameter = 2f * motor.GetCollisionRadiusWorldM();
            int flags = VersusBallSyncMath.FlagLive;
            if (motor.IsDashing()) flags = flags | VersusBallSyncMath.FlagDashing;
            if (motor.IsFalling()) flags = flags | VersusBallSyncMath.FlagFalling;

            float since = Time.time - lastSendTime;
            float error = 0f;
            float velocityChange = 0f;
            if (sentBefore)
            {
                error = VersusBallSyncMath.PredictionErrorM(lastSentPosition.x, lastSentPosition.y, lastSentPosition.z,
                    lastSentVelocity.x, lastSentVelocity.y, lastSentVelocity.z, since,
                    position.x, position.y, position.z);
                velocityChange = VersusBallSyncMath.VelocityChangeMps(lastSentVelocity.x, lastSentVelocity.y,
                    lastSentVelocity.z, velocity.x, velocity.y, velocity.z);
            }
            int quantizedDiameter = VersusBallSyncMath.QuantizeDiameter(diameter);
            int reason = VersusBallSyncMath.SendReason(sentBefore, since, minIntervalSeconds, heartbeatSeconds,
                error, positionToleranceM, velocityChange, velocityToleranceMps,
                sentBefore && quantizedDiameter != lastSentDiameter, sentBefore && flags != lastSentFlags);
            if (reason == VersusBallSyncMath.ReasonNone) return;
            if (Networking.IsClogged)
            {
                // Try again next frame; the reason still holds then.
                clogSkips = clogSkips + 1;
                return;
            }

            Quaternion roll = motor.GetVisualRollRotation();
            syncPosition = position;
            syncVelocityX = VersusBallSyncMath.QuantizeVelocity(velocity.x);
            syncVelocityY = VersusBallSyncMath.QuantizeVelocity(velocity.y);
            syncVelocityZ = VersusBallSyncMath.QuantizeVelocity(velocity.z);
            syncDiameter = VersusBallSyncMath.QuantizeDiameter(diameter);
            syncRotation = VersusBallSyncMath.PackRotation(roll.x, roll.y, roll.z, roll.w);
            syncStamp = Networking.GetServerTimeInMilliseconds();
            syncFlags = (byte)flags;
            RequestSerialization();

            sentBefore = true;
            lastSendTime = Time.time;
            lastSentPosition = position;
            lastSentVelocity = velocity;
            lastSentDiameter = quantizedDiameter;
            lastSentFlags = flags;
            if (reason >= 0 && reason < reasonCounts.Length) reasonCounts[reason] = reasonCounts[reason] + 1;
        }

        public override void OnPostSerialization(SerializationResult result)
        {
            if (!result.success)
            {
                outFailures = outFailures + 1;
                return;
            }
            outMessages = outMessages + 1;
            outBytes = outBytes + result.byteCount;
            totalOutMessages = totalOutMessages + 1;
            totalOutBytes = totalOutBytes + result.byteCount;
            if (result.byteCount > outMaxBytes) outMaxBytes = result.byteCount;
        }

        // ------------------------------------------------------------------ somebody else's ball: read and draw

        public override void OnDeserialization()
        {
            if (Networking.IsOwner(gameObject)) return;
            inMessages = inMessages + 1;
            lastReceived = Time.time;
            wasStale = false;
            if (sampleCount == 0) baseStamp = syncStamp;
            float t = VersusBallSyncMath.ElapsedSeconds(baseStamp, syncStamp);
            float qx;
            float qy;
            float qz;
            float qw;
            VersusBallSyncMath.UnpackRotation(syncRotation, out qx, out qy, out qz, out qw);
            VersusBallInterpMath.Push(samples, ref sampleCount, t, syncPosition.x, syncPosition.y, syncPosition.z,
                VersusBallSyncMath.DequantizeVelocity(syncVelocityX), VersusBallSyncMath.DequantizeVelocity(syncVelocityY),
                VersusBallSyncMath.DequantizeVelocity(syncVelocityZ), VersusBallSyncMath.DequantizeDiameter(syncDiameter),
                qx, qy, qz, qw, syncFlags);
        }

        private void UpdateRemoteBall(VRCPlayerApi me, int phase, int cellId, bool localWatches)
        {
            // Nothing carries over from one round to the next.
            if (phase != VersusMatchMath.PhasePlaying && sampleCount > 0) sampleCount = 0;

            bool hasSamples = sampleCount > 0;
            bool live = false;
            if (hasSamples)
            {
                int newest = (sampleCount - 1) * VersusBallInterpMath.Stride;
                live = ((int)samples[newest + VersusBallInterpMath.Flags] & VersusBallSyncMath.FlagLive) != 0;
                newestVelocityX = samples[newest + VersusBallInterpMath.VX];
                newestVelocityZ = samples[newest + VersusBallInterpMath.VZ];
            }
            // Swallowed and waiting to respawn: not drawn, and the frozen messages of that wait are dropped so the ball
            // reappears at the respawn point instead of gliding there.
            int life = ledger != null ? ledger.GetLifeState(cell) : VersusSwallowMath.LifeActive;
            if (life == VersusSwallowMath.LifeRespawnPending)
            {
                sampleCount = 0;
                SetShowing(false);
                return;
            }

            bool stale = VersusBallPoolMath.IsStale(Time.time, lastReceived, staleSeconds);
            if (hasSamples && stale && !wasStale)
            {
                wasStale = true;
                Debug.Log("[versus-sync] cell=" + cell + " heard nothing for " + staleSeconds + " s; hidden");
            }
            if (!VersusBallPoolMath.ShowsRemote(cellId, me.playerId, phase, localWatches, hasSamples, live, stale))
            {
                SetShowing(false);
                return;
            }

            int nowMs = Networking.GetServerTimeInMilliseconds();
            float renderTime = VersusBallSyncMath.ElapsedSeconds(baseStamp, nowMs) - interpolationDelaySeconds;
            int mode = VersusBallInterpMath.Sample(samples, sampleCount, renderTime, maxExtrapolateSeconds,
                snapDistanceM, drawn);
            if (mode == VersusBallInterpMath.ModeNone)
            {
                SetShowing(false);
                return;
            }
            frames = frames + 1;
            if (mode == VersusBallInterpMath.ModeExtrapolated) extrapolatedFrames = extrapolatedFrames + 1;
            if (mode == VersusBallInterpMath.ModeHeld) heldFrames = heldFrames + 1;
            lastMode = mode;

            SetShowing(true);
            if (displayRoot == null) return;
            displayRoot.position = new Vector3(drawn[VersusBallInterpMath.OutX], drawn[VersusBallInterpMath.OutY],
                drawn[VersusBallInterpMath.OutZ]);
            displayRoot.rotation = new Quaternion(drawn[VersusBallInterpMath.OutQX], drawn[VersusBallInterpMath.OutQY],
                drawn[VersusBallInterpMath.OutQZ], drawn[VersusBallInterpMath.OutQW]);
            float diameter = drawn[VersusBallInterpMath.OutDiameter];
            if (coreMesh != null && diameter > 0f) coreMesh.localScale = Vector3.one * diameter;
            SetHalo(life == VersusSwallowMath.LifeProtected, diameter);
        }

        private void SetHalo(bool on, float diameter)
        {
            if (protectHalo == null) return;
            if (on && diameter > 0f) protectHalo.localScale = Vector3.one * (diameter * protectHaloScale);
            if (haloOn == on) return;
            haloOn = on;
            protectHalo.gameObject.SetActive(on);
        }

        private void SetShowing(bool on)
        {
            if (showing == on) return;
            showing = on;
            if (displayRoot != null) displayRoot.gameObject.SetActive(on);
        }

        // ------------------------------------------------------------------ read-only state

        /// <summary>This object's roster cell.</summary>
        public int GetCell() { return cell; }

        /// <summary>True while the local player is writing this object.</summary>
        public bool IsWriting() { return writingNow; }

        /// <summary>True while this object draws somebody else's ball.</summary>
        public bool IsShowing() { return showing; }

        /// <summary>The drawn ball's centre (valid while <see cref="IsShowing"/>).</summary>
        public Vector3 GetDrawnPosition()
        {
            return new Vector3(drawn[VersusBallInterpMath.OutX], drawn[VersusBallInterpMath.OutY],
                drawn[VersusBallInterpMath.OutZ]);
        }

        /// <summary>The drawn ball's radius in metres.</summary>
        public float GetDrawnRadius() { return 0.5f * drawn[VersusBallInterpMath.OutDiameter]; }

        /// <summary>The newest received planar velocity (x, 0, z).</summary>
        public Vector3 GetNewestVelocity() { return new Vector3(newestVelocityX, 0f, newestVelocityZ); }

        public float GetSecondsSinceReceived() { return Time.time - lastReceived; }

        /// <summary>True when a message of this round is held (drawn or not).</summary>
        public bool HasLatest() { return sampleCount > 0; }

        /// <summary>The newest received centre (valid while <see cref="HasLatest"/>), whether the ball is drawn or not.</summary>
        public Vector3 GetLatestPosition()
        {
            if (sampleCount <= 0) return Vector3.zero;
            int at = (sampleCount - 1) * VersusBallInterpMath.Stride;
            return new Vector3(samples[at + VersusBallInterpMath.PX], samples[at + VersusBallInterpMath.PY],
                samples[at + VersusBallInterpMath.PZ]);
        }

        /// <summary>The newest received radius in metres (half the sent diameter).</summary>
        public float GetLatestRadius()
        {
            if (sampleCount <= 0) return 0f;
            return 0.5f * samples[(sampleCount - 1) * VersusBallInterpMath.Stride + VersusBallInterpMath.Diameter];
        }

        /// <summary>True when the newest message says the ball is in play (the live flag).</summary>
        public bool IsLatestLive()
        {
            if (sampleCount <= 0) return false;
            int flags = (int)samples[(sampleCount - 1) * VersusBallInterpMath.Stride + VersusBallInterpMath.Flags];
            return (flags & VersusBallSyncMath.FlagLive) != 0;
        }

        // Statistics for the [versus-sync] line.
        public int GetOutMessages() { return outMessages; }
        public int GetOutBytes() { return outBytes; }
        public int GetOutMaxBytes() { return outMaxBytes; }
        public int GetOutFailures() { return outFailures; }
        public int GetClogSkips() { return clogSkips; }
        public int GetReasonCount(int reason)
        {
            if (reason < 0 || reason >= reasonCounts.Length) return 0;
            return reasonCounts[reason];
        }
        public int GetInMessages() { return inMessages; }
        public int GetFrames() { return frames; }
        public int GetExtrapolatedFrames() { return extrapolatedFrames; }
        public int GetHeldFrames() { return heldFrames; }
        public int GetTotalOutMessages() { return totalOutMessages; }
        public int GetTotalOutBytes() { return totalOutBytes; }

        /// <summary>Starts a new measuring window (the totals of the round are kept).</summary>
        public void ResetWindow()
        {
            outMessages = 0;
            outBytes = 0;
            outMaxBytes = 0;
            outFailures = 0;
            clogSkips = 0;
            for (int i = 0; i < reasonCounts.Length; i++) reasonCounts[i] = 0;
            inMessages = 0;
            frames = 0;
            extrapolatedFrames = 0;
            heldFrames = 0;
        }
    }
}
