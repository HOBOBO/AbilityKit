#nullable enable
using System;

namespace AbilityKit.Ability.HotReload
{
    /// <summary>
    /// 转发世界的执行与清理阶段，并在世界拆除时请求释放热修复状态。
    /// </summary>
    internal sealed class HotfixSystemProxy : global::Entitas.IExecuteSystem, global::Entitas.ICleanupSystem, global::Entitas.ITearDownSystem
    {
        private readonly Action _onTearDown;
        private global::Entitas.Systems? _current;

        /// <summary>
        /// 创建尚未绑定目标的代理，并指定世界拆除时的释放回调。
        /// </summary>
        public HotfixSystemProxy(Action onTearDown)
        {
            _onTearDown = onTearDown ?? throw new ArgumentNullException(nameof(onTearDown));
        }

        internal void SetCurrent(global::Entitas.Systems? next)
        {
            _current = next;
        }

        /// <summary>
        /// 执行已提交的系统；目标为空时不执行操作。
        /// </summary>
        public void Execute()
        {
            _current?.Execute();
        }

        /// <summary>
        /// 转发已提交系统的帧末清理；目标为空时不执行操作。
        /// </summary>
        public void Cleanup()
        {
            _current?.Cleanup();
        }

        /// <summary>
        /// 运行世界释放回调；由回调统一处理目标的拆除和失败报告。
        /// </summary>
        public void TearDown()
        {
            _onTearDown();
        }
    }
}
