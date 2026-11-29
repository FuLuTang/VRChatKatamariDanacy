namespace VRCKatamari.Story
{
    /// <summary>对应初代 CLEAR_TYPE；数值是场景序列化 ID，并非原作编号。</summary>
    public enum StoryGoalType
    {
        A = 0, // 到时比较球径。
        B = 1, // 到时比较指定物件的确认吸附件数。
        F = 2, // 自由练习，不自动结算。
        N = 3, // 未实现。
        C = 4, // 未实现。
        D = 5, // 未实现。
        E = 6, // 未实现。
        X = 7, // 未实现。
        V = 8  // 限时对战：有倒计时、到时结算，不判过关（结果只给直径）。
    }
}
