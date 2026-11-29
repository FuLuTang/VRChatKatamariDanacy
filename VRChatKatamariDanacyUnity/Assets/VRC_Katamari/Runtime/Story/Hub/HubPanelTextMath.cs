using VRCKatamari.BallPresentation;
using VRCKatamari.Hub;
using VRCKatamari.Story;

namespace VRCKatamari.Story.Hub
{
    /// <summary>
    /// Every word the hub room shows, in Simplified Chinese, English and Japanese, plus the
    /// small formatters that turn records, goals and setting values into panel lines.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One table, looked up by a key constant and a language id
    /// (<see cref="HubSettingsMath.LangZh"/> / <c>LangEn</c> / <c>LangJa</c>). An unknown
    /// language falls back to Chinese, an unknown key to an empty string. Pure functions, so
    /// a missing translation is caught by NUnit (every key must have three non-empty
    /// strings), not in a headset.
    /// </para>
    /// <para>
    /// Controls wording follows Docs/01_GAME_DESIGN.md section 4: the jump key is written as
    /// "Jump" (never a controller model's button name); the panel does not name an item
    /// function because Jump only ends the ride (hold 1.5 s).
    /// </para>
    /// </remarks>
    public static class HubPanelTextMath
    {
        public const int TitleLevels = 0;
        public const int TitleHelp = 1;
        public const int TitleSettings = 2;
        public const int StartTag = 3;
        public const int NoRecord = 4;
        public const int Best = 5;
        public const int Last = 6;
        public const int Plays = 7;
        public const int Version = 8;
        public const int On = 9;
        public const int Off = 10;
        public const int Tank = 11;
        public const int Simple = 12;
        public const int HapticsOff = 13;
        public const int HapticsWeak = 14;
        public const int HapticsNormal = 15;
        public const int PromptHub = 16;
        public const int PromptLoading = 17;
        public const int PromptPlaying = 18;
        public const int PromptResult = 19;
        public const int Credits = 20;
        public const int FreeRoamGoal = 21;
        public const int TimeLimit = 22;
        public const int GoalSize = 23;
        public const int GoalCount = 24;
        public const int Pieces = 25;
        public const int PreviewPending = 26;
        public const int RecordsNoStars = 27;
        public const int Controls = 28;
        public const int Rule1Title = 29;
        public const int Rule1Body = 30;
        public const int Rule2Title = 31;
        public const int Rule2Body = 32;
        public const int Rule3Title = 33;
        public const int Rule3Body = 34;
        public const int Rule4Title = 35;
        public const int Rule4Body = 36;
        public const int Respawn = 37;
        public const int PlatformVr = 38;
        public const int PlatformDesktop = 39;
        public const int PlatformAuto = 40;
        public const int MoveTitle = 41;
        public const int DashTitle = 42;
        public const int TankA = 43;
        public const int TankB = 44;
        public const int SimpleA = 45;
        public const int SimpleB = 46;
        public const int ModeHintTank = 47;
        public const int ModeHintSimple = 48;
        public const int LeftHand = 49;
        public const int RightHand = 50;
        public const int LeftTrigger = 51;
        public const int LeftTriggerNote = 52;
        public const int LeftStick = 53;
        public const int LeftStickNote = 54;
        public const int RightTrigger = 55;
        public const int RightTriggerNote = 56;
        public const int RightStick = 57;
        public const int RightStickNote = 58;
        public const int JumpNote = 59;
        public const int KeySpace = 60;
        public const int KeyClick = 61;
        public const int DeskRoll = 62;
        public const int DeskTurn = 63;
        public const int DeskDashNote = 64;
        public const int DeskSpaceNote = 65;
        public const int DeskClickNote = 66;
        public const int Dash1Vr = 67;
        public const int Dash1Desk = 68;
        public const int Dash2 = 69;
        public const int Dash3 = 70;
        public const int DashNote = 71;
        public const int GroupVr = 72;
        public const int GroupSound = 73;
        public const int GroupBall = 74;
        public const int GroupDisplay = 75;
        public const int Hint = 76;
        public const int Reset = 77;
        public const int ResetAgain = 78;
        public const int DescDeadzone = 79;
        public const int DescLowEffects = 80;
        public const int DescReduceAutoRotate = 81;

        /// <summary>Number of text keys; keys are 0..KeyCount-1.</summary>
        public const int KeyCount = 82;

        private static string Pick(int lang, string zh, string en, string ja)
        {
            if (lang == HubSettingsMath.LangEn) return en;
            if (lang == HubSettingsMath.LangJa) return ja;
            return zh;
        }

