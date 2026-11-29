using System;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The versus spawn-slot rules as pure functions: which group a slot belongs to, how the
    /// original game's centimetre coordinates and heading land in our frame, how a player
    /// number picks a slot, and what the spawn / anchor marker objects are called.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Source of the rules (owner 2026-11-23, VERSUS_MODE §2.3): WLK's <c>ssCoreInit_vs_N</c>
    /// has 8 slots, read as 4 groups of 2 (<c>slot = ctrlId + group * 2</c>); the two points of
    /// a group face each other. The original chooses ONE group at random when the mission
    /// does not name a start point, because it only ever has two players. Ours has up to 8, so
    /// <see cref="SlotForPlayer"/> keeps the original's "whole group, then the next group"
    /// shape and extends it by walking the groups in order from the drawn one: that extension
    /// is a project rule, not an original value.
    /// </para>
    /// <para>
    /// The conversion is the same one every other reference table uses, <c>p = -p_file / 100</c>
    /// (metres, no axis swap); ORIGINAL_PLACEMENT_FORMATS §3. The heading adds 180 degrees
    /// because negating x and z is a half turn about y, so the original's <c>s32Dir</c> must
    /// turn with it for two slots of a group to face each other.
    /// </para>
    /// <para>
    /// Marker names carry the group so no component is needed on a marker: a Transform with a
    /// name is enough for the importer, the assembler and a later versus host to find it.
    /// </para>
    /// </remarks>
    public static class VersusSpawnMath
    {
        public const int SlotCount = 8;
        public const int PlayersPerGroup = 2;
        public const int GroupCount = SlotCount / PlayersPerGroup;

        public const string SpawnMarkerPrefix = "VersusSpawn_";
        public const string AnchorMarkerPrefix = "VersusAnchor_";

        /// <summary>The slot a single local player starts from until the versus round exists.</summary>
        /// <remarks>
        /// Group 1, first player: a flat ground point with nothing inside the ball, so a solo
        /// B1 start needs no collision patch to be safe. The random draw of a group belongs to
        /// the round (B2), which is what the original does too.
        /// </remarks>
        public const int SoloStartSlot = 2;

        /// <summary>Group of a slot (0..3), or -1 when the slot is out of range.</summary>
        public static int GroupOfSlot(int slot)
        {
            if (slot < 0 || slot >= SlotCount) return -1;
            return slot / PlayersPerGroup;
        }

        /// <summary>Position inside the group (0 or 1), or -1 when the slot is out of range.</summary>
        public static int PlayerOfSlot(int slot)
        {
            if (slot < 0 || slot >= SlotCount) return -1;
            return slot % PlayersPerGroup;
        }

        /// <summary>The slot of (group, player), or -1 when either is out of range.</summary>
        public static int SlotOf(int group, int player)
        {
            if (group < 0 || group >= GroupCount) return -1;
            if (player < 0 || player >= PlayersPerGroup) return -1;
            return group * PlayersPerGroup + player;
        }

        /// <summary>The other point of the slot's group, or -1 for a bad slot.</summary>
        public static int PartnerSlot(int slot)
        {
            int group = GroupOfSlot(slot);
            if (group < 0) return -1;
            return SlotOf(group, 1 - PlayerOfSlot(slot));
        }

        /// <summary>How many whole groups a player count needs (0 for none, capped by the slots).</summary>
        public static int GroupsNeeded(int playerCount)
        {
            if (playerCount <= 0) return 0;
            int count = playerCount > SlotCount ? SlotCount : playerCount;
            return (count + PlayersPerGroup - 1) / PlayersPerGroup;
        }

        /// <summary>
        /// The slot of the player'th player (0-based) when the round drew <paramref name="firstGroup"/>:
        /// groups are used whole and in order, wrapping past group 3. -1 for a bad input.
        /// </summary>
        public static int SlotForPlayer(int playerIndex, int firstGroup)
        {
            if (playerIndex < 0 || playerIndex >= SlotCount) return -1;
            if (firstGroup < 0 || firstGroup >= GroupCount) return -1;
            int group = (firstGroup + playerIndex / PlayersPerGroup) % GroupCount;
            return SlotOf(group, playerIndex % PlayersPerGroup);
        }

        /// <summary>The original game's coordinate (centimetres) as our metres: <c>-p / 100</c>.</summary>
        public static float OriginalToMetres(float originalCentimetres)
        {
            return -originalCentimetres / 100f;
        }

        /// <summary>
        /// Our heading (degrees, 0 = +Z, clockwise seen from above) for an original <c>s32Dir</c>,
        /// wrapped into (-180, 180].
        /// </summary>
        public static float HeadingDegrees(int originalDir)
        {
            return WrapDegrees(originalDir + 180f);
        }

        /// <summary>Wraps an angle into (-180, 180].</summary>
        public static float WrapDegrees(float degrees)
        {
            float wrapped = degrees % 360f;
            if (wrapped > 180f) wrapped -= 360f;
            if (wrapped <= -180f) wrapped += 360f;
            return wrapped;
        }

        /// <summary>
        /// Cosine of the angle between a heading and the direction to a target on the XZ plane:
        /// 1 means looking straight at it, -1 straight away. 0 when the target is on the spot.
        /// </summary>
        public static float FacingCosine(float headingDegrees, float fromX, float fromZ,
            float toX, float toZ)
        {
            float dx = toX - fromX;
            float dz = toZ - fromZ;
            float length = (float)Math.Sqrt(dx * dx + dz * dz);
            if (length < 1e-6f) return 0f;
            float radians = headingDegrees * (float)Math.PI / 180f;
            float hx = (float)Math.Sin(radians);
            float hz = (float)Math.Cos(radians);
            return (hx * dx + hz * dz) / length;
        }

        public static string SpawnMarkerName(int slot)
        {
            int group = GroupOfSlot(slot);
            if (group < 0) return null;
            return SpawnMarkerPrefix + "G" + group + "_P" + PlayerOfSlot(slot);
        }

        /// <summary>Parses <c>VersusSpawn_G{group}_P{player}</c> into the slot; false for any other name.</summary>
        public static bool TryParseSpawnMarkerName(string name, out int slot)
        {
            slot = -1;
            if (name == null || !name.StartsWith(SpawnMarkerPrefix, StringComparison.Ordinal)) return false;
            string rest = name.Substring(SpawnMarkerPrefix.Length);
            if (rest.Length != 5 || rest[0] != 'G' || rest[2] != '_' || rest[3] != 'P') return false;
            int group = rest[1] - '0';
            int player = rest[4] - '0';
            int parsed = SlotOf(group, player);
            if (parsed < 0) return false;
            slot = parsed;
            return true;
        }

        public static string AnchorMarkerName(int index)
        {
            if (index < 0 || index > 99) return null;
            return AnchorMarkerPrefix + index.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Parses <c>VersusAnchor_NN</c> into the index; false for any other name.</summary>
        public static bool TryParseAnchorMarkerName(string name, out int index)
        {
            index = -1;
            if (name == null || !name.StartsWith(AnchorMarkerPrefix, StringComparison.Ordinal)) return false;
            string rest = name.Substring(AnchorMarkerPrefix.Length);
            if (rest.Length != 2 || rest[0] < '0' || rest[0] > '9' || rest[1] < '0' || rest[1] > '9') return false;
            index = (rest[0] - '0') * 10 + (rest[1] - '0');
            return true;
        }
    }
}
