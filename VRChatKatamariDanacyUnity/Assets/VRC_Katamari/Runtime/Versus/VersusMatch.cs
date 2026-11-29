using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The versus arbiter: the one synced object of a round (VERSUS_MODE section 2.0). It
    /// holds the phase, the roster (up to 8 player ids), the chosen map, the start time of the
    /// countdown (server time) and the spawn assignment, and it lives on the join zone's
    /// trigger so it also keeps the list of who stands in the zone.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ownership. Only the owner writes. Nobody calls <c>SetOwner</c> on this object: VRChat
    /// hands it to another player when the owner leaves, and that is the only transfer
    /// (<see cref="OnOwnershipRequest"/> refuses every request). Players ask the owner by
    /// network event (map cycling) and read the synced state; they never write it.
    /// </para>
    /// <para>
    /// Owner leaves. Everything the owner does next is derived from the synced phase, start
    /// time and roster plus the server clock (<see cref="VersusMatchMath.NextPhase"/>), so the
    /// new owner needs nothing from the old one. The one owner-local thing, the list of who is
    /// in the zone, is rebuilt from player positions; the new owner takes no decision before
    /// that first scan has run (<c>zoneReady</c>), otherwise an empty zone list would empty
    /// the roster. It writes only after <see cref="OnOwnershipTransferred"/> told it that it
    /// is the owner (section 3.4, rule 2), and bumps <c>epoch</c> once.
    /// </para>
    /// <para>
    /// The zone is the Player Join Zones way (an <c>OnPlayerTrigger*</c> trigger, owner adds on
    /// enter/stay, removes on exit) plus the owner's 0.5 s check of every player's position
    /// against the same box, because a fast mover or a teleport can skip the trigger events.
    /// The check is the truth: it overwrites the event-fed list.
    /// </para>
    /// <para>
    /// The shown text and the local entry/return are other behaviours that only read the
    /// getters below.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class VersusMatch : UdonSharpBehaviour
    {
        [Header("Zone (box centred on this transform, world half extents)")]
        [SerializeField] private Vector3 zoneHalfExtents = new Vector3(1.6f, 1.2f, 1.6f);

        // One row per selectable map. spawnMarkers is flat: row * 8 + original slot; null = no point.
        [Header("Maps (written by the assembler)")]
        [SerializeField] private string[] mapLevelIds;
        [SerializeField] private int[] mapHubIndices;
        [SerializeField] private int[] mapRecommended;
        [SerializeField] private bool[] mapPlayable;
        [SerializeField] private Transform[] spawnMarkers;

        // ---- Synced (owner writes) ----
        [UdonSynced] private int phase;
        [UdonSynced] private int epoch;
        [UdonSynced] private int mapIndex;
        [UdonSynced] private int firstGroup;
        // Server time the countdown began; also the round's identity (a new round has a new one).
        [UdonSynced] private double startTime;
        // Server time the round ended (Results only).
        [UdonSynced] private double resultStamp;
        // 8 cells (VersusMatchMath.MaxPlayers); initialised here so the behaviour syncs.
        [UdonSynced] private int[] rosterIds = new int[8];
        [UdonSynced] private int[] spawnSlots = new int[8];

        // ---- Owner-local ----
        private int[] zoneIds = new int[32];
        private int[] presentIds = new int[96];
        private VRCPlayerApi[] playerBuffer = new VRCPlayerApi[96];
        private bool zoneReady;
        private bool adoptPending;
        private float nextZoneCheck;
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
            if (now >= nextZoneCheck)
            {
                nextZoneCheck = now + VersusMatchMath.ZoneRecheckSeconds;
                ScanZone();
            }
            if (now >= nextTick)
            {
                nextTick = now + VersusMatchMath.TickSeconds;
                Tick();
            }
        }

        // Rebuilds the zone list and the present list from where every player stands.
        private void ScanZone()
        {
            int count = VRCPlayerApi.GetPlayerCount();
            if (count > playerBuffer.Length) count = playerBuffer.Length;
            VRCPlayerApi.GetPlayers(playerBuffer);
            VersusMatchMath.Clear(presentIds);
            Vector3 center = transform.position;
            int present = 0;
            for (int i = 0; i < count; i++)
            {
                VRCPlayerApi player = playerBuffer[i];
                if (!Utilities.IsValid(player)) continue;
                int id = player.playerId;
                presentIds[present] = id;
                present = present + 1;
                Vector3 position = player.GetPosition();
                bool inside = VersusMatchMath.IsInsideBox(position.x, position.y, position.z,
                    center.x, center.y, center.z, zoneHalfExtents.x, zoneHalfExtents.y,
                    zoneHalfExtents.z);
                if (inside) VersusMatchMath.TryAdd(zoneIds, id, VersusMatchMath.ZoneCapacity);
                else VersusMatchMath.RemoveCompact(zoneIds, id);
            }
            // Someone who left the instance is no longer in any list.
            for (int i = zoneIds.Length - 1; i >= 0; i--)
            {
                int id = zoneIds[i];
                if (id > 0 && !VersusMatchMath.Contains(presentIds, id)) VersusMatchMath.RemoveCompact(zoneIds, id);
            }
            zoneReady = true;
        }

        private void Tick()
        {
            // No decision before the first scan: an owner that has not looked yet would see an
            // empty zone and an empty present list and wipe the roster.
            if (!zoneReady) return;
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
            if (VersusMatchMath.PruneAbsent(rosterIds, presentIds, locked)) changed = true;

            if (phase == VersusMatchMath.PhaseLobby || phase == VersusMatchMath.PhaseReady)
            {
                if (VersusMatchMath.ReconcileRoster(rosterIds, zoneIds, GetCap())) changed = true;
            }

            // The clock can owe several steps to an owner that just took over.
            for (int step = 0; step < 4; step++)
            {
                int next = VersusMatchMath.NextPhase(phase, now, startTime, resultStamp,
                    VersusMatchMath.IdCount(rosterIds), VersusMatchMath.ActiveCount(rosterIds),
                    IsMapPlayable());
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
            }
            else if (next == VersusMatchMath.PhasePreparing)
            {
                // The lock: the roster stays as it is, and the spawn group is drawn once.
                firstGroup = VersusMatchMath.DrawFirstGroup(Networking.GetServerTimeInMilliseconds());
                VersusMatchMath.AssignSlots(spawnSlots, VersusMatchMath.IdCount(rosterIds), firstGroup);
            }
            else if (next == VersusMatchMath.PhaseResults)
            {
                resultStamp = VersusMatchMath.ResultStamp(now, startTime);
            }
            else if (next == VersusMatchMath.PhaseLobby)
            {
                if (VersusMatchMath.IsLockedPhase(previous)) VersusMatchMath.Clear(rosterIds);
                VersusMatchMath.AssignSlots(spawnSlots, 0, 0);
                firstGroup = 0;
            }
            Debug.Log("[versus] phase " + previous + " -> " + next + " roster="
                + VersusMatchMath.IdCount(rosterIds) + " active=" + VersusMatchMath.ActiveCount(rosterIds)
                + " start=" + startTime + " group=" + firstGroup + " map=" + mapIndex);
        }

        // ------------------------------------------------------------------ events

        public override void OnPlayerTriggerEnter(VRCPlayerApi player)
        {
            AddToZone(player);
        }

        public override void OnPlayerTriggerStay(VRCPlayerApi player)
        {
            AddToZone(player);
        }

        public override void OnPlayerTriggerExit(VRCPlayerApi player)
        {
            if (!Networking.IsOwner(gameObject) || !Utilities.IsValid(player)) return;
            VersusMatchMath.RemoveCompact(zoneIds, player.playerId);
        }

        private void AddToZone(VRCPlayerApi player)
        {
            if (!Networking.IsOwner(gameObject) || !Utilities.IsValid(player)) return;
            VersusMatchMath.TryAdd(zoneIds, player.playerId, VersusMatchMath.ZoneCapacity);
        }

        public override void OnPlayerLeft(VRCPlayerApi player)
        {
            // The next scan (not later than the next 0.1 s tick after it) drops the leaver from
            // every list; ask for it now instead of waiting up to 0.5 s.
            nextZoneCheck = 0f;
        }

        public override void OnOwnershipTransferred(VRCPlayerApi player)
        {
            if (!Utilities.IsValid(player) || !player.isLocal) return;
            // Not the first owner of the instance: nothing local is trusted until a scan ran.
            zoneReady = false;
            adoptPending = true;
            nextZoneCheck = 0f;
        }

        public override bool OnOwnershipRequest(VRCPlayerApi requester, VRCPlayerApi newOwner)
        {
            return false;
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

        /// <summary>Anyone: ask the owner for the next map. Only honoured in the lobby.</summary>
        public void RequestCycleMap()
        {
            if (Networking.IsOwner(gameObject)) OwnerCycleMap();
            else SendCustomNetworkEvent(VRC.Udon.Common.Interfaces.NetworkEventTarget.Owner, nameof(OwnerCycleMap));
        }

        /// <summary>Owner side of <see cref="RequestCycleMap"/>; public only so the network event can reach it.</summary>
        public void OwnerCycleMap()
        {
            if (!Networking.IsOwner(gameObject)) return;
            int maps = MapCount();
            if (maps < 2 || phase != VersusMatchMath.PhaseLobby) return;
            mapIndex = (mapIndex + 1) % maps;
            // A smaller map can cut the roster down; the next tick reconciles it.
            RequestSerialization();
            Debug.Log("[versus] map -> " + mapIndex + " cap=" + GetCap());
        }

        // ------------------------------------------------------------------ read-only state

        public int GetPhase() { return phase; }
        public int GetEpoch() { return epoch; }
        public int GetMapIndex() { return mapIndex; }
        public double GetStartTime() { return startTime; }
        public double GetResultStamp() { return resultStamp; }
        public int GetFirstGroup() { return firstGroup; }
        public int GetRosterCount() { return VersusMatchMath.IdCount(rosterIds); }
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

        /// <summary>The original spawn slot (0..7) of a roster cell, or -1 before the lock.</summary>
        public int GetSpawnSlot(int rosterIndex)
        {
            if (!VersusMatchMath.IsLockedPhase(phase)) return -1;
            if (rosterIndex < 0 || rosterIndex >= spawnSlots.Length) return -1;
            return spawnSlots[rosterIndex];
        }

        public int MapCount()
        {
            return mapHubIndices == null ? 0 : mapHubIndices.Length;
        }

        /// <summary>The hub level index of the chosen map, or -1.</summary>
        public int GetHubLevelIndex()
        {
            if (mapHubIndices == null || mapIndex < 0 || mapIndex >= mapHubIndices.Length) return -1;
            return mapHubIndices[mapIndex];
        }

        public string GetMapLevelId()
        {
            if (mapLevelIds == null || mapIndex < 0 || mapIndex >= mapLevelIds.Length) return "";
            return mapLevelIds[mapIndex];
        }

        /// <summary>The chosen map's recommended maximum (0 when the table has none).</summary>
        public int GetRecommended()
        {
            if (mapRecommended == null || mapIndex < 0 || mapIndex >= mapRecommended.Length) return 0;
            return mapRecommended[mapIndex];
        }

        /// <summary>The most players the roster takes: the map's recommended maximum, at most 8.</summary>
        public int GetCap()
        {
            return VersusMatchMath.CapFor(GetRecommended());
        }

        public bool IsMapPlayable()
        {
            if (mapPlayable == null || mapIndex < 0 || mapIndex >= mapPlayable.Length) return false;
            return mapPlayable[mapIndex];
        }

        /// <summary>The spawn marker of a player's slot on the chosen map, or null.</summary>
        public Transform GetSpawnTransformForPlayer(int playerId)
        {
            int cell = RosterIndexOf(playerId);
            int slot = GetSpawnSlot(cell);
            if (slot < 0 || spawnMarkers == null) return null;
            int at = mapIndex * VersusSpawnMath.SlotCount + slot;
            if (at < 0 || at >= spawnMarkers.Length) return null;
            return spawnMarkers[at];
        }

        /// <summary>Whether a world point is inside the zone box (the same box the owner checks).</summary>
        public bool IsInsideZone(Vector3 position)
        {
            Vector3 center = transform.position;
            return VersusMatchMath.IsInsideBox(position.x, position.y, position.z,
                center.x, center.y, center.z, zoneHalfExtents.x, zoneHalfExtents.y, zoneHalfExtents.z);
        }
    }
}