        /// <summary>The fixed text of <paramref name="key"/> in <paramref name="lang"/>.</summary>
        public static string Text(int key, int lang)
        {
            if (key == TitleLevels) return Pick(lang, "选择关卡", "Choose a Level", "ステージをえらぶ");
            if (key == TitleHelp) return Pick(lang, "怎么玩", "How to Play", "あそびかた");
            if (key == TitleSettings) return Pick(lang, "设置", "Settings", "せってい");
            if (key == StartTag) return Pick(lang, "开始 →", "Start →", "スタート →");
            if (key == NoRecord) return Pick(lang, "还没有记录", "No record yet", "記録なし");
            if (key == Best) return Pick(lang, "最好", "Best", "ベスト");
            if (key == Last) return Pick(lang, "上次", "Last", "前回");
            if (key == Plays) return Pick(lang, "已玩", "Played", "プレイ");
            if (key == Version) return Pick(lang, "开发版", "Development build", "開発版");
            if (key == On) return Pick(lang, "开", "On", "オン");
            if (key == Off) return Pick(lang, "关", "Off", "オフ");
            if (key == Tank) return Pick(lang, "原作双摇杆", "Classic (2 sticks)", "クラシック");
            if (key == Simple) return Pick(lang, "简单", "Simple", "かんたん");
            if (key == HapticsOff) return Pick(lang, "关", "Off", "オフ");
            if (key == HapticsWeak) return Pick(lang, "弱", "Weak", "よわ");
            if (key == HapticsNormal) return Pick(lang, "标准", "Normal", "ふつう");
            if (key == PromptHub)
            {
                return Pick(lang, "点墙上的关卡卡片开始 · 桌面：对准后左键 · VR：指向后扳机",
                    "Pick a level card on the wall · Desktop: left click · VR: point + trigger",
                    "壁のカードでスタート · PC：左クリック · VR：指してトリガー");
            }
            if (key == PromptLoading) return Pick(lang, "正在进入关卡…", "Entering the level…", "ステージへ移動中…");
            if (key == PromptPlaying) return Pick(lang, "关卡进行中", "Round in progress", "プレイ中");
            if (key == PromptResult)
            {
                return Pick(lang, "本局已结算，即将返回大厅；也可选「回大厅」或「再来一次」",
                    "Round over, returning soon; or press Return / Retry",
                    "結果発表。まもなくロビーへ（ボタンでも可）");
            }
            if (key == Credits)
            {
                return Pick(lang, "VRC塊魂 · 粉丝制作的 VRChat 世界，与官方无关",
                    "VRC Katamari · a fan-made VRChat world, not affiliated with the official games",
                    "VRC塊魂 · ファンメイドの VRChat ワールド（公式とは無関係）");
            }
            if (key == FreeRoamGoal) return Pick(lang, "自由练习 · 不计时", "Free practice · no timer", "フリー練習 · 時間制限なし");
            if (key == TimeLimit) return Pick(lang, "限时", "Time", "制限時間");
            if (key == GoalSize) return Pick(lang, "目标", "Goal", "目標");
            if (key == GoalCount) return Pick(lang, "目标件数", "Goal", "目標");
            if (key == Pieces) return Pick(lang, "件", "items", "個");
            if (key == PreviewPending) return Pick(lang, "预览", "Preview", "プレビュー");
            if (key == RecordsNoStars) return Pick(lang, "不评星", "no stars", "星なし");
            if (key == Controls) return Pick(lang, "操作", "Controls", "そうさ");
            if (key == Rule1Title) return Pick(lang, "碰到就粘", "Touch it, it sticks", "ふれたらくっつく");
            if (key == Rule1Body) return Pick(lang, "比球小的东西，碰到就会粘上来；比球大的粘不上", "Anything smaller than the ball sticks; bigger things don't", "塊より小さいものはくっつく。大きいものはくっつかない");
            if (key == Rule2Title) return Pick(lang, "越滚越大", "Roll bigger", "どんどん大きく");
            if (key == Rule2Body) return Pick(lang, "粘得越多球越大，能吸的东西也越大", "The more it picks up, the bigger it grows", "くっつけるほど大きくなり、大きなものも巻きこめる");
            if (key == Rule3Title) return Pick(lang, "滚到目标大小", "Reach the goal size", "目標の大きさへ");
            if (key == Rule3Body) return Pick(lang, "有时间限制，时间到自动结算", "There is a time limit; when it runs out, the round is scored", "制限時間あり。時間切れで結果発表");
            if (key == Rule4Title) return Pick(lang, "自动回大厅", "Back to the lobby", "自動でロビーへ");
            if (key == Rule4Body) return Pick(lang, "结果显示 8 秒后自动回来；也可点「回大厅」「再来一次」", "Results stay 8 s, then you return here (or press Return / Retry)", "結果は 8 秒表示後に自動でロビーへ（ボタンでも可）");
            if (key == Respawn) return Pick(lang, "菜单里的 Respawn = 放弃本局并回大厅", "Menu Respawn = give up the round and return here", "メニューの Respawn ＝ ギブアップしてロビーへ");
            if (key == PlatformVr) return Pick(lang, "VR", "VR", "VR");
            if (key == PlatformDesktop) return Pick(lang, "桌面", "Desktop", "PC");
            if (key == PlatformAuto) return Pick(lang, "已按设备自动选择", "Picked for your device", "自動で選択");
            if (key == MoveTitle) return Pick(lang, "移动", "Move", "移動");
            if (key == DashTitle) return Pick(lang, "冲刺", "Dash", "ダッシュ");
            if (key == TankA) return Pick(lang, "两根一起推＝前进", "Both forward = roll", "両方前＝前進");
            if (key == TankB) return Pick(lang, "一推一拉＝转弯", "Opposite = turn", "前後逆＝旋回");
            if (key == SimpleA) return Pick(lang, "左摇杆：滚动", "Left stick: roll", "左スティック：転がる");
            if (key == SimpleB) return Pick(lang, "右摇杆：左右转", "Right stick: turn", "右スティック：旋回");
            if (key == ModeHintTank) return Pick(lang, "可在设置里改「简单」", "Switch to Simple in Settings", "せっていで「かんたん」に変更可");
            if (key == ModeHintSimple) return Pick(lang, "可在设置里改「原作双摇杆」", "Switch to Classic in Settings", "せっていで「クラシック」に変更可");
            if (key == LeftHand) return Pick(lang, "左手", "Left hand", "左手");
            if (key == RightHand) return Pick(lang, "右手", "Right hand", "右手");
            if (key == LeftTrigger) return Pick(lang, "左扳机", "Left trigger", "左トリガー");
            if (key == LeftTriggerNote) return Pick(lang, "冲刺（见右）", "Dash (right)", "ダッシュ（右）");
            if (key == LeftStick) return Pick(lang, "摇杆", "Stick", "スティック");
            if (key == LeftStickNote) return Pick(lang, "移动（见右下）", "Move (lower right)", "移動（右下）");
            if (key == RightTrigger) return Pick(lang, "扳机", "Trigger", "トリガー");
            if (key == RightTriggerNote) return Pick(lang, "指向后点选", "Point and select", "指して選択");
            if (key == RightStick) return Pick(lang, "摇杆", "Stick", "スティック");
            if (key == RightStickNote) return Pick(lang, "移动（见下）", "Move (below)", "移動（下）");
            if (key == JumpNote) return Pick(lang, "按住 1.5 秒：下车", "Hold 1.5 s: get off", "1.5 秒長押しで降りる");
            if (key == KeySpace) return Pick(lang, "空格", "Space", "スペース");
            if (key == KeyClick) return Pick(lang, "鼠标左键", "Left click", "左クリック");
            if (key == DeskRoll) return Pick(lang, "前后滚", "Roll", "前後");
            if (key == DeskTurn) return Pick(lang, "转向", "Turn", "旋回");
            if (key == DeskDashNote) return Pick(lang, "冲刺（见右）", "Dash (right)", "ダッシュ（右）");
            if (key == DeskSpaceNote) return Pick(lang, "按住 1.5 秒：下车", "Hold 1.5 s: get off", "1.5 秒長押しで降りる");
            if (key == DeskClickNote) return Pick(lang, "对准后点选", "Aim and select", "左クリックで選択");
            if (key == Dash1Vr) return Pick(lang, "按住左扳机", "Hold left trigger", "左トリガー長押し");
            if (key == Dash1Desk) return Pick(lang, "按住 Shift", "Hold Shift", "Shift 長押し");
            if (key == Dash2) return Pick(lang, "球开始空转：这时松手是小冲", "Ball spins: release now for a small dash", "空転したら：離すと\n小ダッシュ");
            if (key == Dash3) return Pick(lang, "1秒左右：自动冲出", "About 1 s: launches by itself", "1秒ほどで自動発進");
            if (key == DashNote) return Pick(lang, "空转前松手不会冲", "Release before it spins: no dash", "空転前に離したら出ない");
            if (key == GroupVr) return Pick(lang, "VR 手感", "VR handling", "VR 操作感");
            if (key == GroupSound) return Pick(lang, "声音", "Sound", "音");
            if (key == GroupBall) return Pick(lang, "球", "Ball", "塊");
            if (key == GroupDisplay) return Pick(lang, "显示", "Display", "表示");
            if (key == Hint) return Pick(lang, "点选就改，自动保存", "Changes apply and save at once", "選ぶと変更 · 自動保存");
            if (key == Reset) return Pick(lang, "还原设置", "Reset settings", "リセット");
            if (key == ResetAgain) return Pick(lang, "再点一次还原", "Press again to reset", "もう一度でリセット");
            if (key == DescDeadzone) return Pick(lang, "数值越大，摇杆要推得越多", "Higher = push the stick further before it moves", "大きいほど深く倒して動く");
            if (key == DescLowEffects) return Pick(lang, "不画吸物连线，小模型不转", "No pickup lines; the item model stops spinning", "吸いこみ線なし・小モデル停止");
            if (key == DescReduceAutoRotate) return Pick(lang, "视角跟球转得慢一点", "Your view follows the ball's turns more slowly", "視点の回転がゆっくりに");
            return "";
        }

