namespace VRCKatamari.Versus
{
    /// <summary>
    /// What the versus boards show and which buttons work, as pure functions of the arbiter's state
    /// (panel-design 1204-3 west wall, 1204-4 north wall, 1204-9). The display behaviours only read
    /// <c>VersusMatch</c>, ask these functions what to draw, and draw it; no rule lives in them.
    /// Words are <see cref="VersusStatusText"/>'s.
    /// </summary>
    /// <remarks>
    /// Everything is codes and numbers (U# has no user structs): a map row has one of the
    /// <c>Row*</c> states, each of the two right-column button slots has one of the <c>Slot*</c>
    /// kinds, and the blackboard has one of the <c>North*</c> modes.
    /// </remarks>
    public static class VersusBoardMath
    {
        // ------------------------------------------------------------------ left column: map rows

        public const int RowNormal = 0;
        public const int RowMine = 1;
        /// <summary>The roster outgrew the map's recommended maximum: the row is grey and its votes are void.</summary>
        public const int RowOverCap = 2;
        /// <summary>The map has no playable level yet.</summary>
        public const int RowSoon = 3;
        /// <summary>After the lock, a map that was not chosen.</summary>
        public const int RowLockedOther = 4;
        /// <summary>After the lock, the map of this round.</summary>
        public const int RowDecided = 5;

        public const int MaxChips = 5;

        /// <summary>The state of one map row for the local player.</summary>
        /// <param name="roster">Players still on the roster.</param>
        /// <param name="decided">The map of this round (valid from the lock on).</param>
        /// <param name="myVote">The map the local player voted for, or -1.</param>
        public static int RowState(int phase, int roster, int map, int decided, int myVote, int recommended,
            bool playable)
        {
            if (!playable) return RowSoon;
            if (VersusMatchMath.IsLockedPhase(phase))
            {
                return map == decided ? RowDecided : RowLockedOther;
            }
            if (roster > VersusMatchMath.CapFor(recommended)) return RowOverCap;
            return myVote == map ? RowMine : RowNormal;
        }

        /// <summary>A grey row.</summary>
        public static bool RowDimmed(int state)
        {
            return state == RowSoon || state == RowOverCap || state == RowLockedOther;
        }

        /// <summary>A gold-framed row.</summary>
        public static bool RowFramed(int state)
        {
            return state == RowMine || state == RowDecided;
        }

        /// <summary>The row's vote chips and count are drawn (not for a map that cannot be voted for).</summary>
        public static bool RowShowsVotes(int state)
        {
            return state != RowSoon && state != RowOverCap;
        }

        /// <summary>Which tag a row carries: 0 none, 1 "your vote", 2 "this round", 3 "soon", 4 the over-cap reason.</summary>
        public static int RowTag(int state)
        {
            if (state == RowMine) return 1;
            if (state == RowDecided) return 2;
            if (state == RowSoon) return 3;
            if (state == RowOverCap) return 4;
            return 0;
        }

        /// <summary>Whether a press on the row votes: before the lock, for a roster member, on a row that can take votes.</summary>
        public static bool RowClickable(int phase, bool member, int state)
        {
            return VersusMatchMath.IsOpenPhase(phase) && member && (state == RowNormal || state == RowMine);
        }

        /// <summary>How many vote chips a row draws (at most <see cref="MaxChips"/>).</summary>
        public static int ChipsShown(int votes)
        {
            if (votes < 0) return 0;
            return votes > MaxChips ? MaxChips : votes;
        }

        /// <summary>The "+N" after the chips (0 = none).</summary>
        public static int ChipsExtra(int votes)
        {
            return votes > MaxChips ? votes - MaxChips : 0;
        }

        // ------------------------------------------------------------------ right column

        public const int SlotNone = 0;
        public const int SlotJoin = 1;
        public const int SlotStart = 2;
        public const int SlotStartMissing = 3;
        public const int SlotLeave = 4;
        public const int SlotLeaveForfeit = 5;
        public const int SlotLeaveNext = 6;
        public const int SlotJoinNext = 7;
        public const int SlotFull = 8;
        public const int SlotLockedJoin = 9;

        // How a slot is drawn.
        public const int StyleTomato = 0;
        public const int StyleOat = 1;
        public const int StyleWarn = 2;
        public const int StyleGrey = 3;

