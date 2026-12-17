using System;
using AbilityKit.Ability.World.Management;

namespace AbilityKit.Ability.FrameSync
{
    /// <summary>
    /// 将一次驱动步进转发给世界管理器，在推进成功后登记新帧号。
    /// </summary>
    public sealed class WorldManagerFrameDriver : IFrameDriver
    {
        private readonly IWorldManager _worlds;
        private FrameIndex _frame;

        /// <summary>
        /// 完成世界更新和帧号递增后同步调用；回调异常传给调用方，不回退已完成的步进。
        /// </summary>
        public Action<FrameIndex, float> PostStep;

        /// <summary>
        /// 保存非空世界管理器，从帧零开始计数，不立即推进世界。
        /// </summary>
        public WorldManagerFrameDriver(IWorldManager worlds)
        {
            _worlds = worlds ?? throw new ArgumentNullException(nameof(worlds));
            _frame = new FrameIndex(0);
        }

        /// <summary>
        /// 获取最近一次成功更新世界后的帧号，未推进时为零。
        /// </summary>
        public FrameIndex Frame => _frame;

        /// <summary>
        /// 先按传入的秒数更新世界，再将帧号递增一并通知步后回调。
        /// </summary>
        public void Step(float deltaTime)
        {
            _worlds.Tick(deltaTime);
            _frame = new FrameIndex(_frame.Value + 1);

            PostStep?.Invoke(_frame, deltaTime);
        }
    }
}
