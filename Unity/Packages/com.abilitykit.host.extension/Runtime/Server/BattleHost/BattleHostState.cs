namespace AbilityKit.Ability.Host.Extensions.Server.BattleHost
{
    /// <summary>
    /// 保存战斗宿主当前身份和待推进帧号；调用方负责编排初始化、推进与重置的顺序。
    /// </summary>
    public sealed class BattleHostState
    {
        /// <summary>
        /// 当前装配使用的世界编号；未初始化或重置后为零。
        /// </summary>
        public ulong WorldId { get; private set; }
        /// <summary>
        /// 当前战斗标识；未初始化或重置后为空字符串。
        /// </summary>
        public string BattleId { get; private set; }
        /// <summary>
        /// 宿主下一次推进使用的逻辑帧号，不表示已确认的输入或已提交的快照。
        /// </summary>
        public int Frame { get; private set; }
        /// <summary>
        /// 逻辑推进频率，单位为每秒帧数。
        /// </summary>
        public int TickRate { get; private set; }
        /// <summary>
        /// 宿主状态是否已初始化，不代表后续定时器已成功启动。
        /// </summary>
        public bool Initialized { get; private set; }

        /// <summary>
        /// 创建未初始化的状态，默认每秒三十帧。
        /// </summary>
        public BattleHostState()
        {
            BattleId = string.Empty;
            TickRate = 30;
        }

        /// <summary>
        /// 更新战斗身份和频率，令下一次推进帧号为零并标记初始化。
        /// </summary>
        public void Initialize(ulong worldId, string battleId, int tickRate)
        {
            WorldId = worldId;
            BattleId = string.IsNullOrEmpty(battleId) ? worldId.ToString() : battleId;
            TickRate = tickRate > 0 ? tickRate : 30;
            Frame = 0;
            Initialized = true;
        }

        /// <summary>
        /// 将宿主帧号加一；不推进世界，也不检查初始化或提交结果。
        /// </summary>
        public void AdvanceFrame()
        {
            Frame++;
        }

        /// <summary>
        /// 清空身份与帧号，恢复默认频率并取消初始化标记，不释放外部资源。
        /// </summary>
        public void Reset()
        {
            WorldId = 0;
            BattleId = string.Empty;
            Frame = 0;
            TickRate = 30;
            Initialized = false;
        }
    }
}
