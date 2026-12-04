using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The versus arbiter: the one synced object of a round (VERSUS_MODE section 2.0). It holds
    /// the phase, the roster (up to 8 player ids), one vote per roster member, the chosen map,
    /// the start time of the countdown (server time) and the spawn assignment.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Joining is a click (owner 2026-12-04). The board on the west wall calls
    /// <see cref="RequestJoin"/>, <see cref="RequestLeave"/>, <see cref="RequestVote"/> and
    /// <see cref="RequestStart"/> (a roster member starts the countdown; the clock never does); the
    /// local player's request reaches the owner as one network event (<see cref="OwnerRequest"/>:
    /// player id, kind, argument) and is applied there by <see cref="VersusMatchMath.ApplyRequest"/>.
    /// The three kinds share one event name on purpose: events of one name arrive in order, events
    /// of different names do not, and "join" followed by "leave" must not swap. Every request
    /// only sets a state (on the roster / off it / this vote), so a repeated one changes nothing.
    /// Over the network the owner takes the player from <c>NetworkCalling.CallingPlayer</c>, not
    /// from the argument, so nobody can join or vote for somebody else; the argument is the id of
    /// the request that does not come over the network (the owner's own click, and the ClientSim
    /// stand-ins of the acceptance list).
    /// </para>
    /// <para>
    /// The roster stays from one round into the next; it loses a player only when that player
    /// gives up (<see cref="RequestLeave"/>) or leaves the instance, which the owner finds by
    /// scanning the instance every 0.5 s (and at once on <see cref="OnPlayerLeft"/>). After the
    /// lock a give-up is a forfeit: the cell stays, flagged, and the round ends when fewer than two
    /// players remain. Joining is also open while the results run, for the next round.
    /// </para>
    /// <para>
    /// Ownership. Only the owner writes. Nobody calls <c>SetOwner</c> on this object: VRChat
    /// hands it to another player when the owner leaves, and that is the only transfer
    /// (<see cref="OnOwnershipRequest"/> refuses every request). Everything the owner does next is
    /// derived from the synced phase, start time, roster and votes plus the server clock
    /// (<see cref="VersusMatchMath.NextPhase"/>), so the new owner needs nothing from the old
    /// one. It writes only after <see cref="OnOwnershipTransferred"/> told it that it is the
    /// owner (section 3.4, rule 2), bumps <c>epoch</c> once, and takes no decision before its
    /// first instance scan has run (<c>presenceReady</c>): an empty present list would otherwise
    /// empty the roster.
    /// </para>
    /// <para>
    /// The display and the local entry/return are other behaviours that only read the getters
    /// below; the formal west-wall panel replaces the display without touching this class.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class VersusMatch : UdonSharpBehaviour
    {
        // One row per selectable map. spawnMarkers is flat: row * 8 + original slot; null = no point.
        [Header("Maps (written by the assembler)")]
        [SerializeField] private string[] mapLevelIds;
        // The name the boards show for each map, and its starting ball diameter in metres.
        [SerializeField] private string[] mapLabels;
        [SerializeField] private float[] mapDiameterM;
        [SerializeField] private int[] mapHubIndices;
        [SerializeField] private int[] mapRecommended;
        [SerializeField] private bool[] mapPlayable;
        [SerializeField] private Transform[] spawnMarkers;

        // Where a player stands when the round is over (and when it was cancelled), by roster cell.
        [SerializeField] private Transform[] returnPoints;

        // The shared ledger on the same object: the live scores and the numbers the bonuses judge come from it.
        [SerializeField] private VersusLedger ledger;

        // ---- Synced (owner writes) ----
        [UdonSynced] private int phase;
        [UdonSynced] private int epoch;
        // The map of the last locked round; after the next lock, the map that won the vote.
        [UdonSynced] private int mapIndex;
        [UdonSynced] private int firstGroup;
        // Server time the countdown began; also the round's identity (a new round has a new one).
        [UdonSynced] private double startTime;
        // Server time the round ended (Results only). It is also the start of the result show
        // (GetShowStart): the show and its local tail are played from it, never synced.
        [UdonSynced] private double resultStamp;
        // Who pressed start (a player id; 0 = nobody). Set when the countdown begins, cleared in the lobby.
        [UdonSynced] private int starterId;
        // How the map came about / how the countdown ended (VersusMatchMath.LockNote*).
        [UdonSynced] private byte lockNote;
        // 8 cells (VersusMatchMath.MaxPlayers); initialised here so the behaviour syncs.
        [UdonSynced] private int[] rosterIds = new int[8];
        // One cell per roster cell: 0 = no vote, n = the map with index n - 1.
        [UdonSynced] private byte[] votes = new byte[8];
        [UdonSynced] private int[] spawnSlots = new int[8];

        // ---- The last round (the north board reads it; 32 B + 32 B + 4 B + 8 B + 3 B + 96 B) ----
        // The live scores are not here: they are the ledger's confirmed values (GetScore).
        // Copied when a round ends and kept until the next one ends: who played, their scores, the map
        // and when it ended (server time, 0 = no round has finished yet).
        [UdonSynced] private int[] lastRosterIds = new int[8];
        [UdonSynced] private int[] lastScores = new int[8];
        [UdonSynced] private int lastMapIndex;
        [UdonSynced] private double lastEndTime;
        // The three judged items of the last round, in tier order (VersusAwardMath.Item*), and each player's
        // value per tier (tier * 8 + roster cell), from the ledger when the round ends.
        [UdonSynced] private byte[] awardMetric = new byte[3];
        [UdonSynced] private int[] awardValue = new int[24];

        // ---- Owner-local ----
        private int[] presentIds = new int[96];
        private VRCPlayerApi[] playerBuffer = new VRCPlayerApi[96];
        private bool presenceReady;
        private bool adoptPending;
        private float nextPresenceCheck;
        private float nextTick;
        private int lastLoggedPhase = -1;

        private void Start()
        {
            // The synced arrays are not touched here: a non-owner's Start may run after the first
            // deserialization and would overwrite what the owner sent.
            Debug.Log("[versus] ready maps=" + MapCount() + " owner=" + Networking.IsOwner(gameObject));
        }

        // ------------------------------------------------------------------ owner loop

        private void Update()
        {
            if (!Networking.IsOwner(gameObject)) return;
            float now = Time.time;
            if (now >= nextPresenceCheck)
            {
                nextPresenceCheck = now + VersusMatchMath.PresenceCheckSeconds;
                ScanPresence();
            }
            if (now >= nextTick)
            {
                nextTick = now + VersusMatchMath.TickSeconds;
                Tick();
            }
        }

        // Rebuilds the list of the player ids that are in the instance.
        private void ScanPresence()
        {
            int count = VRCPlayerApi.GetPlayerCount();
            if (count > playerBuffer.Length) count = playerBuffer.Length;
            VRCPlayerApi.GetPlayers(playerBuffer);
            for (int i = 0; i < presentIds.Length; i++) presentIds[i] = 0;
            int present = 0;
            for (int i = 0; i < count; i++)
            {
                VRCPlayerApi player = playerBuffer[i];
                if (!Utilities.IsValid(player)) continue;
                presentIds[present] = player.playerId;
                present = present + 1;
            }
            presenceReady = true;
        }

        private void Tick()
        {
            // No decision before the first scan: an owner that has not looked yet would see an
            // empty present list and wipe the roster.
            if (!presenceReady) return;
            bool changed = false;
            double now = Networking.GetServerTimeInSeconds();

            if (adoptPending)
            {
                adoptPending = false;
                epoch = epoch + 1;
                changed = true;
                Debug.Log("[versus] took over as owner epoch=" + epoch + " phase=" + phase);
            }

            bool locked = VersusMatchMath.IsLockedPhase(phase);
            if (VersusMatchMath.PruneAbsent(rosterIds, votes, presentIds, locked)) changed = true;

            // The clock can owe several steps to an owner that just took over (Results -> Lobby, a
            // cancelled countdown -> Lobby). The lobby waits there for somebody to start.
            for (int step = 0; step < 4; step++)
            {
                int next = VersusMatchMath.NextPhase(phase, now, startTime, resultStamp,
                    VersusMatchMath.IdCount(rosterIds), VersusMatchMath.ActiveCount(rosterIds), HasPlayableMap());
                if (next == phase) break;
                EnterPhase(next, now);
                changed = true;
            }

            if (changed) RequestSerialization();
        }

        private void EnterPhase(int next, double now)
        {
            int previous = phase;
            phase = next;
            if (next == VersusMatchMath.PhaseReady)
            {
                startTime = now;
                resultStamp = 0.0;
                lockNote = (byte)VersusMatchMath.LockNoteVote;
            }
            else if (next == VersusMatchMath.PhasePreparing)
            {
                // The lock: the roster stays as it is, the map is decided by the votes, and the
                // spawn group is drawn once. The seed is the server clock in milliseconds.
                int seed = Networking.GetServerTimeInMilliseconds();
                int note = VersusMatchMath.LockNoteVote;
                int winner = VersusMatchMath.ChooseMapWithNote(rosterIds, votes, mapRecommended, mapPlayable,
                    mapIndex, seed / 4, out note);
                if (winner >= 0) mapIndex = winner;
                lockNote = (byte)note;
                firstGroup = VersusMatchMath.DrawFirstGroup(seed);
                VersusMatchMath.AssignSlots(spawnSlots, VersusMatchMath.IdCount(rosterIds), firstGroup);
                // A new match: the ledger starts from nothing (scores, ball sizes, which props are taken).
                if (ledger != null) ledger.BeginRound(startTime, mapIndex);
            }
            else if (next == VersusMatchMath.PhaseResults)
            {
                resultStamp = VersusMatchMath.ResultStamp(now, startTime);
                StoreLastRound();
            }
            else if (next == VersusMatchMath.PhaseLobby)
            {
                // A countdown that fell below two players is a cancelled round (the board says so).
                if (previous == VersusMatchMath.PhaseReady || previous == VersusMatchMath.PhasePreparing)
                    lockNote = (byte)VersusMatchMath.LockNoteCancelled;
                starterId = 0;
                // The roster stays; whoever left during the round closes up, and the votes start over.
                if (VersusMatchMath.IsLockedPhase(previous)) VersusMatchMath.ResetForNextRound(rosterIds, votes);
                VersusMatchMath.AssignSlots(spawnSlots, 0, 0);
                firstGroup = 0;
            }
            Debug.Log("[versus] phase " + previous + " -> " + next + " roster="
                + VersusMatchMath.IdCount(rosterIds) + " active=" + VersusMatchMath.ActiveCount(rosterIds)
                + " start=" + startTime + " group=" + firstGroup + " map=" + mapIndex);
        }

        // The round is over: keep who played and how it went for the north board. The three items the bonuses judge
        // are drawn here; each player's value for them and the live score come from the ledger (confirmed values
        // only), and the bonus points (50 for each tier a player won, VersusAwardMath) are added to the stored score.
        private void StoreLastRound()
        {
            int[] items = new int[VersusAwardMath.TierCount];
            VersusAwardMath.DrawItems(Networking.GetServerTimeInMilliseconds(), items);
            for (int t = 0; t < items.Length; t++) awardMetric[t] = (byte)items[t];

            int[] ledgerScores = new int[8];
            int[] objects = new int[8];
            int[] diameters = new int[8];
            int[] dashes = new int[8];
            int[] clumps = new int[8];
            if (ledger != null && ledger.IsCurrent())
            {
                ledger.CopyScores(ledgerScores);
                ledger.CopyObjectCounts(objects);
                ledger.CopyMaxDiameters(diameters);
                ledger.CopyDashCounts(dashes);
                ledger.CopyClumpCounts(clumps);
            }
            int[] values = new int[awardValue.Length];
            VersusLedgerMath.BuildAwardValues(items, objects, diameters, dashes, clumps, 8, values);
            bool[] judged = new bool[8];
            for (int i = 0; i < 8; i++) judged[i] = rosterIds[i] > 0;
            int[] finalScores = new int[8];
            VersusLedgerMath.FinalScores(ledgerScores, values, judged, 8, VersusAwardMath.TierCount, finalScores);

            for (int i = 0; i < lastRosterIds.Length; i++)
            {
                lastRosterIds[i] = rosterIds[i];
                lastScores[i] = finalScores[i];
            }
            lastMapIndex = mapIndex;
            lastEndTime = resultStamp;
            for (int i = 0; i < awardValue.Length; i++) awardValue[i] = values[i];
            Debug.Log("[versus-ledger] round stored scores=" + finalScores[0] + "," + finalScores[1] + "," + finalScores[2] + ","
                + finalScores[3] + "," + finalScores[4] + "," + finalScores[5] + "," + finalScores[6] + "," + finalScores[7]
                + " ledger=" + ledgerScores[0] + "," + ledgerScores[1] + "," + ledgerScores[2] + "," + ledgerScores[3] + ","
                + ledgerScores[4] + "," + ledgerScores[5] + "," + ledgerScores[6] + "," + ledgerScores[7]
                + " items=" + items[0] + "," + items[1] + "," + items[2]);
        }

        // ------------------------------------------------------------------ events

        public override void OnPlayerLeft(VRCPlayerApi player)
        {
            // The next scan (not later than the next 0.1 s tick after it) drops the leaver from
            // the roster; ask for it now instead of waiting up to 0.5 s.
            nextPresenceCheck = 0f;
        }

        public override void OnOwnershipTransferred(VRCPlayerApi player)
        {
            if (!Utilities.IsValid(player) || !player.isLocal) return;
            // Not the first owner of the instance: nothing local is trusted until a scan ran.
            presenceReady = false;
            adoptPending = true;
            nextPresenceCheck = 0f;
        }

        public override bool OnOwnershipRequest(VRCPlayerApi requester, VRCPlayerApi newOwner)
        {
            return false;
        }

        // The outgoing messages of this object, counted for the [versus-sync] line (VersusBallPool); the
        // figures replace the arbiter's estimate of VERSUS_MODE section 3.3.
        private int outMessages;
        private int outBytes;
        private int outMaxBytes;
        private int outFailures;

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

        public int GetOutMessages() { return outMessages; }
        public int GetOutBytes() { return outBytes; }
        public int GetOutMaxBytes() { return outMaxBytes; }
        public int GetOutFailures() { return outFailures; }

        /// <summary>Starts a new measuring window of the outgoing counters.</summary>
        public void ResetOutWindow()
        {
            outMessages = 0;
            outBytes = 0;
            outMaxBytes = 0;
            outFailures = 0;
        }

        public override void OnDeserialization()
        {
            if (phase != lastLoggedPhase)
            {
                lastLoggedPhase = phase;
                Debug.Log("[versus] synced phase=" + phase + " roster=" + VersusMatchMath.IdCount(rosterIds)
                    + " start=" + startTime + " epoch=" + epoch + " map=" + mapIndex);
            }
        }

        // ------------------------------------------------------------------ requests

        /// <summary>The board's join button: the local player asks to be on the roster.</summary>
        public void RequestJoin()
        {
            SendRequest(VersusMatchMath.RequestJoin, 0);
        }

        /// <summary>The board's give-up button: the local player asks to be off the roster.</summary>
        public void RequestLeave()
        {
            SendRequest(VersusMatchMath.RequestLeave, 0);
        }

        /// <summary>A map button of the board: the local player votes for the map (a roster member, before the lock).</summary>
        public void RequestVote(int map)
        {
            SendRequest(VersusMatchMath.RequestVote, map);
        }

        /// <summary>The board's start button: a roster member asks to begin the countdown (the lobby, two or more players).</summary>
        public void RequestStart()
        {
            SendRequest(VersusMatchMath.RequestStart, 0);
        }

        private void SendRequest(int kind, int arg)
        {
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;
            if (Networking.IsOwner(gameObject))
            {
                ApplyRequest(me.playerId, kind, arg);
                return;
            }
            SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(OwnerRequest), me.playerId, kind, arg);
        }

        /// <summary>
        /// Owner side of every request; public only so the network event can reach it. The
        /// parameter names are the Udon variable names a stand-in sets (see the acceptance list).
        /// </summary>
        [NetworkCallable]
        public void OwnerRequest(int requestPlayerId, int requestKind, int requestArg)
        {
            if (!Networking.IsOwner(gameObject)) return;
            int sender = requestPlayerId;
            if (NetworkCalling.InNetworkCall)
            {
                VRCPlayerApi caller = NetworkCalling.CallingPlayer;
                if (Utilities.IsValid(caller)) sender = caller.playerId;
            }
            ApplyRequest(sender, requestKind, requestArg);
        }

        private void ApplyRequest(int playerId, int kind, int arg)
        {
            VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerId);
            bool present = Utilities.IsValid(player);
            if (kind == VersusMatchMath.RequestStart)
            {
                if (present && VersusMatchMath.CanStartRound(phase, rosterIds, playerId, HasPlayableMap()))
                {
                    starterId = playerId;
                    EnterPhase(VersusMatchMath.PhaseReady, Networking.GetServerTimeInSeconds());
                    RequestSerialization();
                }
                return;
            }
            if (VersusMatchMath.ApplyRequest(phase, rosterIds, votes, playerId, kind, arg, GetJoinCap(),
                mapRecommended, mapPlayable, present))
            {
                Debug.Log("[versus] request kind=" + kind + " arg=" + arg + " player=" + playerId
                    + " roster=" + VersusMatchMath.IdCount(rosterIds));
                RequestSerialization();
            }
        }

        // ------------------------------------------------------------------ read-only state

        public int GetPhase() { return phase; }
        public int GetEpoch() { return epoch; }
        public double GetStartTime() { return startTime; }
        public double GetResultStamp() { return resultStamp; }

        /// <summary>
        /// Server time the result show began (Results only; 0 before the first one). The show runs 18 s in
        /// the Results phase and each client plays its 10 s hold and 1 s sink locally from this time,
        /// in the lobby, without any synced state.
        /// </summary>
        public double GetShowStart() { return resultStamp; }

        /// <summary>Who pressed start for the running countdown / round (player id), or 0.</summary>
        public int GetStarterId() { return starterId; }

        /// <summary>How the map came about or how the countdown ended (<c>VersusMatchMath.LockNote*</c>); 4 = cancelled.</summary>
        public int GetLockNote() { return lockNote; }

        /// <summary>True in the lobby after a countdown was cancelled (the board says "cancelled, roster kept").</summary>
        public bool WasCancelled()
        {
            return lockNote == VersusMatchMath.LockNoteCancelled;
        }

        /// <summary>True in the results of a round that ended before its clock did (fewer than two players were left).</summary>
        public bool EndedEarly()
        {
            return phase == VersusMatchMath.PhaseResults && resultStamp < VersusMatchMath.PlayEnd(startTime) - 0.5;
        }
        public int GetFirstGroup() { return firstGroup; }

        /// <summary>The cells in use, including players who left a locked roster.</summary>
        public int GetRosterCount() { return VersusMatchMath.IdCount(rosterIds); }

        /// <summary>The players still here.</summary>
        public int GetActiveCount() { return VersusMatchMath.ActiveCount(rosterIds); }

        /// <summary>Cell <paramref name="index"/> of the roster: a player id, negative when that player left, 0 when empty.</summary>
        public int GetRosterId(int index)
        {
            if (index < 0 || index >= rosterIds.Length) return 0;
            return rosterIds[index];
        }

        /// <summary>The roster cell of a player still in the round, or -1.</summary>
        public int RosterIndexOf(int playerId)
        {
            return VersusMatchMath.IndexOf(rosterIds, playerId);
        }

        public bool IsInRoster(int playerId)
        {
            return VersusMatchMath.Contains(rosterIds, playerId);
        }

        /// <summary>The original spawn slot (0..7) of a roster cell, or -1 before the lock.</summary>
        public int GetSpawnSlot(int rosterIndex)
        {
            if (!VersusMatchMath.IsLockedPhase(phase)) return -1;
            if (rosterIndex < 0 || rosterIndex >= spawnSlots.Length) return -1;
            return spawnSlots[rosterIndex];
        }

        // ---- maps and votes ----

        // ---- scores and the last round ----

        /// <summary>The live score of a roster cell: the ledger's confirmed value, 0 when the ledger is not of this round.</summary>
        public int GetScore(int cell)
        {
            if (ledger == null || !ledger.IsCurrent()) return 0;
            return ledger.GetScore(cell);
        }

        /// <summary>True once a round has finished (the north board shows its result).</summary>
        public bool HasLastRound() { return lastEndTime > 0.0; }
        public double GetLastEndTime() { return lastEndTime; }
        public int GetLastMapIndex() { return lastMapIndex; }

        /// <summary>Cell of the last round's roster: a player id (negative = left), 0 empty.</summary>
        public int GetLastRosterId(int cell)
        {
            if (cell < 0 || cell >= lastRosterIds.Length) return 0;
            return lastRosterIds[cell];
        }

        public int GetLastScore(int cell)
        {
            if (cell < 0 || cell >= lastScores.Length) return 0;
            return lastScores[cell];
        }

        /// <summary>The item the bonus of a tier (0-2) judged in the last round (<c>VersusAwardMath.Item*</c>).</summary>
        public int GetAwardMetric(int tier)
        {
            if (tier < 0 || tier >= awardMetric.Length) return 0;
            return awardMetric[tier];
        }

        /// <summary>A roster cell's value for the item of a tier in the last round.</summary>
        public int GetAwardValue(int tier, int cell)
        {
            int at = tier * 8 + cell;
            if (tier < 0 || cell < 0 || cell >= 8 || at >= awardValue.Length) return 0;
            return awardValue[at];
        }

        /// <summary>Seconds since the last round ended on the server clock; -1 when none has.</summary>
        public double GetSecondsSinceLastEnd()
        {
            if (lastEndTime <= 0.0) return -1.0;
            return Networking.GetServerTimeInSeconds() - lastEndTime;
        }

        /// <summary>True when the roster has no free cell or no room under the join cap (a joiner would be refused).</summary>
        public bool IsRosterFull()
        {
            return VersusMatchMath.ActiveCount(rosterIds) >= GetJoinCap()
                || VersusMatchMath.IdCount(rosterIds) >= rosterIds.Length;
        }

        public int MapCount()
        {
            return mapHubIndices == null ? 0 : mapHubIndices.Length;
        }

        /// <summary>The map of the last locked round (before the next lock), or of this round (from the lock on).</summary>
        public int GetMapIndex() { return mapIndex; }

        /// <summary>The hub level index of the decided map, or -1.</summary>
        public int GetHubLevelIndex()
        {
            if (mapHubIndices == null || mapIndex < 0 || mapIndex >= mapHubIndices.Length) return -1;
            return mapHubIndices[mapIndex];
        }

        public string GetMapLevelId(int map)
        {
            if (mapLevelIds == null || map < 0 || map >= mapLevelIds.Length) return "";
            return mapLevelIds[map];
        }

        /// <summary>A map's starting ball diameter in metres (0 when unknown).</summary>
        public float GetMapDiameterM(int map)
        {
            if (mapDiameterM == null || map < 0 || map >= mapDiameterM.Length) return 0f;
            return mapDiameterM[map];
        }

        /// <summary>The name the board shows for a map.</summary>
        public string GetMapLabel(int map)
        {
            if (mapLabels == null || map < 0 || map >= mapLabels.Length) return "";
            return mapLabels[map];
        }

        /// <summary>A map's recommended maximum (0 when the table has none).</summary>
        public int GetMapRecommended(int map)
        {
            if (mapRecommended == null || map < 0 || map >= mapRecommended.Length) return 0;
            return mapRecommended[map];
        }

        public bool IsMapPlayable(int map)
        {
            if (mapPlayable == null || map < 0 || map >= mapPlayable.Length) return false;
            return mapPlayable[map];
        }

        /// <summary>The map can be played and takes the whole roster, so it can win the vote.</summary>
        public bool IsMapEligible(int map)
        {
            return VersusMatchMath.IsEligible(map, VersusMatchMath.ActiveCount(rosterIds),
                mapRecommended, mapPlayable);
        }

        /// <summary>Votes for a map from the players on the roster.</summary>
        public int GetVoteCount(int map)
        {
            return VersusMatchMath.VotesFor(rosterIds, votes, map);
        }

        /// <summary>The map a player voted for, or -1.</summary>
        public int GetVoteOf(int playerId)
        {
            return VersusMatchMath.VoteOf(rosterIds, votes, playerId);
        }

        /// <summary>The most players the roster takes: the largest recommended maximum among the playable maps.</summary>
        public int GetJoinCap()
        {
            return VersusMatchMath.JoinCap(mapRecommended, mapPlayable);
        }

        /// <summary>False when no map can be played: no countdown can start.</summary>
        public bool HasPlayableMap()
        {
            return GetJoinCap() > 0;
        }

        // ---- what the local player may press now (for enabling the buttons) ----

        /// <summary>Join is open before the lock and during the results (for the next round), while there is room.</summary>
        public bool CanJoin(int playerId)
        {
            return VersusMatchMath.CanJoinNow(phase, rosterIds, playerId, GetJoinCap());
        }

        /// <summary>
        /// Leaving is always possible for a roster member; after the lock it is a forfeit (the round
        /// ends when fewer than two remain).
        /// </summary>
        public bool CanLeave(int playerId)
        {
            return IsInRoster(playerId);
        }

        /// <summary>
        /// A roster member can vote before the lock for a map that can be played and holds the whole
        /// roster; a vote for a map the roster outgrew is void (the owner clears it when someone joins).
        /// </summary>
        public bool CanVote(int playerId, int map)
        {
            return VersusMatchMath.IsOpenPhase(phase) && IsInRoster(playerId) && IsMapPlayable(map)
                && IsMapEligible(map);
        }

        /// <summary>
        /// The start button: the lobby, the player on the roster, two or more players here, a playable
        /// map. Pressing it again once the countdown runs does nothing.
        /// </summary>
        public bool CanStart(int playerId)
        {
            return VersusMatchMath.CanStartRound(phase, rosterIds, playerId, HasPlayableMap());
        }

        // ---- the clock, in the server's seconds ----

        /// <summary>Seconds until the roster locks (Ready); 0 outside it.</summary>
        public float GetSecondsToLock()
        {
            if (phase != VersusMatchMath.PhaseReady) return 0f;
            return VersusMatchMath.Remaining(Networking.GetServerTimeInSeconds(), VersusMatchMath.LockAt(startTime));
        }

        /// <summary>Seconds until the teleport (Ready, Preparing); 0 outside them.</summary>
        public float GetSecondsToGo()
        {
            if (phase != VersusMatchMath.PhaseReady && phase != VersusMatchMath.PhasePreparing) return 0f;
            return VersusMatchMath.Remaining(Networking.GetServerTimeInSeconds(), VersusMatchMath.GoAt(startTime));
        }

        /// <summary>Seconds left of the round (Preparing, Playing); 0 outside them.</summary>
        public float GetSecondsLeft()
        {
            if (phase != VersusMatchMath.PhasePreparing && phase != VersusMatchMath.PhasePlaying) return 0f;
            return VersusMatchMath.Remaining(Networking.GetServerTimeInSeconds(), VersusMatchMath.PlayEnd(startTime));
        }

        /// <summary>Where a player stands when the round is over or cancelled: the point of a roster cell, or null.</summary>
        public Transform GetReturnTransform(int cell)
        {
            if (returnPoints == null || cell < 0 || cell >= returnPoints.Length) return null;
            return returnPoints[cell];
        }

        /// <summary>Spawn marker <paramref name="slot"/> (0..7) of the decided map, or null: the respawn candidates.</summary>
        public Transform GetSpawnMarker(int slot)
        {
            if (spawnMarkers == null || slot < 0 || slot >= VersusSpawnMath.SlotCount) return null;
            int at = mapIndex * VersusSpawnMath.SlotCount + slot;
            if (mapIndex < 0 || at >= spawnMarkers.Length) return null;
            return spawnMarkers[at];
        }

        /// <summary>The spawn marker of a player's slot on the decided map, or null.</summary>
        public Transform GetSpawnTransformForPlayer(int playerId)
        {
            int cell = RosterIndexOf(playerId);
            int slot = GetSpawnSlot(cell);
            if (slot < 0 || spawnMarkers == null) return null;
            int at = mapIndex * VersusSpawnMath.SlotCount + slot;
            if (at < 0 || at >= spawnMarkers.Length) return null;
            return spawnMarkers[at];
        }
    }
}
