using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;
using VRCKatamari.BallMotor;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The shared ledger of a versus round (VERSUS_MODE B4): the one place that decides which player took which
    /// prop and who banked what. It sits on the round object next to <see cref="VersusMatch"/> and
    /// <see cref="VersusLedgerSnapshot"/>, so the owner of the match is the owner of the ledger; nobody calls
    /// <c>SetOwner</c> on it. Only confirmed values count for the score and the ball's size: everything a player's
    /// own ball shows before that is a prediction that <see cref="VersusLedgerClient"/> corrects.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Requests. A player's client sends two network events to the owner, both on this object: a batch of absorption
    /// claims (<see cref="OwnerAbsorb"/>: up to 8 claims, each <c>row | roundGeneration &lt;&lt; 16</c>) and a bank hop
    /// (<see cref="OwnerHop"/>: a per-cell sequence number and the zone). The owner takes the sender from
    /// <c>NetworkCalling.CallingPlayer</c>, never from the argument (the argument is the stand-in's way in, like
    /// <see cref="VersusMatch.OwnerRequest"/>). The answer is not a reply: the owner changes the synced state and
    /// everybody reads it. Absorption is decided by <see cref="VersusLedgerMath.ResolveClaim"/> (first claim wins, a
    /// repeat of one's own is a no-op), a hop by <see cref="VersusBankMath.DecideHop"/> (a lit zone, half a second
    /// apart, a hop left, a sequence above the decided one).
    /// </para>
    /// <para>
    /// Synced state (Manual, resent as a whole, at most 5 times a second and at once when 24 commits are waiting): per
    /// cell the confirmed growth in mm^3, the score, the decided hop sequence, the objects taken, the largest diameter
    /// and the dashes reported; the ring of the last 32 commits; the round generation, the map and the first lit zone.
    /// The full ownership table goes out in <see cref="VersusLedgerSnapshot"/>. Receivers rebuild the table from
    /// the snapshot and the ring (<see cref="VersusLedgerMath.Reconcile"/>), so a late joiner or a spectator can hide
    /// the props that are gone.
    /// </para>
    /// <para>
    /// Swallows (B5, <see cref="VersusSwallowMath"/>). A player's client that sees its ball touch a smaller one sends
    /// <see cref="OwnerSwallow"/> (the victim's cell and life number) every 0.25 s while the contact lasts; the owner
    /// checks the confirmed diameters and the newest positions it holds (the ball objects' last messages, its own motor
    /// for its own ball) and, on a yes, stamps the victim's cell with the moment, counts the swallow for the attacker
    /// (<c>clumpCounts</c>, the bonus item) and sends at once. The victim keeps its score and its size. After the respawn
    /// delay the owner picks the respawn point (<see cref="VersusSwallowMath.ChooseRespawnSlot"/> among the map's eight
    /// spawn markers) and sends it. The life state (waiting, protected, active) is derived from the stamp and the clock on
    /// every client. A waiting cell's absorption claims and a waiting or protected cell's hops are refused.
    /// </para>
    /// <para>
    /// When the owner leaves VRChat gives the object to another player, who already holds the last synced rows and the
    /// table it merged; it keeps going from there. Whatever the old owner decided but never sent is lost and the
    /// players send it again (the table and <c>hopDecided</c> make a resend safe in both cases).
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class VersusLedger : UdonSharpBehaviour
    {
        [Header("Wiring (written by the assembler)")]
        [SerializeField] private VersusMatch match;
        [SerializeField] private VersusLedgerSnapshot snapshot;
        [Tooltip("Per map row: the first index of its props in rowGainMm3; one entry more than there are maps.")]
        [SerializeField] private int[] mapRowStart;
        [Tooltip("The growth (mm^3) of every prop of every map, one after another: the pickup hosts' propGrowthMm3.")]
        [SerializeField] private long[] rowGainMm3;
        [Tooltip("The bank zone markers of every map, 4 per map row (null = none); a map's zones are the leading non-null ones.")]
        [SerializeField] private Transform[] anchorMarkers;
        [Tooltip("The eight ball objects by roster cell: the newest position of every other player's ball (swallow and respawn checks).")]
        [SerializeField] private VersusBallSync[] balls;
        [Tooltip("The local ball's motor: the owner's own ball.")]
        [SerializeField] private KatamariBallMotor motor;

        [Header("Size model (the ball motor's own values, copied by the assembler)")]
        [SerializeField] private float maxBallDiameterM = 400f;
        [SerializeField] private float collisionToCoreRadiusRatio = 1f;
        [SerializeField] private float semanticDiameterPerCoreDiameter = 1f;

        [Header("Tuning")]
        [Tooltip("The owner sends the synced rows at most this often (an urgent send ignores it).")]
        [SerializeField] private float serializeMinSeconds = 0.2f;
        [SerializeField] private float snapshotSeconds = 5f;
        [SerializeField] private int snapshotEveryCommits = 24;
        [Tooltip("A hop for the zone that went out this long ago still counts (the request was on its way).")]
        [SerializeField] private float hopGraceSeconds = 0.5f;
        [Tooltip("A hop may come this much sooner than the hop interval (network jitter).")]
        [SerializeField] private float hopToleranceSeconds = 0.1f;
        [SerializeField] private float logIntervalSeconds = 5f;

        // ---- Synced (the owner writes) ----
        // The round the rows belong to: its generation plus 0x10000, 0 = no round yet.
        [UdonSynced] private int ledgerRound;
        [UdonSynced] private int ledgerMap;
        [UdonSynced] private int firstAnchor;
        // Commits so far this round, and the last 32 of them (row, cell).
        [UdonSynced] private int commitSeq;
        [UdonSynced] private ushort[] deltaRows = new ushort[32];
        [UdonSynced] private byte[] deltaCells = new byte[32];
        // One entry per roster cell.
        [UdonSynced] private long[] growthMm3 = new long[8];
        [UdonSynced] private int[] scores = new int[8];
        [UdonSynced] private int[] hopDecided = new int[8];
        [UdonSynced] private int[] objectCounts = new int[8];
        [UdonSynced] private int[] maxDiameterMm = new int[8];
        [UdonSynced] private int[] dashCounts = new int[8];
        // Swallows, per cell (B5): the moment of the last swallow (ms after the go time + 1, 0 = never), the times swallowed
        // (the life number a request names), who did it (cell + 1), the respawn point picked after it (slot + 1, 0 = not
        // yet), and the other players this cell swallowed. 32 + 8 + 8 + 8 + 32 B.
        [UdonSynced] private int[] koStamps = new int[8];
        [UdonSynced] private byte[] koCounts = new byte[8];
        [UdonSynced] private byte[] koBy = new byte[8];
        [UdonSynced] private byte[] respawnSlots = new byte[8];
        [UdonSynced] private int[] clumpCounts = new int[8];

        // ---- Local: the table every client keeps (the owner's own is the authoritative one) ----
        private byte[] view = new byte[1024];
        private int appliedSeq;
        private int viewRound;
        private bool gap;
        private int viewVersion;
        // Counts up only when the ownership table changed (a commit, a new round, a snapshot installed).
        private int tableVersion;

        // ---- Owner-local ----
        private bool dirty;
        private float nextSerialize;
        private int lastSerializedSeq;
        private int snapshotSeqSent;
        private float lastSnapshotAt;
        private bool snapshotDirty;
        private double[] lastHopTime = new double[8];
        private bool hopTimesReady;

        // Round numbers derived from the map, cached per map.
        private int cachedMap = -1;
        private long cachedStartVolumeMm3;
        private float cachedStartDiameterM;

        // ---- Statistics of the owner's side (the [versus-ledger] line) ----
        private float nextLog;
        private int absorbBatches;
        private int[] claimResults = new int[7];
        private int[] hopVerdicts = new int[8];
        private int outMessages;
        private int outBytes;
        private int outMaxBytes;
        private int outFailures;
        private int urgentSends;
        private int[] swallowVerdicts = new int[VersusSwallowMath.VerdictCount];
        private int hopShielded;
        private int respawnsPicked;

        // Owner-local scratch of the swallow and respawn checks (no allocation per request).
        private float probeX;
        private float probeY;
        private float probeZ;
        private float probeRadius;
        private float[] spotX = new float[VersusSpawnMath.SlotCount];
        private float[] spotY = new float[VersusSpawnMath.SlotCount];
        private float[] spotZ = new float[VersusSpawnMath.SlotCount];
        private bool[] spotValid = new bool[VersusSpawnMath.SlotCount];
        private float[] otherX = new float[8];
        private float[] otherY = new float[8];
        private float[] otherZ = new float[8];
        private float[] otherRadius = new float[8];

        private void Start()
        {
            for (int i = 0; i < lastHopTime.Length; i++) lastHopTime[i] = -1.0;
            hopTimesReady = true;
        }

        // ------------------------------------------------------------------ owner loop

        private void Update()
        {
            if (!Networking.IsOwner(gameObject)) return;
            float now = Time.time;
            if (ledgerRound != 0 && match != null && match.GetPhase() == VersusMatchMath.PhasePlaying && IsCurrent())
                CheckRespawns();
            if (dirty && now >= nextSerialize && !Networking.IsClogged) SerializeNow(false);
            if (snapshot != null && ledgerRound != 0)
            {
                if (snapshotDirty || VersusLedgerMath.NeedsSnapshot(commitSeq, snapshotSeqSent, now - lastSnapshotAt,
                    snapshotEveryCommits, snapshotSeconds))
                {
                    PublishSnapshot();
                    if (dirty && !Networking.IsClogged) SerializeNow(false);
                }
            }
            if (now >= nextLog)
            {
                nextLog = now + logIntervalSeconds;
                LogOwnerWindow();
            }
        }

        private void SerializeNow(bool urgent)
        {
            RequestSerialization();
            dirty = false;
            nextSerialize = Time.time + serializeMinSeconds;
            lastSerializedSeq = commitSeq;
            if (urgent) urgentSends = urgentSends + 1;
        }

        private void PublishSnapshot()
        {
            snapshot.Publish(view, RowCount(), commitSeq, ledgerRound);
            snapshotSeqSent = commitSeq;
            lastSnapshotAt = Time.time;
            snapshotDirty = false;
        }

        // ------------------------------------------------------------------ the round

        /// <summary>
        /// Owner only (the arbiter calls it when it locks the roster): clears the ledger for a new round of the given map.
        /// </summary>
        public void BeginRound(double startTime, int map)
        {
            if (!Networking.IsOwner(gameObject)) return;
            ledgerRound = VersusLedgerMath.GenerationOf(startTime) + 0x10000;
            ledgerMap = map;
            int anchors = AnchorCountOf(map);
            firstAnchor = anchors > 0 ? VersusMatchMath.DrawIndex(Networking.GetServerTimeInMilliseconds() / 8, anchors) : 0;
            commitSeq = 0;
            for (int i = 0; i < deltaRows.Length; i++)
            {
                deltaRows[i] = 0;
                deltaCells[i] = 0;
            }
            for (int cell = 0; cell < 8; cell++)
            {
                growthMm3[cell] = 0L;
                scores[cell] = 0;
                hopDecided[cell] = 0;
                objectCounts[cell] = 0;
                maxDiameterMm[cell] = 0;
                dashCounts[cell] = 0;
                koStamps[cell] = 0;
                koCounts[cell] = 0;
                koBy[cell] = 0;
                respawnSlots[cell] = 0;
                clumpCounts[cell] = 0;
                lastHopTime[cell] = -1.0;
            }
            VersusLedgerMath.ClearTable(view, ref appliedSeq);
            viewRound = ledgerRound;
            gap = false;
            EnsureRoundCache();
            lastSerializedSeq = 0;
            snapshotSeqSent = 0;
            viewVersion = viewVersion + 1;
            tableVersion = tableVersion + 1;
            PublishSnapshot();
            SerializeNow(true);
            Debug.Log("[versus-ledger] round begins generation=" + (ledgerRound & 0xFFFF) + " map=" + map
                + " rows=" + RowCount() + " zones=" + anchors + " firstZone=" + firstAnchor + " startD="
                + cachedStartDiameterM + " m");
        }

        private void EnsureRoundCache()
        {
            if (cachedMap == ledgerMap && cachedStartDiameterM > 0f) return;
            cachedMap = ledgerMap;
            cachedStartDiameterM = match != null ? match.GetMapDiameterM(ledgerMap) : 0f;
            long volume;
            if (cachedStartDiameterM > 0f
                && VersusBankMath.TryStartVolumeMm3(cachedStartDiameterM, semanticDiameterPerCoreDiameter, out volume))
                cachedStartVolumeMm3 = volume;
            else cachedStartVolumeMm3 = 0L;
        }

        // ------------------------------------------------------------------ requests

        /// <summary>
        /// A client's absorption claims. The local player calls this; the owner applies it at once, any other client sends
        /// it as one network event (<see cref="OwnerAbsorb"/>).
        /// </summary>
        public void SubmitAbsorbs(int[] claims, int count, int batch, int dashes)
        {
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me) || claims == null || count < 1) return;
            if (count > VersusLedgerMath.ClaimBatchMax) count = VersusLedgerMath.ClaimBatchMax;
            int[] sent = new int[count];
            for (int i = 0; i < count; i++) sent[i] = claims[i];
            if (Networking.IsOwner(gameObject))
            {
                ProcessAbsorb(me.playerId, sent, dashes);
                return;
            }
            SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(OwnerAbsorb), me.playerId, sent, batch, dashes);
        }

        /// <summary>A client's bank hop request; same routing as <see cref="SubmitAbsorbs"/>.</summary>
        public void SubmitHop(int sequence, int anchor, int dashes)
        {
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;
            if (Networking.IsOwner(gameObject))
            {
                ProcessHop(me.playerId, sequence, anchor, dashes);
                return;
            }
            SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(OwnerHop), me.playerId, sequence, anchor, dashes);
        }

        /// <summary>
        /// The local player's ball touched the ball of roster cell <paramref name="victimCell"/>: ask the owner to decide a
        /// swallow. <paramref name="victimLife"/> is the victim's life number as this client sees it (<see cref="GetKoCount"/>).
        /// Same routing as <see cref="SubmitAbsorbs"/>.
        /// </summary>
        public void SubmitSwallow(int victimCell, int victimLife)
        {
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;
            if (Networking.IsOwner(gameObject))
            {
                ProcessSwallow(me.playerId, victimCell, victimLife);
                return;
            }
            SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(OwnerSwallow), me.playerId, victimCell, victimLife);
        }

        /// <summary>
        /// Owner side of an absorption batch; public only so the network event can reach it. The parameter names are the
        /// Udon variable names a stand-in sets (see the acceptance list).
        /// </summary>
        [NetworkCallable(10)]
        public void OwnerAbsorb(int absorbPlayerId, int[] absorbClaims, int absorbBatch, int absorbDashes)
        {
            if (!Networking.IsOwner(gameObject)) return;
            ProcessAbsorb(SenderOf(absorbPlayerId), absorbClaims, absorbDashes);
        }

        /// <summary>Owner side of a hop request (same naming rule as <see cref="OwnerAbsorb"/>).</summary>
        [NetworkCallable(10)]
        public void OwnerHop(int hopPlayerId, int hopSequence, int hopAnchor, int hopDashes)
        {
            if (!Networking.IsOwner(gameObject)) return;
            ProcessHop(SenderOf(hopPlayerId), hopSequence, hopAnchor, hopDashes);
        }

        /// <summary>Owner side of a swallow request (same naming rule as <see cref="OwnerAbsorb"/>).</summary>
        [NetworkCallable(10)]
        public void OwnerSwallow(int swallowPlayerId, int swallowVictimCell, int swallowVictimLife)
        {
            if (!Networking.IsOwner(gameObject)) return;
            ProcessSwallow(SenderOf(swallowPlayerId), swallowVictimCell, swallowVictimLife);
        }

        private int SenderOf(int argumentId)
        {
            int sender = argumentId;
            if (NetworkCalling.InNetworkCall)
            {
                VRCPlayerApi caller = NetworkCalling.CallingPlayer;
                if (Utilities.IsValid(caller)) sender = caller.playerId;
            }
            return sender;
        }

        private bool IsOpen(double now)
        {
            if (ledgerRound == 0 || match == null) return false;
            if (match.GetPhase() != VersusMatchMath.PhasePlaying) return false;
            double start = match.GetStartTime();
            if (VersusLedgerMath.GenerationOf(start) != (ledgerRound & 0xFFFF)) return false;
            return now < VersusMatchMath.PlayEnd(start);
        }

        private void ProcessAbsorb(int playerId, int[] claims, int dashes)
        {
            if (claims == null || match == null) return;
            absorbBatches = absorbBatches + 1;
            int cell = match.RosterIndexOf(playerId);
            double now = Networking.GetServerTimeInSeconds();
            bool open = IsOpen(now);
            int generation = ledgerRound & 0xFFFF;
            int rows = RowCount();
            int count = claims.Length > VersusLedgerMath.ClaimBatchMax ? VersusLedgerMath.ClaimBatchMax : claims.Length;
            bool changed = false;
            bool confirmed = false;
            EnsureRoundCache();
            // A ball waiting to respawn takes nothing; the claim stays pending on its client and is sent again.
            bool cellActive = cell >= 0 && cell < 8 && VersusSwallowMath.MayAbsorb(LifeOf(cell, now));
            for (int i = 0; i < count; i++)
            {
                int result = VersusLedgerMath.ResolveClaim(view, rows, cell, cellActive, open, generation, claims[i]);
                claimResults[result] = claimResults[result] + 1;
                if (result == VersusLedgerMath.ClaimAlreadyMine) confirmed = true;
                if (result != VersusLedgerMath.ClaimAccepted) continue;
                confirmed = true;
                int row = VersusLedgerMath.ClaimRow(claims[i]);
                growthMm3[cell] = VersusPredictMath.TargetGrowth(growthMm3[cell], GainOf(row));
                objectCounts[cell] = objectCounts[cell] + 1;
                VersusLedgerMath.AppendDelta(deltaRows, deltaCells, ref commitSeq, row, cell);
                NoteDiameter(cell);
                changed = true;
                tableVersion = tableVersion + 1;
            }
            // The dash total rides on a batch that was confirmed only (a refused batch counts for nothing).
            if (cell >= 0 && open && MergeDashes(cell, dashes, confirmed)) changed = true;
            if (!changed) return;
            viewVersion = viewVersion + 1;
            dirty = true;
            // The ring holds 32 commits; a receiver that heard the last send needs every commit since it.
            if (commitSeq - lastSerializedSeq >= 24 && !Networking.IsClogged) SerializeNow(true);
        }

        private void ProcessHop(int playerId, int sequence, int anchor, int dashes)
        {
            if (match == null) return;
            int cell = match.RosterIndexOf(playerId);
            double now = Networking.GetServerTimeInSeconds();
            bool open = IsOpen(now);
            EnsureRoundCache();
            if (!hopTimesReady)
            {
                for (int i = 0; i < lastHopTime.Length; i++) lastHopTime[i] = -1.0;
                hopTimesReady = true;
            }
            if (cell < 0 || cell >= 8)
            {
                hopVerdicts[VersusBankMath.DecisionBadCell] = hopVerdicts[VersusBankMath.DecisionBadCell] + 1;
                return;
            }
            // Waiting to respawn or protected: no banking. A new sequence is decided (refused) so the client stops it.
            if (open && !VersusSwallowMath.MayBank(LifeOf(cell, now)))
            {
                hopShielded = hopShielded + 1;
                if (VersusBankMath.IsNewSequence(hopDecided[cell], sequence))
                {
                    hopDecided[cell] = sequence;
                    viewVersion = viewVersion + 1;
                    dirty = true;
                }
                return;
            }
            long next;
            float before;
            float after;
            int verdict = VersusBankMath.DecideHop(open, true, hopDecided[cell], sequence, anchor, now,
                VersusMatchMath.GoAt(match.GetStartTime()), firstAnchor, AnchorCountOf(ledgerMap), hopGraceSeconds,
                lastHopTime[cell], hopToleranceSeconds, cachedStartVolumeMm3, growthMm3[cell], cachedStartDiameterM,
                maxBallDiameterM, collisionToCoreRadiusRatio, semanticDiameterPerCoreDiameter,
                out next, out before, out after);
            hopVerdicts[verdict] = hopVerdicts[verdict] + 1;
            if (verdict == VersusBankMath.DecisionClosed || verdict == VersusBankMath.DecisionBadCell
                || verdict == VersusBankMath.DecisionDuplicate) return;

            // Decided, accepted or not: the client stops sending this sequence.
            hopDecided[cell] = sequence;
            if (verdict == VersusBankMath.DecisionAccepted)
            {
                growthMm3[cell] = next;
                scores[cell] = scores[cell] + VersusBankMath.HopPoints;
                lastHopTime[cell] = now;
                Debug.Log("[versus-ledger] hop cell=" + cell + " seq=" + sequence + " zone=" + anchor + " diameter "
                    + before + " -> " + after + " m score=" + scores[cell]);
            }
            // The dash total rides on an accepted hop only.
            MergeDashes(cell, dashes, verdict == VersusBankMath.DecisionAccepted);
            viewVersion = viewVersion + 1;
            dirty = true;
        }

        private void ProcessSwallow(int playerId, int victimCell, int victimLife)
        {
            if (match == null) return;
            double now = Networking.GetServerTimeInSeconds();
            bool open = IsOpen(now);
            EnsureRoundCache();
            int attacker = match.RosterIndexOf(playerId);
            bool victimInRange = victimCell >= 0 && victimCell < 8;
            int victimId = victimInRange ? match.GetRosterId(victimCell) : 0;
            bool attackerInRange = attacker >= 0 && attacker < 8;
            int attackerLife = attackerInRange ? LifeOf(attacker, now) : VersusSwallowMath.LifeActive;
            int victimLifeState = victimInRange ? LifeOf(victimCell, now) : VersusSwallowMath.LifeActive;
            float attackerD = attackerInRange ? GetConfirmedDiameterM(attacker) : 0f;
            float victimD = victimInRange ? GetConfirmedDiameterM(victimCell) : 0f;

            bool known = false;
            bool contact = false;
            float distance = -1f;
            float reach = 0f;
            if (attackerInRange && victimInRange && victimId > 0 && ProbeBall(attacker))
            {
                float ax = probeX;
                float ay = probeY;
                float az = probeZ;
                float ar = probeRadius;
                if (ProbeBall(victimCell))
                {
                    known = true;
                    contact = VersusSwallowMath.InContact(ax, ay, az, ar, probeX, probeY, probeZ, probeRadius);
                    float dx = ax - probeX;
                    float dy = ay - probeY;
                    float dz = az - probeZ;
                    distance = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                    reach = VersusSwallowMath.ContactReachM(ar, probeRadius);
                }
            }
            int koCount = victimInRange ? koCounts[victimCell] : 0;
            int verdict = VersusSwallowMath.DecideSwallow(open, attacker, victimCell, victimId, victimLife, koCount,
                attackerLife, victimLifeState, attackerD, victimD, known, contact);
            swallowVerdicts[verdict] = swallowVerdicts[verdict] + 1;
            if (verdict != VersusSwallowMath.SwallowAccepted) return;

            double go = VersusMatchMath.GoAt(match.GetStartTime());
            koStamps[victimCell] = VersusSwallowMath.KoStamp(now, go);
            koCounts[victimCell] = (byte)((koCount + 1) & 0xFF);
            koBy[victimCell] = (byte)(attacker + 1);
            respawnSlots[victimCell] = 0;
            clumpCounts[attacker] = clumpCounts[attacker] + 1;
            // The attacker's share is 0 (VersusSwallowMath.AttackerSharePercent); the victim keeps its growth and score.
            long gain = VersusSwallowMath.AttackerGainMm3(growthMm3[victimCell]);
            if (gain > 0L)
            {
                growthMm3[attacker] = VersusPredictMath.TargetGrowth(growthMm3[attacker], gain);
                NoteDiameter(attacker);
            }
            viewVersion = viewVersion + 1;
            dirty = true;
            if (!Networking.IsClogged) SerializeNow(true);
            else nextSerialize = 0f;
            Debug.Log("[versus-swallow] KO attacker cell=" + attacker + " (" + attackerD + " m) victim cell=" + victimCell
                + " (" + victimD + " m) ratio=" + (victimD > 0f ? attackerD / victimD : 0f) + " distance=" + distance
                + " reach=" + reach + " life=" + koCounts[victimCell] + " clumps=" + clumpCounts[attacker]);
        }

        // The owner picks the respawn point of every cell whose delay is over.
        private void CheckRespawns()
        {
            double now = Networking.GetServerTimeInSeconds();
            double go = VersusMatchMath.GoAt(match.GetStartTime());
            for (int cell = 0; cell < 8; cell++)
            {
                if (!VersusSwallowMath.RespawnDue(koStamps[cell], respawnSlots[cell] != 0, now, go)) continue;
                int slot = PickRespawnSlot(cell, now);
                // No marker at all cannot happen on a playable map; slot 0 then still ends the wait.
                if (slot < 0) slot = 0;
                respawnSlots[cell] = (byte)(slot + 1);
                respawnsPicked = respawnsPicked + 1;
                viewVersion = viewVersion + 1;
                dirty = true;
                if (!Networking.IsClogged) SerializeNow(true);
                else nextSerialize = 0f;
                Debug.Log("[versus-swallow] respawn cell=" + cell + " slot=" + slot + " life=" + koCounts[cell]);
            }
        }

        private int PickRespawnSlot(int cell, double now)
        {
            for (int s = 0; s < VersusSpawnMath.SlotCount; s++)
            {
                Transform marker = match.GetSpawnMarker(s);
                spotValid[s] = marker != null;
                if (marker == null) continue;
                Vector3 at = marker.position;
                spotX[s] = at.x;
                spotY[s] = at.y;
                spotZ[s] = at.z;
            }
            float ownRadius = ProbeBall(cell) ? probeRadius : 0.5f * GetConfirmedDiameterM(cell);
            int others = 0;
            for (int other = 0; other < 8; other++)
            {
                if (other == cell || match.GetRosterId(other) <= 0) continue;
                if (LifeOf(other, now) == VersusSwallowMath.LifeRespawnPending) continue;
                if (!ProbeBall(other)) continue;
                otherX[others] = probeX;
                otherY[others] = probeY;
                otherZ[others] = probeZ;
                otherRadius[others] = probeRadius;
                others = others + 1;
            }
            return VersusSwallowMath.ChooseRespawnSlot(spotX, spotY, spotZ, spotValid, VersusSpawnMath.SlotCount, otherX,
                otherY, otherZ, otherRadius, others, ownRadius, VersusSwallowMath.SpawnClearanceM);
        }

        // The newest position and radius the owner holds for a cell's ball (into probeX/Y/Z/Radius): its own motor for the
        // owner's own ball, else the ball object's last message (live and not older than StalePositionSeconds).
        private bool ProbeBall(int cell)
        {
            int id = match.GetRosterId(cell);
            if (id <= 0) return false;
            VRCPlayerApi me = Networking.LocalPlayer;
            if (Utilities.IsValid(me) && me.playerId == id)
            {
                if (motor == null) return false;
                Vector3 own = motor.GetCenterWorld();
                probeX = own.x;
                probeY = own.y;
                probeZ = own.z;
                probeRadius = motor.GetCollisionRadiusWorldM();
                return probeRadius > 0f;
            }
            if (balls == null || cell >= balls.Length || balls[cell] == null) return false;
            VersusBallSync ball = balls[cell];
            if (!ball.HasLatest() || !ball.IsLatestLive()) return false;
            if (ball.GetSecondsSinceReceived() > VersusSwallowMath.StalePositionSeconds) return false;
            Vector3 at = ball.GetLatestPosition();
            probeX = at.x;
            probeY = at.y;
            probeZ = at.z;
            probeRadius = ball.GetLatestRadius();
            return probeRadius > 0f;
        }

        private int LifeOf(int cell, double now)
        {
            if (match == null) return VersusSwallowMath.LifeActive;
            return VersusSwallowMath.LifeState(koStamps[cell], respawnSlots[cell] != 0, now,
                VersusMatchMath.GoAt(match.GetStartTime()));
        }

        private bool MergeDashes(int cell, int dashes, bool confirmed)
        {
            int merged = VersusLedgerMath.MergeDashes(dashCounts[cell], dashes, confirmed);
            if (merged == dashCounts[cell]) return false;
            dashCounts[cell] = merged;
            return true;
        }

        private void NoteDiameter(int cell)
        {
            float diameter = VersusBankMath.DiameterOf(cachedStartVolumeMm3, growthMm3[cell], maxBallDiameterM,
                collisionToCoreRadiusRatio, semanticDiameterPerCoreDiameter);
            int mm = (int)(diameter * 1000f + 0.5f);
            if (mm > maxDiameterMm[cell]) maxDiameterMm[cell] = mm;
        }

        private long GainOf(int row)
        {
            if (mapRowStart == null || rowGainMm3 == null || ledgerMap < 0 || ledgerMap + 1 >= mapRowStart.Length) return 0L;
            int at = mapRowStart[ledgerMap] + row;
            if (row < 0 || at >= mapRowStart[ledgerMap + 1] || at >= rowGainMm3.Length) return 0L;
            return rowGainMm3[at];
        }

        // ------------------------------------------------------------------ events

        public override void OnOwnershipTransferred(VRCPlayerApi player)
        {
            if (!Utilities.IsValid(player) || !player.isLocal) return;
            for (int i = 0; i < lastHopTime.Length; i++) lastHopTime[i] = -1.0;
            hopTimesReady = true;
            // What this client merged is now the truth: say so with a snapshot and a full send.
            lastSerializedSeq = appliedSeq;
            snapshotSeqSent = appliedSeq;
            snapshotDirty = true;
            dirty = true;
            nextSerialize = 0f;
            Debug.Log("[versus-ledger] took over as owner round=" + (ledgerRound & 0xFFFF) + " commits=" + commitSeq
                + " applied=" + appliedSeq + " gap=" + gap);
        }

        public override bool OnOwnershipRequest(VRCPlayerApi requester, VRCPlayerApi newOwner)
        {
            return false;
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
            if (result.byteCount > outMaxBytes) outMaxBytes = result.byteCount;
        }

        public override void OnDeserialization()
        {
            MergeView();
        }

        /// <summary>The snapshot object heard something (called by <see cref="VersusLedgerSnapshot"/>).</summary>
        public void OnSnapshotArrived()
        {
            MergeView();
        }

        // Brings the local table up to date from the synced ring and the snapshot.
        private void MergeView()
        {
            if (Networking.IsOwner(gameObject)) return;
            if (ledgerRound == 0)
            {
                viewVersion = viewVersion + 1;
                return;
            }
            bool tableChanged = false;
            if (viewRound != ledgerRound)
            {
                VersusLedgerMath.ClearTable(view, ref appliedSeq);
                viewRound = ledgerRound;
                gap = false;
                tableChanged = true;
            }
            byte[] packed = snapshot != null ? snapshot.GetPacked() : null;
            int snapSeq = snapshot != null ? snapshot.GetSeq() : 0;
            bool snapCurrent = snapshot != null && snapshot.GetRound() == ledgerRound;
            int result = VersusLedgerMath.Reconcile(view, RowCount(), ref appliedSeq, deltaRows, deltaCells, commitSeq,
                packed, snapSeq, snapCurrent);
            bool wasGap = gap;
            gap = result == VersusLedgerMath.MergeGap;
            if (result == VersusLedgerMath.MergeApplied || result == VersusLedgerMath.MergeSnapshotInstalled)
                tableChanged = true;
            if (tableChanged) tableVersion = tableVersion + 1;
            if (gap && !wasGap)
                Debug.LogWarning("[versus-ledger] the increment ring cannot reach back to commit " + appliedSeq
                    + " (now " + commitSeq + "); waiting for the next snapshot");
            viewVersion = viewVersion + 1;
        }

        // ------------------------------------------------------------------ reading

        /// <summary>True when the ledger's state belongs to the round the arbiter is running now.</summary>
        public bool IsCurrent()
        {
            if (ledgerRound == 0 || match == null) return false;
            return VersusLedgerMath.GenerationOf(match.GetStartTime()) == (ledgerRound & 0xFFFF);
        }

        /// <summary>The round generation claims must carry (16 bits).</summary>
        public int GetGeneration() { return ledgerRound & 0xFFFF; }

        /// <summary>Counts up every time anything a reader looks at changed.</summary>
        public int GetViewVersion() { return viewVersion; }

        /// <summary>Counts up only when the ownership table changed.</summary>
        public int GetTableVersion() { return tableVersion; }

        /// <summary>True while the table could not be brought up to date (waiting for a snapshot).</summary>
        public bool IsGap() { return gap; }

        public int GetCommitSeq() { return commitSeq; }

        public int GetRowCount() { return RowCount(); }

        private int RowCount()
        {
            if (mapRowStart == null || ledgerMap < 0 || ledgerMap + 1 >= mapRowStart.Length) return 0;
            int rows = mapRowStart[ledgerMap + 1] - mapRowStart[ledgerMap];
            if (rows > VersusLedgerMath.MaxRows) rows = VersusLedgerMath.MaxRows;
            return rows < 0 ? 0 : rows;
        }

        /// <summary>The local ownership table itself (read it, do not write it): per row 0 = free, n = taken by roster cell n - 1.</summary>
        public byte[] GetTable() { return view; }

        /// <summary>0 = nobody took the prop, n = the roster cell n - 1 did.</summary>
        public int GetRowOwner(int row)
        {
            if (row < 0 || row >= view.Length) return 0;
            return view[row];
        }

        public long GetGrowthMm3(int cell)
        {
            if (cell < 0 || cell >= growthMm3.Length) return 0L;
            return growthMm3[cell];
        }

        public int GetScore(int cell)
        {
            if (cell < 0 || cell >= scores.Length) return 0;
            return scores[cell];
        }

        public int GetHopDecided(int cell)
        {
            if (cell < 0 || cell >= hopDecided.Length) return 0;
            return hopDecided[cell];
        }

        public int GetObjectCount(int cell)
        {
            if (cell < 0 || cell >= objectCounts.Length) return 0;
            return objectCounts[cell];
        }

        public int GetMaxDiameterMm(int cell)
        {
            if (cell < 0 || cell >= maxDiameterMm.Length) return 0;
            return maxDiameterMm[cell];
        }

        public int GetDashCount(int cell)
        {
            if (cell < 0 || cell >= dashCounts.Length) return 0;
            return dashCounts[cell];
        }

        // ---- swallows ----

        /// <summary>A cell's life state now (<c>VersusSwallowMath.Life*</c>); active when the ledger is not of this round.</summary>
        public int GetLifeState(int cell)
        {
            if (cell < 0 || cell >= 8 || !IsCurrent()) return VersusSwallowMath.LifeActive;
            return LifeOf(cell, Networking.GetServerTimeInSeconds());
        }

        /// <summary>Times the cell was swallowed this round: its life number, which a swallow request names.</summary>
        public int GetKoCount(int cell)
        {
            if (cell < 0 || cell >= koCounts.Length) return 0;
            return koCounts[cell];
        }

        /// <summary>The cell that swallowed this cell last, or -1.</summary>
        public int GetKoBy(int cell)
        {
            if (cell < 0 || cell >= koBy.Length) return -1;
            return koBy[cell] - 1;
        }

        /// <summary>The spawn slot (0..7) the cell respawns at after its last swallow, or -1 while the owner has not picked it.</summary>
        public int GetRespawnSlot(int cell)
        {
            if (cell < 0 || cell >= respawnSlots.Length) return -1;
            return respawnSlots[cell] - 1;
        }

        /// <summary>Seconds until the cell's respawn (0 when not waiting).</summary>
        public float GetRespawnSecondsLeft(int cell)
        {
            if (cell < 0 || cell >= koStamps.Length || match == null) return 0f;
            return VersusSwallowMath.RespawnSecondsLeft(koStamps[cell], Networking.GetServerTimeInSeconds(),
                VersusMatchMath.GoAt(match.GetStartTime()));
        }

        /// <summary>Other players the cell swallowed this round (confirmed by the owner).</summary>
        public int GetClumpCount(int cell)
        {
            if (cell < 0 || cell >= clumpCounts.Length) return 0;
            return clumpCounts[cell];
        }

        /// <summary>The map's starting ball diameter in metres (0 before a round).</summary>
        public float GetStartDiameterM()
        {
            EnsureRoundCache();
            return cachedStartDiameterM;
        }

        /// <summary>The confirmed diameter of a cell's ball in metres.</summary>
        public float GetConfirmedDiameterM(int cell)
        {
            EnsureRoundCache();
            return VersusBankMath.DiameterOf(cachedStartVolumeMm3, GetGrowthMm3(cell), maxBallDiameterM,
                collisionToCoreRadiusRatio, semanticDiameterPerCoreDiameter);
        }

        /// <summary>Hops a cell's confirmed ball has left.</summary>
        public int GetHopsLeft(int cell)
        {
            EnsureRoundCache();
            return VersusBankMath.RemainingHops(GetConfirmedDiameterM(cell), cachedStartDiameterM);
        }

        // ---- the bank zones ----

        /// <summary>Zones the round's map has (0 = none: nothing can be banked there).</summary>
        public int GetAnchorCount()
        {
            return AnchorCountOf(ledgerMap);
        }

        private int AnchorCountOf(int map)
        {
            if (anchorMarkers == null || map < 0) return 0;
            int count = 0;
            for (int i = 0; i < VersusAnchorMath.AnchorCount; i++)
            {
                int at = map * VersusAnchorMath.AnchorCount + i;
                if (at >= anchorMarkers.Length || anchorMarkers[at] == null) break;
                count = count + 1;
            }
            return count;
        }

        /// <summary>The lit zone now (server time), or -1 when no round or the map has no zone.</summary>
        public int GetActiveAnchor()
        {
            if (ledgerRound == 0 || match == null) return -1;
            return VersusBankMath.ActiveAnchor(Networking.GetServerTimeInSeconds(),
                VersusMatchMath.GoAt(match.GetStartTime()), firstAnchor, AnchorCountOf(ledgerMap));
        }

        /// <summary>Seconds the lit zone stays lit (60 down to 0).</summary>
        public float GetAnchorSecondsLeft()
        {
            if (ledgerRound == 0 || match == null) return 0f;
            return VersusBankMath.AnchorSecondsLeft(Networking.GetServerTimeInSeconds(),
                VersusMatchMath.GoAt(match.GetStartTime()));
        }

        /// <summary>The marker of zone <paramref name="anchor"/> of the round's map, or null.</summary>
        public Transform GetAnchorMarker(int anchor)
        {
            if (anchorMarkers == null || anchor < 0 || anchor >= VersusAnchorMath.AnchorCount) return null;
            int at = ledgerMap * VersusAnchorMath.AnchorCount + anchor;
            if (ledgerMap < 0 || at >= anchorMarkers.Length) return null;
            return anchorMarkers[at];
        }

        public int GetMapIndex() { return ledgerMap; }

        // ---- copies for the result (the arbiter reads them when the round ends) ----

        public void CopyScores(int[] into) { CopyInts(scores, into); }
        public void CopyObjectCounts(int[] into) { CopyInts(objectCounts, into); }
        public void CopyMaxDiameters(int[] into) { CopyInts(maxDiameterMm, into); }
        public void CopyDashCounts(int[] into) { CopyInts(dashCounts, into); }
        public void CopyClumpCounts(int[] into) { CopyInts(clumpCounts, into); }

        private void CopyInts(int[] from, int[] into)
        {
            if (into == null) return;
            for (int i = 0; i < into.Length; i++) into[i] = i < from.Length ? from[i] : 0;
        }

        // ------------------------------------------------------------------ the log line

        public int GetOutMessages() { return outMessages; }
        public int GetOutBytes() { return outBytes; }
        public int GetOutMaxBytes() { return outMaxBytes; }
        public int GetOutFailures() { return outFailures; }

        private void LogOwnerWindow()
        {
            if (ledgerRound == 0) return;
            if (absorbBatches == 0 && outMessages == 0 && !HasHopTraffic() && !HasSwallowTraffic()) return;
            int snapMessages = snapshot != null ? snapshot.GetOutMessages() : 0;
            int snapBytes = snapshot != null ? snapshot.GetOutBytes() : 0;
            int snapMax = snapshot != null ? snapshot.GetOutMaxBytes() : 0;
            Debug.Log("[versus-ledger] OWNER " + logIntervalSeconds + " s window round=" + (ledgerRound & 0xFFFF)
                + " commits=" + commitSeq + ": absorb batches=" + absorbBatches
                + " claims accepted=" + claimResults[VersusLedgerMath.ClaimAccepted]
                + " repeat=" + claimResults[VersusLedgerMath.ClaimAlreadyMine]
                + " taken=" + claimResults[VersusLedgerMath.ClaimTakenByOther]
                + " other=" + (claimResults[VersusLedgerMath.ClaimBadRow] + claimResults[VersusLedgerMath.ClaimStaleRound]
                    + claimResults[VersusLedgerMath.ClaimNotOpen] + claimResults[VersusLedgerMath.ClaimBadCell])
                + "; hops ok=" + hopVerdicts[VersusBankMath.DecisionAccepted]
                + " dup=" + hopVerdicts[VersusBankMath.DecisionDuplicate]
                + " zone=" + hopVerdicts[VersusBankMath.DecisionWrongZone]
                + " soon=" + hopVerdicts[VersusBankMath.DecisionTooSoon]
                + " small=" + hopVerdicts[VersusBankMath.DecisionTooSmall]
                + " closed=" + hopVerdicts[VersusBankMath.DecisionClosed]
                + " shielded=" + hopShielded
                + "; swallows ok=" + swallowVerdicts[VersusSwallowMath.SwallowAccepted]
                + " small=" + swallowVerdicts[VersusSwallowMath.SwallowTooSmall]
                + " noContact=" + swallowVerdicts[VersusSwallowMath.SwallowNoContact]
                + " noPosition=" + swallowVerdicts[VersusSwallowMath.SwallowNoPosition]
                + " shielded=" + (swallowVerdicts[VersusSwallowMath.SwallowVictimShielded]
                    + swallowVerdicts[VersusSwallowMath.SwallowAttackerShielded])
                + " stale=" + swallowVerdicts[VersusSwallowMath.SwallowStaleLife]
                + " other=" + (swallowVerdicts[VersusSwallowMath.SwallowClosed] + swallowVerdicts[VersusSwallowMath.SwallowBadCell])
                + " respawns=" + respawnsPicked
                + "; OUT ledger msgs=" + outMessages + " bytes=" + outBytes + " max=" + outMaxBytes
                + " urgent=" + urgentSends + " failed=" + outFailures
                + " snapshot msgs=" + snapMessages + " bytes=" + snapBytes + " max=" + snapMax
                + " total B/s=" + ((outBytes + snapBytes) / logIntervalSeconds));
            absorbBatches = 0;
            urgentSends = 0;
            for (int i = 0; i < claimResults.Length; i++) claimResults[i] = 0;
            for (int i = 0; i < hopVerdicts.Length; i++) hopVerdicts[i] = 0;
            for (int i = 0; i < swallowVerdicts.Length; i++) swallowVerdicts[i] = 0;
            hopShielded = 0;
            respawnsPicked = 0;
            outMessages = 0;
            outBytes = 0;
            outMaxBytes = 0;
            outFailures = 0;
            if (snapshot != null) snapshot.ResetOutWindow();
        }

        private bool HasSwallowTraffic()
        {
            if (hopShielded != 0 || respawnsPicked != 0) return true;
            for (int i = 0; i < swallowVerdicts.Length; i++)
            {
                if (swallowVerdicts[i] != 0) return true;
            }
            return false;
        }

        private bool HasHopTraffic()
        {
            for (int i = 0; i < hopVerdicts.Length; i++)
            {
                if (hopVerdicts[i] != 0) return true;
            }
            return false;
        }
    }
}
