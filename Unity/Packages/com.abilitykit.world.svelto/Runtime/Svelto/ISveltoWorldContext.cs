using System;
using Svelto.ECS;
using Svelto.ECS.Schedulers;

namespace AbilityKit.World.Svelto
{
    /// <summary>
    /// 提供 Svelto 实体操作和显式提交入口；宿主决定每次提交在世界推进中的时机。
    /// </summary>
    public interface ISveltoWorldContext : IDisposable
    {
        /// <summary>
        /// 当前上下文的引擎根；通过此入口访问的调用方不应单独释放它。
        /// </summary>
        EnginesRoot EnginesRoot { get; }

        /// <summary>
        /// 与引擎根配套的实体提交调度器；访问方不单独释放。
        /// </summary>
        EntitiesSubmissionScheduler Scheduler { get; }

        /// <summary>
        /// 当前引擎根提供的实体数据库，随同引擎根使用。
        /// </summary>
        EntitiesDB EntitiesDB { get; }

        /// <summary>
        /// 当前引擎根提供的实体创建入口。
        /// </summary>
        IEntityFactory EntityFactory { get; }

        /// <summary>
        /// 当前引擎根提供的实体操作入口。
        /// </summary>
        IEntityFunctions EntityFunctions { get; }

        /// <summary>
        /// 立即按调度器规则提交待处理的实体操作，不自行推进世界时钟。
        /// </summary>
        void SubmitEntities();
    }
}
