using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCKatamari.BallMotor;
using VRCKatamari.Pickup;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The local player's half of the shared ledger (VERSUS_MODE B4): it lets the ball predict absorptions at once,
    /// tells the owner about them, and makes the ball and the field agree with what the owner confirmed. It owns no
    /// synced state; it reads <see cref="VersusLedger"/> and drives the local motor and pickup host.
    /// </summary>
    /// <remarks>
    /// <para>
    /// While the local player is in a round the motor runs in predict mode (<see cref="KatamariBallMotor.SetPredictMode"/>):
    /// an absorption attaches the prop and grows the ball at once, skips the motor's own single-player ledger and
    /// leaves (prop, gain) in an outgoing ring. Each ring entry becomes a pending claim; the pending claims go to the owner in
    /// batches of at most 8 every 0.25 s (<see cref="VersusPredictMath"/>), and again after 1 s, or at once when the owner
    /// changed, until the ownership table answers: the row is mine (confirmed), someone else's (refused: the prop comes
    /// off the ball, <see cref="PickupFieldHost.UndoAttach"/>) or still free (not answered yet).
    /// </para>
    /// <para>
    /// The ball's size is the confirmed growth plus the pending gains, and the motor is told only when that differs from
    /// what it shows (<see cref="KatamariBallMotor.SetVersusGrowthMm3"/>): a refused claim shrinks the ball by its gain, a hop
    /// of the owner shrinks it by the confirmed amount, a confirmed claim changes nothing. Props that other players
    /// took (the table says so) are hidden in the local field, for players, spectators and late joiners alike
    /// (<see cref="PickupFieldHost.MarkTakenByOther"/>).
    /// </para>
    /// <para>
    /// Banking. A ball inside the lit zone, with a hop left in its confirmed size, sends a hop request every half second,
    /// one in flight at a time (it is sent again after 1 s, and at once when the owner changed); the score and the
    /// smaller ball arrive through the synced state. Dashes are counted here (a dash starting) and ride on the requests
    /// as a running total.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusLedgerClient : UdonSharpBehaviour
    {
        [Header("Wiring (written by the assembler)")]
        [SerializeField] private VersusLedger ledger;
        [SerializeField] private VersusMatch match;
        [SerializeField] private VersusLocalFlow flow;
        [SerializeField] private KatamariBallMotor motor;
        [Tooltip("The pickup host of every map row of the arbiter, in the same order.")]
        [SerializeField] private PickupFieldHost[] mapPickupHosts;

        [Header("Tuning")]
        [SerializeField] private float claimBatchSeconds = 0.25f;
        [SerializeField] private float resendSeconds = 1f;
        [Tooltip("A ball centre this near a zone marker horizontally banks.")]
        [SerializeField] private float anchorRadiusM = 3f;
        [Tooltip("...and at most this far above it.")]
        [SerializeField] private float anchorHeightM = 4f;
        [SerializeField] private float logIntervalSeconds = 5f;

        // ---- the local round ----
        private bool wasActive;
        private int lastGeneration = -1;
        private int lastEpoch = -1;
        private int outCursor;

        // ---- pending claims ----
        private int[] claims = new int[VersusPredictMath.PendingCapacity];
        private long[] gains = new long[VersusPredictMath.PendingCapacity];
        private float[] sentAt = new float[VersusPredictMath.PendingCapacity];
        private int pendingCount;
        private int[] batch = new int[VersusLedgerMath.ClaimBatchMax];
        private int[] refusedRows = new int[VersusPredictMath.PendingCapacity];
        private float nextBatchAt;
        private int batchId;
        private bool pendingCleared;

        // ---- the table as applied to the local field ----
        private byte[] applied = new byte[VersusLedgerMath.MaxRows];
        private int lastTableVersion = -1;
        private int lastViewVersion = -1;
        private PickupFieldHost lastHost;
        private int lastSettledVersion = -1;
        private bool forceReconcile;
        // The level entry resets the local field some time after the round's go time; the taken props are hidden again then.
        private int reapplyLeft;
        private float reapplyAt;

        // ---- banking ----
        private int hopInFlight;
        private int hopAnchor = -1;
        private int hopLastUsed;
        private float hopLastSentAt = -999f;
        private float hopNextAt;
        private bool lastDashing;
        private int dashCount;

        // ---- statistics ----
        private float nextLog;
        private int predicted;
        private int unknownRows;
        private int listFull;
        private int lostFromRing;
        private int sentBatches;
        private int sentClaims;
        private int ownerChanges;
        private int confirmed;
        private int refused;
        private int stale;
        private int undone;
        private int reconciles;
        private int hopsSent;
        private int hopsResent;
        private int tookByOthers;

        private void Update()
        {
            if (match == null || ledger == null || flow == null || motor == null) return;
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;

            int phase = match.GetPhase();
            int cell = match.RosterIndexOf(me.playerId);
            bool active = flow.IsInRound() && cell >= 0;
            if (active != wasActive)
            {
                wasActive = active;
                if (active) EnterRound();
                else LeaveRound();
            }

            int generation = VersusLedgerMath.GenerationOf(match.GetStartTime());
            if (generation != lastGeneration)
            {
                lastGeneration = generation;
                StartRoundState();
            }

            bool current = ledger.IsCurrent() && !ledger.IsGap();
            PickupFieldHost host = CurrentHost();
            if (host != lastHost)
            {
                lastHost = host;
                lastTableVersion = -1;
            }

            // A field reset at the local level entry brings the taken props back: hide them again, twice.
            if (reapplyLeft > 0 && Time.time >= reapplyAt)
            {
                reapplyLeft = reapplyLeft - 1;
                reapplyAt = Time.time + 1.5f;
                for (int i = 0; i < applied.Length; i++) applied[i] = 0;
                lastTableVersion = -1;
            }

            // The props other players took go out of the local field (players, spectators, late joiners).
            if (current && host != null && ledger.GetTableVersion() != lastTableVersion)
            {
                if (ApplyTaken(host, cell)) lastTableVersion = ledger.GetTableVersion();
            }

            if (!active)
            {
                LogWindow(false);
                return;
            }

            if (phase != VersusMatchMath.PhasePlaying)
            {
                // The round is over (or has not begun): nothing is claimed any more. What the ball shows stays.
                if (!pendingCleared)
                {
                    pendingCleared = true;
                    pendingCount = 0;
                }
                outCursor = motor.GetPredictedOutCount();
                LogWindow(true);
                return;
            }
            pendingCleared = false;

            int epoch = match.GetEpoch();
            if (epoch != lastEpoch)
            {
                if (lastEpoch >= 0)
                {
                    ownerChanges = ownerChanges + 1;
                    VersusPredictMath.MarkAllUnsent(sentAt, pendingCount);
                    hopLastSentAt = -999f;
                }
                lastEpoch = epoch;
            }

            // Predictions are listed whatever the ledger's state; the rest waits until the ledger's state is the round's.
            PollPredictions(host, generation);
            if (!current)
            {
                LogWindow(true);
                return;
            }
            SettleClaims(host, cell, generation);
            Reconcile(cell);
            SendClaims();
            Dashes();
            Banking(cell);
            LogWindow(true);
        }

        // ------------------------------------------------------------------ entering and leaving

        private void EnterRound()
        {
            motor.SetPredictMode(true);
            outCursor = motor.GetPredictedOutCount();
            pendingCount = 0;
            lastDashing = motor.IsDashing();
            forceReconcile = true;
            nextBatchAt = 0f;
            reapplyLeft = 2;
            reapplyAt = Time.time + 0.5f;
            Debug.Log("[versus-ledger] CLIENT enters the round: predict mode on");
        }

        private void LeaveRound()
        {
            motor.SetPredictMode(false);
            pendingCount = 0;
            Debug.Log("[versus-ledger] CLIENT leaves the round: predict mode off");
        }

        // A new round: everything the client remembers about the last one goes.
        private void StartRoundState()
        {
            pendingCount = 0;
            for (int i = 0; i < applied.Length; i++) applied[i] = 0;
            lastTableVersion = -1;
            lastViewVersion = -1;
            lastSettledVersion = -1;
            hopInFlight = 0;
            hopAnchor = -1;
            hopLastUsed = 0;
            hopLastSentAt = -999f;
            hopNextAt = 0f;
            dashCount = 0;
            forceReconcile = true;
            pendingCleared = false;
        }

        /// <summary>
        /// A spectator opens the view: the local copy of the map's field goes back to the start of a round (what
        /// the last round left hidden comes back), and the props other players took are hidden again from the
        /// table. A client that is in the round resets its field when it enters the level instead, so this does
        /// nothing for it. Returns false when the field is not usable yet (its island is off).
        /// </summary>
        public bool PrepareSpectatorField()
        {
            if (flow != null && flow.IsInRound()) return false;
            PickupFieldHost host = CurrentHost();
            if (host == null || !host.gameObject.activeInHierarchy) return false;
            host.ResetField();
            for (int i = 0; i < applied.Length; i++) applied[i] = 0;
            lastTableVersion = -1;
            Debug.Log("[versus-ledger] CLIENT prepares the spectator field: reset, taken props are hidden again");
            return true;
        }

        private PickupFieldHost CurrentHost()
        {
            if (mapPickupHosts == null) return null;
            int map = match.GetMapIndex();
            if (map < 0 || map >= mapPickupHosts.Length) return null;
            return mapPickupHosts[map];
        }

        // ------------------------------------------------------------------ the field

        // Hides the props the table gives to somebody else. Returns false when the host cannot be used yet (its island is
        // off or it has not started): the next frame tries again.
        private bool ApplyTaken(PickupFieldHost host, int cell)
        {
            if (!host.gameObject.activeInHierarchy || host.GetPropCount() <= 0) return false;
            int rows = ledger.GetRowCount();
            if (rows > applied.Length) rows = applied.Length;
            for (int row = 0; row < rows; row++)
            {
                int owner = ledger.GetRowOwner(row);
                if (owner == 0 || owner == cell + 1 || applied[row] != 0) continue;
                if (host.MarkTakenByOther(row))
                {
                    applied[row] = 1;
                    tookByOthers = tookByOthers + 1;
                }
                else if (!host.IsPropAttached(row)) applied[row] = 1;
            }
            return true;
        }

        // ------------------------------------------------------------------ predictions and claims

        // New absorptions of the motor become pending claims.
        private void PollPredictions(PickupFieldHost host, int generation)
        {
            int total = motor.GetPredictedOutCount();
            int capacity = motor.GetPredictedOutCapacity();
            if (total - outCursor > capacity)
            {
                lostFromRing = lostFromRing + (total - outCursor - capacity);
                outCursor = total - capacity;
            }
            while (outCursor < total)
            {
                string itemId = motor.GetPredictedOutItemId(outCursor);
                long gain = motor.GetPredictedOutGainMm3(outCursor);
                outCursor = outCursor + 1;
                predicted = predicted + 1;
                int row = host != null ? host.GetPropRowOf(itemId) : -1;
                if (row < 0 || itemId.Length == 0)
                {
                    unknownRows = unknownRows + 1;
                    continue;
                }
                if (!VersusPredictMath.Add(claims, gains, sentAt, ref pendingCount, VersusLedgerMath.PackClaim(row, generation), gain))
                    listFull = listFull + 1;
            }
        }

        // Settles the pending claims against the ownership table; a refused one comes off the ball.
        private void SettleClaims(PickupFieldHost host, int cell, int generation)
        {
            if (pendingCount == 0 || ledger.GetTableVersion() == lastSettledVersion) return;
            lastSettledVersion = ledger.GetTableVersion();
            int confirmedNow;
            int refusedNow;
            int staleNow;
            VersusPredictMath.Settle(claims, gains, sentAt, ref pendingCount, ledger.GetTable(), ledger.GetRowCount(), cell,
                generation, refusedRows, out confirmedNow, out refusedNow, out staleNow);
            confirmed = confirmed + confirmedNow;
            refused = refused + refusedNow;
            stale = stale + staleNow;
            for (int i = 0; i < refusedNow && i < refusedRows.Length; i++)
            {
                if (host != null && host.UndoAttach(refusedRows[i], true)) undone = undone + 1;
            }
            if (refusedNow > 0 || staleNow > 0) forceReconcile = true;
        }

        // The ball shows confirmed growth plus pending gains; the motor hears about it only when that differs.
        private void Reconcile(int cell)
        {
            int version = ledger.GetViewVersion();
            if (!forceReconcile && version == lastViewVersion) return;
            lastViewVersion = version;
            forceReconcile = false;
            long target = VersusPredictMath.TargetGrowth(ledger.GetGrowthMm3(cell),
                VersusPredictMath.PendingGainSum(gains, pendingCount));
            if (target == motor.GetConfirmedVolumeMm3()) return;
            if (motor.SetVersusGrowthMm3(target)) reconciles = reconciles + 1;
        }

        private void SendClaims()
        {
            if (pendingCount == 0 || Time.time < nextBatchAt || Networking.IsClogged) return;
            int count = VersusPredictMath.CollectDue(claims, sentAt, pendingCount, Time.time, resendSeconds, batch);
            if (count == 0) return;
            batchId = batchId + 1;
            nextBatchAt = Time.time + claimBatchSeconds;
            sentBatches = sentBatches + 1;
            sentClaims = sentClaims + count;
            ledger.SubmitAbsorbs(batch, count, batchId, dashCount);
        }

        // ------------------------------------------------------------------ dashes and banking

        private void Dashes()
        {
            bool dashing = motor.IsDashing();
            if (dashing && !lastDashing) dashCount = dashCount + 1;
            lastDashing = dashing;
        }

        private void Banking(int cell)
        {
            int zone = ledger.GetActiveAnchor();
            bool wants = false;
            // Waiting to respawn or protected after it: no banking (the owner refuses it too).
            if (zone >= 0 && ledger.GetHopsLeft(cell) >= 1 && VersusSwallowMath.MayBank(ledger.GetLifeState(cell)))
            {
                Transform marker = ledger.GetAnchorMarker(zone);
                if (marker != null)
                {
                    Vector3 centre = motor.GetCenterWorld();
                    Vector3 at = marker.position;
                    wants = VersusBankMath.InsideZone(centre.x, centre.y, centre.z, at.x, at.y, at.z, anchorRadiusM,
                        anchorHeightM);
                }
            }
            int decided = ledger.GetHopDecided(cell);
            int action = VersusPredictMath.HopAction(hopInFlight, decided, Time.time, hopLastSentAt, hopNextAt,
                resendSeconds, wants);
            if (action == VersusPredictMath.HopActionNone || Networking.IsClogged) return;
            if (action == VersusPredictMath.HopActionSendNew)
            {
                hopLastUsed = VersusPredictMath.NextSequence(decided, hopLastUsed);
                hopInFlight = hopLastUsed;
                hopAnchor = zone;
                hopNextAt = Time.time + VersusBankMath.HopIntervalSeconds;
                hopsSent = hopsSent + 1;
            }
            else hopsResent = hopsResent + 1;
            hopLastSentAt = Time.time;
            ledger.SubmitHop(hopInFlight, hopAnchor, dashCount);
        }

        // ------------------------------------------------------------------ the log line

        private void LogWindow(bool inRound)
        {
            if (Time.time < nextLog) return;
            nextLog = Time.time + logIntervalSeconds;
            if (!inRound && predicted == 0 && tookByOthers == 0) return;
            Debug.Log("[versus-ledger] CLIENT " + logIntervalSeconds + " s window pending=" + pendingCount
                + " predicted=" + predicted + " sent batches=" + sentBatches + " claims=" + sentClaims
                + " owner changes=" + ownerChanges + " confirmed=" + confirmed + " refused=" + refused
                + " undone=" + undone + " stale=" + stale + " unknownRows=" + unknownRows + " listFull=" + listFull
                + " lostFromRing=" + lostFromRing + " reconciles=" + reconciles + " hops sent=" + hopsSent
                + " resent=" + hopsResent + " dashes=" + dashCount + " hidden for others=" + tookByOthers
                + " gap=" + ledger.IsGap());
            predicted = 0;
            unknownRows = 0;
            listFull = 0;
            lostFromRing = 0;
            sentBatches = 0;
            sentClaims = 0;
            ownerChanges = 0;
            confirmed = 0;
            refused = 0;
            stale = 0;
            undone = 0;
            reconciles = 0;
            hopsSent = 0;
            hopsResent = 0;
            tookByOthers = 0;
        }

        // ------------------------------------------------------------------ read-only (acceptance checks)

        public int GetPendingCount() { return pendingCount; }
        public int GetDashCount() { return dashCount; }
        public bool IsActive() { return wasActive; }
    }
}
