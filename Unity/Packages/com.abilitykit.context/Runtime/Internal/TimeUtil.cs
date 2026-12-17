using System;

namespace AbilityKit.Context
{
    /// <summary>
    /// 读取 Unix 毫秒时间供观测元数据使用，不参与模拟步长推进。
    /// </summary>
    internal static class TimeUtil
    {
        public static long CurrentTimeMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
}