        /// <summary>The label of setting <paramref name="id"/>; the language row is always trilingual.</summary>
        public static string SettingLabel(int id, int lang)
        {
            if (id == HubSettingsMath.ControlMode) return Pick(lang, "VR 操作方式", "VR controls", "VR 操作");
            if (id == HubSettingsMath.SwapHands) return Pick(lang, "左右手互换", "Swap hands", "左右入れ替え");
            if (id == HubSettingsMath.Deadzone) return Pick(lang, "摇杆死区", "Stick deadzone", "スティック遊び");
            if (id == HubSettingsMath.TurnSensitivity) return Pick(lang, "转向灵敏度", "Turn sensitivity", "旋回感度");
            if (id == HubSettingsMath.MusicVolume) return Pick(lang, "音乐", "Music", "BGM");
            if (id == HubSettingsMath.EffectsVolume) return Pick(lang, "音效", "Sound effects", "効果音");
            if (id == HubSettingsMath.VoiceVolume) return Pick(lang, "提示音", "Cues", "お知らせ音");
            if (id == HubSettingsMath.Haptics) return Pick(lang, "振动", "Vibration", "振動");
            if (id == HubSettingsMath.LowEffects) return Pick(lang, "低特效", "Reduced effects", "エフェクト控えめ");
            if (id == HubSettingsMath.ReduceAutoRotate) return Pick(lang, "减弱自动转向", "Less auto-turn", "自動回転ひかえめ");
            if (id == HubSettingsMath.Language) return "语言 / Language / 言語";
            if (id == HubSettingsMath.PushCue) return Pick(lang, "推进方向箭头", "Push direction arrow", "方向ガイド");
            if (id == HubSettingsMath.CatchName) return Pick(lang, "显示吸到的东西", "Show caught item", "吸った物を表示");
            if (id == HubSettingsMath.CollisionWireframe)
                return Pick(lang, "显示物理", "Show colliders", "あたり表示");
            // 「球样式」: the panel font has no 皮/肤 yet (Tools/hubart/hub_panel_charset.txt).
            if (id == HubSettingsMath.BallSkin) return Pick(lang, "球样式", "Ball skin", "塊のスキン");
            return "";
        }

