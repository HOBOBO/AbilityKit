using System;
using System.Collections.Generic;
using AbilityKit.Pipeline.Pooling;

namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 保存阶段配置并创建单次运行；运行推进由返回的运行句柄负责。
    /// </summary>
    /// <typeparam name="TCtx">本管线使用的上下文类型。</typeparam>
    public abstract partial class AbilityPipeline<TCtx> : IAbilityPipeline<TCtx>, IPipelineDebugStructureProvider, IPipelineDebugGraphProvider
        where TCtx : IAbilityPipelineContext
    {
        /// <summary>
        /// 管线事件集合。
        /// </summary>
        public AbilityPipelineEvents<TCtx> Events { get; } = new AbilityPipelineEvents<TCtx>();

        /// <summary>
        /// 创建后续运行时使用的运行时服务；设置此属性不会切换已启动运行的服务。
        /// </summary>
        public PipelineRuntime Runtime { get; set; } = Pipeline.DefaultRuntime;

        private readonly List<IAbilityPipelinePhase<TCtx>> _phases = new List<IAbilityPipelinePhase<TCtx>>(8);

        /// <summary>
        /// 按当前阶段配置创建运行，先同步通知启动，再登记运行；本方法不推进阶段。
        /// </summary>
        /// <param name="config">本次运行的配置。</param>
        /// <param name="context">本次运行使用的上下文；本方法不会为其绑定能力实例或设置起始时间。</param>
        /// <returns>已登记的单次运行句柄。</returns>
        /// <remarks>启动失败时由调用方清理业务上下文；不支持创建实例的阶段沿用配置对象，其可变状态不会因启动新运行而隔离。</remarks>
        public IAbilityPipelineRun<TCtx> Start(IAbilityPipelineConfig config, TCtx context)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (context == null) throw new ArgumentNullException(nameof(context));

            var runPhases = AbilityPipelinePhaseRuntime.CreateRunPhases(_phases);
            try
            {
                return new Run(this, Runtime ?? Pipeline.DefaultRuntime, config, context, runPhases);
            }
            catch
            {
                PipelinePools.ReleaseRunPhaseList(runPhases);
                throw;
            }
        }

        /// <summary>
        /// 附着一次运行，在登记前由调用方初始化运行状态，跳过普通启动事件。
        /// 调用方负责校验和恢复业务数据；登记及调试观察仍会执行。
        /// </summary>
        /// <param name="config">本次运行的配置。</param>
        /// <param name="context">调用方为本次运行准备的上下文。</param>
        /// <param name="initialize">在登记前同步执行的初始化回调，可设置游标及运行标记。</param>
        /// <returns>已登记的单次运行句柄。</returns>
        /// <remarks>初始化或登记失败时由调用方清理业务上下文；附着本身不推进阶段。</remarks>
        public IAbilityPipelineRun<TCtx> AttachRun(IAbilityPipelineConfig config, TCtx context,
            Action<IAbilityPipelineRun<TCtx>> initialize)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (initialize == null) throw new ArgumentNullException(nameof(initialize));
            var runPhases = AbilityPipelinePhaseRuntime.CreateRunPhases(_phases);
            try
            {
                return new Run(this, Runtime ?? Pipeline.DefaultRuntime, config, context, runPhases, initialize);
            }
            catch
            {
                PipelinePools.ReleaseRunPhaseList(runPhases);
                throw;
            }
        }

        /// <summary>
        /// 重置管线内所有阶段运行态。
        /// </summary>
        public virtual void Reset()
        {
            for (int i = 0; i < _phases.Count; i++)
            {
                _phases[i].Reset();
            }
        }

        /// <summary>
        /// 将阶段追加到管线末尾。
        /// </summary>
        public void AddPhase(IAbilityPipelinePhase<TCtx> phase)
        {
            if (phase == null) throw new ArgumentNullException(nameof(phase));
            _phases.Add(phase);
        }

        /// <summary>
        /// 将阶段插入到指定索引位置。
        /// </summary>
        public void InsertPhase(int index, IAbilityPipelinePhase<TCtx> phase)
        {
            if (phase == null) throw new ArgumentNullException(nameof(phase));
            _phases.Insert(index, phase);
        }

        /// <summary>
        /// 按阶段 ID 移除第一个匹配阶段。
        /// </summary>
        public void RemovePhase(AbilityPipelinePhaseId phaseId)
        {
            for (int i = 0; i < _phases.Count; i++)
            {
                if (_phases[i].PhaseId == phaseId)
                {
                    _phases.RemoveAt(i);
                    return;
                }
            }
        }

        /// <summary>
        /// 正常完成或失败清理时释放运行绑定的上下文；显式释放运行句柄和启动失败不调用本方法。
        /// </summary>
        protected abstract void ReleaseContext(TCtx context);
    }
}
