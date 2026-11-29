using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The versus round's skeleton as pure functions: the roster (who is in the round, in
    /// which order), the zone check, the phase clock, the spawn-group draw and the cap a map
    /// puts on the roster. The synced behaviour (<c>VersusMatch</c>) only feeds these the
    /// synced state and the local facts (server time, who is in the zone, who is still in
    /// the instance) and writes back what they return.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything the round does next is derived from the synced state and the server clock,
    /// never from a counter that lives on the owner alone. That is what makes an owner leaving
    /// harmless (VERSUS_MODE section 3.4): the new owner reads the same phase, start time and
    /// roster the old one last serialized, asks <see cref="NextPhase"/> what the clock says,
    /// and carries on. The only owner-local data is the zone list, and that is rebuilt from
    /// player positions every 0.5 s.
    /// </para>
    /// <para>
    /// Id lists. A roster or zone list is an int array where 0 is an empty cell, a positive
    /// number is a player id, and the cells are kept packed (no zero before a non-zero one),
    /// so the order of the cells is the order of arrival. After the roster is locked nobody is
    /// removed any more: a player who leaves the instance keeps the cell with a negative id
    /// (<see cref="MarkLeft"/>), so the cell index, and the spawn slot that belongs to it,
    /// stay what everyone saw at the lock.
    /// </para>
    /// <para>
    /// The timeline (all server seconds, <c>start</c> is when the countdown began): the
    /// countdown lasts <see cref="CountdownSeconds"/>; the roster locks
    /// <see cref="LockLeadSeconds"/> before its end; at its end everybody who is on the
    /// roster teleports in and the round clock starts; the round lasts
    /// <see cref="RoundSeconds"/>. The numbers 8, 3, 2 and 8 are owner decisions
    /// (VERSUS_MODE section 6.1, 2.2); the 4 s the result phase holds is a project value.
    /// </para>
    /// </remarks>
    public static class VersusMatchMath
    {
        // ---- Phases (the numbering of LedgerPhase; 4 is reserved for the settling step B5 adds) ----
        public const int PhaseLobby = 0;
        public const int PhaseReady = 1;
        public const int PhasePreparing = 2;
        public const int PhasePlaying = 3;
        public const int PhaseResults = 5;

        public const int MaxPlayers = 8;
        public const int MinPlayers = 2;
        /// <summary>Capacity of the owner-local list of everyone standing in the zone.</summary>
        public const int ZoneCapacity = 32;

        public const double CountdownSeconds = 8.0;
        public const double LockLeadSeconds = 3.0;
        public const double RoundSeconds = VersusLevelRules.RoundSeconds;
        /// <summary>How long the result phase lasts before the roster is cleared (project value).</summary>
        public const double ResultsSeconds = 4.0;

        /// <summary>The owner's position re-check of the zone (owner decision, VERSUS_MODE 2.1).</summary>
        public const float ZoneRecheckSeconds = 0.5f;
        /// <summary>How often the owner looks at the clock.</summary>
        public const float TickSeconds = 0.1f;

        public static bool IsValidPhase(int phase)
        {
            return phase == PhaseLobby || phase == PhaseReady || phase == PhasePreparing
                || phase == PhasePlaying || phase == PhaseResults;
        }

        /// <summary>True from the lock on: the roster no longer changes, only marks leavers.</summary>
        public static bool IsLockedPhase(int phase)
        {
            return phase == PhasePreparing || phase == PhasePlaying || phase == PhaseResults;
        }

        // ------------------------------------------------------------------ timeline

        public static double LockAt(double start)
        {
            return start + CountdownSeconds - LockLeadSeconds;
        }

        /// <summary>When the roster teleports in and the round clock starts.</summary>
        public static double GoAt(double start)
        {
            return start + CountdownSeconds;
        }

        public static double PlayEnd(double start)
        {
            return GoAt(start) + RoundSeconds;
        }

        /// <summary>Seconds from <paramref name="now"/> until <paramref name="target"/>, never negative.</summary>
        public static float Remaining(double now, double target)
        {
            double left = target - now;
            return left > 0.0 ? (float)left : 0f;
        }

        /// <summary>The server time a finished round is stamped with: the real end, or the clock end if it was reached.</summary>
        public static double ResultStamp(double now, double start)
        {
            double end = PlayEnd(start);
            return now < end ? now : end;
        }

        /// <summary>
        /// The phase the clock and the roster call for. One step at a time: a caller that was
        /// away (a new owner) calls it again until it returns the phase it was given.
        /// </summary>
        /// <param name="rosterCount">Roster cells in use (<see cref="IdCount"/>).</param>
        /// <param name="activeCount">Roster cells whose player is still in the instance (<see cref="ActiveCount"/>).</param>
        /// <param name="mapPlayable">False when the chosen map has no spawn points: no countdown starts.</param>
        public static int NextPhase(int phase, double now, double start, double resultStamp,
            int rosterCount, int activeCount, bool mapPlayable)
        {
            if (phase == PhaseLobby)
            {
                return rosterCount >= MinPlayers && mapPlayable ? PhaseReady : PhaseLobby;
            }
            if (phase == PhaseReady)
            {
                if (rosterCount < MinPlayers || !mapPlayable) return PhaseLobby;
                return now >= LockAt(start) ? PhasePreparing : PhaseReady;
            }
            if (phase == PhasePreparing)
            {
                if (activeCount < MinPlayers) return PhaseLobby;
                return now >= GoAt(start) ? PhasePlaying : PhasePreparing;
            }
            if (phase == PhasePlaying)
            {
                if (activeCount < MinPlayers || now >= PlayEnd(start)) return PhaseResults;
                return PhasePlaying;
            }
            if (phase == PhaseResults)
            {
                return now >= resultStamp + ResultsSeconds ? PhaseLobby : PhaseResults;
            }
            return PhaseLobby;
        }

        /// <summary>True while a client on the roster should be inside the level (from the go time to the end).</summary>
        public static bool ShouldBeInRound(int phase, double now, double start)
        {
            if (phase != PhasePreparing && phase != PhasePlaying) return false;
            return now >= GoAt(start) && now < PlayEnd(start);
        }

        /// <summary>True once a client that entered the round of <paramref name="start"/> must go home.</summary>
        public static bool ShouldReturn(int phase, double now, double start, double currentStart)
        {
            // A different start time means the roster of this round is gone (a new round, or
            // the lobby after a cancel): whoever is still inside leaves.
            if (currentStart != start) return true;
            if (phase == PhaseResults || phase == PhaseLobby) return true;
            return now >= PlayEnd(start);
        }

        // ------------------------------------------------------------------ id lists

        /// <summary>Cells in use (non-zero), positive or negative.</summary>
        public static int IdCount(int[] ids)
        {
            if (ids == null) return 0;
            int count = 0;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] != 0) count++;
            }
            return count;
        }

        /// <summary>Cells whose player is still here (positive ids).</summary>
        public static int ActiveCount(int[] ids)
        {
            if (ids == null) return 0;
            int count = 0;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] > 0) count++;
            }
            return count;
        }

        /// <summary>The cell holding the player (positive id), or -1.</summary>
        public static int IndexOf(int[] ids, int playerId)
        {
            if (ids == null || playerId <= 0) return -1;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] == playerId) return i;
            }
            return -1;
        }

        public static bool Contains(int[] ids, int playerId)
        {
            return IndexOf(ids, playerId) >= 0;
        }

        /// <summary>
        /// Appends the player in the first empty cell when fewer than <paramref name="cap"/> cells
        /// are used and the player is not on the list. Returns whether it was added.
        /// </summary>
        public static bool TryAdd(int[] ids, int playerId, int cap)
        {
            if (ids == null || playerId <= 0 || cap <= 0) return false;
            if (Contains(ids, playerId)) return false;
            if (IdCount(ids) >= cap) return false;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] == 0)
                {
                    ids[i] = playerId;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Removes the player and packs the cells after it down by one. Returns whether it was there.</summary>
        public static bool RemoveCompact(int[] ids, int playerId)
        {
            int index = IndexOf(ids, playerId);
            if (index < 0) return false;
            for (int i = index; i < ids.Length - 1; i++) ids[i] = ids[i + 1];
            ids[ids.Length - 1] = 0;
            return true;
        }

        /// <summary>Keeps the cell but flags the player as gone (negative id). Returns whether it changed.</summary>
        public static bool MarkLeft(int[] ids, int playerId)
        {
            int index = IndexOf(ids, playerId);
            if (index < 0) return false;
            ids[index] = -playerId;
            return true;
        }

        public static void Clear(int[] ids)
        {
            if (ids == null) return;
            for (int i = 0; i < ids.Length; i++) ids[i] = 0;
        }

        // ------------------------------------------------------------------ roster rules

        /// <summary>
        /// The roster while it is still open (Lobby, Ready): members who are no longer in the zone
        /// are removed (the rest close up), members beyond <paramref name="cap"/> drop off the end,
        /// and zone members not yet listed join in the order the zone list has them until the cap
        /// is reached. Returns whether the roster changed.
        /// </summary>
        public static bool ReconcileRoster(int[] roster, int[] zoneIds, int cap)
        {
            if (roster == null) return false;
            bool changed = false;
            for (int i = roster.Length - 1; i >= 0; i--)
            {
                int id = roster[i];
                if (id <= 0) continue;
                if (!Contains(zoneIds, id))
                {
                    RemoveCompact(roster, id);
                    changed = true;
                }
            }
            while (IdCount(roster) > cap && cap >= 0)
            {
                int last = IdCount(roster) - 1;
                roster[last] = 0;
                changed = true;
            }
            if (zoneIds != null)
            {
                for (int i = 0; i < zoneIds.Length; i++)
                {
                    if (zoneIds[i] <= 0) continue;
                    if (TryAdd(roster, zoneIds[i], cap)) changed = true;
                }
            }
            return changed;
        }

        /// <summary>
        /// Drops the players who are no longer in the instance. An open roster closes up over them;
        /// a locked one keeps the cell and flags it (<see cref="MarkLeft"/>). Returns whether anything changed.
        /// </summary>
        public static bool PruneAbsent(int[] roster, int[] presentIds, bool locked)
        {
            if (roster == null) return false;
            bool changed = false;
            for (int i = roster.Length - 1; i >= 0; i--)
            {
                int id = roster[i];
                if (id <= 0) continue;
                if (Contains(presentIds, id)) continue;
                if (locked) MarkLeft(roster, id);
                else RemoveCompact(roster, id);
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// The most players a map takes: its recommended maximum, never more than
        /// <see cref="MaxPlayers"/>; a missing value (below 1) means no map limit.
        /// </summary>
        public static int CapFor(int recommendedMax)
        {
            if (recommendedMax < 1) return MaxPlayers;
            return recommendedMax > MaxPlayers ? MaxPlayers : recommendedMax;
        }

        // ------------------------------------------------------------------ spawn slots

        /// <summary>The first spawn group (0..3) for a seed; any int, including negatives, gives a group.</summary>
        public static int DrawFirstGroup(int seed)
        {
            // int only: Udon exposes no long % int. |seed % n| equals |seed| % n for every int.
            int r = seed % VersusSpawnMath.GroupCount;
            return r < 0 ? -r : r;
        }

        /// <summary>
        /// Fills <paramref name="slots"/> with the original spawn slot of each roster cell: the cell
        /// order follows <see cref="VersusSpawnMath.SlotForPlayer"/>, whole groups from the drawn
        /// one. Cells past <paramref name="count"/> get -1. Cells of a locked roster that were
        /// emptied by a leaver keep their slot (the roster does not close up after the lock).
        /// </summary>
        public static void AssignSlots(int[] slots, int count, int firstGroup)
        {
            if (slots == null) return;
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i] = i < count ? VersusSpawnMath.SlotForPlayer(i, firstGroup) : -1;
            }
        }

        // ------------------------------------------------------------------ zone

        /// <summary>
        /// Whether a point is inside an axis-aligned box given by its centre and half extents
        /// (edges count as inside). The owner's 0.5 s position check; the box is the zone's.
        /// </summary>
        public static bool IsInsideBox(float px, float py, float pz,
            float cx, float cy, float cz, float halfX, float halfY, float halfZ)
        {
            return Mathf.Abs(px - cx) <= halfX && Mathf.Abs(py - cy) <= halfY
                && Mathf.Abs(pz - cz) <= halfZ;
        }
    }
}
