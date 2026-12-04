using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The one text table of the versus boards: every word the west-wall signup board and the
    /// north-wall blackboard print is built here, nowhere else (panel-design 1204-3, 1204-4, 1204-9).
    /// Pure functions of the arbiter's state, so the formal panel and the tests read the same words.
    /// </summary>
    /// <remarks>
    /// Chinese only for now. The panel font (<c>Tools/hubart/hub_panel_charset.txt</c>) is generated
    /// from the string literals of this file (<c>Tools/hubart/build_hub_font.py</c> reads it), and
    /// <c>VersusStatusTextTests</c> checks every string below against the generated set, so a word added
    /// here without regenerating the font fails the test instead of drawing a square on the wall.
    /// Player names are not in the font; they fall back to VRChat's built-in font like everywhere else.
    /// </remarks>
    public static class VersusStatusText
    {
        // ------------------------------------------------------------------ west wall, left column

        public const string TitleVote = "地图投票";
        public const string TitleDecided = "本局地图";
        public const string TagMine = "你投的";
        public const string TagDecided = "本局";
        public const string TagSoon = "即将加入";

        /// <summary>The hint under the title.</summary>
        /// <param name="tieMapName">Name of the map a tie was drawn for (only used when <paramref name="tie"/>).</param>
        public static string LeftHint(bool locked, bool member, bool tie, string tieMapName)
        {
            if (locked)
            {
                if (tie) return "平局，抽签选中「" + tieMapName + "」";
                return "票最多的图获胜，比赛结束后再投";
            }
            return member ? "点一行投票，锁定前可以改；平局抽签" : "加入后才能投票";
        }

        /// <summary>The second line of a map row: "最多 8 人 · 球径 1.5 m" or "推荐 4 人以内 · 球径 5 cm".</summary>
        public static string MapDetail(int recommended, float diameterM)
        {
            string people = recommended >= VersusMatchMath.MaxPlayers
                ? "最多 " + VersusMatchMath.MaxPlayers + " 人"
                : "推荐 " + recommended + " 人以内";
            return people + " · 球径 " + FormatDiameter(diameterM);
        }

        /// <summary>1 m and up in metres with one decimal ("1.5 m"), below it in whole centimetres ("5 cm").</summary>
        public static string FormatDiameter(float meters)
        {
            if (!(meters > 0f)) return "-";
            if (meters >= 1f)
            {
                int tenths = Mathf.RoundToInt(meters * 10f);
                if (tenths % 10 == 0) return (tenths / 10) + " m";
                return (tenths / 10) + "." + (tenths % 10) + " m";
            }
            int cm = Mathf.RoundToInt(meters * 100f);
            if (cm < 1) cm = 1;
            return cm + " cm";
        }

        /// <summary>The tag of a map that cannot be voted for because the roster outgrew it.</summary>
        public static string TagOverCap(int roster, int recommended)
        {
            return "现在 " + roster + " 人，本图推荐 " + recommended + " 人以内";
        }

        public static string VoteCount(int votes)
        {
            return votes + " 票";
        }

        public static string VoteMore(int extra)
        {
            return "+" + extra;
        }

        // ------------------------------------------------------------------ west wall, right column

        public const string TitleSignup = "报名";
        public const string TitleSpectate = "观战";

        public const string LabelJoin = "加入";
        public const string LabelStart = "开始";
        public const string LabelLeave = "退出";
        public const string LabelLeaveForfeit = "退出（弃权）";
        public const string LabelLeaveNext = "退出（不参加下一局）";
        public const string LabelJoinNext = "加入（下一局）";
        public const string LabelLockedJoin = "下一局再加入";

        public static string LabelStartMissing(int missing)
        {
            return "开始（还差 " + missing + " 人）";
        }

        public static string LabelFull(int cap)
        {
            return "已满 " + cap + " 人";
        }

        // Notes above the headline, in the lobby.
        public const string NoteJustFinished = "刚结束一局，名单留着";
        public const string NoteCancelled = "上一局人数不足 2 人，已取消";

        public static string HeadMissing(int missing)
        {
            return "还差 " + missing + " 人";
        }

        public const string HeadCanStart = "可以开始了";
        public const string SubNeedTwo = "2 人以上就能点「开始」";
        public const string SubAnyoneStarts = "名单里谁都可以点「开始」";

        // The countdown (Ready) and the lock (Preparing).
        public const string CountSeconds = "秒后开始";
        public const string CountLockSoon = "剩 3 秒锁名单";
        public const string LockedHead = "名单已锁定";
        public const string LockedSub = "准备入场";
        public const string LockedWarning = "现在退出算弃权，这一局的分不再算";

        public static string StarterLine(string name)
        {
            return name + " 点了开始";
        }

        // The results.
        public const string ResultsHead = "结算中";
        public const string ResultsLook = "请看北墙";
        public const string ResultsSoon = "18 秒左右后回到准备";
        public const string ResultsKept = "名单会留着，下一局不用再加入";
        public const string ResultsJoinNext = "现在加入，进的是下一局";

        // Spectating (the match is running): the west board's remote and the north board's picture label.
        public static string SpectateClock(float secondsLeft)
        {
            return "比赛中 · 剩 " + Clock(secondsLeft);
        }

        public const string SpectateOpen = "打开观战";
        // The design says "关闭观战"; 闭 is not in the panel font (hub_panel_charset.txt), so the stop button reads 停止观战.
        public const string SpectateClose = "停止观战";
        public const string SpectateBird = "鸟瞰";
        public const string SpectateFollow = "跟随";
        public const string SpectateFollowWho = "跟随谁：";
        public const string SpectateOnBoard = "画面在北墙黑板上";

        // Why the controls are grey, by VersusSpectateMath.Reason*.
        public static string SpectateReason(int reason)
        {
            if (reason == VersusSpectateMath.ReasonNoMatch) return "现在没有比赛";
            if (reason == VersusSpectateMath.ReasonOnRoster) return "你在这局的名单里，不能观战";
            if (reason == VersusSpectateMath.ReasonSoloLevel) return "单人关进行中，先回大厅再观战";
            if (reason == VersusSpectateMath.ReasonNoMap) return "这局的场地还没准备好";
            return SpectateOnBoard;
        }

        // The north board's picture label (top-left corner of the picture).
        public const string ViewBird = "鸟瞰";

        public static string ViewFollow(string playerName)
        {
            return "跟随 " + playerName;
        }

        // The roster list.
        public static string RosterHeader(int count, int cap)
        {
            return "名单 " + count + " / " + cap;
        }

        public const string RosterEmpty = "空位";
        public const string RosterYou = "（你）";
        public const string RosterLeft = "（已离开）";

        // ------------------------------------------------------------------ north wall

        public const string NorthIdleTitle = "对战区";
        public const string NorthIdleHint = "在西墙木板上点「加入」，2 人就能开一局";

        public static string NorthLastTitle(string mapName)
        {
            return "上一局 · " + mapName;
        }

        /// <summary>"刚刚" under a minute, else the whole minutes ("18 分钟前").</summary>
        public static string NorthAgo(double secondsSince)
        {
            if (!(secondsSince >= 60.0)) return "刚刚";
            return ((int)(secondsSince / 60.0)) + " 分钟前";
        }

        public static string ScoreLine(int score)
        {
            return score + " 分";
        }

        public const string ScoreHidden = "?????";
        public const string NorthNobody = "谁都没做到";

        public static string AwardLine(string names)
        {
            return names + " +50";
        }

        // The three bonus titles (panel-design 1204-2, set A) in tier order, and the judged items in the
        // order of VersusAwardMath (objects, diameter, dashes, opponents taken).
        public static string TierName(int tier)
        {
            if (tier == 0) return "扑通扑通奖";
            if (tier == 1) return "美滋滋奖";
            return "捏把汗奖";
        }

        public static string ItemName(int item)
        {
            if (item == VersusAwardMath.ItemObjects) return "滚进的东西数";
            if (item == VersusAwardMath.ItemDiameter) return "最大球径";
            if (item == VersusAwardMath.ItemDashes) return "冲刺次数";
            return "吸走对手的次数";
        }

        // ------------------------------------------------------------------ the result show (panel-design 1204-2, 1204-4, 1204-5)

        public const string ShowOpening = "结果发表！";
        public const string ShowFinal = "最终结果是……";
        public const string ShowNobody = "这一项……谁都没做到！";
        public const string ShowBonus = "+50";

        /// <summary>Under the opening banner: "海边小镇 · 5 人".</summary>
        public static string ShowOpeningSub(string mapName, int players)
        {
            return mapName + " · " + players + " 人";
        }

        /// <summary>The small line over the banner during an item: "扑通扑通奖 · 滚进的东西数".</summary>
        public static string ShowTierLine(int tier, int item)
        {
            return TierName(tier) + " · " + ItemName(item);
        }

        /// <summary>
        /// The first beat of an item: "第一项扑通扑通奖是……滚进的东西数！". The opening word follows the tier (the
        /// original's First / next / And finally); the numerals two and three are not in the panel font, so
        /// the middle item is the next one, not the second (1204-2).
        /// </summary>
        public static string ShowAnnounce(int tier, int item)
        {
            return TierLead(tier) + TierName(tier) + "是……" + ItemAsked(item) + "！";
        }

        public static string TierLead(int tier)
        {
            if (tier == 0) return "第一项";
            if (tier == 1) return "下一项";
            return "最后一项";
        }

        /// <summary>How an item is asked in the first beat.</summary>
        public static string ItemAsked(int item)
        {
            if (item == VersusAwardMath.ItemObjects) return "滚进的东西数";
            if (item == VersusAwardMath.ItemDiameter) return "球滚得最大的那一刻";
            if (item == VersusAwardMath.ItemDashes) return "冲刺的次数";
            return "吸走对手的次数";
        }

        /// <summary>The second beat: "滚进东西最多的是……FuLuTang！" (names already joined, <see cref="JoinNames"/>).</summary>
        public static string ShowReveal(int item, string names)
        {
            return RevealHead(item) + names + "！";
        }

        public static string RevealHead(int item)
        {
            if (item == VersusAwardMath.ItemObjects) return "滚进东西最多的是……";
            if (item == VersusAwardMath.ItemDiameter) return "球滚得最大的是……";
            if (item == VersusAwardMath.ItemDashes) return "冲刺最多的是……";
            return "吸走对手最多的是……";
        }

        /// <summary>"第一名是……FuLuTang！" (ties joined like the bonuses).</summary>
        public static string ShowFirst(string names)
        {
            return "第一名是……" + names + "！";
        }

        /// <summary>Longest joined list of names a banner takes before it says "XX 等 N 人" instead.</summary>
        public const int JoinMaxChars = 24;

        /// <summary>
        /// The chosen names for a banner: "XX", "XX 和 YY", "XX、YY 和 ZZ"; four or more, or a list longer than
        /// <see cref="JoinMaxChars"/>, is "XX 等 N 人" (1204-2).
        /// </summary>
        public static string JoinNames(string[] names, bool[] chosen)
        {
            if (names == null || chosen == null) return "";
            int count = 0;
            string first = "";
            for (int i = 0; i < names.Length && i < chosen.Length; i++)
            {
                if (!chosen[i]) continue;
                if (count == 0) first = names[i];
                count = count + 1;
            }
            if (count == 0) return "";
            if (count == 1) return first;

            string joined = "";
            int seen = 0;
            for (int i = 0; i < names.Length && i < chosen.Length; i++)
            {
                if (!chosen[i]) continue;
                seen = seen + 1;
                if (seen == 1) joined = names[i];
                else if (seen == count) joined = joined + " 和 " + names[i];
                else joined = joined + "、" + names[i];
            }
            if (count >= 4 || joined.Length > JoinMaxChars) return first + " 等 " + count + " 人";
            return joined;
        }

        /// <summary>A bubble / board value: the diameter (whole millimetres) in metres or centimetres, other items as counts.</summary>
        public static string ShowValue(int item, int value)
        {
            if (item == VersusAwardMath.ItemDiameter) return ShowDiameter(value);
            return "" + value;
        }

        /// <summary>
        /// A diameter in millimetres with enough digits to tell close values apart: "2.58 m" from 1 m, "58.3 cm"
        /// below (the bubbles compare players, the map rows' one-decimal form would show ties that are not).
        /// </summary>
        public static string ShowDiameter(int millimetres)
        {
            if (millimetres <= 0) return "-";
            if (millimetres >= 1000)
            {
                int cm = (millimetres + 5) / 10;
                int rest = cm % 100;
                string pad = "";
                if (rest < 10) pad = "0";
                return (cm / 100) + "." + pad + rest + " m";
            }
            return (millimetres / 10) + "." + (millimetres % 10) + " cm";
        }

        public const string NorthPlayTitle = "比赛进行中";
        public const string NorthPlayHint1 = "在西墙木板上点「打开观战」，";
        public const string NorthPlayHint2 = "画面就显示在这里";
        public const string NorthPlayFooter = "本机没打开观战：只显示计时和名次";
        public const string NorthRankByScore = "按分数排";
        public const string NorthLastMinute = "最后 60 秒只显示名次";

        // ------------------------------------------------------------------ small helpers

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
