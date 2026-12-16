using System.Collections.Generic;

namespace UpperComputer.Services
{
    /// <summary>
    /// The P3000 states and P3007 fault codes of the X/Y homing PLC (PLC 14, home_xy.pmc). A cycle that fails
    /// or is aborted ends with P3000 = 900 + P3007 and stays there until P3000 is written again.
    /// </summary>
    internal static class PmacHomingCycle
    {
        private const int StateStartRequested = 1;
        private const int StateRunning = 10;
        private const int FaultStateBase = 900;

        private static readonly IDictionary<int, string> Meanings = new Dictionary<int, string>
        {
            { 1, "X 轴放大器未使能，回零未启动" },
            { 2, "Y 轴放大器未使能，回零未启动" },
            { 3, "其他 PLC 正在使用运动轴，回零未启动" },
            { 4, "运动轴尚未停止，回零未启动" },
            { 5, "HOME 开关与 PLIM 同时有效，回零未启动" },
            { 40, "操作员中止了回零" },
            { 41, "回零途中运动轴被其他 PLC 占用" }
        };

        /// <summary>Keyed by the last digit of the fault code: 11–16 are the X axis's, 21–26 the Y axis's.</summary>
        private static readonly IDictionary<int, string> AxisFaults = new Dictionary<int, string>
        {
            { 1, "{0} 轴未在限定距离内退出 HOME 挡片" },
            { 2, "{0} 轴碰到 PLIM，或反向后再次碰到 MLIM" },
            { 3, "{0} 轴在搜索距离内未找到 HOME 开关" },
            { 4, "{0} 轴放大器在运动中掉使能" },
            { 5, "{0} 轴 HOMEZ 后未能建立零点" },
            { 6, "{0} 轴在精搜距离内未找到 Z 相索引脉冲" }
        };

        /// <summary>
        /// True while P3000 does not say yet how the cycle ends. The PLC picks a start up on a later scan,
        /// so P3000 can read 1 for a while after the window has written it.
        /// </summary>
        public static bool IsInProgress(int state)
        {
            return state == StateStartRequested || state == StateRunning;
        }

        /// <summary>The fault code a state of 900–999 carries, which is what P3007 held when the PLC latched it.</summary>
        public static bool TryGetFaultCode(int state, out int code)
        {
            code = 0;
            if (state < FaultStateBase || state >= FaultStateBase + 100)
            {
                return false;
            }
            code = state - FaultStateBase;
            return true;
        }

        public static string DescribeFault(int code)
        {
            int axisFault = code % 10;
            if (code >= 11 && code <= 26 && axisFault >= 1 && axisFault <= 6)
            {
                return string.Format(AxisFaults[axisFault], code < 20 ? "X" : "Y");
            }

            string meaning;
            return Meanings.TryGetValue(code, out meaning) ? meaning : "未知故障码";
        }
    }
}
