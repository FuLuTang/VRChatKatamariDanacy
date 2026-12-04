namespace VRCKatamari.Versus
{
    /// <summary>
    /// The shared ledger's object-ownership side (VERSUS_MODE B4) as pure functions over caller-owned arrays:
    /// who took which prop, the claim rule, the increment ring and the full snapshot that carry the table to
    /// the other clients, and the numbers the result bonuses judge.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Rules, as <c>GrowthLedgerMath</c> has them (integer columns instead of strings, so the table can be
    /// synced): a claim names a prop by its row in the map's pickup host and a round generation; the first
    /// claim that reaches the owner takes the prop (<see cref="ClaimAccepted"/>), the same player asking again
    /// changes nothing (<see cref="ClaimAlreadyMine"/>: this is what makes a resend after the owner left safe),
    /// anybody else asking is refused (<see cref="ClaimTakenByOther"/>), and a claim of another round or outside
    /// the open window is refused. Only confirmed values count: the table is the confirmation.
    /// </para>
    /// <para>
    /// Sync. Every accepted claim is appended to a ring of <see cref="DeltaCapacity"/> entries and bumps
    /// the commit sequence. A receiver that has applied everything up to sequence s needs the ring to hold s+1
    /// to the newest; when it does not (it joined late, or missed more than a ring), it installs the latest
    /// snapshot first and applies the ring entries after the snapshot's sequence (<see cref="Reconcile"/>). The
    /// table is 4 bits a row (0 = free, 1-8 = the taker's roster cell + 1), so 1024 rows are 512 bytes.
    /// </para>
    /// </remarks>
    public static class VersusLedgerMath
    {
        public const int MaxRows = 1024;
        public const int MaxCells = VersusMatchMath.MaxPlayers;
        public const int DeltaCapacity = 32;
        public const int ClaimBatchMax = 8;

        // ResolveClaim results.
        public const int ClaimAccepted = 0;
        public const int ClaimAlreadyMine = 1;
        public const int ClaimTakenByOther = 2;
        public const int ClaimBadRow = 3;
        public const int ClaimStaleRound = 4;
        public const int ClaimNotOpen = 5;
        public const int ClaimBadCell = 6;

        // Reconcile results.
        public const int MergeIdle = 0;
        public const int MergeApplied = 1;
        public const int MergeGap = 2;
        public const int MergeSnapshotInstalled = 3;

        // ------------------------------------------------------------------ claims

        /// <summary>The generation of a round, from its start time: 16 bits, and a new round has a new one.</summary>
        public static int GenerationOf(double startTime)
        {
            if (startTime < 0.0) return 0;
            // Whole seconds modulo 65536 with casts and a subtraction only (no double remainder in Udon).
            double wraps = (double)((int)(startTime / 65536.0));
            return ((int)(startTime - wraps * 65536.0)) & 0xFFFF;
        }

        /// <summary>One claim as one int: the row in the low 16 bits, the round generation in the high 16.</summary>
        public static int PackClaim(int row, int generation)
        {
            return ((generation & 0xFFFF) << 16) | (row & 0xFFFF);
        }

        public static int ClaimRow(int claim)
        {
            return claim & 0xFFFF;
        }

        public static int ClaimGeneration(int claim)
        {
            return (claim >> 16) & 0xFFFF;
        }

        /// <summary>
        /// Decides one claim and, when it is the first, writes it into the table.
        /// </summary>
        /// <param name="owners">The table: 0 = free, cell + 1 = taken by that roster cell.</param>
        /// <param name="rowCount">Rows of the map in play.</param>
        /// <param name="open">The round is running and not past its deadline.</param>
        /// <param name="cellActive">The claimant is a player still in the round.</param>
        public static int ResolveClaim(byte[] owners, int rowCount, int cell, bool cellActive, bool open,
            int currentGeneration, int claim)
        {
            if (!open) return ClaimNotOpen;
            if (cell < 0 || cell >= MaxCells || !cellActive) return ClaimBadCell;
            if (ClaimGeneration(claim) != (currentGeneration & 0xFFFF)) return ClaimStaleRound;
            int row = ClaimRow(claim);
            if (owners == null || row < 0 || row >= rowCount || row >= owners.Length) return ClaimBadRow;
            int taker = owners[row];
            if (taker == 0)
            {
                owners[row] = (byte)(cell + 1);
                return ClaimAccepted;
            }
            return taker == cell + 1 ? ClaimAlreadyMine : ClaimTakenByOther;
        }

        // ------------------------------------------------------------------ the increment ring

        /// <summary>Appends an accepted claim; <paramref name="commitSeq"/> is the number of commits so far.</summary>
        public static void AppendDelta(ushort[] rows, byte[] cells, ref int commitSeq, int row, int cell)
        {
            if (rows == null || cells == null || rows.Length == 0 || rows.Length != cells.Length) return;
            int at = commitSeq % rows.Length;
            rows[at] = (ushort)row;
            cells[at] = (byte)cell;
            commitSeq = commitSeq + 1;
        }

        /// <summary>
        /// Applies ring entries <c>appliedSeq + 1 .. commitSeq</c> to the table. False when the ring no longer
        /// holds the first of them (more than a ring of commits were missed): nothing is changed then.
        /// </summary>
        public static bool TryApplyDeltas(byte[] view, int rowCount, ushort[] rows, byte[] cells, int commitSeq,
            ref int appliedSeq)
        {
            if (view == null || rows == null || cells == null || rows.Length == 0) return false;
            if (commitSeq < appliedSeq) return false;
            if (commitSeq - appliedSeq > rows.Length) return false;
            for (int seq = appliedSeq; seq < commitSeq; seq++)
            {
                int at = seq % rows.Length;
                int row = rows[at];
                if (row < rowCount && row < view.Length && view[row] == 0) view[row] = (byte)(cells[at] + 1);
            }
            appliedSeq = commitSeq;
            return true;
        }

        // ------------------------------------------------------------------ the snapshot

        /// <summary>Bytes of a packed snapshot of <paramref name="rowCount"/> rows (two rows to a byte).</summary>
        public static int PackedLength(int rowCount)
        {
            return (rowCount + 1) / 2;
        }

        /// <summary>Packs the table into 4 bits a row; the rest of <paramref name="packed"/> is zeroed.</summary>
        public static void PackOwners(byte[] owners, int rowCount, byte[] packed)
        {
            if (owners == null || packed == null) return;
            for (int i = 0; i < packed.Length; i++) packed[i] = 0;
            for (int row = 0; row < rowCount && row < owners.Length; row++)
            {
                int at = row / 2;
                if (at >= packed.Length) break;
                int nibble = owners[row] & 0x0F;
                if ((row & 1) == 0) packed[at] = (byte)(packed[at] | nibble);
                else packed[at] = (byte)(packed[at] | (nibble << 4));
            }
        }

        public static void UnpackOwners(byte[] packed, int rowCount, byte[] owners)
        {
            if (owners == null || packed == null) return;
            for (int i = 0; i < owners.Length; i++) owners[i] = 0;
            for (int row = 0; row < rowCount && row < owners.Length; row++)
            {
                int at = row / 2;
                if (at >= packed.Length) break;
                int value = packed[at];
                owners[row] = (byte)((row & 1) == 0 ? (value & 0x0F) : ((value >> 4) & 0x0F));
            }
        }

        /// <summary>The owner publishes a snapshot when enough commits piled up, or enough time passed with something new.</summary>
        public static bool NeedsSnapshot(int commitSeq, int snapshotSeq, float secondsSinceSnapshot,
            int everyCommits, float everySeconds)
        {
            int behind = commitSeq - snapshotSeq;
            if (behind <= 0) return false;
            return behind >= everyCommits || secondsSinceSnapshot >= everySeconds;
        }

        /// <summary>
        /// Brings a receiver's table up to date from what the ledger and the snapshot objects hold. A snapshot
        /// of this round that is ahead of the receiver replaces its table; the ring entries after the receiver's
        /// sequence are then applied. <see cref="MergeGap"/> = the ring cannot reach back to the receiver and no
        /// newer snapshot is here yet (wait for the next one; nothing was changed).
        /// </summary>
        public static int Reconcile(byte[] view, int rowCount, ref int appliedSeq, ushort[] deltaRows,
            byte[] deltaCells, int commitSeq, byte[] snapshotPacked, int snapshotSeq, bool snapshotCurrent)
        {
            int result = MergeIdle;
            if (snapshotCurrent && snapshotPacked != null && snapshotSeq > appliedSeq && snapshotSeq <= commitSeq)
            {
                // Only a snapshot that is not newer than the ring's newest entry is usable: its table is exactly the
                // state after commit snapshotSeq.
                UnpackOwners(snapshotPacked, rowCount, view);
                appliedSeq = snapshotSeq;
                result = MergeSnapshotInstalled;
            }
            if (commitSeq == appliedSeq) return result;
            if (TryApplyDeltas(view, rowCount, deltaRows, deltaCells, commitSeq, ref appliedSeq))
                return result == MergeSnapshotInstalled ? MergeSnapshotInstalled : MergeApplied;
            return MergeGap;
        }

        /// <summary>Clears a table and its sequence for a new round.</summary>
        public static void ClearTable(byte[] view, ref int appliedSeq)
        {
            if (view != null)
            {
                for (int i = 0; i < view.Length; i++) view[i] = 0;
            }
            appliedSeq = 0;
        }

        /// <summary>How many rows a cell holds in the table (a test and log helper).</summary>
        public static int CountOwned(byte[] view, int rowCount, int cell)
        {
            if (view == null) return 0;
            int count = 0;
            for (int row = 0; row < rowCount && row < view.Length; row++)
            {
                if (view[row] == cell + 1) count = count + 1;
            }
            return count;
        }

        // ------------------------------------------------------------------ dashes

        public const int MaxDashes = 100000;

        /// <summary>
        /// The dash total the ledger keeps for a cell. The client reports a running total on its requests; the ledger
        /// takes it only from a confirmed request (a batch that took or repeated a prop of its own, a hop that was
        /// accepted), so what a refused batch carries counts for nothing. The next confirmed request carries the same
        /// running total, so nothing is lost, only delayed. A total never goes down, and is capped.
        /// </summary>
        public static int MergeDashes(int current, int reported, bool confirmed)
        {
            if (!confirmed) return current;
            if (reported > MaxDashes) reported = MaxDashes;
            return reported > current ? reported : current;
        }

        // ------------------------------------------------------------------ the numbers the bonuses judge

        /// <summary>
        /// One player's value for a bonus item: objects rolled up, the largest diameter reached (whole
        /// millimetres), dashes made, other players rolled up (the swallows the owner decided).
        /// </summary>
        public static int MetricValue(int item, int objects, int maxDiameterMm, int dashes, int clumps)
        {
            if (item == VersusAwardMath.ItemObjects) return objects;
            if (item == VersusAwardMath.ItemDiameter) return maxDiameterMm;
            if (item == VersusAwardMath.ItemDashes) return dashes;
            if (item == VersusAwardMath.ItemClumps) return clumps;
            return 0;
        }

        /// <summary>
        /// Fills the per-tier values (index = tier * 8 + cell) the bonuses are judged on, for the three drawn items.
        /// </summary>
        public static void BuildAwardValues(int[] items, int[] objects, int[] maxDiameterMm, int[] dashes,
            int[] clumps, int cells, int[] values)
        {
            if (items == null || values == null) return;
            for (int i = 0; i < values.Length; i++) values[i] = 0;
            for (int tier = 0; tier < items.Length; tier++)
            {
                for (int cell = 0; cell < cells && cell < MaxCells; cell++)
                {
                    int at = tier * MaxCells + cell;
                    if (at >= values.Length) continue;
                    values[at] = MetricValue(items[tier], At(objects, cell), At(maxDiameterMm, cell),
                        At(dashes, cell), At(clumps, cell));
                }
            }
        }

        /// <summary>
        /// The final score of every cell: the confirmed ledger score plus the bonus points of the tiers it won.
        /// Cells that are not in <paramref name="judged"/> (they left) keep their score and win nothing.
        /// </summary>
        public static void FinalScores(int[] ledgerScores, int[] values, bool[] judged, int cells, int tiers,
            int[] finalScores)
        {
            if (ledgerScores == null || finalScores == null) return;
            int[] points = new int[MaxCells];
            float[] floats = new float[tiers * MaxCells];
            if (values != null)
            {
                for (int i = 0; i < floats.Length && i < values.Length; i++) floats[i] = values[i];
            }
            VersusAwardMath.Bonuses(floats, judged, MaxCells, tiers, points);
            for (int cell = 0; cell < finalScores.Length; cell++)
            {
                int score = cell < ledgerScores.Length ? ledgerScores[cell] : 0;
                finalScores[cell] = cell < cells ? score + points[cell] : score;
            }
        }

        private static int At(int[] values, int index)
        {
            if (values == null || index < 0 || index >= values.Length) return 0;
            return values[index];
        }
    }
}
