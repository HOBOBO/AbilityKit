using System;
using Svelto.ECS;
using Svelto.ECS.Schedulers;

namespace AbilityKit.World.Svelto
{
    /// <summary>
    /// 创建并持有引擎根及其调度器；对外暴露的访问句柄不得在上下文释放后继续使用。
    /// </summary>
    public sealed class SveltoWorldContext : ISveltoWorldContext
    {
        private bool _disposed;

        /// <summary>
        /// 使用新建的实体提交调度器初始化上下文。
        /// </summary>
        public SveltoWorldContext()
            : this(new EntitiesSubmissionScheduler())
        {
        }

        /// <summary>
        /// 使用非空的指定调度器创建引擎根；成功构造后由上下文负责释放调度器。
        /// </summary>
        public SveltoWorldContext(EntitiesSubmissionScheduler scheduler)
        {
            Scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
            EnginesRoot = new EnginesRoot(Scheduler);
            EntityFactory = EnginesRoot.GenerateEntityFactory();
            EntityFunctions = EnginesRoot.GenerateEntityFunctions();
            EntitiesDB = ((IUnitTestingInterface)EnginesRoot).entitiesForTesting;
        }

        /// <summary>
        /// 返回由上下文持有的引擎根，不转移所有权。
        /// </summary>
        public EnginesRoot EnginesRoot { get; }

        /// <summary>
        /// 返回构造时绑定的调度器，不转移所有权。
        /// </summary>
        public EntitiesSubmissionScheduler Scheduler { get; }

        /// <summary>
        /// 返回从引擎根取得的实体库访问入口。
        /// </summary>
        public EntitiesDB EntitiesDB { get; }

        /// <summary>
        /// 返回由引擎根生成的实体创建入口。
        /// </summary>
        public IEntityFactory EntityFactory { get; }

        /// <summary>
        /// 返回由引擎根生成的实体操作入口。
        /// </summary>
        public IEntityFunctions EntityFunctions { get; }

        /// <summary>
        /// 同步委托调度器提交待处理操作；释放后调用抛出异常。
        /// </summary>
        public void SubmitEntities()
        {
            ThrowIfDisposed();
            Scheduler.SubmitEntities();
        }

        /// <summary>
        /// 先标记已释放，再依次释放引擎根和调度器；异常向调用方传播，后续调用不重试。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            EnginesRoot.Dispose();
            Scheduler.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SveltoWorldContext));
        }
    }
}