        /// <summary>True while the right column is the spectator remote (the match is running).</summary>
        public static bool IsSpectateView(int phase)
        {
            return phase == VersusMatchMath.PhasePlaying;
        }

        /// <summary>
        /// The roster list under the signup column is shown while the column is the signup; the spectator remote takes
        /// the whole column (its follow-who buttons already list the players), so the list is hidden then (1204-3 state 6).
        /// </summary>
        public static bool RosterVisible(int phase)
        {
            return !IsSpectateView(phase);
        }

        /// <summary>
        /// The main button slot (y 540): join or start in the lobby, nothing otherwise. A full roster
        /// shows a grey "full" instead of "join".
        /// </summary>
        public static int MainSlot(int phase, bool member, int active, bool full)
        {
            if (phase != VersusMatchMath.PhaseLobby) return SlotNone;
            if (!member) return full ? SlotFull : SlotJoin;
            return active >= VersusMatchMath.MinPlayers ? SlotStart : SlotStartMissing;
        }

        /// <summary>The second button slot (y 790): leave, or join while the countdown runs and during the results.</summary>
        public static int SecondSlot(int phase, bool member, bool full)
        {
            if (phase == VersusMatchMath.PhaseLobby) return member ? SlotLeave : SlotNone;
            if (phase == VersusMatchMath.PhaseReady)
            {
                if (member) return SlotLeave;
                return full ? SlotFull : SlotJoin;
            }
            if (phase == VersusMatchMath.PhasePreparing) return member ? SlotLeaveForfeit : SlotLockedJoin;
            if (phase == VersusMatchMath.PhaseResults)
            {
                if (member) return SlotLeaveNext;
                return full ? SlotFull : SlotJoinNext;
            }
            return SlotNone;
        }

        public static bool SlotEnabled(int kind)
        {
            return kind != SlotNone && kind != SlotStartMissing && kind != SlotFull && kind != SlotLockedJoin;
        }

        /// <summary>The request a slot sends (<c>VersusMatchMath.Request*</c>), or -1 for a slot that does nothing.</summary>
        public static int SlotRequest(int kind)
        {
            if (kind == SlotJoin || kind == SlotJoinNext) return VersusMatchMath.RequestJoin;
            if (kind == SlotStart) return VersusMatchMath.RequestStart;
            if (kind == SlotLeave || kind == SlotLeaveForfeit || kind == SlotLeaveNext) return VersusMatchMath.RequestLeave;
            return -1;
        }

        public static int SlotStyle(int kind)
        {
            if (kind == SlotJoin || kind == SlotStart || kind == SlotJoinNext) return StyleTomato;
            if (kind == SlotLeaveForfeit) return StyleWarn;
            if (kind == SlotStartMissing || kind == SlotFull || kind == SlotLockedJoin) return StyleGrey;
            return StyleOat;
        }

        public static string SlotLabel(int kind, int missing, int cap)
        {
            if (kind == SlotJoin) return VersusStatusText.LabelJoin;
            if (kind == SlotStart) return VersusStatusText.LabelStart;
            if (kind == SlotStartMissing) return VersusStatusText.LabelStartMissing(missing);
            if (kind == SlotLeave) return VersusStatusText.LabelLeave;
            if (kind == SlotLeaveForfeit) return VersusStatusText.LabelLeaveForfeit;
            if (kind == SlotLeaveNext) return VersusStatusText.LabelLeaveNext;
            if (kind == SlotJoinNext) return VersusStatusText.LabelJoinNext;
            if (kind == SlotFull) return VersusStatusText.LabelFull(cap);
            if (kind == SlotLockedJoin) return VersusStatusText.LabelLockedJoin;
            return "";
        }

        /// <summary>Players still missing for a start (0 once two are on the roster).</summary>
        public static int Missing(int active)
        {
            int missing = VersusMatchMath.MinPlayers - active;
            return missing > 0 ? missing : 0;
        }

        // ---- the status area (y 230-520): a note, a headline and a sub line, or the countdown ----

        /// <summary>Shows the big countdown number (Ready, Preparing) instead of the headline.</summary>
        public static bool ShowsCountdown(int phase)
        {
            return phase == VersusMatchMath.PhaseReady || phase == VersusMatchMath.PhasePreparing;
        }

