#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;

namespace AbilityKit.Compute.UnityJobs
{
    /// <summary>
    /// 按添加顺序构建作业依赖图；只允许依赖现有节点，因此不会形成环。
    /// </summary>
    public sealed class UnityJobPlanBuilder
    {
        private static long _nextPlanIdentity;
        private readonly long _planIdentity = Interlocked.Increment(ref _nextPlanIdentity);
        private readonly List<UnityJobPlanNode> _nodes = new List<UnityJobPlanNode>();
        private bool _built;

        /// <summary>
        /// 添加节点并返回计划内标识；前驱标识必须来自本构建器已添加的节点。
        /// </summary>
        /// <remarks>
        /// 节点名用于诊断，不要求唯一。依赖数组只在调用时读取，内部保存节点下标。
        /// </remarks>
        public UnityJobNodeId Add(string name, params UnityJobNodeId[] dependencies)
        {
            if (_built)
            {
                throw new InvalidOperationException("A job plan builder cannot be changed after Build.");
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("A job node name is required.", nameof(name));
            }

            if (dependencies == null)
            {
                throw new ArgumentNullException(nameof(dependencies));
            }

            var dependencyIndices = new int[dependencies.Length];
            for (var index = 0; index < dependencies.Length; index++)
            {
                var dependency = dependencies[index];
                var dependencyIndex = dependency.Value;
                if (!dependency.BelongsTo(_planIdentity) || dependencyIndex < 0 || dependencyIndex >= _nodes.Count)
                {
                    throw new ArgumentException(
                        "Job dependencies must refer to nodes already added to this builder.",
                        nameof(dependencies));
                }

                dependencyIndices[index] = dependencyIndex;
            }

            var id = new UnityJobNodeId(_planIdentity, _nodes.Count);
            _nodes.Add(new UnityJobPlanNode(name, dependencyIndices));
            return id;
        }

        /// <summary>
        /// 冻结拓扑并创建可复用计划；构建器只可构建一次，允许空计划。
        /// </summary>
        public UnityJobPlan Build()
        {
            if (_built)
            {
                throw new InvalidOperationException("Build can only be called once.");
            }

            _built = true;
            return new UnityJobPlan(_planIdentity, _nodes.ToArray());
        }
    }
}