        /// <summary>The grey explanation line under a setting's label; empty for settings without one.</summary>
        public static string SettingDesc(int id, int lang)
        {
            if (id == HubSettingsMath.Deadzone) return Text(DescDeadzone, lang);
            if (id == HubSettingsMath.LowEffects) return Text(DescLowEffects, lang);
            if (id == HubSettingsMath.ReduceAutoRotate) return Text(DescReduceAutoRotate, lang);
            return "";
        }

        /// <summary>The shown value of setting <paramref name="id"/> at <paramref name="step"/>.</summary>
        public static string SettingValue(int id, int step, int lang)
        {
            int v = HubSettingsMath.Clamp(id, step);
            if (id == HubSettingsMath.ControlMode) return v == 1 ? Text(Simple, lang) : Text(Tank, lang);
            if (id == HubSettingsMath.SwapHands || id == HubSettingsMath.LowEffects
                || id == HubSettingsMath.ReduceAutoRotate || id == HubSettingsMath.PushCue
                || id == HubSettingsMath.CatchName || id == HubSettingsMath.CollisionWireframe)
            {
                return v == 1 ? Text(On, lang) : Text(Off, lang);
            }
            if (id == HubSettingsMath.Deadzone) return HubSettingsMath.DeadzoneValue(v).ToString("0.00");
            if (id == HubSettingsMath.TurnSensitivity)
            {
                return "×" + HubSettingsMath.TurnSensitivityValue(v).ToString("0.0");
            }
            if (id == HubSettingsMath.MusicVolume || id == HubSettingsMath.EffectsVolume
                || id == HubSettingsMath.VoiceVolume)
            {
                return (v * 10) + "%";
            }
            if (id == HubSettingsMath.Haptics)
            {
                if (v == 0) return Text(HapticsOff, lang);
                if (v == 1) return Text(HapticsWeak, lang);
                return Text(HapticsNormal, lang);
            }
            if (id == HubSettingsMath.Language)
            {
                if (v == HubSettingsMath.LangEn) return "English";
                if (v == HubSettingsMath.LangJa) return "日本語";
                return "简体中文";
            }
            if (id == HubSettingsMath.BallSkin) return BallSkinMath.Label(v);
            return "";
        }

