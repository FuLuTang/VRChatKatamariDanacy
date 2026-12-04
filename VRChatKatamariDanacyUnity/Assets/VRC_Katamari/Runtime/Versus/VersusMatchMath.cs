namespace VRCKatamari.Versus
{
    /// <summary>
    /// The versus round's skeleton as pure functions: the roster (who has joined, in which
    /// order), the votes for the map, the phase clock, the spawn-group draw and the join cap the
    /// maps give. The synced behaviour (<c>VersusMatch</c>) only feeds these the synced state
    /// and the facts it can see (server time, who is still in the instance) and writes back
    /// what they return.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Joining is a click (owner 2026-12-04), not a position: a player asks the arbiter's owner
    /// to join, leave or vote (<see cref="ApplyRequest"/>), and the roster stays until the player
    /// leaves by choice or leaves the instance, so it survives from one round into the next.
    /// A round starts only when somebody on the roster asks for it (<see cref="CanStartRound"/>):
    /// the clock never starts a countdown by itself, not for the first round and not for any
    /// later one.
    /// </para>
    /// <para>
    /// Everything the round does next is derived from the synced state and the server clock,
    /// never from a counter that lives on the owner alone. That is what makes an owner leaving
    /// harmless (VERSUS_MODE section 3.4): the new owner reads the same phase, start time, roster
    /// and votes the old one last serialized, asks <see cref="NextPhase"/> what the clock says,
    /// and carries on. Nothing is owner-local except the instance scan, which is repeated.
    /// </para>
    /// <para>
    /// Id lists. A roster is an int array where 0 is an empty cell, a positive number is a
    /// player id, and the cells are kept packed (no zero before a non-zero one), so the order of
    /// the cells is the order of joining. <c>votes</c> is a parallel byte array: 0 = no vote,
    /// n = the map with index n - 1; an empty cell has no vote. After the roster is locked nobody
    /// is removed any more: a player who leaves keeps the cell with a negative id
    /// (<see cref="MarkLeft"/>), so the cell index, and the spawn slot that belongs to it, stay
    /// what everyone saw at the lock. The flagged cells close up when the round is over
    /// (<see cref="ResetForNextRound"/>).
    /// </para>
    /// <para>
    /// The timeline (all server seconds, <c>start</c> is when the countdown began): the
    /// countdown lasts <see cref="CountdownSeconds"/>; the roster locks and the map is decided
    /// <see cref="LockLeadSeconds"/> before its end; at its end everybody who is on the roster
    /// teleports in and the round clock starts; the round lasts <see cref="RoundSeconds"/>. The
    /// numbers 8, 3, 2 and 8 are owner decisions (VERSUS_MODE section 6.1, 2.2). The result phase
    /// lasts <see cref="ResultsSeconds"/>, the 18 s of the show (owner 2026-12-04); the lobby then takes
    /// the standing roster back and waits for the next start, while each client finishes the pillars'
    /// 10 s hold locally (<see cref="ShowHoldSeconds"/>).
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

        // ---- Requests a player sends to the owner ----
        public const int RequestJoin = 0;
        public const int RequestLeave = 1;
        public const int RequestVote = 2;
        public const int RequestStart = 3;

        // ---- How the round's map came about / how the countdown ended (a synced byte the board reads) ----
        public const int LockNoteVote = 0;
        public const int LockNoteTie = 1;
        public const int LockNoteNoVoteLast = 2;
        public const int LockNoteNoVoteFirst = 3;
        /// <summary>The countdown fell below the minimum players and went back to the lobby.</summary>
        public const int LockNoteCancelled = 4;

        /// <summary>The value of a vote cell that has not voted.</summary>
        public const int NoVote = 0;

        public const double CountdownSeconds = 8.0;
        public const double LockLeadSeconds = 3.0;
        public const double RoundSeconds = VersusLevelRules.RoundSeconds;
        /// <summary>The result show, and so the result phase: the show must be watched together (owner 2026-12-04).</summary>
        public const double ResultsSeconds = 18.0;
        /// <summary>
        /// How long the pillars of the show stay up after it, and the second they take to sink. These are not
        /// part of any phase: every client plays them locally in the lobby from the show's start time
        /// (<c>VersusMatch.GetShowStart</c>), never synced and never holding up a start; a client sent into a
        /// new round puts them away at once.
        /// </summary>
        public const double ShowHoldSeconds = 10.0;
        public const double ShowSinkSeconds = 1.0;
        /// <summary>The show's own length including the local tail (18 + 10 + 1 s).</summary>
        public const double ShowTotalSeconds = ResultsSeconds + ShowHoldSeconds + ShowSinkSeconds;

        /// <summary>How often the owner looks at who is still in the instance.</summary>
        public const float PresenceCheckSeconds = 0.5f;
        /// <summary>How often the owner looks at the clock.</summary>
        public const float TickSeconds = 0.1f;

        public static bool IsValidPhase(int phase)
        {
            return phase == PhaseLobby || phase == PhaseReady || phase == PhasePreparing
                || phase == PhasePlaying || phase == PhaseResults;
        }

        /// <summary>True before the lock: players may join, leave and change their vote.</summary>
        public static bool IsOpenPhase(int phase)
        {
            return phase == PhaseLobby || phase == PhaseReady;
        }

        /// <summary>
        /// True while a click on "join" counts: before the lock, and during the results (the player
        /// joins the next round; the round that just ended is closed to joiners).
        /// </summary>
        public static bool IsJoinPhase(int phase)
        {
            return phase == PhaseLobby || phase == PhaseReady || phase == PhaseResults;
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
        /// <param name="hasMap">False when no map can be played (none has its spawn points): a countdown cannot run.</param>
        /// <remarks>
        /// The lobby never leaves by the clock: it goes to <see cref="PhaseReady"/> only when a roster
        /// member asked to start (<see cref="CanStartRound"/>), which the owner applies itself.
        /// </remarks>
        public static int NextPhase(int phase, double now, double start, double resultStamp,
            int rosterCount, int activeCount, bool hasMap)
        {
            if (phase == PhaseLobby)
            {
                return PhaseLobby;
            }
            if (phase == PhaseReady)
            {
                if (rosterCount < MinPlayers || !hasMap) return PhaseLobby;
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

        /// <summary>
        /// Whether a "start" request begins the countdown: the lobby, a player on the roster, at least
        /// <see cref="MinPlayers"/> players still here, and a map that can be played. Idempotent: once the
        /// countdown runs the phase is no longer the lobby.
        /// </summary>
        public static bool CanStartRound(int phase, int[] ids, int playerId, bool hasMap)
        {
            if (phase != PhaseLobby || !hasMap) return false;
            if (!Contains(ids, playerId)) return false;
            return ActiveCount(ids) >= MinPlayers;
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

        /// <summary>
        /// True when the roster cell a client entered with holds its own id flagged as gone (<see cref="MarkLeft"/>): the
        /// player forfeited a locked round and goes home while the others play on.
        /// </summary>
        public static bool HasForfeited(int cellId, int playerId)
        {
            return playerId > 0 && cellId == -playerId;
        }

        // ------------------------------------------------------------------ roster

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
        /// Appends the player in the first empty cell (no vote yet) when fewer than <paramref name="cap"/>
        /// players are on the list and the player is not on it. The cells of players who left a locked
        /// roster stay taken (the cell index is what the round and its show refer to), so a roster whose
        /// cells are all used refuses a joiner even when fewer than <paramref name="cap"/> are still here.
        /// Returns whether it was added.
        /// </summary>
        public static bool TryJoin(int[] ids, byte[] votes, int playerId, int cap)
        {
            if (ids == null || votes == null || playerId <= 0 || cap <= 0) return false;
            if (Contains(ids, playerId)) return false;
            if (ActiveCount(ids) >= cap) return false;
            for (int i = 0; i < ids.Length && i < votes.Length; i++)
            {
                if (ids[i] == 0)
                {
                    ids[i] = playerId;
                    votes[i] = (byte)NoVote;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether a join click would be accepted now (what enables the join button).</summary>
        public static bool CanJoinNow(int phase, int[] ids, int playerId, int cap)
        {
            if (!IsJoinPhase(phase) || ids == null || playerId <= 0 || cap <= 0) return false;
            if (Contains(ids, playerId)) return false;
            return ActiveCount(ids) < cap && IdCount(ids) < ids.Length;
        }

        /// <summary>Removes the player (and the vote) and packs the cells after it down by one. Returns whether it was there.</summary>
        public static bool RemoveCompact(int[] ids, byte[] votes, int playerId)
        {
            int index = IndexOf(ids, playerId);
            if (index < 0 || votes == null) return false;
            for (int i = index; i < ids.Length - 1; i++)
            {
                ids[i] = ids[i + 1];
                votes[i] = votes[i + 1];
            }
            ids[ids.Length - 1] = 0;
            votes[ids.Length - 1] = (byte)NoVote;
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

        /// <summary>
        /// A player leaves (by choice or by leaving the instance): an open roster closes up over
        /// them, a locked one keeps the cell and flags it. Returns whether anything changed.
        /// </summary>
        public static bool TryLeave(int[] ids, byte[] votes, int playerId, bool locked)
        {
            if (locked) return MarkLeft(ids, playerId);
            return RemoveCompact(ids, votes, playerId);
        }

        /// <summary>
        /// Drops the players who are no longer in the instance (<see cref="TryLeave"/> for each).
        /// Returns whether anything changed.
        /// </summary>
        public static bool PruneAbsent(int[] ids, byte[] votes, int[] presentIds, bool locked)
        {
            if (ids == null) return false;
            bool changed = false;
            for (int i = ids.Length - 1; i >= 0; i--)
            {
                int id = ids[i];
                if (id <= 0) continue;
                if (Contains(presentIds, id)) continue;
                if (TryLeave(ids, votes, id, locked)) changed = true;
            }
            return changed;
        }

        /// <summary>
        /// The round is over (or was cancelled): the cells of players who left close up and every
        /// vote is cleared, so the roster stays and the next gathering votes again.
        /// </summary>
        public static void ResetForNextRound(int[] ids, byte[] votes)
        {
            if (ids == null || votes == null) return;
            for (int i = ids.Length - 1; i >= 0; i--)
            {
                if (ids[i] >= 0) continue;
                for (int k = i; k < ids.Length - 1; k++) ids[k] = ids[k + 1];
                ids[ids.Length - 1] = 0;
            }
            for (int i = 0; i < votes.Length; i++) votes[i] = (byte)NoVote;
        }

        // ------------------------------------------------------------------ maps and votes

        /// <summary>
        /// The most players the roster takes: the largest recommended maximum (capped at
        /// <see cref="MaxPlayers"/>, a missing value means no map limit) among the maps that can be
        /// played; 0 when none can. So the roster can always be held by at least one map.
        /// </summary>
        public static int JoinCap(int[] recommended, bool[] playable)
        {
            if (playable == null) return 0;
            int best = 0;
            for (int i = 0; i < playable.Length; i++)
            {
                if (!playable[i]) continue;
                int rec = recommended != null && i < recommended.Length ? recommended[i] : 0;
                int cap = CapFor(rec);
                if (cap > best) best = cap;
            }
            return best;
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

        /// <summary>A map can win the vote when it can be played and takes the whole roster.</summary>
        public static bool IsEligible(int mapIndex, int rosterCount, int[] recommended, bool[] playable)
        {
            if (playable == null || mapIndex < 0 || mapIndex >= playable.Length) return false;
            if (!playable[mapIndex]) return false;
            int rec = recommended != null && mapIndex < recommended.Length ? recommended[mapIndex] : 0;
            return CapFor(rec) >= rosterCount;
        }

        /// <summary>The map the player voted for, or -1 (no vote, not on the roster).</summary>
        public static int VoteOf(int[] ids, byte[] votes, int playerId)
        {
            int index = IndexOf(ids, playerId);
            if (index < 0 || votes == null || index >= votes.Length) return -1;
            int v = votes[index];
            return v == NoVote ? -1 : v - 1;
        }

        /// <summary>Votes for a map from players still on the roster.</summary>
        public static int VotesFor(int[] ids, byte[] votes, int mapIndex)
        {
            if (ids == null || votes == null || mapIndex < 0) return 0;
            int count = 0;
            for (int i = 0; i < ids.Length && i < votes.Length; i++)
            {
                if (ids[i] > 0 && votes[i] == mapIndex + 1) count++;
            }
            return count;
        }

        /// <summary>
        /// Sets (or changes) the vote of a roster member. False when the player is not on the roster,
        /// the map does not exist, cannot be played or cannot hold the whole roster
        /// (<see cref="IsEligible"/>), or the vote is already that.
        /// </summary>
        public static bool TrySetVote(int[] ids, byte[] votes, int playerId, int mapIndex, int[] recommended,
            bool[] playable)
        {
            int index = IndexOf(ids, playerId);
            if (index < 0 || votes == null || index >= votes.Length) return false;
            if (mapIndex > 253) return false;
            if (!IsEligible(mapIndex, ActiveCount(ids), recommended, playable)) return false;
            if (votes[index] == mapIndex + 1) return false;
            votes[index] = (byte)(mapIndex + 1);
            return true;
        }

        /// <summary>
        /// Clears the votes for maps that can no longer hold the roster (it grew past the map's
        /// recommended maximum): such a vote is void, and its voter may vote again. Returns whether
        /// anything was cleared.
        /// </summary>
        public static bool VoidIneligibleVotes(int[] ids, byte[] votes, int[] recommended, bool[] playable)
        {
            if (ids == null || votes == null) return false;
            int roster = ActiveCount(ids);
            bool changed = false;
            for (int i = 0; i < ids.Length && i < votes.Length; i++)
            {
                if (votes[i] == NoVote) continue;
                if (IsEligible(votes[i] - 1, roster, recommended, playable)) continue;
                votes[i] = (byte)NoVote;
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// Applies one request of a player to the roster and votes. Idempotent: a request that
        /// changes nothing returns false. Joining and voting only count before the lock; leaving
        /// always counts (an open roster closes up, a locked one flags the cell). A join also voids
        /// the votes the bigger roster made ineligible. <see cref="RequestStart"/> changes no roster
        /// and is answered by <see cref="CanStartRound"/>, which the owner applies to the phase.
        /// </summary>
        /// <param name="isPresent">The player is in the instance (the owner checked).</param>
        public static bool ApplyRequest(int phase, int[] ids, byte[] votes, int playerId, int kind,
            int arg, int cap, int[] recommended, bool[] playable, bool isPresent)
        {
            if (playerId <= 0 || !isPresent) return false;
            if (kind == RequestJoin)
            {
                if (!IsJoinPhase(phase) || !TryJoin(ids, votes, playerId, cap)) return false;
                VoidIneligibleVotes(ids, votes, recommended, playable);
                return true;
            }
            if (kind == RequestLeave)
            {
                return TryLeave(ids, votes, playerId, IsLockedPhase(phase));
            }
            if (kind == RequestVote)
            {
                return IsOpenPhase(phase) && TrySetVote(ids, votes, playerId, arg, recommended, playable);
            }
            return false;
        }

        /// <summary>
        /// The map that wins when the roster locks: the eligible map with the most votes; a tie is
        /// drawn with the seed; with no vote for an eligible map the last map stays when it is
        /// eligible, else the first eligible one. -1 when no map is eligible.
        /// </summary>
        public static int ChooseMap(int[] ids, byte[] votes, int[] recommended, bool[] playable,
            int lastMap, int seed)
        {
            int note = LockNoteVote;
            return ChooseMapWithNote(ids, votes, recommended, playable, lastMap, seed, out note);
        }

        /// <summary>
        /// <see cref="ChooseMap"/> that also says how the map came about (<c>LockNote*</c>): the most votes,
        /// a drawn tie, nobody voted and the last map stayed, or nobody voted and the first eligible map
        /// was taken (also the note when no map is eligible and -1 comes back).
        /// </summary>
        public static int ChooseMapWithNote(int[] ids, byte[] votes, int[] recommended, bool[] playable,
            int lastMap, int seed, out int note)
        {
            note = LockNoteNoVoteFirst;
            if (playable == null) return -1;
            int maps = playable.Length;
            int roster = ActiveCount(ids);
            int best = 0;
            int tied = 0;
            for (int m = 0; m < maps; m++)
            {
                if (!IsEligible(m, roster, recommended, playable)) continue;
                int count = VotesFor(ids, votes, m);
                if (count > best)
                {
                    best = count;
                    tied = 1;
                }
                else if (count == best && count > 0)
                {
                    tied = tied + 1;
                }
            }
            if (best > 0)
            {
                note = tied > 1 ? LockNoteTie : LockNoteVote;
                int pick = DrawIndex(seed, tied);
                for (int m = 0; m < maps; m++)
                {
                    if (!IsEligible(m, roster, recommended, playable)) continue;
                    if (VotesFor(ids, votes, m) != best) continue;
                    if (pick == 0) return m;
                    pick = pick - 1;
                }
            }
            if (IsEligible(lastMap, roster, recommended, playable))
            {
                note = LockNoteNoVoteLast;
                return lastMap;
            }
            note = LockNoteNoVoteFirst;
            for (int m = 0; m < maps; m++)
            {
                if (IsEligible(m, roster, recommended, playable)) return m;
            }
            return -1;
        }

        // ------------------------------------------------------------------ draws

        /// <summary>A number in 0..count-1 from a seed (any int, including negatives); 0 when count is below 1.</summary>
        public static int DrawIndex(int seed, int count)
        {
            if (count < 1) return 0;
            // int only: Udon exposes no long % int. |seed % n| equals |seed| % n for every int.
            int r = seed % count;
            return r < 0 ? -r : r;
        }

        /// <summary>The first spawn group (0..3) for a seed.</summary>
        public static int DrawFirstGroup(int seed)
        {
            return DrawIndex(seed, VersusSpawnMath.GroupCount);
        }

        // ------------------------------------------------------------------ spawn slots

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
    }
}