        /// <summary>The big number: whole seconds to the go time, never below 0.</summary>
        public static int CountdownNumber(float secondsToGo)
        {
            return VersusStatusText.CeilSeconds(secondsToGo);
        }

        /// <summary>The countdown bar's fill, 0..1 (seconds left of the 8).</summary>
        public static float BarFill(float secondsToGo)
        {
            float fraction = secondsToGo / (float)VersusMatchMath.CountdownSeconds;
            if (fraction < 0f) return 0f;
            return fraction > 1f ? 1f : fraction;
        }

        /// <summary>Where the lock tick sits on the bar, 0..1 from the left: the last 3 s are locked.</summary>
        public static float BarLockTick()
        {
            return (float)(VersusMatchMath.LockLeadSeconds / VersusMatchMath.CountdownSeconds);
        }

        /// <summary>The right column's title: "signup", "spectating" while the match runs, "results" after it.</summary>
        public static string RightTitle(int phase)
        {
            if (phase == VersusMatchMath.PhasePlaying) return VersusStatusText.TitleSpectate;
            if (phase == VersusMatchMath.PhaseResults) return VersusStatusText.ResultsHead;
            return VersusStatusText.TitleSignup;
        }

        /// <summary>The note above the headline (lobby only), or "".</summary>
        public static string Note(int phase, int lockNote, double secondsSinceResults, bool hasResults)
        {
            if (phase != VersusMatchMath.PhaseLobby) return "";
            if (lockNote == VersusMatchMath.LockNoteCancelled) return VersusStatusText.NoteCancelled;
            if (hasResults && secondsSinceResults >= 0.0 && secondsSinceResults < NoteJustFinishedSeconds)
                return VersusStatusText.NoteJustFinished;
            return "";
        }

        /// <summary>How long "just finished a round" stays on the board after the results.</summary>
        public const double NoteJustFinishedSeconds = 120.0;

        public static string Headline(int phase, int active)
        {
            if (phase == VersusMatchMath.PhaseResults) return VersusStatusText.ResultsLook;
            if (phase == VersusMatchMath.PhasePreparing) return VersusStatusText.LockedHead;
            if (phase == VersusMatchMath.PhaseReady) return VersusStatusText.CountSeconds;
            int missing = Missing(active);
            return missing > 0 ? VersusStatusText.HeadMissing(missing) : VersusStatusText.HeadCanStart;
        }

        /// <summary>The line under the headline (or beside the big number).</summary>
        public static string SubLine(int phase, int active, bool hadNote)
        {
            if (phase == VersusMatchMath.PhaseResults) return VersusStatusText.ResultsSoon;
            if (phase == VersusMatchMath.PhasePreparing) return VersusStatusText.LockedSub;
            if (phase == VersusMatchMath.PhaseReady) return "";
            if (Missing(active) > 0) return hadNote ? "" : VersusStatusText.SubNeedTwo;
            return VersusStatusText.SubAnyoneStarts;
        }

        /// <summary>The line at y 640 (only where the main slot is empty): the forfeit warning, or the results line.</summary>
        public static string HintLine(int phase, bool member)
        {
            if (phase == VersusMatchMath.PhasePreparing && member) return VersusStatusText.LockedWarning;
            if (phase == VersusMatchMath.PhaseResults)
                return member ? VersusStatusText.ResultsKept : VersusStatusText.ResultsJoinNext;
            return "";
        }

        /// <summary>The countdown's amber third line ("last 3 s lock the roster"), Ready only.</summary>
        public static string CountdownNote(int phase)
        {
            return phase == VersusMatchMath.PhaseReady ? VersusStatusText.CountLockSoon : "";
        }

        // ------------------------------------------------------------------ the roster list

        /// <summary>One roster row: 0 empty, 1 a player, 2 a player who left a locked roster.</summary>
        public static int RosterRowKind(int cellId)
        {
            if (cellId > 0) return 1;
            return cellId < 0 ? 2 : 0;
        }

        /// <summary>The player count of the header: the players still here.</summary>
        public static int RosterShown(int[] ids)
        {
            return VersusMatchMath.ActiveCount(ids);
        }

