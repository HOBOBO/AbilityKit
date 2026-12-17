using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;
using AbilityKit.BehaviorTree.Diagnostics;
using AbilityKit.BehaviorTree.Nodes;
using Blackboard = AbilityKit.BehaviorTree.Blackboard.Blackboard;
using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 管理单棵行为树的节点实例、执行栈与条件重评估。
    /// 创建时校验定义并初始化节点；启用后由宿主传入帧号和定点时间推进。
    /// 节点随机流由树种子和节点标识派生，并随运行时快照保存。
    /// </summary>
    public sealed class TreeRuntime : TreeDebugView, TreeDebugDeltaView, IDisposable
    {
        /// <summary>
        /// 已完成条件的重评估记录，保存基线状态、中止范围和可选的黑板依赖版本。
        /// </summary>
        private sealed class ConditionalReevaluate
        {
            public int Index;
            public NodeState State;
            /// <summary>
            /// 处理此条件中止的组合节点扁平索引；未挂靠时为 -1。
            /// </summary>
            public int CompositeIndex;
            /// <summary>
            /// 条件在挂靠组合节点下所属分支的相对子序号，用于比较执行分支的优先级。
            /// </summary>
            public int BranchIndex;
            public readonly string[]? Dependencies;
            public readonly ulong[]? DependencyVersions;

            public ConditionalReevaluate(
                int index,
                NodeState state,
                int compositeIndex,
                int branchIndex,
                ConditionDependencyProvider? dependencyProvider,
                AbilityKit.BehaviorTree.Blackboard.Blackboard blackboard)
            {
                Index = index;
                State = state;
                CompositeIndex = compositeIndex;
                BranchIndex = branchIndex;
                if (dependencyProvider == null) return;

                var declared = dependencyProvider.BlackboardDependencies
                    ?? throw new InvalidOperationException("Condition dependency list cannot be null.");
                Dependencies = new string[declared.Count];
                DependencyVersions = new ulong[declared.Count];
                for (var i = 0; i < declared.Count; i++)
                {
                    var key = declared[i];
                    if (string.IsNullOrEmpty(key))
                        throw new InvalidOperationException("Condition dependency key cannot be empty.");
                    Dependencies[i] = key;
                    DependencyVersions[i] = blackboard.GetKeyVersion(key);
                }
            }

            public bool ShouldReevaluate(AbilityKit.BehaviorTree.Blackboard.Blackboard blackboard)
            {
                if (Dependencies == null || DependencyVersions == null) return true;
                for (var i = 0; i < Dependencies.Length; i++)
                {
                    if (blackboard.GetKeyVersion(Dependencies[i]) != DependencyVersions[i]) return true;
                }
                return false;
            }

            public void CaptureDependencyVersions(AbilityKit.BehaviorTree.Blackboard.Blackboard blackboard)
            {
                if (Dependencies == null || DependencyVersions == null) return;
                for (var i = 0; i < Dependencies.Length; i++)
                {
                    DependencyVersions[i] = blackboard.GetKeyVersion(Dependencies[i]);
                }
            }
        }

        private readonly TreeDefinition _definition;
        private readonly NodeRegistry _registry;
        private readonly TreeRunOptions _options;
        private readonly long _definitionHash;
        private readonly ExecutionContext _context;
        private readonly TreeTopology _topology;
        private readonly List<LifecycleExceptionRecord> _lifecycleExceptions = new();

        /*
         * 节点实例和随机流以运行时节点标识存取；构造时再按拓扑绑定执行顺序。
         */
        private readonly Dictionary<string, NodeBase> _nodesById = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DeterministicRandom> _randomsById = new(StringComparer.Ordinal);

        /*
         * 前序索引及父子关系在实例构造时绑定；重新启用或重启不重建拓扑。
         */
        private NodeBase[] _flatNodes = Array.Empty<NodeBase>();
        private NodeDefinition[] _flatDefinitions = Array.Empty<NodeDefinition>();
        private int[] _parentIndex = Array.Empty<int>();
        /*
         * 叶节点的子节点索引列表为空。
         */
        private int[][] _childrenIndex = Array.Empty<int[]>();
        private int[] _relativeChildIndex = Array.Empty<int>();
        private int[] _parentCompositeIndex = Array.Empty<int>();
        /*
         * 仅组合节点记录直接条件子节点的索引。
         */
        private int[][] _childConditionalIndex = Array.Empty<int[]>();
        private readonly TreeDebugProjection _debugProjection = new TreeDebugProjection();

        private readonly List<ConditionalReevaluate> _conditionalReevaluates = new();
        private readonly Dictionary<int, ConditionalReevaluate> _index2ConditionalReevaluate = new();

        /*
         * 每条运行栈用自底向顶的扁平索引表示执行路径；并行分支可拥有独立运行栈。
         */
        private readonly List<List<int>> _runStacks = new();

        private bool _enabled;
        private int _lastFrame;
        private IReadOnlyDictionary<string, string>? _nodeSourceTree;
        private IReadOnlyDictionary<string, string>? _nodeSourceNode;
        private IReadOnlyList<SubtreeInstance> _subtreeInstances = Array.Empty<SubtreeInstance>();
        private NodeState _treeState = NodeState.Inactive;
        private int _preIndex = -1;
        private NodeState _preState = NodeState.Inactive;
        private AbilityKit.BehaviorTree.Diagnostics.DebugHandle? _debugHandle;
        private bool _disposed;
        private Exception? _lastFaultException;
        private Exception? _pendingLifecycleException;
        private long _debugSequence;
        private long _lastDebugDeltaBaseSequence = -1;
        private NodeState[]? _lastDebugStates;
        private int[]? _lastDebugOnStack;
        private int[]? _lastDebugRunningChild;



        /// <summary>
        /// 获取当前运行定义的深副本；修改返回对象不会影响当前树实例。
        /// </summary>
        public TreeDefinition Definition => _definition.DeepClone();
        /// <summary>
        /// 获取节点读写的当前实例黑板；返回的是运行中的对象，而非快照。
        /// </summary>
        public AbilityKit.BehaviorTree.Blackboard.Blackboard Blackboard => _context.Blackboard;
        /// <summary>
        /// 树是否已启用。未启用时调用推进方法不会执行节点。
        /// </summary>
        public bool IsEnabled => _enabled;
        /// <summary>
        /// 树整体的执行状态，可用于区分根节点完成和运行时故障。
        /// </summary>
        public NodeState TreeState => _treeState;
        /// <summary>
        /// 当前根节点自身的执行状态；没有根节点时返回未激活。
        /// </summary>
        public NodeState RootNodeState => _flatNodes.Length > 0 ? _flatNodes[0].State : NodeState.Inactive;
        /// <summary>
        /// 树是否因运行异常进入故障状态，而不是正常执行失败。
        /// </summary>
        public bool IsFaulted => _treeState == NodeState.Faulted;
        /// <summary>
        /// 最近一次使树进入故障状态的原始异常；再次启用时清除。
        /// </summary>
        public Exception? LastFaultException => _lastFaultException;
        /// <summary>
        /// 已实例化并绑定到执行拓扑的节点数。
        /// </summary>
        public int NodeCount => _flatNodes.Length;
        /// <summary>
        /// 当前运行定义的前序拓扑；从中取得的节点定义应视为只读。
        /// </summary>
        public TreeTopology Topology => _topology;
        /// <summary>
        /// 当前实例记录的生命周期回调异常列表；后续发生的异常会追加到此视图。
        /// </summary>
        public IReadOnlyList<LifecycleExceptionRecord> LifecycleExceptions => _lifecycleExceptions;
        /// <summary>
        /// 最后记录的一次生命周期回调异常；没有记录时为空。
        /// </summary>
        public LifecycleExceptionRecord? LastLifecycleException =>
            _lifecycleExceptions.Count == 0 ? null : _lifecycleExceptions[_lifecycleExceptions.Count - 1];
        /// <summary>
        /// 子树展开后的节点标识到源树标识的映射；未从展开结果创建时为空。
        /// </summary>
        public IReadOnlyDictionary<string, string>? NodeSourceTree => _nodeSourceTree;

        /// <summary>
        /// 子树展开后的节点标识到源定义原始节点标识的映射；未从展开结果创建时为空。
        /// </summary>
        public IReadOnlyDictionary<string, string>? NodeSourceNode => _nodeSourceNode;

        /// <summary>
        /// 子树展开产生的实例记录，关联内联根标识与被引用树标识。
        /// </summary>
        public IReadOnlyList<SubtreeInstance> SubtreeInstances => _subtreeInstances;

        private TreeRuntime(TreeDefinition definition, NodeRegistry registry, ServiceResolver services, TreeRunOptions? options)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            _definition = definition.DeepClone();
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _options = options ?? new TreeRunOptions();
            _definitionHash = _definition.ComputeDefinitionHash();

            var errors = TreeValidator.Validate(_definition, registry);
            if (errors.Count > 0)
            {
                throw new InvalidOperationException(
                    "Invalid behavior tree definition '" + _definition.TreeId + "':\n" + string.Join("\n", errors));
            }
            _topology = TreeTopology.Compile(_definition, registry);

            _context = new ExecutionContext(AbilityKit.BehaviorTree.Blackboard.Blackboard.Create(_definition.Blackboard), services ?? new DefaultServiceResolver());

            foreach (var nodeDefinition in _definition.Nodes)
            {
                try
                {
                    var node = registry.CreateNode(nodeDefinition.Type);
                    node.NodeId = nodeDefinition.Id;
                    var random = new DeterministicRandom(DeriveNodeSeed(_options.Seed, nodeDefinition.Id));
                    var initContext = new NodeInitContext
                    {
                        Tree = _definition,
                        Definition = nodeDefinition,
                        Properties = new PropertyReader(nodeDefinition.Properties),
                        ChildCount = nodeDefinition.ChildIds.Count,
                        Registry = registry,
                        Random = random,
                        Context = _context,
                    };
                    node.OnInit(in initContext);
                    _nodesById.Add(nodeDefinition.Id, node);
                    _randomsById.Add(nodeDefinition.Id, random);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        $"行为树节点 '{nodeDefinition.Id}'（{nodeDefinition.Type}）创建或初始化失败：{ex.Message}",
                        ex);
                }
            }

            BindTopology();
            _debugProjection.Rebuild(_flatDefinitions, _topology, _nodeSourceTree, _registry);

            if (!string.IsNullOrEmpty(_options.DebugName))
            {
                _debugHandle = DebugRegistry.Register(this);
            }
        }

        /// <summary>
        /// 校验并实例化树，初始化节点及其随机流，但不启动根节点。
        /// 提供子树解析器时先展开引用，再使用展开后的定义创建实例。
        /// </summary>
        public static TreeRuntime Create(
            TreeDefinition definition,
            NodeRegistry registry,
            ServiceResolver? services = null,
            TreeRunOptions? options = null,
            TreeDefinitionResolver? subtreeResolver = null)
        {
            if (subtreeResolver != null)
            {
                var expansion = TreeCompiler.ExpandReferences(definition, subtreeResolver, registry);
                return Create(expansion, registry, services, options);
            }
            return new TreeRuntime(definition, registry, services, options);
        }

        /// <summary>
        /// 从已有展开结果创建尚未启用的实例，保留来源映射而不重复展开引用。
        /// </summary>
        public static TreeRuntime Create(
            ExpansionResult expansion,
            NodeRegistry registry,
            ServiceResolver? services = null,
            TreeRunOptions? options = null)
        {
            if (expansion == null) throw new ArgumentNullException(nameof(expansion));
            var runtime = new TreeRuntime(expansion.Definition, registry, services, options)
            {
                _nodeSourceTree = expansion.NodeSourceTree,
                _nodeSourceNode = expansion.NodeSourceNode,
                _subtreeInstances = expansion.SubtreeInstances,
            };
            runtime._debugProjection.Rebuild(runtime._flatDefinitions, runtime._topology, runtime._nodeSourceTree, runtime._registry);
            return runtime;
        }

        /// <summary>
        /// 以释放原因为仍在运行的节点执行停止回调，并解除调试注册。
        /// 可重复调用；即使停止异常需要向外抛出，实例也会标记为已释放。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            Exception? stopError = null;
            try
            {
                DisableCore(NodeStopReason.Disposed);
            }
            catch (Exception ex)
            {
                stopError = ex;
            }
            finally
            {
                _disposed = true;
                if (_debugHandle != null)
                {
                    AbilityKit.BehaviorTree.Diagnostics.DebugRegistry.Unregister(_debugHandle);
                    _debugHandle = null;
                }
            }
            if (stopError != null) throw stopError;
        }

        private static ulong DeriveNodeSeed(ulong treeSeed, string nodeId)
        {
            var hash = (ulong)TreeDefinition.HashString(nodeId);
            return unchecked(treeSeed ^ (hash * 0x9E3779B97F4A7C15UL));
        }


        /// <summary>
        /// 使用宿主提供的初始帧号和时间重置执行状态并启动根节点。
        /// 若已启用，先禁用旧执行路径；此操作不重新创建拓扑、黑板或随机流。
        /// </summary>
        public void Enable(int frame = 0, Fixed64? time = null)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TreeRuntime));
            if (_enabled) Disable();
            _context.BeginTick(frame, time ?? Fixed64.Zero);
            _lastFrame = frame;
            _lastFaultException = null;
            _pendingLifecycleException = null;
            ResetState();

            _runStacks.Add(new List<int>());
            _enabled = true;
            try
            {
                PushNode(0, 0);
                _treeState = NodeState.Running;
                MarkRuntimeChanged();
            }
            catch (Exception ex)
            {
                var isLifecycleException = ReferenceEquals(ex, _pendingLifecycleException);
                TransitionToFaulted(ex, NodeStopReason.EnableFailed);
                if (_options.LifecycleExceptionPolicy == LifecycleExceptionPolicy.Throw || !isLifecycleException)
                {
                    throw;
                }
            }
        }

        /// <summary>
        /// 禁用树，按各栈自顶向下停止仍在栈中的节点并清空执行路径。
        /// 跨栈重复出现的节点只接收一次停止回调；未启用时无操作。
        /// </summary>
        public void Disable()
            => DisableCore(NodeStopReason.Disabled);

        private void DisableCore(NodeStopReason reason)
        {
            if (!_enabled) return;
            Exception? firstError = null;
            try
            {
                firstError = StopRunningNodes(reason);
            }
            finally
            {
                _enabled = false;
                ResetState();
                MarkRuntimeChanged();
            }
            if (firstError != null) throw firstError;
        }

        private Exception? StopRunningNodes(NodeStopReason reason)
        {
            Exception? firstError = null;
            var stopped = new HashSet<int>();
            for (var stackIndex = _runStacks.Count - 1; stackIndex >= 0; stackIndex--)
            {
                var stack = _runStacks[stackIndex];
                for (var index = stack.Count - 1; index >= 0; index--)
                {
                    var nodeIndex = stack[index];
                    if (!stopped.Add(nodeIndex)) continue;
                    var stopError = StopNode(nodeIndex, reason);
                    firstError ??= stopError;
                    _flatNodes[nodeIndex].State = NodeState.Inactive;
                }
            }
            return firstError;
        }

        private Exception? StopNode(int index, NodeStopReason reason)
        {
            try
            {
                _context.BeginStop(reason);
                _flatNodes[index].OnStop(_context);
                return null;
            }
            catch (Exception ex)
            {
                RecordLifecycleException(index, "OnStop", reason, ex);
                _pendingLifecycleException = ex;
                return _options.LifecycleExceptionPolicy == LifecycleExceptionPolicy.Throw ? ex : null;
            }
            finally
            {
                _context.EndStop();
            }
        }

        private void RecordLifecycleException(int index, string callback, NodeStopReason reason, Exception exception)
        {
            var nodeId = (uint)index < (uint)_flatDefinitions.Length ? _flatDefinitions[index].Id : "";
            _lifecycleExceptions.Add(new LifecycleExceptionRecord(nodeId, callback, reason, exception));
        }

        private void MarkRuntimeChanged()
        {
            _debugSequence++;
        }

        private void ResetState()
        {
            _treeState = NodeState.Inactive;
            _conditionalReevaluates.Clear();
            _index2ConditionalReevaluate.Clear();
            _runStacks.Clear();
            _preIndex = -1;
            _preState = NodeState.Inactive;

            foreach (var node in _nodesById.Values)
            {
                node.State = NodeState.Inactive;
            }
        }

        private void TransitionToFaulted(Exception exception, NodeStopReason stopReason = NodeStopReason.Faulted)
        {
            _lastFaultException = exception;
            try
            {
                StopRunningNodes(stopReason);
            }
            catch (Exception)
            {
                /*
                 * 停止失败会单独记录，不能覆盖最初触发树故障的异常。
                 */
            }

            _enabled = false;
            _conditionalReevaluates.Clear();
            _index2ConditionalReevaluate.Clear();
            _runStacks.Clear();
            _preIndex = -1;
            _preState = NodeState.Inactive;
            foreach (var node in _flatNodes)
            {
                if (node.State == NodeState.Running) node.State = NodeState.Inactive;
            }
            if (_flatNodes.Length > 0) _flatNodes[0].State = NodeState.Faulted;
            _treeState = NodeState.Faulted;
            _pendingLifecycleException = null;
            MarkRuntimeChanged();
        }

        private void BindTopology()
        {
            _flatDefinitions = _topology.FlatDefinitions;
            _parentIndex = _topology.ParentIndex;
            _childrenIndex = _topology.ChildrenIndex;
            _relativeChildIndex = _topology.RelativeChildIndex;
            _parentCompositeIndex = _topology.ParentCompositeIndex;
            _flatNodes = new NodeBase[_flatDefinitions.Length];

            for (var i = 0; i < _flatDefinitions.Length; i++)
            {
                _flatNodes[i] = _nodesById[_flatDefinitions[i].Id];
            }

            _childConditionalIndex = new int[_flatNodes.Length][];
            for (var i = 0; i < _flatNodes.Length; i++)
            {
                if (_flatNodes[i] is not CompositeNode)
                {
                    _childConditionalIndex[i] = Array.Empty<int>();
                    continue;
                }

                var conditionalChildren = new List<int>();
                foreach (var childIndex in _childrenIndex[i])
                {
                    if (_flatNodes[childIndex] is ConditionNodeBase)
                    {
                        conditionalChildren.Add(childIndex);
                    }
                }
                _childConditionalIndex[i] = conditionalChildren.ToArray();
            }
        }

        /// <summary>
        /// 用宿主传入的帧号和定点时间推进一次树，先重评估条件，再推进运行栈。
        /// 树未启用时不执行任何节点。
        /// </summary>
        public void Update(int frame, Fixed64 time)
        {
            if (!_enabled) return;
            _context.BeginTick(frame, time);
            _lastFrame = frame;
            _pendingLifecycleException = null;

            try
            {
                ReevaluateConditionalNodes();

                for (var i = _runStacks.Count - 1; i >= 0; i--)
                {
                    if (i >= _runStacks.Count) continue;
                    var stack = _runStacks[i];
                    _preIndex = -1;
                    _preState = NodeState.Inactive;

                    /*
                     * 节点返回运行中时，此栈不在同一帧继续向前推进。
                     * 处理过程中并行分支栈可能被移除，因此循环需要重新检查栈索引。
                     */
                    while (_preState != NodeState.Running && i < _runStacks.Count && stack.Count > 0)
                    {
                        if (TryPreemptDecorators(i)) break;
                        var index = stack[stack.Count - 1];
                        if (_preIndex == index) break;

                        _preIndex = index;
                        _preState = RunNode(index, i, _preState);
                    }
                }
                MarkRuntimeChanged();
            }
            catch (Exception ex)
            {
                var isLifecycleException = ReferenceEquals(ex, _pendingLifecycleException);
                if (!IsFaulted) TransitionToFaulted(ex);
                if (_options.LifecycleExceptionPolicy == LifecycleExceptionPolicy.Throw || !isLifecycleException)
                {
                    throw;
                }
            }
        }

        /// <summary>
        /// 停止当前运行路径并重新进入根节点，不重建实例、黑板或随机流。
        /// 可在根节点完成后开始新一轮执行；树未启用时无操作。
        /// </summary>
        public void Restart()
        {
            if (!_enabled) return;
            _pendingLifecycleException = null;
            var stopError = StopRunningNodes(NodeStopReason.Restarted);
            if (stopError != null)
            {
                _runStacks.Clear();
                TransitionToFaulted(stopError, NodeStopReason.Restarted);
                throw stopError;
            }
            RemoveChildConditionalReevaluate(-1);
            _runStacks.Clear();
            _runStacks.Add(new List<int>());
            _treeState = NodeState.Inactive;
            try
            {
                PushNode(0, 0);
                _treeState = NodeState.Running;
                MarkRuntimeChanged();
            }
            catch (Exception ex)
            {
                var isLifecycleException = ReferenceEquals(ex, _pendingLifecycleException);
                TransitionToFaulted(ex);
                if (_options.LifecycleExceptionPolicy == LifecycleExceptionPolicy.Throw || !isLifecycleException)
                {
                    throw;
                }
            }
        }

        /// <summary>
        /// 尝试将运行时节点标识转换为前序扁平索引；找不到时返回失败。
        /// </summary>
        public bool TryGetNodeIndex(string nodeId, out int flatIndex)
            => _topology.TryGetNodeIndex(nodeId, out flatIndex);


        private void PushNode(int index, int stackIndex)
        {
            var stack = _runStacks[stackIndex];
            if (stack.Count > 0 && stack[stack.Count - 1] == index) return;

            stack.Add(index);
            var node = _flatNodes[index];
            try
            {
                node.OnStart(_context);
            }
            catch (Exception ex)
            {
                RecordLifecycleException(index, "OnStart", NodeStopReason.None, ex);
                _pendingLifecycleException = ex;
                throw;
            }
            node.State = NodeState.Running;
        }

        private NodeState RunNode(int index, int stackIndex, NodeState preState)
        {
            PushNode(index, stackIndex);
            var node = _flatNodes[index];
            var state = preState;

            if (node is ParentNodeBase parentNode)
            {
                state = RunParentNode(index, stackIndex, state);
                state = parentNode.OverrideState(state);
            }
            else
            {
                state = TickNode(index);
                node.State = state;
            }

            if (state != NodeState.Running)
            {
                state = PopNode(index, stackIndex, state, true, NodeStopReason.Completed);
            }

            return state;
        }

        private NodeState TickNode(int index)
        {
            try
            {
                return _flatNodes[index].OnTick(_context);
            }
            catch (Exception ex)
            {
                RecordLifecycleException(index, "OnTick", NodeStopReason.None, ex);
                _pendingLifecycleException = ex;
                throw;
            }
        }

        private NodeState RunParentNode(int index, int stackIndex, NodeState preState)
        {
            var node = (ParentNodeBase)_flatNodes[index];

            /*
             * 并行节点仍在运行时，不在同一帧重复推进它的子节点。
             */
            if (node.CanRunParallel() && node.OverrideState(NodeState.Running) == NodeState.Running)
            {
                return preState;
            }

            var childState = NodeState.Inactive;
            var preIndex = -1;
            while (node.CanExecute() && (childState != NodeState.Running || node.CanRunParallel()))
            {
                var childIndex = node.CurrentChildIndex;
                if (node.CanRunParallel())
                {
                    _runStacks.Add(new List<int>());
                    stackIndex = _runStacks.Count - 1;
                    node.OnChildStart();
                }

                /*
                 * 重复执行型装饰节点可能选择同一个子节点；将重复执行留到下一帧以避免同帧循环。
                 */
                var curIndex = childIndex;
                if (curIndex == preIndex)
                {
                    preState = NodeState.Running;
                    break;
                }

                /*
                 * 冷却等入口门控可以在启动子节点前直接给出本次结果。
                 */
                if (node is DecoratorNode gate && gate.TryTickOverride(_context, out var overridden))
                {
                    preState = PopNode(index, stackIndex, overridden);
                    break;
                }

                preIndex = curIndex;
                childState = preState = RunNode(_childrenIndex[index][childIndex], stackIndex, preState);
            }

            /*
             * 子节点完成后，父节点可能不再允许派发子节点；此时返回最后一个子节点的结果。
             */
            return preState;
        }

        private NodeState PopNode(
            int index,
            int stackIndex,
            NodeState state,
            bool popChildren = true,
            NodeStopReason stopReason = NodeStopReason.Completed)
        {
            var stack = _runStacks[stackIndex];
            if (stack.Count == 0 || stack[stack.Count - 1] != index)
            {
                throw new InvalidOperationException(
                    $"BT pop invariant violated: node {index} is not the top of stack {stackIndex}.");
            }
            stack.RemoveAt(stack.Count - 1);

            var node = _flatNodes[index];
            var stopError = StopNode(index, stopReason);
            if (stopError != null) throw stopError;
            node.State = state;

            var parentIndex = _parentIndex[index];
            if (parentIndex != -1)
            {
                /*
                 * 已完成的条件挂到最近允许中止的组合祖先，由后续推进重新评估。
                 */
                if (node is ConditionNodeBase)
                {
                    var abortComposite = FindAbortComposite(index, out var branchIndex);
                    if (abortComposite != -1)
                    {
                        if (_index2ConditionalReevaluate.TryGetValue(index, out var reevaluate))
                        {
                            reevaluate.CompositeIndex = abortComposite;
                            reevaluate.BranchIndex = branchIndex;
                            reevaluate.State = state;
                            reevaluate.CaptureDependencyVersions(_context.Blackboard);
                        }
                        else
                        {
                            reevaluate = new ConditionalReevaluate(
                                index,
                                state,
                                abortComposite,
                                branchIndex,
                                node as ConditionDependencyProvider,
                                _context.Blackboard);
                            _conditionalReevaluates.Add(reevaluate);
                            _index2ConditionalReevaluate.Add(index, reevaluate);
                        }
                    }
                }

                if (_flatNodes[parentIndex] is ParentNodeBase parent)
                {
                    parent.OnChildExecuted(_relativeChildIndex[index], state);
                }

                if (_flatNodes[parentIndex] is DecoratorNode decorator)
                {
                    state = decorator.Decorate(state);
                }
            }

            if (node is CompositeNode)
            {
                /*
                 * 组合节点出栈后不再处理所属子树的条件中止，移除相应的重评估记录。
                 */
                RemoveChildConditionalReevaluate(index);
            }

            /*
             * 并行节点退出时，需要连带停止其后代分支的执行栈。
             */
            if (popChildren)
            {
                for (var i = _runStacks.Count - 1; i > stackIndex; i--)
                {
                    var backStack = _runStacks[i];
                    if (backStack.Count > 0 && IsParentNode(index, backStack[backStack.Count - 1]))
                    {
                        for (var j = backStack.Count - 1; j >= 0; j--)
                        {
                            PopNode(backStack[j], i, NodeState.Failure, false, NodeStopReason.Aborted);
                        }
                    }
                }
            }

            if (stack.Count > 0)
            {
                return state;
            }

            if (stackIndex == 0)
            {
                _treeState = state;
                if (_options.RestartWhenComplete)
                {
                    Restart();
                }
            }
            else
            {
                _runStacks.RemoveAt(stackIndex);
                state = NodeState.Running;
            }

            return state;
        }

        private void ReevaluateConditionalNodes()
        {
            for (var i = _conditionalReevaluates.Count - 1; i >= 0; i--)
            {
                var record = _conditionalReevaluates[i];
                if (record.CompositeIndex < 0) continue;
                if (_flatNodes[record.CompositeIndex] is not CompositeNode composite) continue;
                if (!record.ShouldReevaluate(_context.Blackboard)) continue;

                var conditionNode = _flatNodes[record.Index];
                var curState = TickNode(record.Index);
                record.CaptureDependencyVersions(_context.Blackboard);
                conditionNode.State = curState;
                if (curState == record.State) continue;

                var shouldAbort = composite.AbortType switch
                {
                    AbortType.Self => true,
                    AbortType.LowerPriority => curState == NodeState.Success,
                    AbortType.Both => true,
                    _ => false,
                };
                /*
                 * 低优先级模式下，条件由成功变为非成功只更新基线，不触发中止。
                 */
                record.State = curState;

                if (!shouldAbort) continue;

                var runningBranch = FindRunningBranchUnder(record.CompositeIndex);
                if (runningBranch == -1) continue;
                /*
                 * 低优先级模式只中止顺序上排在该条件所属分支之后的运行分支。
                 * 自身或两者模式在此处不做分支优先级比较。
                 */
                if (composite.AbortType == AbortType.LowerPriority && runningBranch <= record.BranchIndex) continue;

                /*
                 * 清除当前运行分支，由组合节点将执行游标调整到该条件所属分支。
                 */
                AbortRunningBranch(record.CompositeIndex);
                composite.OnConditionalAbort(record.BranchIndex);
            }
        }

        /// <summary>
        /// 沿最近的组合祖先链查找首个启用条件中止的组合节点。
        /// 同时返回条件所属直接分支的相对子序号；没有匹配时返回 -1。
        /// </summary>
        private int FindAbortComposite(int conditionIndex, out int branchIndex)
        {
            var composite = _parentCompositeIndex[conditionIndex];
            while (composite != -1)
            {
                if (_flatNodes[composite] is CompositeNode node && node.AbortType != AbortType.None)
                {
                    var cur = conditionIndex;
                    while (_parentIndex[cur] != composite) cur = _parentIndex[cur];
                    branchIndex = _relativeChildIndex[cur];
                    return composite;
                }
                composite = _parentCompositeIndex[composite];
            }
            branchIndex = -1;
            return -1;
        }

        /// <summary>
        /// 查找当前执行路径在该组合节点下对应的分支相对子序号；没有匹配时返回 -1。
        /// </summary>
        private int FindRunningBranchUnder(int compositeIndex)
        {
            for (var j = _runStacks.Count - 1; j >= 0; j--)
            {
                var stack = _runStacks[j];
                if (stack.Count == 0) continue;
                var cur = stack[stack.Count - 1];
                while (cur != -1 && _parentIndex[cur] != compositeIndex) cur = _parentIndex[cur];
                if (cur != -1) return _relativeChildIndex[cur];
            }
            return -1;
        }

        /// <summary>
        /// 自栈顶逐个停止并弹出该组合节点上方的运行分支节点，保留组合节点本身。
        /// </summary>
        private void AbortRunningBranch(int compositeIndex)
        {
            if (_flatNodes[compositeIndex] is CompositeNode composite && composite.CanRunParallel())
            {
                AbortParallelDescendantStacks(compositeIndex);
                return;
            }

            for (var j = _runStacks.Count - 1; j >= 0; j--)
            {
                var stack = _runStacks[j];
                if (stack.Count == 0 || stack.IndexOf(compositeIndex) < 0) continue;

                while (stack.Count > 0 && stack[stack.Count - 1] != compositeIndex)
                {
                    PopNode(stack[stack.Count - 1], j, NodeState.Failure, true, NodeStopReason.Aborted);
                    if (j >= _runStacks.Count || !ReferenceEquals(_runStacks[j], stack)) return;
                }
                return;
            }
        }

        private void AbortParallelDescendantStacks(int compositeIndex)
        {
            for (var stackIndex = _runStacks.Count - 1; stackIndex >= 0; stackIndex--)
            {
                if (stackIndex >= _runStacks.Count) continue;
                var stack = _runStacks[stackIndex];
                if (stack.Count == 0
                    || stack.IndexOf(compositeIndex) >= 0
                    || !IsParentNode(compositeIndex, stack[stack.Count - 1]))
                {
                    continue;
                }

                while (stackIndex < _runStacks.Count
                    && ReferenceEquals(_runStacks[stackIndex], stack)
                    && stack.Count > 0)
                {
                    PopNode(stack[stack.Count - 1], stackIndex, NodeState.Failure, true, NodeStopReason.Aborted);
                }
            }
        }

        /// <summary>
        /// 从栈顶向下查找首个产生覆盖结果的装饰器，并抢占其正在运行的子树。
        /// </summary>
        private bool TryPreemptDecorators(int stackIndex)
        {
            var stack = _runStacks[stackIndex];
            for (var j = stack.Count - 1; j >= 0; j--)
            {
                if (_flatNodes[stack[j]] is not DecoratorNode decorator) continue;
                if (!decorator.TryTickOverride(_context, out var state)) continue;

                while (stack.Count - 1 > j)
                {
                    PopNode(stack[stack.Count - 1], stackIndex, NodeState.Failure, true, NodeStopReason.Preempted);
                    if (stackIndex >= _runStacks.Count || !ReferenceEquals(_runStacks[stackIndex], stack)) return true;
                    if (stack.Count <= j) return true;
                }
                if (stack.Count > j)
                {
                    PopNode(stack[j], stackIndex, state, true, NodeStopReason.Completed);
                }
                return true;
            }
            return false;
        }

        private int FindCommonParentIndex(int conditionalIndex, int curNodeIndex)
        {
            var hashSet = new HashSet<int>();
            while (conditionalIndex != -1)
            {
                hashSet.Add(conditionalIndex);
                conditionalIndex = _parentIndex[conditionalIndex];
            }

            while (!hashSet.Contains(curNodeIndex))
            {
                curNodeIndex = _parentIndex[curNodeIndex];
            }

            return curNodeIndex;
        }

        private bool IsParentNode(int parentIndex, int childIndex)
        {
            for (var i = childIndex; i != -1; i = _parentIndex[i])
            {
                if (i == parentIndex) return true;
            }
            return false;
        }

        private void RemoveChildConditionalReevaluate(int index)
        {
            for (var i = _conditionalReevaluates.Count - 1; i >= 0; i--)
            {
                if (_conditionalReevaluates[i].CompositeIndex != index) continue;
                _index2ConditionalReevaluate.Remove(_conditionalReevaluates[i].Index);
                _conditionalReevaluates.RemoveAt(i);
            }
        }


        /// <summary>
        /// 捕获已启用树的节点状态、随机流、运行栈、条件记录和黑板值。
        /// 快照不保存宿主帧号与时间；未启用时抛出 <see cref="InvalidOperationException"/>。
        /// </summary>
        public TreeRuntimeSnapshot CaptureState()
        {
            if (!_enabled)
                throw new InvalidOperationException("BT runtime must be enabled before capturing state.");

            var snapshot = new TreeRuntimeSnapshot
            {
                DefinitionHash = _definitionHash,
                Enabled = _enabled,
                TreeState = _treeState,
            };

            for (var i = 0; i < _flatNodes.Length; i++)
            {
                var node = _flatNodes[i];
                var nodeSnapshot = new NodeRuntimeSnapshot
                {
                    NodeId = _flatDefinitions[i].Id,
                    State = node.State,
                    RunningChildIndex = node is ParentNodeBase parent ? parent.CaptureRunningIndex() : -1,
                    CustomState = (node as NodeStateful)?.CaptureState(),
                };
                if (_randomsById.TryGetValue(_flatDefinitions[i].Id, out var random))
                {
                    random.CaptureState(out var s0, out var s1, out var sequence);
                    nodeSnapshot.RandomS0 = s0;
                    nodeSnapshot.RandomS1 = s1;
                    nodeSnapshot.RandomSequence = sequence;
                }
                snapshot.Nodes.Add(nodeSnapshot);
            }

            foreach (var stack in _runStacks)
            {
                snapshot.RunStacks.Add(new RunStackSnapshot { NodeIndexes = new List<int>(stack) });
            }

            foreach (var reevaluate in _conditionalReevaluates)
            {
                snapshot.ConditionalReevaluates.Add(new ConditionalReevaluateSnapshot
                {
                    Index = reevaluate.Index,
                    State = reevaluate.State,
                    CompositeIndex = reevaluate.CompositeIndex,
                    BranchIndex = reevaluate.BranchIndex,
                });
            }

            snapshot.Blackboard = _context.Blackboard.CaptureValues();
            return snapshot;
        }

        /// <summary>
        /// 只读验证快照的版本、定义、节点结构和黑板类型，不调用节点恢复或推进逻辑。
        /// 自定义节点仍须对自身状态格式和恢复副作用负责。
        /// </summary>
        public void ValidateState(TreeRuntimeSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (!_enabled) throw new InvalidOperationException("BT runtime must be enabled before validating state.");
            ValidateRestoreSnapshot(RuntimeSnapshotMigrationRegistry.Global.MigrateToCurrent(snapshot));
        }

        /// <summary>
        /// 将快照迁移至当前版本并验证定义、拓扑和黑板后，恢复已启用实例的运行状态。
        /// 不调用节点启动或停止回调。应用失败时尝试还原原状态，并保留原始恢复异常。
        /// </summary>
        public void RestoreState(TreeRuntimeSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (!_enabled)
                throw new InvalidOperationException("BT runtime must be enabled before restoring state.");

            var migrated = RuntimeSnapshotMigrationRegistry.Global.MigrateToCurrent(snapshot);
            ValidateRestoreSnapshot(migrated);

            var previous = CaptureState();
            try
            {
                ApplyValidatedSnapshot(migrated);
            }
            catch
            {
                try { ApplyValidatedSnapshot(previous); }
                catch (Exception)
                {
                    /*
                     * 自定义节点可能再次抛出异常，因此回滚只尽力执行，不能覆盖原始恢复异常。
                     */
                }
                throw;
            }
            MarkRuntimeChanged();
        }

        private void ValidateRestoreSnapshot(TreeRuntimeSnapshot snapshot)
        {
            if (snapshot.SnapshotVersion != TreeRuntimeSnapshot.CurrentSnapshotVersion)
                throw new InvalidOperationException($"Unsupported BT runtime snapshot version '{snapshot.SnapshotVersion}'.");
            if (!snapshot.Enabled)
                throw new InvalidOperationException("BT runtime snapshot must represent an enabled tree.");
            if (snapshot.Nodes == null)
                throw new InvalidOperationException("BT runtime snapshot requires a non-null node list.");
            if (snapshot.RunStacks == null)
                throw new InvalidOperationException("BT runtime snapshot requires a non-null run-stack list.");
            if (snapshot.ConditionalReevaluates == null)
                throw new InvalidOperationException("BT runtime snapshot requires a non-null conditional reevaluate list.");
            if (snapshot.DefinitionHash != _definitionHash)
                throw new InvalidOperationException("BT runtime snapshot definition hash does not match the current tree.");
            if (snapshot.Nodes.Count != _flatNodes.Length)
                throw new InvalidOperationException("BT runtime snapshot node count does not match the enabled tree.");

            for (var i = 0; i < snapshot.Nodes.Count; i++)
            {
                var nodeSnapshot = snapshot.Nodes[i]
                    ?? throw new InvalidOperationException("BT runtime snapshot contains a null node snapshot.");
                if (!string.Equals(nodeSnapshot.NodeId, _flatDefinitions[i].Id, StringComparison.Ordinal))
                    throw new InvalidOperationException("BT runtime snapshot node identity does not match the enabled tree.");
                ValidateNodeState(nodeSnapshot.State, "BT runtime snapshot contains an invalid node state.");
                if (_flatNodes[i] is ParentNodeBase)
                {
                    var childCount = _childrenIndex[i].Length;
                    /*
                     * 这里保存的是推进游标，不是用于直接访问子节点的索引。
                     * 顺序和选择节点耗尽末项、并行节点派发完全部分支时，游标可等于子节点数。
                     */
                    var allowsExhaustedCursor = _flatNodes[i] is SequenceNode or SelectorNode or ParallelNode;
                    var cursor = nodeSnapshot.RunningChildIndex;
                    if (cursor < -1 || cursor > childCount || cursor == childCount && !allowsExhaustedCursor)
                        throw new InvalidOperationException("BT runtime snapshot contains an invalid running child index.");
                }
                else if (nodeSnapshot.RunningChildIndex != -1)
                {
                    throw new InvalidOperationException("BT runtime snapshot contains running child state for a non-parent node.");
                }
                if (_flatNodes[i] is not NodeStateful && nodeSnapshot.CustomState != null)
                    throw new InvalidOperationException("BT runtime snapshot contains custom state for a stateless node.");
            }
            ValidateNodeState(snapshot.TreeState, "BT runtime snapshot contains an invalid tree state.");

            foreach (var stackSnapshot in snapshot.RunStacks)
            {
                if (stackSnapshot == null || stackSnapshot.NodeIndexes == null)
                    throw new InvalidOperationException("BT runtime snapshot contains a null run-stack.");
                var previousIndex = -1;
                foreach (var index in stackSnapshot.NodeIndexes)
                {
                    if (index < 0 || index >= _flatNodes.Length)
                        throw new InvalidOperationException("BT runtime snapshot contains an invalid run-stack node index.");
                    if (previousIndex != -1 && _parentIndex[index] != previousIndex)
                        throw new InvalidOperationException("BT runtime snapshot run-stack path is not parent-child contiguous.");
                    previousIndex = index;
                }
            }

            foreach (var item in snapshot.ConditionalReevaluates)
            {
                if (item == null)
                    throw new InvalidOperationException("BT runtime snapshot contains a null conditional reevaluate entry.");
                if (item.Index < 0 || item.Index >= _flatNodes.Length
                    || item.CompositeIndex < -1 || item.CompositeIndex >= _flatNodes.Length)
                    throw new InvalidOperationException("BT runtime snapshot contains an invalid conditional reevaluate index.");
                if (_flatNodes[item.Index] is not ConditionNodeBase)
                    throw new InvalidOperationException("BT runtime snapshot conditional reevaluate entry must reference a condition node.");
                if (item.CompositeIndex >= 0)
                {
                    if (_flatNodes[item.CompositeIndex] is not CompositeNode)
                        throw new InvalidOperationException("BT runtime snapshot conditional reevaluate entry must reference a composite node.");
                    if (item.BranchIndex < 0 || item.BranchIndex >= _childrenIndex[item.CompositeIndex].Length)
                        throw new InvalidOperationException("BT runtime snapshot contains an invalid conditional reevaluate branch index.");
                }
                ValidateNodeState(item.State, "BT runtime snapshot contains an invalid conditional reevaluate state.");
            }

            if (snapshot.Blackboard != null)
            {
                _context.Blackboard.ValidateValues(snapshot.Blackboard);
            }
        }

        private static void ValidateNodeState(NodeState state, string message)
        {
            if (state is not (NodeState.Inactive or NodeState.Running or NodeState.Success or NodeState.Failure))
                throw new InvalidOperationException(message);
        }

        private void ApplyValidatedSnapshot(TreeRuntimeSnapshot snapshot)
        {
            for (var i = 0; i < snapshot.Nodes.Count; i++)
            {
                var nodeSnapshot = snapshot.Nodes[i];
                var node = _flatNodes[i];
                node.State = nodeSnapshot.State;
                if (node is ParentNodeBase parent)
                {
                    parent.RestoreRunningIndex(nodeSnapshot.RunningChildIndex);
                }
                if (node is NodeStateful stateful && nodeSnapshot.CustomState != null)
                {
                    stateful.RestoreState(nodeSnapshot.CustomState);
                }
                if (_randomsById.TryGetValue(_flatDefinitions[i].Id, out var random))
                {
                    random.RestoreState(nodeSnapshot.RandomS0, nodeSnapshot.RandomS1, nodeSnapshot.RandomSequence);
                }
            }

            _treeState = snapshot.TreeState;

            _runStacks.Clear();
            foreach (var stackSnapshot in snapshot.RunStacks)
            {
                _runStacks.Add(new List<int>(stackSnapshot.NodeIndexes));
            }

            if (snapshot.Blackboard != null)
            {
                _context.Blackboard.RestoreValues(snapshot.Blackboard);
            }

            _conditionalReevaluates.Clear();
            _index2ConditionalReevaluate.Clear();
            foreach (var item in snapshot.ConditionalReevaluates)
            {
                var reevaluate = new ConditionalReevaluate(
                    item.Index,
                    item.State,
                    item.CompositeIndex,
                    item.BranchIndex,
                    _flatNodes[item.Index] as ConditionDependencyProvider,
                    _context.Blackboard);
                _conditionalReevaluates.Add(reevaluate);
                _index2ConditionalReevaluate[item.Index] = reevaluate;
            }
        }

        /*
         * 以下显式接口成员供调试观察端读取树实例状态。
         */

        string TreeDebugView.TreeId => _definition.TreeId;
        string TreeDebugView.DisplayName => _options.DebugName ?? _definition.TreeId;
        string TreeDebugView.OwnerLabel => _options.DebugOwnerLabel ?? "";

        int TreeDebugView.NodeCount => _flatNodes.Length;

        int TreeDebugView.LastFrame => _lastFrame;

        /// <summary>
        /// 为观察端提供树定义深副本，避免观察端修改正在执行的配置。
        /// </summary>
        TreeDefinition TreeDebugView.TreeDefinition => _definition.DeepClone();

        IReadOnlyDictionary<string, string>? TreeDebugView.NodeSourceTree => _nodeSourceTree;

        IReadOnlyDictionary<string, string>? TreeDebugView.NodeSourceNode => _nodeSourceNode;

        IReadOnlyList<SubtreeInstance> TreeDebugView.SubtreeInstances => _subtreeInstances;

        List<NodeDebugInfo> TreeDebugView.GetNodeStates()
            => _debugProjection.BuildNodeDebugInfos(_flatNodes, _runStacks, full: true, null, null, null);

        BlackboardValueSnapshot TreeDebugView.GetBlackboard() => _context.Blackboard.CaptureValues();

        long TreeDebugDeltaView.DebugSequence => _debugSequence;

        TreeDebugDelta TreeDebugDeltaView.CaptureDebugDelta(long knownSequence, bool includeBlackboard)
        {
            var full = knownSequence == 0 || knownSequence != _lastDebugDeltaBaseSequence;
            var nodes = _debugProjection.BuildNodeDebugInfos(_flatNodes, _runStacks, full, _lastDebugStates, _lastDebugOnStack, _lastDebugRunningChild);
            TreeDebugProjection.CaptureDebugDynamicState(_flatNodes, _runStacks, out _lastDebugStates, out _lastDebugOnStack, out _lastDebugRunningChild);
            _lastDebugDeltaBaseSequence = _debugSequence;
            return new TreeDebugDelta
            {
                Sequence = _debugSequence,
                IsFull = full,
                LastFrame = _lastFrame,
                Nodes = nodes,
                Blackboard = includeBlackboard ? _context.Blackboard.CaptureValues() : null,
            };
        }

    }
}
