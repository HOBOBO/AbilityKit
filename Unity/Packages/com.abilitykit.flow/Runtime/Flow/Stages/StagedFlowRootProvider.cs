using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Flow.Blocks;
using AbilityKit.Ability.Flow.Nodes;
using AbilityKit.Ability.Flow.Pooling;

namespace AbilityKit.Ability.Flow.Stages
{
    /// <summary>
    /// 按默认阶段顺序组装执行段和收尾段；每阶段先加入扩展，再加入主体节点。
    /// </summary>
    public sealed class StagedFlowRootProvider<TArgs> : IFlowRootProvider<TArgs>
    {
        private readonly IStagedFlowProvider<TArgs> _core;
        private readonly IReadOnlyList<IFlowStageContributor<TArgs>> _contributors;

        /// <summary>
        /// 保存非空主体提供器；过滤空贡献者并按排序键升序保存，同值保留输入顺序。
        /// </summary>
        public StagedFlowRootProvider(IStagedFlowProvider<TArgs> core, IReadOnlyList<IFlowStageContributor<TArgs>> contributors)
        {
            _core = core ?? throw new ArgumentNullException(nameof(core));
            _contributors = (contributors ?? Array.Empty<IFlowStageContributor<TArgs>>())
                .Where(c => c != null)
                .OrderBy(c => c.Order)
                .ToArray();
        }

        /// <summary>
        /// 分别按默认顺序构建执行与收尾节点，再封装为带收尾逻辑的根节点。
        /// </summary>
        public IFlowNode CreateRoot(TArgs args)
        {
            var tryNode = BuildStages(FlowStages.DefaultTryOrder, args);
            var finallyNode = BuildStages(FlowStages.DefaultFinallyOrder, args);
            return new FinallyNode(tryNode, finallyNode);
        }

        private IFlowNode BuildStages(IReadOnlyList<FlowStageKey> stages, TArgs args)
        {
            var nodes = FlowPools.RentStageNodeList();
            try
            {
                for (int i = 0; i < stages.Count; i++)
                {
                    var stage = stages[i];
                    AddStageNodes(stage, args, nodes);
                }

                if (nodes.Count == 0) return new DoNode();
                if (nodes.Count == 1) return nodes[0];
                return new SequenceNode(nodes);
            }
            finally
            {
                FlowPools.ReleaseStageNodeList(nodes);
            }
        }

        private void AddStageNodes(FlowStageKey stage, TArgs args, List<IFlowNode> into)
        {
            for (int i = 0; i < _contributors.Count; i++)
            {
                var c = _contributors[i];
                if (!c.CanContribute(stage)) continue;

                var n = c.CreateNode(stage, args);
                if (n != null) into.Add(n);
            }

            var coreNode = _core.CreateStage(stage, args);
            if (coreNode != null) into.Add(coreNode);
        }
    }
}