        /// <summary>
        /// The heading of the "Move" box on the VR page: "Move · Classic (2 sticks)" for the
        /// original two-stick scheme, "Move · Simple" for <see cref="HubSettingsMath.ControlMode"/> 1.
        /// </summary>
        public static string MoveHeading(int controlMode, int lang)
        {
            return Text(MoveTitle, lang) + " · " + Text(controlMode == 1 ? Simple : Tank, lang);
        }

        /// <summary>A ball diameter as players read it: centimetres under 1 m, else metres.</summary>
        public static string Diameter(float metres)
        {
            if (!(metres >= 0f)) return "-";
            if (metres < 1f) return ((int)(metres * 100f + 0.5f)) + " cm";
            return metres.ToString("0.00") + " m";
        }

        /// <summary>"7:00" for 420 s.</summary>
        public static string Clock(float seconds)
        {
            if (!(seconds >= 0f)) return "-";
            int total = (int)(seconds + 0.5f);
            int s = total % 60;
            return (total / 60) + ":" + (s < 10 ? "0" : "") + s;
        }

        private static string CountLabel(string kind, int lang)
        {
            if (kind == "crab") return Pick(lang, "螃蟹", "Crabs", "カニ");
            return Text(Pieces, lang);
        }

        public static string CountTarget(string kind, int target, int lang)
        {
            return kind == "crab" ? CountLabel(kind, lang) + " " + target
                : Text(GoalCount, lang) + " " + target + " " + CountLabel(kind, lang);
        }

        public static string CountProgress(string kind, int count, int target, int lang)
        {
            return CountLabel(kind, lang) + " " + count + "/" + target;
        }

        public static string ClearLabel(int clearResult, int lang)
        {
            if (clearResult == StoryRoundMath.ClearPassed) return Pick(lang, "通关", "Clear", "クリア");
            if (clearResult == StoryRoundMath.ClearFailed) return Pick(lang, "未通关", "Not cleared", "失敗");
            return "";
        }

        /// <summary>The goal line of a level card.</summary>
        public static string GoalLine(int goalType, float targetDiameterM, int targetCount,
            float timeLimitSeconds, string countKind, int lang)
        {
            if (goalType == (int)StoryGoalType.F) return Text(FreeRoamGoal, lang);
            if (goalType == (int)StoryGoalType.V) return Text(TimeLimit, lang) + " " + Clock(timeLimitSeconds);
            string goal = goalType == (int)StoryGoalType.B
                ? CountTarget(countKind, targetCount, lang)
                : Text(GoalSize, lang) + " " + Diameter(targetDiameterM);
            return Text(TimeLimit, lang) + " " + Clock(timeLimitSeconds) + " · " + goal;
        }

        /// <summary>One record fact pair, "82 cm · 135 件".</summary>
        public static string RecordPair(float diameterM, int count, int lang)
        {
            return Diameter(diameterM) + " · " + count + " " + Text(Pieces, lang);
        }

        /// <summary>The record lines of a level card (best, last, plays), or "no record".</summary>
        public static string RecordLines(bool recorded, bool hasRecord, float bestDiameterM,
            int bestCount, float lastDiameterM, int lastCount, int plays, int lang)
        {
            if (!recorded) return "";
            if (!hasRecord) return Text(NoRecord, lang);
            return Text(Best, lang) + " " + RecordPair(bestDiameterM, bestCount, lang) + "\n"
                + Text(Last, lang) + " " + RecordPair(lastDiameterM, lastCount, lang)
                + "  ·  " + Text(Plays, lang) + " " + plays;
        }
    }
}
