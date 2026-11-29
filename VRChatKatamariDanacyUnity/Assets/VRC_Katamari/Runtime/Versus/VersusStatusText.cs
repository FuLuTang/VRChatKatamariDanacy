using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The words of the temporary status text above the join zone: one headline and one detail
    /// line per phase, built from the arbiter's read-only state. The formal panel replaces the
    /// display, not this contract: it reads the same state.
    /// </summary>
    /// <remarks>
    /// Chinese only, and only characters of the hub panel font
    /// (<c>Tools/hubart/hub_panel_charset.txt</c>; <c>VersusStatusTextTests</c> checks every
    /// string against it). Words the font lacks are avoided, not worked around: "full" is
    /// "已到上限", "not enough" is "再来N人开局".
    /// </remarks>
    public static class VersusStatusText
    {
        public const string Title = "对战 加入区";

        /// <summary>The headline of a phase.</summary>
        public static string Headline(int phase)
        {
            if (phase == VersusMatchMath.PhaseReady) return "倒计时";
            if (phase == VersusMatchMath.PhasePreparing) return "名单已锁定";
            if (phase == VersusMatchMath.PhasePlaying) return "对战中";
            if (phase == VersusMatchMath.PhaseResults) return "对战结算";
            return "请进入方形区";
        }

        /// <summary>
        /// The detail line.
        /// </summary>
        /// <param name="rosterCount">Players on the roster.</param>
        /// <param name="cap">Most players the chosen map takes.</param>
        /// <param name="secondsToLock">Seconds until the roster locks (Ready).</param>
        /// <param name="secondsToGo">Seconds until the teleport (Ready, Preparing).</param>
        /// <param name="secondsLeft">Seconds left of the round (Playing).</param>
        /// <param name="mapPlayable">False when the chosen map has no spawn points yet.</param>
        public static string Detail(int phase, int rosterCount, int cap, float secondsToLock,
            float secondsToGo, float secondsLeft, bool mapPlayable)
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
                return "返回大厅";
            }
            if (!mapPlayable) return "地图未准备好";
            int missing = VersusMatchMath.MinPlayers - rosterCount;
            if (missing > 0) return "再来" + missing + "人开局";
            return "人数 " + rosterCount + "/" + cap;
        }

        /// <summary>The player count line, "人数 n/cap".</summary>
        public static string Count(int rosterCount, int cap)
        {
            return "人数 " + rosterCount + "/" + cap;
        }

        /// <summary>Shown to a player standing in the zone who is not on the roster because it is full.</summary>
        public const string ZoneFull = "已到上限";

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