        // ------------------------------------------------------------------ the north wall

        public const int NorthIdle = 0;
        public const int NorthLast = 1;
        public const int NorthPlay = 2;
        /// <summary>The result show (1204-4 states 5-8): the first 18 s after a round ended.</summary>
        public const int NorthShow = 3;

        /// <summary>
        /// What the blackboard shows: the empty hint, the result show (the first 18 s after the last round ended,
        /// <paramref name="secondsSinceLastEnd"/> on the server clock, negative when none ended), the last round's
        /// result after it, or the running match.
        /// </summary>
        public static int NorthMode(int phase, bool hasLastRound, double secondsSinceLastEnd)
        {
            if (phase == VersusMatchMath.PhasePlaying) return NorthPlay;
            if (!hasLastRound) return NorthIdle;
            float t = (float)secondsSinceLastEnd;
            if (VersusShowMath.IsOnBoard(t)) return NorthShow;
            // A clock a little behind the end stamp must not show the new ranking before the show reveals it.
            if (phase == VersusMatchMath.PhaseResults && t < VersusShowMath.ShowEndAt) return NorthShow;
            return NorthLast;
        }

        /// <summary>
        /// The pitch of a list of <paramref name="count"/> rows stacked from <paramref name="top"/> that must end above
        /// <paramref name="bottom"/> (canvas mm): the design pitch, or less when the rows would not fit. The rows are then
        /// scaled by pitch / design pitch, so a long list gets a smaller block and nothing overlaps.
        /// </summary>
        public static float RowPitch(int count, float top, float bottom, float designPitch)
        {
            if (count < 1) return designPitch;
            float pitch = (bottom - top) / count;
            if (pitch > designPitch) pitch = designPitch;
            return pitch;
        }

        /// <summary>Scores are hidden (all "?????", only the order shown) in the last minute of the match.</summary>
        public const float HideScoresSeconds = 60f;

        public static bool ScoresHidden(int phase, float secondsLeft)
        {
            return phase == VersusMatchMath.PhasePlaying && secondsLeft <= HideScoresSeconds;
        }

        public static string ScoreText(int score, bool hidden)
        {
            return hidden ? VersusStatusText.ScoreHidden : VersusStatusText.ScoreLine(score);
        }

        /// <summary>
        /// Orders the players still on the roster (positive id) by score, highest first, ties by the
        /// lower roster cell. Writes the cells into <paramref name="order"/> and returns how many.
        /// </summary>
        public static int RankOrder(int[] ids, int[] scores, int[] order)
        {
            if (ids == null || scores == null || order == null) return 0;
            int count = 0;
            for (int i = 0; i < ids.Length && i < scores.Length; i++)
            {
                if (ids[i] <= 0 || count >= order.Length) continue;
                // Insert i after every cell that scores at least as much (cells come in ascending order,
                // so equal scores keep the lower cell first).
                int at = count;
                while (at > 0 && scores[order[at - 1]] < scores[i])
                {
                    order[at] = order[at - 1];
                    at = at - 1;
                }
                order[at] = i;
                count = count + 1;
            }
            return count;
        }

        /// <summary>
        /// The player ids in rank order: entry r is the id of the player <see cref="RankOrder"/> puts r-th.
        /// The boards read names from this list, so a row's name and its place can never come from
        /// different roster cells. Returns how many are ranked.
        /// </summary>
        public static int RankIds(int[] ids, int[] scores, int[] rankedIds)
        {
            if (ids == null || scores == null || rankedIds == null) return 0;
            int[] order = new int[rankedIds.Length];
            int count = RankOrder(ids, scores, order);
            for (int r = 0; r < count; r++) rankedIds[r] = ids[order[r]];
            return count;
        }

        /// <summary>
        /// The place of the <paramref name="position"/>-th entry of an order from <see cref="RankOrder"/>:
        /// players with the same score share a place (1, 2, 2, 4).
        /// </summary>
        public static int RankOf(int[] scores, int[] order, int position)
        {
            if (scores == null || order == null || position < 0 || position >= order.Length) return 0;
            int at = position;
            while (at > 0 && scores[order[at - 1]] == scores[order[position]]) at = at - 1;
            return at + 1;
        }
    }
}
