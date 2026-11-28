using UnityEngine;
using VRCKatamari.Core;

namespace VRCKatamari.Motion
{
    /// <summary>
    /// WLK REROLL+ Royal Reverie（v20230608）的球速表：RunParam（按球径的速度、加速度列）
    /// 与每关倍率表 AccWeight 的插值。球速上限、冲刺倍数共用这一份数值。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 查表规则（gYm_CoreMoveGetCrtRunParam 0x95ca10）：球径取整毫米，在相邻两档之间按
    /// t = (D − D_i) / (D_{i+1} − D_i) 逐列线性插值，小于首档取首档；整型列（SpeedF/B/S/D）
    /// 插值后截断成整数。单位：有效 SpeedF ÷ 36 = m/s（厘米/30 Hz 逻辑步，乘 1e5/1.08e6）。
    /// 例：300 mm → 54 → 1.500 m/s；1 m → 160 → 4.444 m/s；1.5 m 乘 18 号表 1.275 → 7.260 m/s。
    /// </para>
    /// <para>
    /// 只写本作用到的 50 mm – 1,000 m 共 12 档（超过 1,000 m 取末档）和 18 号倍率表，
    /// 是数值参数，不是原作资源文件。UdonSharp 无静态数组，所以按档位用 switch 取值。
    /// 倍率表只乘速度上限与加速度，不乘刹车和滚阻；冲刺分支里原作疑似乘两次倍率，
    /// 未经游戏内验证，这里按乘一次实现。SpeedS 在本作范围内与 SpeedB 逐档相同。
    /// </para>
    /// </remarks>
    public static class WlkRunParamMath
    {
        public const float SpeedUnitsPerMps = 36f;
        public const int NoAccWeightTable = 0;
        public const int VsTwoAccWeightTable = 18;

        private const int RowCount = 12;
        private const int MaxMillimetres = 1000000;

        /// <summary>mission_info 的 s8Acc：vs_2 用 18 号表；其余关卡没有对应原作任务，倍率为 1。</summary>
        public static int AccWeightTableForLevel(string levelId)
        {
            return levelId == "_ref_wlk_vs2" ? VsTwoAccWeightTable : NoAccWeightTable;
        }

        /// <summary>前进满杆上限，m/s：SpeedF(D) × 关卡倍率 ÷ 36。</summary>
        public static float ForwardSpeedMps(float diameterM, int accWeightTable)
        {
            return SpeedUnits(diameterM, 0) * AccWeight(accWeightTable, diameterM) / SpeedUnitsPerMps;
        }

        /// <summary>冲刺上限，m/s：SpeedD(D) × 关卡倍率 ÷ 36。</summary>
        public static float DashSpeedMps(float diameterM, int accWeightTable)
        {
            return SpeedUnits(diameterM, 3) * AccWeight(accWeightTable, diameterM) / SpeedUnitsPerMps;
        }

        /// <summary>后退上限 / 前进上限（SpeedB / SpeedF，倍率相同时与关卡无关）。</summary>
        public static float ReverseSpeedRatio(float diameterM)
        {
            return SpeedUnits(diameterM, 1) / SpeedUnits(diameterM, 0);
        }

        /// <summary>侧移上限 / 前进上限（SpeedS / SpeedF）。</summary>
        public static float LateralSpeedRatio(float diameterM)
        {
            return SpeedUnits(diameterM, 2) / SpeedUnits(diameterM, 0);
        }

        /// <summary>冲刺 / 普通上限：SpeedD / SpeedF（截断后的整数之比）。</summary>
        public static void DashRatios(float diameterM, out float speed, out float acceleration)
        {
            speed = SpeedUnits(diameterM, 3) / SpeedUnits(diameterM, 0);
            int low;
            float t;
            Locate(diameterM, out low, out t);
            acceleration = Interpolate(AccD(low), AccD(low + 1), t) / Interpolate(AccF(low), AccF(low + 1), t);
        }

        /// <summary>
        /// 关卡倍率（AccWeight 五列在 18 号表里逐行相同，速度与加速度共用这一个值）。
        /// 档位 50/100/200/500/1000/3000/5000/10000 mm，其后全为 1。
        /// </summary>
        public static float AccWeight(int accWeightTable, float diameterM)
        {
            if (accWeightTable != VsTwoAccWeightTable) return 1f;
            int mm = Millimetres(diameterM);
            if (mm <= 500) return 1f;
            if (mm <= 1000) return Interpolate(1f, 1.4f, Fraction(mm, 500, 1000));
            if (mm <= 3000) return Interpolate(1.4f, 0.9f, Fraction(mm, 1000, 3000));
            if (mm <= 5000) return Interpolate(0.9f, 0.7f, Fraction(mm, 3000, 5000));
            if (mm <= 10000) return Interpolate(0.7f, 1f, Fraction(mm, 5000, 10000));
            return 1f;
        }

