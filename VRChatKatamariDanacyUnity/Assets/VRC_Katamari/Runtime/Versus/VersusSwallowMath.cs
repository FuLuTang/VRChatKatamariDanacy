using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// A player rolling up another player in a versus round (VERSUS_MODE section 2.4, "玩家吞玩家") as pure functions:
    /// the owner's verdict on a swallow request, the life state a cell is in after being swallowed, the respawn point,
    /// and the words the players see.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The verdict uses confirmed values only: the confirmed diameters of the two balls (the ledger's) and the newest
    /// positions the owner holds (the ball objects' last messages, the owner's own motor for its own ball). A swallow
    /// needs the attacker's diameter to be at least <see cref="SwallowRatio"/> times the victim's, the two balls to touch
    /// (<see cref="InContact"/>, with a tolerance for the positions' age), both to be in the field (neither waiting to
    /// respawn nor protected) and the request to name the victim's current life (<c>victimLife</c> = how many times the
    /// victim was swallowed this round, as the requester saw it). A ratio too small leaves the balls to bounce
    /// (<see cref="VersusBounceMath"/>); nothing here pushes.
    /// </para>
    /// <para>
    /// One verdict per pair: once the owner swallowed a victim the victim is out of the field until it respawns and then
    /// protected, so every further request about it (the same attacker resending, another attacker, the victim's old
    /// life) is refused; the reverse request fails the ratio.
    /// </para>
    /// <para>
    /// The life state is not synced. The ledger syncs per cell the moment of the last swallow (milliseconds after the
    /// round's go time, plus one so that 0 means "never") and whether the owner has picked the respawn point yet; every
    /// client derives the state from the server clock (<see cref="LifeState"/>).
    /// </para>
    /// </remarks>
    public static class VersusSwallowMath
    {
        // ---- Tuning (PROVISIONAL: project values inside the ranges the original was seen in) ----

        /// <summary>
        /// The attacker's confirmed diameter must be at least this many times the victim's. PROVISIONAL: the original
        /// was only seen to swallow at ratios 1.65, 1.86 and about 2.1, and to bounce at "the same size" and at "a little
        /// smaller", so its threshold lies somewhere in (1.0, 1.65] (.work/notes/research/kball_video.md section 5 and
        /// R2-3). 1.35 is the project's value inside that range.
        /// </summary>
        public const float SwallowRatio = 1.35f;

        /// <summary>
        /// Seconds from being swallowed to the respawn. PROVISIONAL: the original took about 6.2 s and about 5 s in the
        /// two samples measured (kball_video section 5, events 2 and 3).
        /// </summary>
        public const float RespawnDelaySeconds = 6f;

        /// <summary>
        /// Seconds of protection after the respawn: the ball cannot be swallowed, cannot swallow and cannot bank.
        /// PROVISIONAL: the original showed a translucent ball for less than 5 s, not timed (kball_video section 5, event 2).
        /// </summary>
        public const float ProtectSeconds = 3f;

        /// <summary>
        /// The contact test's tolerance for the age of the positions the owner holds: a fixed part plus a part of the two
        /// radii. PROVISIONAL (VERSUS_MODE section 6.2 item 6: to be measured with several clients).
        /// </summary>
        public const float ContactToleranceM = 0.2f;
        public const float ContactToleranceFraction = 0.15f;

        /// <summary>A remote ball's newest message older than this is no position to judge a contact by.</summary>
        public const float StalePositionSeconds = 1f;

        /// <summary>While the balls keep touching, the attacker's client sends the request again this often.</summary>
        public const float RequestIntervalSeconds = 0.25f;

        /// <summary>A respawn point must keep this much room between the respawning ball and every other ball.</summary>
        public const float SpawnClearanceM = 1f;

        /// <summary>
        /// Per cent of the victim's confirmed growth the attacker gets. 0: the original gave the attacker no score and
        /// next to no diameter (kball_video R2-3), and VERSUS_MODE section 6.1 Q4 takes option A for the first version.
        /// </summary>
        public const int AttackerSharePercent = 0;

        // ---- Life states ----
        public const int LifeActive = 0;
        public const int LifeRespawnPending = 1;
        public const int LifeProtected = 2;

        // ---- Verdicts (DecideSwallow) ----
        public const int SwallowAccepted = 0;
        public const int SwallowClosed = 1;
        public const int SwallowBadCell = 2;
        public const int SwallowStaleLife = 3;
        public const int SwallowVictimShielded = 4;
        public const int SwallowAttackerShielded = 5;
        public const int SwallowTooSmall = 6;
        public const int SwallowNoPosition = 7;
        public const int SwallowNoContact = 8;
        public const int VerdictCount = 9;

        // ------------------------------------------------------------------ the moment and the life state

        /// <summary>The synced stamp of a swallow at <paramref name="now"/>: milliseconds after the go time, plus one (never 0).</summary>
        public static int KoStamp(double now, double goTime)
        {
            double ms = (now - goTime) * 1000.0;
            if (ms < 0.0) ms = 0.0;
            if (ms > 2000000000.0) ms = 2000000000.0;
            return (int)ms + 1;
        }

        /// <summary>The server time a stamp stands for (only meaningful for a stamp above 0).</summary>
        public static double KoTime(int koStamp, double goTime)
        {
            return goTime + (koStamp - 1) / 1000.0;
        }

        /// <summary>
        /// The life state of a cell: active when never swallowed; waiting to respawn for <see cref="RespawnDelaySeconds"/>
        /// after the swallow and until the owner has picked the respawn point (<paramref name="respawned"/>); then
        /// protected until <see cref="ProtectSeconds"/> after the respawn delay; then active again.
        /// </summary>
        public static int LifeState(int koStamp, bool respawned, double now, double goTime)
        {
            if (koStamp <= 0) return LifeActive;
            double since = now - KoTime(koStamp, goTime);
            if (since < RespawnDelaySeconds || !respawned) return LifeRespawnPending;
            if (since < RespawnDelaySeconds + ProtectSeconds) return LifeProtected;
            return LifeActive;
        }

        /// <summary>True when the owner owes the cell its respawn point: swallowed, the delay over, no point picked yet.</summary>
        public static bool RespawnDue(int koStamp, bool respawned, double now, double goTime)
        {
            if (koStamp <= 0 || respawned) return false;
            return now - KoTime(koStamp, goTime) >= RespawnDelaySeconds;
        }

        /// <summary>Seconds until the respawn (0 when it is due or the cell is not waiting).</summary>
        public static float RespawnSecondsLeft(int koStamp, double now, double goTime)
        {
            if (koStamp <= 0) return 0f;
            double left = KoTime(koStamp, goTime) + RespawnDelaySeconds - now;
            return left > 0.0 ? (float)left : 0f;
        }

        /// <summary>A cell in this state may bank a hop: only an active one (not waiting, not protected).</summary>
        public static bool MayBank(int lifeState)
        {
            return lifeState == LifeActive;
        }

        /// <summary>A cell in this state may have its absorption claims taken: not while it waits to respawn.</summary>
        public static bool MayAbsorb(int lifeState)
        {
            return lifeState != LifeRespawnPending;
        }

        // ------------------------------------------------------------------ the verdict

        /// <summary>The ratio rule: the attacker's diameter is at least <see cref="SwallowRatio"/> times the victim's.</summary>
        public static bool RatioAllows(float attackerDiameterM, float victimDiameterM)
        {
            if (!(victimDiameterM > 0f) || !(attackerDiameterM > 0f)) return false;
            return attackerDiameterM >= victimDiameterM * SwallowRatio;
        }

        /// <summary>The centre distance at which two balls of these radii count as touching (tolerance included).</summary>
        public static float ContactReachM(float radiusA, float radiusB)
        {
            float sum = radiusA + radiusB;
            return sum + ContactToleranceM + ContactToleranceFraction * sum;
        }

        /// <summary>The contact rule: the two centres are within <see cref="ContactReachM"/>.</summary>
        public static bool InContact(float ax, float ay, float az, float radiusA, float bx, float by, float bz, float radiusB)
        {
            if (!(radiusA > 0f) || !(radiusB > 0f)) return false;
            float dx = ax - bx;
            float dy = ay - by;
            float dz = az - bz;
            float reach = ContactReachM(radiusA, radiusB);
            return dx * dx + dy * dy + dz * dz <= reach * reach;
        }

        /// <summary>
        /// The owner's verdict on "attacker swallows victim", in the order it checks: the round is open; both cells are
        /// in the round (different cells, the victim still here); the request names the victim's current life; the victim
        /// is in the field (not waiting, not protected); the attacker is in the field; the ratio; both positions known;
        /// the contact. Only <see cref="SwallowAccepted"/> changes anything.
        /// </summary>
        /// <param name="victimLifeSeen">How many times the requester saw the victim swallowed (its life number).</param>
        /// <param name="victimKoCount">How many times the ledger has the victim swallowed (a byte, so compared mod 256).</param>
        public static int DecideSwallow(bool open, int attackerCell, int victimCell, int victimId, int victimLifeSeen,
            int victimKoCount, int attackerLife, int victimLife, float attackerDiameterM, float victimDiameterM,
            bool positionsKnown, bool contact)
        {
            if (!open) return SwallowClosed;
            if (attackerCell < 0 || attackerCell >= VersusMatchMath.MaxPlayers) return SwallowBadCell;
            if (victimCell < 0 || victimCell >= VersusMatchMath.MaxPlayers) return SwallowBadCell;
            if (attackerCell == victimCell || victimId <= 0) return SwallowBadCell;
            if ((victimLifeSeen & 0xFF) != (victimKoCount & 0xFF)) return SwallowStaleLife;
            if (victimLife != LifeActive) return SwallowVictimShielded;
            if (attackerLife != LifeActive) return SwallowAttackerShielded;
            if (!RatioAllows(attackerDiameterM, victimDiameterM)) return SwallowTooSmall;
            if (!positionsKnown) return SwallowNoPosition;
            if (!contact) return SwallowNoContact;
            return SwallowAccepted;
        }

        /// <summary>What the attacker's growth gains from a swallow: <see cref="AttackerSharePercent"/> of the victim's growth (0).</summary>
        public static long AttackerGainMm3(long victimGrowthMm3)
        {
            if (victimGrowthMm3 <= 0L || AttackerSharePercent <= 0) return 0L;
            return victimGrowthMm3 * AttackerSharePercent / 100L;
        }

        /// <summary>The attacker's client sends again when the victim changed or the interval has passed.</summary>
        public static bool ShouldSendRequest(float now, float lastSentAt, int lastVictimCell, int victimCell)
        {
            if (victimCell != lastVictimCell) return true;
            return now - lastSentAt >= RequestIntervalSeconds;
        }

        // ------------------------------------------------------------------ the respawn point

        /// <summary>
        /// Picks the respawn point among the map's spawn markers: the one whose nearest other ball is farthest away
        /// (distance from the point to that ball's surface), among the points where no ball overlaps the respawning one
        /// (centre distance below the two radii plus <paramref name="clearanceM"/>). When every point is overlapped, the
        /// farthest one anyway. Ties go to the lower index. -1 when no point is valid.
        /// </summary>
        public static int ChooseRespawnSlot(float[] spotX, float[] spotY, float[] spotZ, bool[] spotValid, int spotCount,
            float[] ballX, float[] ballY, float[] ballZ, float[] ballRadius, int ballCount, float ownRadiusM,
            float clearanceM)
        {
            if (spotX == null || spotY == null || spotZ == null || spotValid == null) return -1;
            int bestFree = -1;
            float bestFreeScore = 0f;
            int bestAny = -1;
            float bestAnyScore = 0f;
            for (int i = 0; i < spotCount && i < spotValid.Length; i++)
            {
                if (!spotValid[i]) continue;
                bool overlapped = false;
                float score = 1e30f;
                for (int b = 0; b < ballCount; b++)
                {
                    float dx = spotX[i] - ballX[b];
                    float dy = spotY[i] - ballY[b];
                    float dz = spotZ[i] - ballZ[b];
                    float distance = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                    float gap = distance - ballRadius[b];
                    if (gap < score) score = gap;
                    if (distance < ballRadius[b] + ownRadiusM + clearanceM) overlapped = true;
                }
                if (bestAny < 0 || score > bestAnyScore)
                {
                    bestAny = i;
                    bestAnyScore = score;
                }
                if (overlapped) continue;
                if (bestFree < 0 || score > bestFreeScore)
                {
                    bestFree = i;
                    bestFreeScore = score;
                }
            }
            return bestFree >= 0 ? bestFree : bestAny;
        }

        /// <summary>
        /// The ball centre at a respawn marker: the marker is the centre of a ball of the map's starting size, so a grown
        /// ball goes up by the difference of the radii and keeps its diameter.
        /// </summary>
        public static float RespawnLiftM(float radiusM, float startRadiusM)
        {
            float lift = radiusM - startRadiusM;
            return lift > 0f ? lift : 0f;
        }

        // ------------------------------------------------------------------ the words (every character is in Tools/hubart/hub_panel_charset.txt)

        /// <summary>What the attacker sees: "吸走了 XX！".</summary>
        public static string SwallowerLine(string victimName)
        {
            return "吸走了 " + NameOrDash(victimName) + "！";
        }

        /// <summary>What the victim sees: "XX 吸走了你！" (the charset has no 被).</summary>
        public static string VictimLine(string attackerName)
        {
            return NameOrDash(attackerName) + " 吸走了你！";
        }

        /// <summary>The victim's second line while waiting: "N 秒后回到场上".</summary>
        public static string RespawnCountdownLine(float secondsLeft)
        {
            int whole = (int)Mathf.Ceil(secondsLeft);
            if (whole < 1) whole = 1;
            return whole + " 秒后回到场上";
        }

        /// <summary>The forfeit button's face before and after the first press, and after the forfeit.</summary>
        public const string ForfeitIdleLabel = "弃权（点两次）";
        public const string ForfeitArmedLabel = "再点一次就弃权";
        public const string ForfeitDoneLabel = "已弃权，回对战区";

        private static string NameOrDash(string name)
        {
            if (name == null || name.Length == 0) return "-";
            return name;
        }
    }
}
