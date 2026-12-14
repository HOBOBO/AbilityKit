using System;

namespace AbilityKit.Ability.Host.Extensions.Server.BattleHost
{
    /// <summary>
    /// 携带一次宿主启动所需的世界身份、战斗标识与逻辑推进频率。
    /// </summary>
    public sealed class BattleHostStartContext
    {
        /// <summary>
        /// 空战斗标识回退到世界编号的文本；非正频率回退为每秒三十次。
        /// </summary>
        public BattleHostStartContext(ulong worldId, string battleId, int tickRate)
        {
            WorldId = worldId;
            BattleId = string.IsNullOrEmpty(battleId) ? worldId.ToString() : battleId;
            TickRate = tickRate > 0 ? tickRate : 30;
        }

        /// <summary>
        /// 此次启动对应的世界编号。
        /// </summary>
        public ulong WorldId { get; }
        /// <summary>
        /// 此次启动使用的战斗标识。
        /// </summary>
        public string BattleId { get; }
        /// <summary>
        /// 每秒的逻辑推进次数；构造后始终为正。
        /// </summary>
        public int TickRate { get; }
        /// <summary>
        /// 由推进频率换算的单次定时间隔，不反映墙钟上的实际调度精度。
        /// </summary>
        public TimeSpan TickInterval => TimeSpan.FromMilliseconds(1000.0 / TickRate);
    }

    /// <summary>
    /// 引用宿主持有的可变状态，不复制启动状态或帧号。
    /// </summary>
    public sealed class BattleHostLifecycleContext
    {
        /// <summary>
        /// 包装非空状态实例；不在此处启动或初始化宿主。
        /// </summary>
        public BattleHostLifecycleContext(BattleHostState state)
        {
            State = state ?? throw new ArgumentNullException(nameof(state));
        }

        /// <summary>
        /// 供宿主读取的原状态实例，修改会立即反映到此上下文。
        /// </summary>
        public BattleHostState State { get; }
        /// <summary>
        /// 当前是否已标记初始化；启动流程中可早于首个快照和定时器成功。
        /// </summary>
        public bool Started => State.Initialized;
    }
}