        /// <summary>整毫米球径；非法输入按 0（取首档）。</summary>
        public static int Millimetres(float diameterM)
        {
            if (!KatamariMath.IsFiniteFloat(diameterM) || diameterM <= 0f) return 0;
            float mm = Mathf.Round(diameterM * 1000f);
            if (mm > MaxMillimetres) return MaxMillimetres;
            return (int)mm;
        }

        // 列：0 = SpeedF，1 = SpeedB，2 = SpeedS，3 = SpeedD。插值后截断成整数，再以浮点参与运算。
        private static float SpeedUnits(float diameterM, int column)
        {
            int low;
            float t;
            Locate(diameterM, out low, out t);
            float a = SpeedCell(column, low);
            float b = SpeedCell(column, low + 1);
            return (float)(int)Interpolate(a, b, t);
        }

        private static void Locate(float diameterM, out int low, out float t)
        {
            int mm = Millimetres(diameterM);
            low = 0;
            t = 0f;
            if (mm <= RowMillimetres(0)) return;
            if (mm >= RowMillimetres(RowCount - 1))
            {
                low = RowCount - 2;
                t = 1f;
                return;
            }
            while (mm > RowMillimetres(low + 1)) low = low + 1;
            t = Fraction(mm, RowMillimetres(low), RowMillimetres(low + 1));
        }

        private static float Fraction(int mm, int lowMm, int highMm)
        {
            return (float)(mm - lowMm) / (float)(highMm - lowMm);
        }

        private static float Interpolate(float a, float b, float t)
        {
            return a + (b - a) * t;
        }

        private static int RowMillimetres(int row)
        {
            switch (row)
            {
                case 0: return 50;
                case 1: return 200;
                case 2: return 500;
                case 3: return 1000;
                case 4: return 3000;
                case 5: return 5000;
                case 6: return 12000;
                case 7: return 30000;
                case 8: return 60000;
                case 9: return 90000;
                case 10: return 340000;
                default: return 1000000;
            }
        }

        private static float SpeedCell(int column, int row)
        {
            if (column == 0) return SpeedF(row);
            if (column == 1 || column == 2) return SpeedB(row);
            return SpeedD(row);
        }

        private static float SpeedF(int row)
        {
            switch (row)
            {
                case 0: return 9f;
                case 1: return 33f;
                case 2: return 97f;
                case 3: return 160f;
                case 4: return 340f;
                case 5: return 463f;
                case 6: return 957f;
                case 7: return 1909f;
                case 8: return 2799f;
                case 9: return 4669f;
                case 10: return 20000f;
                default: return 40280f;
            }
        }

        // SpeedS 与 SpeedB 在这 12 档里逐档相同。
        private static float SpeedB(int row)
        {
            switch (row)
            {
                case 0: return 4f;
                case 1: return 14f;
                case 2: return 40f;
                case 3: return 67f;
                case 4: return 143f;
                case 5: return 208f;
                case 6: return 430f;
                case 7: return 859f;
                case 8: return 1259f;
                case 9: return 2101f;
                case 10: return 10000f;
                default: return 20140f;
            }
        }

        private static float SpeedD(int row)
        {
            switch (row)
            {
                case 0: return 27f;
                case 1: return 82f;
                case 2: return 242f;
                case 3: return 400f;
                case 4: return 850f;
                case 5: return 1157f;
                case 6: return 2966f;
                case 7: return 5918f;
                case 8: return 8677f;
                case 9: return 14474f;
                case 10: return 62000f;
                default: return 100000f;
            }
        }

        private static float AccF(int row)
        {
            switch (row)
            {
                case 0: return 0.4f;
                case 1: return 0.7f;
                case 2: return 1.9f;
                case 3: return 2.6f;
                case 4: return 6f;
                case 5: return 6f;
                case 6: return 18f;
                case 7: return 43f;
                case 8: return 60f;
                case 9: return 85f;
                case 10: return 172f;
                default: return 302f;
            }
        }

        private static float AccD(int row)
        {
            switch (row)
            {
                case 0: return 5f;
                case 1: return 4f;
                case 2: return 5f;
                case 3: return 5f;
                case 4: return 30f;
                case 5: return 50f;
                case 6: return 120f;
                case 7: return 300f;
                default: return 500f;
            }
        }
    }
}
