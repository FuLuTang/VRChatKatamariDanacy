using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The words of the temporary west-wall display: one headline and one detail line per phase,
    /// the roster count, the membership line and one line per voted map, all built from the
    /// arbiter's read-only state. The formal panel replaces the display, not this contract: it
    /// reads the same <c>VersusMatch</c> getters and may use these strings or its own.
    /// </summary>
    /// <remarks>
    /// Chinese only, and only characters of the hub panel font
    /// (<c>Tools/hubart/hub_panel_charset.txt</c>; <c>VersusStatusTextTests</c> checks every
    /// string against it). Words the font lacks are avoided, not worked around: the leave button
    /// reads "放弃" because the font has no 退, "not enough" is "再来N人开局", and the vote count
    /// is "×n" because it has no 票.
    /// </remarks>
    public static class VersusStatusText
    {
        public const string Title = "对战";
        public const string JoinLabel = "加入";
        public const string LeaveLabel = "放弃";
        public const string StartLabel = "开始";

        /// <summary>The headline of a phase.</summary>
        public static string Headline(int phase)
        {
            if (phase == VersusMatchMath.PhaseReady) return "倒计时";
            if (phase == VersusMatchMath.PhasePreparing) return "名单已锁定";
            if (phase == VersusMatchMath.PhasePlaying) return "对战中";
            if (phase == VersusMatchMath.PhaseResults) return "对战结算";
            return "准备中";
        }

        /// <summary>
        /// The detail line.
        /// </summary>
        /// <param name="rosterCount">Players on the roster.</param>
        /// <param name="cap">Most players the roster takes.</param>
        /// <param name="secondsToLock">Seconds until the roster locks (Ready).</param>
        /// <param name="secondsToGo">Seconds until the teleport (Ready, Preparing).</param>
        /// <param name="secondsLeft">Seconds left of the round (Playing).</param>
        /// <param name="hasMap">False when no map has its spawn points yet.</param>
        public static string Detail(int phase, int rosterCount, int cap, float secondsToLock,
            float secondsToGo, float secondsLeft, bool hasMap)
        {
            if (phase == VersusMatchMath.PhaseReady)
            {
                return CeilSeconds(secondsToLock) + "秒后锁定名单";
            }
            if (phase == VersusMatchMath.PhasePreparing)
            {
                return CeilSeconds(secondsToGo) + "秒后传送";
            }
            if (phase == VersusMatchMath.PhasePlaying)
            {
                return "剩余 " + Clock(secondsLeft);
            }
            if (phase == VersusMatchMath.PhaseResults)
            {
                return "结果发表 可加入下一局";
            }
            if (!hasMap) return "地图未准备好";
            int missing = VersusMatchMath.MinPlayers - rosterCount;
            if (missing > 0) return "再来" + missing + "人开局";
            return "点" + StartLabel;
        }

        /// <summary>The player count line, "人数 n/cap".</summary>
        public static string Count(int rosterCount, int cap)
        {
            return "人数 " + rosterCount + "/" + cap;
        }

        /// <summary>Whether the local player is on the roster.</summary>
        public static string Membership(bool isMember)
        {
            return isMember ? "已加入" : "未加入";
        }

        /// <summary>
        /// One map's vote line: "▶ label ×n" (the arrow marks the local player's vote). A map that
        /// cannot be played says so; one that cannot hold the roster says it cannot be chosen.
        /// </summary>
        public static string MapLine(string label, int voteCount, bool mine, bool playable, bool eligible)
        {
            string text = (mine ? "▶ " : "") + label;
            if (!playable) return text + " 未开放";
            if (!eligible) return text + " 不可选";
            return text + " ×" + voteCount;
        }

        /// <summary>
        /// The map line of the decision: the map of this round once the roster is locked, else
        /// the map of the last round (which stays when nobody votes).
        /// </summary>
        public static string DecidedMap(int phase, string label)
        {
            return (VersusMatchMath.IsLockedPhase(phase) ? "本局 " : "上局 ") + label;
        }

        /// <summary>Whole seconds, rounded up, never below 0.</summary>
        public static int CeilSeconds(float seconds)
        {
            if (!(seconds > 0f)) return 0;
            return Mathf.CeilToInt(seconds);
        }

        /// <summary>m:ss, rounded up to the second.</summary>
        public static string Clock(float seconds)
        {
            int total = CeilSeconds(seconds);
            int minutes = total / 60;
            int rest = total % 60;
            return minutes + ":" + (rest < 10 ? "0" : "") + rest;
        }
    }
}
