#nullable enable

using System;
using Unity.Jobs;

namespace AbilityKit.Compute.UnityJobs
{
    /// <summary>
    /// 跟踪可复用的作业依赖图及本轮句柄，不替调用方调度作业。
    /// </summary>
    /// <remarks>
    /// 在同一调度线程使用。调用方应在业务程序集中直接调度具体作业，
    /// 并立即登记句柄，以保留 Jobs 和 Burst 的具体调度入口。
    /// </remarks>
    public sealed class UnityJobPlan
    {
        private readonly long _planIdentity;
        private readonly UnityJobPlanNode[] _nodes;
        private readonly JobHandle[] _nodeHandles;
        private readonly bool[] _recordedNodes;
        private JobHandle _inputDependency;
        private JobHandle _completion;
        private bool _isScheduling;
        private bool _inFlight;

        internal UnityJobPlan(long planIdentity, UnityJobPlanNode[] nodes)
        {
            _planIdentity = planIdentity;
            _nodes = nodes;
            _nodeHandles = new JobHandle[nodes.Length];
            _recordedNodes = new bool[nodes.Length];
        }

        /// <summary>
        /// 获取构建时固定的节点数量。
        /// </summary>
        public int NodeCount => _nodes.Length;

        /// <summary>
        /// 判断当前是否处于登记作业句柄的阶段。
        /// </summary>
        public bool IsScheduling => _isScheduling;

        /// <summary>
        /// 判断是否有已登记的作业，或结束登记后是否仍须完成上游依赖；不代表作业仍在运行。
        /// </summary>
        public bool IsInFlight => _inFlight;

        /// <summary>
        /// 探测轮次是否已结束调度且相关作业已经执行完毕；不替代 <see cref="Complete"/>。
        /// </summary>
        public bool IsCompleted => !_isScheduling && (!_inFlight || _completion.IsCompleted);

        /// <summary>
        /// 开始一轮句柄登记，并将上游句柄加入本轮依赖。
        /// </summary>
        /// <remarks>
        /// 禁止重叠登记或覆盖尚未执行完毕的轮次；已执行完毕的旧轮次先完成再复用。
        /// </remarks>
        public void BeginSchedule(JobHandle inputDependency = default)
        {
            if (_isScheduling)
            {
                throw new InvalidOperationException("The current job plan schedule has not ended.");
            }

            if (_inFlight)
            {
                if (!_completion.IsCompleted)
                {
                    throw new InvalidOperationException(
                        "Complete the current job plan execution before scheduling it again.");
                }

                Complete();
            }

            Array.Clear(_recordedNodes, 0, _recordedNodes.Length);
            _inputDependency = inputDependency;
            _completion = inputDependency;
            _isScheduling = true;
        }

        /// <summary>
        /// 合并本轮上游句柄和指定节点的直接前驱句柄，作为调度入参。
        /// </summary>
        /// <remarks>
        /// 只可为当前轮次尚未登记的本计划节点调用，且其直接前驱必须已登记。
        /// </remarks>
        public JobHandle GetDependency(UnityJobNodeId node)
        {
            EnsureScheduling();
            var nodeIndex = ValidateNode(node);
            if (_recordedNodes[nodeIndex])
            {
                throw new InvalidOperationException(
                    "A handle has already been recorded for job node '" + _nodes[nodeIndex].Name + "'.");
            }

            var dependency = _inputDependency;
            var dependencies = _nodes[nodeIndex].Dependencies;
            for (var index = 0; index < dependencies.Length; index++)
            {
                var dependencyIndex = dependencies[index];
                if (!_recordedNodes[dependencyIndex])
                {
                    throw new InvalidOperationException(
                        "Record dependency node '" + _nodes[dependencyIndex].Name +
                        "' before scheduling job node '" + _nodes[nodeIndex].Name + "'.");
                }

                dependency = JobHandle.CombineDependencies(
                    dependency,
                    _nodeHandles[dependencyIndex]);
            }

            return dependency;
        }

        /// <summary>
        /// 按依赖顺序登记本计划节点的作业句柄，每轮每个节点只允许登记一次。
        /// </summary>
        /// <remarks>
        /// 先用 <see cref="GetDependency"/> 的结果调度，再登记实际句柄；计划不验证作业是否使用了该依赖。
        /// </remarks>
        public void Record(UnityJobNodeId node, JobHandle handle)
        {
            EnsureScheduling();
            var nodeIndex = ValidateNode(node);
            if (_recordedNodes[nodeIndex])
            {
                throw new InvalidOperationException(
                    "A handle has already been recorded for job node '" + _nodes[nodeIndex].Name + "'.");
            }

            var dependencies = _nodes[nodeIndex].Dependencies;
            for (var index = 0; index < dependencies.Length; index++)
            {
                if (!_recordedNodes[dependencies[index]])
                {
                    throw new InvalidOperationException(
                        "Record every dependency before recording job node '" +
                        _nodes[nodeIndex].Name + "'.");
                }
            }

            _nodeHandles[nodeIndex] = handle;
            _recordedNodes[nodeIndex] = true;
            _completion = JobHandle.CombineDependencies(_completion, handle);
            _inFlight = true;
        }

        /// <summary>
        /// 校验所有节点均已登记，结束登记阶段并返回合并句柄，不等待作业完成。
        /// </summary>
        /// <remarks>
        /// 即使没有节点，合并句柄仍包含本轮上游依赖。校验失败时保留登记阶段，可用 <see cref="Complete"/> 收尾。
        /// </remarks>
        public JobHandle EndSchedule()
        {
            EnsureScheduling();
            for (var index = 0; index < _recordedNodes.Length; index++)
            {
                if (!_recordedNodes[index])
                {
                    throw new InvalidOperationException(
                        "No handle was recorded for job node '" + _nodes[index].Name + "'.");
                }
            }

            _isScheduling = false;
            _inFlight = _inFlight || !_inputDependency.Equals(default(JobHandle));
            return _completion;
        }

        /// <summary>
        /// 同步完成上游和已登记的作业并重置本轮状态；计划空闲时不执行操作。
        /// </summary>
        /// <remarks>
        /// 允许在登记中途调用，用于部分调度后的收尾。调用方仍须等待未登记到本计划的作业。
        /// </remarks>
        public void Complete()
        {
            if (!_isScheduling && !_inFlight)
            {
                return;
            }

            _completion.Complete();
            _inputDependency = default;
            _completion = default;
            _isScheduling = false;
            _inFlight = false;
        }

        private void EnsureScheduling()
        {
            if (!_isScheduling)
            {
                throw new InvalidOperationException("Call BeginSchedule before using job plan nodes.");
            }
        }

        private int ValidateNode(UnityJobNodeId node)
        {
            if (!node.BelongsTo(_planIdentity))
            {
                throw new ArgumentException("The job node does not belong to this plan.", nameof(node));
            }

            if (node.Value < 0 || node.Value >= _nodes.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(node));
            }

            return node.Value;
        }
    }
}
