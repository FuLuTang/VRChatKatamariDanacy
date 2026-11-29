namespace VRCKatamari.Hub
{
    /// <summary>
    /// The level-select list's rules: which catalogue entries a scene can offer, and how the
    /// offered ones are numbered.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One implementation, no scene. The editor assembler (Editor/Hub/HubAssembler) reads
    /// the catalogue and the open scene, and asks this class every question it would
    /// otherwise answer with its own arithmetic, so the index mapping exists once and is tested
    /// without Unity.
    /// </para>
    /// <para>
    /// The index that matters is the compact one. <c>HubLevelLauncher.levelEntries[i]</c>,
    /// <c>HubRoomHost.levelButtons[i]</c> and a <c>HubStartButton.levelIndex</c> all mean the
    /// same level for the same <c>i</c>, so the list that is written into the scene must
    /// have no holes: a catalogue entry that the scene cannot play (its level was never
    /// imported into this scene) is skipped, and the entries after it close up.
    /// </para>
    /// </remarks>
    public static class HubSelectMath
    {
        /// <summary>
        /// Writes, for each offered entry, the index it had in the catalogue, and returns
        /// how many entries are offered.
        /// </summary>
        /// <param name="offered">
        /// One flag per catalogue entry: the scene holds that level's content and its entry
        /// point. A null array or a null buffer offers nothing.
        /// </param>
        /// <param name="sourceIndexOfCompact">
        /// Caller-owned buffer, at least as long as <paramref name="offered"/>. Slot
        /// <c>k</c> receives the catalogue index of the <c>k</c>-th offered entry; slots
        /// from the returned count onward are set to -1.
        /// </param>
        public static int CompactOffered(bool[] offered, int[] sourceIndexOfCompact)
        {
            if (offered == null || sourceIndexOfCompact == null) return 0;
            if (sourceIndexOfCompact.Length < offered.Length) return 0;

            for (int i = 0; i < sourceIndexOfCompact.Length; i++)
            {
                sourceIndexOfCompact[i] = -1;
            }

            int count = 0;
            for (int i = 0; i < offered.Length; i++)
            {
                if (!offered[i]) continue;
                sourceIndexOfCompact[count] = i;
                count++;
            }
            return count;
        }

        /// <summary>
        /// Whether an identifier can be a catalogue key: not null, not empty, and not made
        /// of whitespace only.
        /// </summary>
        public static bool IsUsableId(string id)
        {
            if (id == null) return false;
            for (int i = 0; i < id.Length; i++)
            {
                if (!char.IsWhiteSpace(id[i])) return true;
            }
            return false;
        }

        /// <summary>
        /// The index of the first entry whose id repeats an earlier one (ordinal compare),
        /// or -1 when every id is distinct. Unusable ids are not compared.
        /// </summary>
        public static int FirstDuplicateId(string[] ids)
        {
            if (ids == null) return -1;
            for (int i = 1; i < ids.Length; i++)
            {
                if (!IsUsableId(ids[i])) continue;
                for (int j = 0; j < i; j++)
                {
                    if (string.Equals(ids[i], ids[j])) return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// Whether a level import may point the world spawn at the level's own spawn marker.
        /// False when the scene has a hub: the player is born in the hub and the level's
        /// spawn is only where a start sends them.
        /// </summary>
        public static bool LevelMayOwnWorldSpawn(bool sceneHasHubSpawn)
        {
            return !sceneHasHubSpawn;
        }
    }
}
