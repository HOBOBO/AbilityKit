using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 标识元数据的用途；该分类本身不触发对应玩法机制。
    /// </summary>
    public enum ETriggerPlanMetadataKind : byte
    {
        /// <summary>
        /// 未进一步分类的元数据。
        /// </summary>
        Generic = 0,
        /// <summary>
        /// 标签相关的元数据。
        /// </summary>
        Tags = 1,
        /// <summary>
        /// 修饰器相关的元数据。
        /// </summary>
        Modifiers = 2,
        /// <summary>
        /// 叠层相关的元数据。
        /// </summary>
        Stack = 3,
        /// <summary>
        /// 层级关系相关的元数据。
        /// </summary>
        Hierarchy = 4,
        /// <summary>
        /// 能力描述相关的元数据。
        /// </summary>
        Capability = 5,
        /// <summary>
        /// 持续时间相关的元数据。
        /// </summary>
        Duration = 6,
        /// <summary>
        /// 持续执行相关的元数据。
        /// </summary>
        Continuous = 7,
    }

    /// <summary>
    /// 将元数据与可选子节点一起保存；执行时只转发子节点结果，不解释元数据值。
    /// </summary>
    public sealed class MetadataTriggerPlanExecutable : TriggerPlanExecutableBase
    {
        private readonly ITriggerPlanExecutable _child;
        private readonly Dictionary<string, string> _values;

        /// <summary>
        /// 复制传入的元数据映射，键以忽略大小写的序数规则比较。
        /// </summary>
        public MetadataTriggerPlanExecutable(
            ITriggerPlanExecutable child,
            ETriggerPlanMetadataKind metadataKind,
            IReadOnlyDictionary<string, string> values = null,
            ITriggerPlanCondition condition = null,
            float weight = 1f)
            : base(condition, weight)
        {
            _child = child;
            MetadataKind = metadataKind;
            _values = values != null
                ? new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 包含元数据分类与子节点名的诊断名称。
        /// </summary>
        public override string Name => $"Metadata({MetadataKind}, {_child?.Name ?? "null"})";
        /// <summary>
        /// 标识为元数据包装节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Metadata;
        /// <summary>
        /// 供外部读取的元数据分类，不改变节点执行分支。
        /// </summary>
        public ETriggerPlanMetadataKind MetadataKind { get; }
        /// <summary>
        /// 节点内部元数据映射的只读视图，不是每次访问生成的副本。
        /// </summary>
        public IReadOnlyDictionary<string, string> Values => _values;
        /// <summary>
        /// 待转发执行的节点；为空时返回跳过。
        /// </summary>
        public ITriggerPlanExecutable Child => _child;

        /// <summary>
        /// 原样返回子节点结果，空子节点返回跳过；不执行元数据所描述的机制。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            if (_child == null)
                return TriggerPlanExecutionResult.Skipped("Metadata child is empty");

            return _child.Execute(args, in ctx);
        }
    }
}
