using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 为组合节点保存按配置排列的子节点；不自行遍历子节点。
    /// </summary>
    public abstract class CompositeTriggerPlanExecutableBase : TriggerPlanExecutableBase
    {
        private readonly ITriggerPlanExecutable[] _children;

        /// <summary>
        /// 按传入顺序访问子节点。底层保留原数组引用，构造后不应再修改该数组。
        /// </summary>
        public IReadOnlyList<ITriggerPlanExecutable> Children => _children;

        /// <summary>
        /// 保留调用方给定的子节点顺序；空引用按空子列表处理。
        /// </summary>
        protected CompositeTriggerPlanExecutableBase(ITriggerPlanExecutable[] children, ITriggerPlanCondition condition = null, float weight = 1f)
            : base(condition, weight)
        {
            _children = children ?? Array.Empty<ITriggerPlanExecutable>();
        }
    }
}
