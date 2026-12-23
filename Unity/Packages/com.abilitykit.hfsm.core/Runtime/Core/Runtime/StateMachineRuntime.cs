#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;
using AbilityKit.HFSM.Visualization;

namespace AbilityKit.HFSM.Runtime
{
    /// <summary>
    /// 串行驱动确定性分层状态机，逻辑时钟与宿主由调用方提供。
    /// 构造时复制定义语义并编译，后续修改作者化定义不会改变本运行时。
    /// </summary>
    public sealed class StateMachineRuntime<TOwner> : IVisualizationProvider
    {
        private readonly TOwner _owner;
        private readonly StateMachineDefinition _definition;
        private readonly long _definitionHash;
        private readonly Dictionary<string, CompiledHfsmMachine<TOwner>> _machines;
        private readonly CompiledHfsmMachine<TOwner> _root;
        private readonly List<IRuntimeObserver> _observers = new List<IRuntimeObserver>();
        private HfsmRuntimeVisualization? _visualization;
        private const int MaximumGhostTransitions = 1024;
        private bool _initialized;
        private bool _faulted;
        private int _currentFrame;
        private long _currentTimeRaw;

        /// <summary>
        /// 校验并复制定义，通过显式工厂绑定建立各状态与转换实例；定义或绑定无效时构造失败。
        /// </summary>
        public StateMachineRuntime(
            TOwner owner,
            StateMachineDefinition definition,
            RuntimeBindings<TOwner> bindings)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));

            DefinitionValidator.ValidateOrThrow(definition);
            _owner = owner;
            _definition = StateMachineCompiler<TOwner>.CloneDefinition(definition);
            _definitionHash = _definition.ComputeDefinitionHash();
            _machines = StateMachineCompiler<TOwner>.Compile(_definition, bindings);
            _root = _machines[_definition.RootMachineId];
        }

        /// <summary>
        /// 返回编译时计算的定义语义哈希，作为快照匹配依据。
        /// </summary>
        public long DefinitionHash => _definitionHash;

        /// <summary>
        /// 指示根机器的初始化标记；判断能否继续推进还应考虑故障状态。
        /// </summary>
        public bool IsInitialized => _initialized;

        /// <summary>
        /// 指示运行时是否处于故障状态；恢复有效快照可以清除此标记。
        /// </summary>
        public bool IsFaulted => _faulted;

        /// <summary>
        /// 返回最近一次记录的逻辑帧，停止后不会在此属性中自动清零。
        /// </summary>
        public int CurrentFrame => _currentFrame;

        /// <summary>
        /// 返回最近一次记录的固定时间，停止后不会在此属性中自动清零。
        /// </summary>
        public Fixed64 CurrentTime => Fixed64.FromRaw(_currentTimeRaw);

        /// <summary>
        /// 追加非空观察器；已有的相同观察器不会重复注册，通知使用分派开始时的列表快照。
        /// </summary>
        public void AddObserver(IRuntimeObserver observer)
        {
            if (observer == null) throw new ArgumentNullException(nameof(observer));
            if (!_observers.Contains(observer)) _observers.Add(observer);
        }

        /// <summary>
        /// 移除观察器，返回是否确实移除；空引用或未注册观察器返回假。
        /// </summary>
        public bool RemoveObserver(IRuntimeObserver observer)
        {
            return observer != null && _observers.Remove(observer);
        }

        /// <summary>
        /// 按需创建可视化桥接并订阅运行时观察事件；从订阅时起统计进入次数和转换历史。
        /// </summary>
        private HfsmRuntimeVisualization Visualization
        {
            get
            {
                var visualization = _visualization;
                if (visualization == null)
                {
                    visualization = new HfsmRuntimeVisualization(
                        _definition,
                        () => _initialized && !_faulted ? CaptureSnapshot() : null,
                        () => _currentTimeRaw);
                    _visualization = visualization;
                    AddObserver(visualization);
                }

                return visualization;
            }
        }

        FsmSnapshot IVisualizationProvider.GetSnapshot() => Visualization.GetSnapshot();

        IEnumerable<string> IVisualizationProvider.GetActiveStatePaths() => Visualization.GetActiveStatePaths();

        IEnumerable<ParameterInfo> IVisualizationProvider.GetParameters() => Visualization.GetParameters();

        IEnumerable<(string name, string parentPath, bool isStateMachine)> IVisualizationProvider.GetStateStructure()
            => Visualization.GetStateStructure();

        IEnumerable<TransitionInfo> IVisualizationProvider.GetTransitions() => Visualization.GetTransitions();

        void IVisualizationProvider.RecordTransition(string fromPath, string toPath, string trigger)
            => Visualization.RecordTransition(fromPath, toPath, trigger);

        IEnumerable<StateTransitionRecord> IVisualizationProvider.GetHistory(int maxCount)
            => Visualization.GetHistory(maxCount);

        /// <summary>
        /// 用非负帧与固定时间进入根机器，初始化的时间增量为零。
        /// 重复初始化或故障时拒绝执行；进入过程抛出异常时标记故障。
        /// </summary>
        public void Initialize(int frame, Fixed64 time)
        {
            EnsureNotFaulted();
            if (_initialized) throw new InvalidOperationException("The HFSM runtime is already initialized.");
            ValidateClock(frame, time.RawValue, allowSameFrame: true);

            _currentFrame = frame;
            _currentTimeRaw = time.RawValue;
            var context = new TickContext(frame, time, Fixed64.Zero);
            try
            {
                _initialized = true;
                EnterMachine(_root, in context);
                Notify(RuntimeEventType.Initialized, in context, _root.Id, _root.ActiveStateId, string.Empty);
            }
            catch
            {
                Fault(in context);
                throw;
            }
        }

        /// <summary>
        /// 推进一个严格递增的逻辑帧，固定时间不得回退；状态或转换执行抛出异常时标记故障并重新抛出。
        /// </summary>
        public void Tick(int frame, Fixed64 time)
        {
            EnsureOperational();
            ValidateClock(frame, time.RawValue, allowSameFrame: false);

            TickCore(frame, time, allowSameFrame: false);
        }

        /// <summary>
        /// 使用当前帧与零时间增量重新推进活动层级，包括状态推进回调，不只是检查条件。
        /// 可用于常规帧推进后同帧应用新的条件值，不改变当前帧或时间。
        /// </summary>
        public void ReevaluateCurrentFrame()
        {
            EnsureOperational();
            var frame = _currentFrame;
            var time = Fixed64.FromRaw(_currentTimeRaw);
            TickCore(frame, time, allowSameFrame: true);
        }

        private void TickCore(int frame, Fixed64 time, bool allowSameFrame)
        {
            ValidateClock(frame, time.RawValue, allowSameFrame);

            var delta = Fixed64.FromRaw(checked(time.RawValue - _currentTimeRaw));
            _currentFrame = frame;
            _currentTimeRaw = time.RawValue;
            var context = new TickContext(frame, time, delta);
            try
            {
                TickMachine(_root, in context);
            }
            catch
            {
                Fault(in context);
                throw;
            }
        }

        /// <summary>
        /// 从根机器向活动叶子分派非空白触发键；转换接收触发即返回真，包括转换进入挂起状态。
        /// </summary>
        public bool Trigger(string triggerId)
        {
            EnsureOperational();
            if (string.IsNullOrWhiteSpace(triggerId))
                throw new ArgumentException("HFSM trigger id is required.", nameof(triggerId));

            var context = new TickContext(
                _currentFrame,
                Fixed64.FromRaw(_currentTimeRaw),
                Fixed64.Zero);
            try
            {
                return TriggerMachine(_root, triggerId, in context);
            }
            catch
            {
                Fault(in context);
                throw;
            }
        }

        /// <summary>
        /// 仅在当前活动路径有符合条件且可立即进入指定叶状态的转换时执行，不创建延后请求。
        /// </summary>
        public bool TryTriggerImmediate(string triggerId, string targetPath, int frame, Fixed64 time)
        {
            EnsureOperational();
            if (string.IsNullOrWhiteSpace(triggerId) || string.IsNullOrWhiteSpace(targetPath) ||
                frame < _currentFrame || time.RawValue < _currentTimeRaw) return false;
            var context = new TickContext(frame, time, Fixed64.Zero);
            try
            {
                var machine = _root;
                var parentPath = string.Empty;
                while (machine != null)
                {
                    if (!string.IsNullOrEmpty(machine.PendingTransitionId)) return false;
                    var state = machine.StatesById[machine.ActiveStateId];
                    var transition = SelectTransition(machine, state, triggerId, false, in context);
                    if (transition != null)
                    {
                        var target = transition.Definition.ToStateId;
                        if (transition.Definition.ExitMachine || parentPath + machine.Id + "/" + target != targetPath ||
                            !machine.StatesById.TryGetValue(target, out var destination) ||
                            destination.ChildMachine != null || destination.Definition.IsGhostState ||
                            state.ChildMachine != null || (state.Definition.RequiresExitApproval &&
                                !state.Behavior.CanExit(_owner, in context))) return false;
                        PerformTransition(machine, state, transition, triggerId, in context);
                        return true;
                    }

                    parentPath += machine.Id + "/" + state.Id + "/";
                    machine = state.ChildMachine;
                }
                return false;
            }
            catch
            {
                Fault(in context);
                throw;
            }
        }

        /// <summary>
        /// 使用当前时钟和零增量退出活动层级并清除初始化标记；退出过程失败会标记故障并抛出异常。
        /// </summary>
        public void Shutdown()
        {
            EnsureOperational();
            var context = new TickContext(
                _currentFrame,
                Fixed64.FromRaw(_currentTimeRaw),
                Fixed64.Zero);
            try
            {
                ExitMachine(_root, in context);
                _initialized = false;
                Notify(RuntimeEventType.Shutdown, in context, _root.Id, string.Empty, string.Empty);
            }
            catch
            {
                Fault(in context);
                throw;
            }
        }

        /// <summary>
        /// 返回从根到活动叶子的机器及状态路径快照，元素形如机器标识加斜杠加状态标识；未初始化时返回空列表。
        /// </summary>
        public IReadOnlyList<string> GetActivePath()
        {
            if (!_initialized) return Array.Empty<string>();

            var path = new List<string>();
            var machine = _root;
            while (!string.IsNullOrEmpty(machine.ActiveStateId))
            {
                path.Add(machine.Id + "/" + machine.ActiveStateId);
                var state = machine.StatesById[machine.ActiveStateId];
                if (state.ChildMachine == null) break;
                machine = state.ChildMachine;
            }

            return path.AsReadOnly();
        }

        /// <summary>
        /// 按斜杠连接当前活动路径。仅当调用方提供的文本与当前完整路径逐段一致时复用它；
        /// 不保留调用方数据，不依赖迁移通知或快照恢复时的缓存失效。
        /// </summary>
        public string GetActivePathText(string? previousPath = null)
        {
            if (!_initialized) return string.Empty;
            if (previousPath != null)
            {
                var offset = 0;
                var machine = _root;
                while (!string.IsNullOrEmpty(machine.ActiveStateId))
                {
                    if (!MatchPathSegment(previousPath, ref offset, machine.Id) ||
                        !MatchPathSegment(previousPath, ref offset, machine.ActiveStateId))
                        return string.Join("/", GetActivePath());
                    var child = machine.StatesById[machine.ActiveStateId].ChildMachine;
                    if (child == null) break;
                    machine = child;
                }
                if (offset == previousPath.Length) return previousPath;
            }
            return string.Join("/", GetActivePath());
        }

        private static bool MatchPathSegment(string path, ref int offset, string segment)
        {
            if (offset > 0 && (offset >= path.Length || path[offset++] != '/')) return false;
            if (segment.Length > path.Length - offset ||
                string.CompareOrdinal(path, offset, segment, 0, segment.Length) != 0) return false;
            offset += segment.Length;
            return true;
        }

        /// <summary>
        /// 捕获时钟、各机器的结构位置和参与状态的私有载荷；不捕获宿主，故障时拒绝捕获。
        /// </summary>
        public RuntimeSnapshot CaptureSnapshot()
        {
            EnsureNotFaulted();
            var snapshot = new RuntimeSnapshot
            {
                DefinitionHash = _definitionHash,
                Initialized = _initialized,
                Frame = _currentFrame,
                TimeRaw = _currentTimeRaw,
            };

            var machineIds = new List<string>(_machines.Keys);
            machineIds.Sort(StringComparer.Ordinal);
            for (var machineIndex = 0; machineIndex < machineIds.Count; machineIndex++)
            {
                var machine = _machines[machineIds[machineIndex]];
                snapshot.Machines.Add(new MachineRuntimeSnapshot
                {
                    MachineId = machine.Id,
                    ActiveStateId = machine.ActiveStateId,
                    RememberedStateId = machine.RememberedStateId,
                    PendingTransitionId = machine.PendingTransitionId,
                    PendingTriggerId = machine.PendingTriggerId,
                    ActiveSinceRaw = machine.ActiveSinceRaw,
                });

                var stateIds = new List<string>(machine.StatesById.Keys);
                stateIds.Sort(StringComparer.Ordinal);
                for (var stateIndex = 0; stateIndex < stateIds.Count; stateIndex++)
                {
                    var state = machine.StatesById[stateIds[stateIndex]];
                    if (state.Behavior is not IStateSnapshotParticipant participant) continue;
                    snapshot.States.Add(new StateRuntimeSnapshot
                    {
                        MachineId = machine.Id,
                        StateId = state.Id,
                        PayloadVersion = participant.SnapshotVersion,
                        Payload = participant.CaptureSnapshot() ?? string.Empty,
                    });
                }
            }

            return snapshot;
        }

        /// <summary>
        /// 先校验全部结构和参与者载荷，再恢复结构与私有状态，不执行状态进入或退出回调。
        /// 实际导入失败会标记故障，已执行的载荷导入不保证自动撤销。
        /// </summary>
        public void RestoreSnapshot(RuntimeSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            var restore = ValidateSnapshot(snapshot);
            var context = new TickContext(
                snapshot.Frame,
                Fixed64.FromRaw(snapshot.TimeRaw),
                Fixed64.Zero);

            try
            {
                for (var index = 0; index < restore.StatePayloads.Count; index++)
                {
                    var payload = restore.StatePayloads[index];
                    payload.Participant.RestoreSnapshot(payload.Snapshot.PayloadVersion, payload.Snapshot.Payload);
                }

                foreach (var pair in restore.Machines)
                {
                    var machine = _machines[pair.Key];
                    var source = pair.Value;
                    machine.ActiveStateId = source.ActiveStateId;
                    machine.RememberedStateId = source.RememberedStateId;
                    machine.PendingTransitionId = source.PendingTransitionId;
                    machine.PendingTriggerId = source.PendingTriggerId;
                    machine.ActiveSinceRaw = source.ActiveSinceRaw;
                }

                _currentFrame = snapshot.Frame;
                _currentTimeRaw = snapshot.TimeRaw;
                _initialized = snapshot.Initialized;
                _faulted = false;
                Notify(RuntimeEventType.Restored, in context, _root.Id, _root.ActiveStateId, string.Empty);
            }
            catch
            {
                Fault(in context);
                throw;
            }
        }

        private void TickMachine(CompiledHfsmMachine<TOwner> machine, in TickContext context)
        {
            if (string.IsNullOrEmpty(machine.ActiveStateId)) return;
            var state = machine.StatesById[machine.ActiveStateId];
            if (!string.IsNullOrEmpty(machine.PendingTransitionId))
            {
                var forced = SelectTransition(machine, state, triggerId: string.Empty, forceOnly: true, in context);
                if (forced != null)
                {
                    PerformTransition(machine, state, forced, string.Empty, in context);
                    if (string.IsNullOrEmpty(machine.ActiveStateId)) return;
                    state = machine.StatesById[machine.ActiveStateId];
                }
                else
                {
                    /*
                     * 延迟退出时，来源状态先完成本帧逻辑，再检查退出许可；本帧不会推进目标状态。
                     */
                    state.Behavior.OnTick(_owner, in context);
                    if (state.ChildMachine != null) TickMachine(state.ChildMachine, in context);

                    if (!string.Equals(machine.ActiveStateId, state.Id, StringComparison.Ordinal) ||
                        string.IsNullOrEmpty(machine.PendingTransitionId))
                    {
                        return;
                    }

                    if (state.ChildMachine == null && state.Behavior.CanExit(_owner, in context))
                    {
                        var pending = machine.TransitionsById[machine.PendingTransitionId];
                        PerformTransition(machine, state, pending, machine.PendingTriggerId, in context);
                    }

                    return;
                }
            }
            else
            {
                var transition = SelectTransition(machine, state, triggerId: string.Empty, forceOnly: false, in context);
                if (transition != null)
                {
                    RequestTransition(machine, state, transition, string.Empty, in context);
                    if (string.IsNullOrEmpty(machine.ActiveStateId)) return;
                    state = machine.StatesById[machine.ActiveStateId];
                }
            }

            state.Behavior.OnTick(_owner, in context);
            if (state.ChildMachine != null) TickMachine(state.ChildMachine, in context);
        }

        private bool TriggerMachine(CompiledHfsmMachine<TOwner> machine, string triggerId, in TickContext context)
        {
            var state = machine.StatesById[machine.ActiveStateId];
            var forceOnly = !string.IsNullOrEmpty(machine.PendingTransitionId);
            var transition = SelectTransition(machine, state, triggerId, forceOnly, in context);
            if (transition != null)
            {
                RequestTransition(machine, state, transition, triggerId, in context);
                return true;
            }

            return state.ChildMachine != null && TriggerMachine(state.ChildMachine, triggerId, in context);
        }

        private CompiledHfsmTransition<TOwner>? SelectTransition(
            CompiledHfsmMachine<TOwner> machine,
            CompiledHfsmState<TOwner> state,
            string triggerId,
            bool forceOnly,
            in TickContext context)
        {
            List<CompiledHfsmTransition<TOwner>>? any;
            List<CompiledHfsmTransition<TOwner>>? local;
            if (string.IsNullOrEmpty(triggerId))
            {
                any = machine.TickFromAny;
                local = state.TickTransitions;
            }
            else
            {
                machine.TriggerFromAny.TryGetValue(triggerId, out any);
                state.TriggerTransitions.TryGetValue(triggerId, out local);
            }

            return SelectFromList(machine, state, any, triggerId, forceOnly, in context)
                ?? SelectFromList(machine, state, local, triggerId, forceOnly, in context);
        }

        private CompiledHfsmTransition<TOwner>? SelectFromList(
            CompiledHfsmMachine<TOwner> machine,
            CompiledHfsmState<TOwner> state,
            List<CompiledHfsmTransition<TOwner>>? transitions,
            string triggerId,
            bool forceOnly,
            in TickContext context)
        {
            if (transitions == null) return null;
            for (var index = 0; index < transitions.Count; index++)
            {
                var transition = transitions[index];
                if (forceOnly && !transition.Definition.ForceImmediate) continue;
                if (transition.Definition.ExitMachine &&
                    (machine.ParentMachine == null ||
                     string.IsNullOrEmpty(machine.ParentMachine.PendingTransitionId)))
                {
                    continue;
                }

                var activeDurationRaw = checked(context.TimeRaw - machine.ActiveSinceRaw);
                if (activeDurationRaw < transition.Definition.MinimumActiveDurationRaw) continue;

                var transitionContext = new TransitionContext(
                    context,
                    machine.Id,
                    state.Id,
                    transition.Definition,
                    triggerId,
                    machine.ActiveSinceRaw);
                if (transition.Condition == null || transition.Condition.Evaluate(_owner, in transitionContext))
                    return transition;
            }

            return null;
        }

        private void RequestTransition(
            CompiledHfsmMachine<TOwner> machine,
            CompiledHfsmState<TOwner> state,
            CompiledHfsmTransition<TOwner> transition,
            string triggerId,
            in TickContext context,
            bool resolveGhost = true)
        {
            if (transition.Definition.ForceImmediate ||
                !state.Definition.RequiresExitApproval)
            {
                PerformTransition(machine, state, transition, triggerId, in context, resolveGhost);
                return;
            }

            machine.PendingTransitionId = transition.Definition.Id;
            machine.PendingTriggerId = triggerId;
            Notify(RuntimeEventType.ExitRequested, in context, machine.Id, state.Id,
                transition.Definition.Id, triggerId);
            state.Behavior.OnExitRequested(_owner, in context);
            if (state.ChildMachine != null)
            {
                RequestMachineExit(state.ChildMachine, in context);
            }
            else if (state.Behavior.CanExit(_owner, in context))
            {
                PerformTransition(machine, state, transition, triggerId, in context, resolveGhost);
            }
        }

        private void PerformTransition(
            CompiledHfsmMachine<TOwner> machine,
            CompiledHfsmState<TOwner> source,
            CompiledHfsmTransition<TOwner> transition,
            string triggerId,
            in TickContext context,
            bool resolveGhost = true)
        {
            var transitionContext = new TransitionContext(
                context,
                machine.Id,
                source.Id,
                transition.Definition,
                triggerId,
                machine.ActiveSinceRaw);

            if (transition.Definition.ExitMachine)
            {
                PerformExitTransition(machine, source, transition, in transitionContext, in context);
                return;
            }

            transition.Action?.BeforeTransition(_owner, in transitionContext);
            if (source.ChildMachine != null) ExitMachine(source.ChildMachine, in context);
            source.Behavior.OnExit(_owner, in context);
            ExecuteStateActions(source.ExitActions, source.Id, in context, entering: false);
            Notify(RuntimeEventType.StateExited, in context, machine.Id, source.Id,
                transition.Definition.Id, triggerId);

            machine.PendingTransitionId = string.Empty;
            machine.PendingTriggerId = string.Empty;
            machine.ActiveStateId = transition.Definition.ToStateId;
            machine.RememberedStateId = machine.ActiveStateId;
            machine.ActiveSinceRaw = context.TimeRaw;

            var target = machine.StatesById[machine.ActiveStateId];
            target.Behavior.OnEnter(_owner, in context);
            ExecuteStateActions(target.EntryActions, target.Id, in context, entering: true);
            Notify(RuntimeEventType.StateEntered, in context, machine.Id, target.Id,
                transition.Definition.Id, triggerId);
            if (target.ChildMachine != null) EnterMachine(target.ChildMachine, in context);

            transition.Action?.AfterTransition(_owner, in transitionContext);
            Notify(RuntimeEventType.TransitionCompleted, in context,
                machine.Id, target.Id, transition.Definition.Id, triggerId);
            if (resolveGhost) ResolveGhostTransitions(machine, in context);
        }

        private void PerformExitTransition(
            CompiledHfsmMachine<TOwner> machine,
            CompiledHfsmState<TOwner> source,
            CompiledHfsmTransition<TOwner> transition,
            in TransitionContext transitionContext,
            in TickContext context)
        {
            var parent = machine.ParentMachine;
            if (parent == null || string.IsNullOrEmpty(parent.PendingTransitionId)) return;

            transition.Action?.BeforeTransition(_owner, in transitionContext);
            machine.PendingTransitionId = string.Empty;
            machine.PendingTriggerId = string.Empty;
            CompletePendingTransition(parent, in context);
            transition.Action?.AfterTransition(_owner, in transitionContext);
            Notify(RuntimeEventType.TransitionCompleted, in context,
                machine.Id, source.Id, transition.Definition.Id, transitionContext.TriggerId);
        }

        private void CompletePendingTransition(CompiledHfsmMachine<TOwner> machine, in TickContext context)
        {
            if (string.IsNullOrEmpty(machine.PendingTransitionId) ||
                string.IsNullOrEmpty(machine.ActiveStateId))
            {
                return;
            }

            var transition = machine.TransitionsById[machine.PendingTransitionId];
            var triggerId = machine.PendingTriggerId;
            var source = machine.StatesById[machine.ActiveStateId];
            machine.PendingTransitionId = string.Empty;
            machine.PendingTriggerId = string.Empty;
            PerformTransition(machine, source, transition, triggerId, in context);
        }

        private void RequestMachineExit(CompiledHfsmMachine<TOwner> machine, in TickContext context)
        {
            if (string.IsNullOrEmpty(machine.ActiveStateId)) return;
            var state = machine.StatesById[machine.ActiveStateId];
            if (!state.Definition.RequiresExitApproval) return;
            state.Behavior.OnExitRequested(_owner, in context);
            if (state.ChildMachine != null) RequestMachineExit(state.ChildMachine, in context);
        }

        private void ResolveGhostTransitions(CompiledHfsmMachine<TOwner> machine, in TickContext context)
        {
            var transitionCount = 0;
            while (!string.IsNullOrEmpty(machine.ActiveStateId))
            {
                var state = machine.StatesById[machine.ActiveStateId];
                if (!state.Definition.IsGhostState || !string.IsNullOrEmpty(machine.PendingTransitionId)) return;

                var transition = SelectFromList(
                    machine,
                    state,
                    state.TickTransitions,
                    string.Empty,
                    forceOnly: false,
                    in context);
                if (transition == null) return;
                if (++transitionCount > MaximumGhostTransitions)
                    throw new InvalidOperationException(
                        $"HFSM ghost transition limit ({MaximumGhostTransitions}) exceeded in machine '{machine.Id}'.");

                RequestTransition(machine, state, transition, string.Empty, in context, resolveGhost: false);
                if (!string.IsNullOrEmpty(machine.PendingTransitionId)) return;
            }
        }

        private void EnterMachine(CompiledHfsmMachine<TOwner> machine, in TickContext context)
        {
            var stateId = machine.Definition.RememberLastState &&
                          !string.IsNullOrEmpty(machine.RememberedStateId)
                ? machine.RememberedStateId
                : machine.Definition.InitialStateId;

            machine.ActiveStateId = stateId;
            machine.PendingTransitionId = string.Empty;
            machine.PendingTriggerId = string.Empty;
            machine.ActiveSinceRaw = context.TimeRaw;
            var state = machine.StatesById[stateId];
            state.Behavior.OnEnter(_owner, in context);
            ExecuteStateActions(state.EntryActions, state.Id, in context, entering: true);
            Notify(RuntimeEventType.StateEntered, in context, machine.Id, state.Id, string.Empty);
            if (state.ChildMachine != null) EnterMachine(state.ChildMachine, in context);
            ResolveGhostTransitions(machine, in context);
        }

        private void ExitMachine(CompiledHfsmMachine<TOwner> machine, in TickContext context)
        {
            if (string.IsNullOrEmpty(machine.ActiveStateId)) return;
            var state = machine.StatesById[machine.ActiveStateId];
            if (state.ChildMachine != null) ExitMachine(state.ChildMachine, in context);
            state.Behavior.OnExit(_owner, in context);
            ExecuteStateActions(state.ExitActions, state.Id, in context, entering: false);
            Notify(RuntimeEventType.StateExited, in context, machine.Id, state.Id, string.Empty);
            machine.RememberedStateId = state.Id;
            machine.ActiveStateId = string.Empty;
            machine.PendingTransitionId = string.Empty;
            machine.PendingTriggerId = string.Empty;
            machine.ActiveSinceRaw = 0L;
        }

        private SnapshotRestorePlan ValidateSnapshot(RuntimeSnapshot snapshot)
        {
            if (snapshot.SnapshotVersion != RuntimeSnapshot.CurrentSnapshotVersion)
                throw new InvalidOperationException($"Unsupported HFSM snapshot version '{snapshot.SnapshotVersion}'.");
            if (snapshot.DefinitionHash != _definitionHash)
                throw new InvalidOperationException("HFSM snapshot definition hash does not match the runtime definition.");
            if (snapshot.Frame < 0 || snapshot.TimeRaw < 0)
                throw new InvalidOperationException("HFSM snapshot clock values cannot be negative.");

            var snapshots = snapshot.Machines ?? new List<MachineRuntimeSnapshot>();
            if (snapshots.Count != _machines.Count)
                throw new InvalidOperationException("HFSM snapshot machine count does not match the definition.");

            var machines = new Dictionary<string, MachineRuntimeSnapshot>(StringComparer.Ordinal);
            for (var index = 0; index < snapshots.Count; index++)
            {
                var item = snapshots[index];
                if (item == null || string.IsNullOrEmpty(item.MachineId) || !machines.TryAdd(item.MachineId, item))
                    throw new InvalidOperationException("HFSM snapshot contains a null or duplicate machine.");
                if (!_machines.ContainsKey(item.MachineId))
                    throw new InvalidOperationException($"HFSM snapshot contains unknown machine '{item.MachineId}'.");
            }

            foreach (var pair in _machines)
            {
                var runtime = pair.Value;
                var item = machines[pair.Key];
                if (!string.IsNullOrEmpty(item.ActiveStateId) && !runtime.StatesById.ContainsKey(item.ActiveStateId))
                    throw new InvalidOperationException($"HFSM snapshot machine '{pair.Key}' has an unknown active state.");
                if (!string.IsNullOrEmpty(item.RememberedStateId) && !runtime.StatesById.ContainsKey(item.RememberedStateId))
                    throw new InvalidOperationException($"HFSM snapshot machine '{pair.Key}' has an unknown remembered state.");
                if (!string.IsNullOrEmpty(item.PendingTransitionId))
                {
                    if (string.IsNullOrEmpty(item.ActiveStateId) ||
                        !runtime.TransitionsById.TryGetValue(item.PendingTransitionId, out var pending) ||
                        pending.Definition.ForceImmediate ||
                        !runtime.StatesById[item.ActiveStateId].Definition.RequiresExitApproval ||
                        !string.Equals(pending.Definition.TriggerId, item.PendingTriggerId, StringComparison.Ordinal) ||
                        (!pending.Definition.FromAnyState &&
                         !string.Equals(pending.Definition.FromStateId, item.ActiveStateId, StringComparison.Ordinal)) ||
                        (pending.Definition.ExitMachine &&
                         (runtime.ParentMachine == null ||
                          !machines.TryGetValue(runtime.ParentMachine.Id, out var parentSnapshot) ||
                          string.IsNullOrEmpty(parentSnapshot.PendingTransitionId))))
                    {
                        throw new InvalidOperationException($"HFSM snapshot machine '{pair.Key}' has an invalid pending transition.");
                    }
                }
                else if (!string.IsNullOrEmpty(item.PendingTriggerId))
                {
                    throw new InvalidOperationException(
                        $"HFSM snapshot machine '{pair.Key}' has a trigger without a pending transition.");
                }

                if (string.IsNullOrEmpty(item.ActiveStateId))
                {
                    if (!string.IsNullOrEmpty(item.PendingTransitionId) || item.ActiveSinceRaw != 0L)
                        throw new InvalidOperationException($"Inactive HFSM snapshot machine '{pair.Key}' contains active state data.");
                }
                else if (item.ActiveSinceRaw < 0 || item.ActiveSinceRaw > snapshot.TimeRaw)
                {
                    throw new InvalidOperationException($"HFSM snapshot machine '{pair.Key}' has an invalid active timestamp.");
                }
            }

            ValidateSnapshotHierarchy(_root, expectedActive: snapshot.Initialized, machines);

            var statePayloads = snapshot.States ?? new List<StateRuntimeSnapshot>();
            var payloadsByKey = new Dictionary<string, StateRuntimeSnapshot>(StringComparer.Ordinal);
            for (var index = 0; index < statePayloads.Count; index++)
            {
                var payload = statePayloads[index];
                if (payload == null || !payloadsByKey.TryAdd(StateKey(payload.MachineId, payload.StateId), payload))
                    throw new InvalidOperationException("HFSM snapshot contains a null or duplicate state payload.");
            }

            var payloadPlan = new List<StatePayloadRestore>();
            foreach (var machinePair in _machines)
            {
                foreach (var statePair in machinePair.Value.StatesById)
                {
                    var key = StateKey(machinePair.Key, statePair.Key);
                    if (statePair.Value.Behavior is IStateSnapshotParticipant participant)
                    {
                        if (!payloadsByKey.Remove(key, out var payload))
                            throw new InvalidOperationException($"HFSM snapshot is missing state payload '{machinePair.Key}/{statePair.Key}'.");
                        participant.ValidateSnapshot(payload.PayloadVersion, payload.Payload ?? string.Empty);
                        payload.Payload ??= string.Empty;
                        payloadPlan.Add(new StatePayloadRestore(participant, payload));
                    }
                }
            }

            if (payloadsByKey.Count != 0)
                throw new InvalidOperationException("HFSM snapshot contains a payload for a non-stateful or unknown state.");

            return new SnapshotRestorePlan(machines, payloadPlan);
        }

        private static void ValidateSnapshotHierarchy(
            CompiledHfsmMachine<TOwner> machine,
            bool expectedActive,
            Dictionary<string, MachineRuntimeSnapshot> snapshots)
        {
            var machineSnapshot = snapshots[machine.Id];
            var isActive = !string.IsNullOrEmpty(machineSnapshot.ActiveStateId);
            if (isActive != expectedActive)
                throw new InvalidOperationException($"HFSM snapshot hierarchy activity mismatch at machine '{machine.Id}'.");

            foreach (var statePair in machine.StatesById)
            {
                if (statePair.Value.ChildMachine == null) continue;
                var childShouldBeActive = isActive &&
                                          string.Equals(machineSnapshot.ActiveStateId, statePair.Key, StringComparison.Ordinal);
                ValidateSnapshotHierarchy(statePair.Value.ChildMachine, childShouldBeActive, snapshots);
            }
        }

        private void ValidateClock(int frame, long timeRaw, bool allowSameFrame)
        {
            if (frame < 0) throw new ArgumentOutOfRangeException(nameof(frame));
            if (timeRaw < 0) throw new ArgumentOutOfRangeException(nameof(timeRaw));
            if (!_initialized) return;
            if (allowSameFrame ? frame < _currentFrame : frame <= _currentFrame)
                throw new InvalidOperationException("HFSM frames must advance monotonically.");
            if (timeRaw < _currentTimeRaw)
                throw new InvalidOperationException("HFSM time cannot move backwards.");
        }

        private void EnsureOperational()
        {
            EnsureNotFaulted();
            if (!_initialized) throw new InvalidOperationException("The HFSM runtime is not initialized.");
        }

        private void EnsureNotFaulted()
        {
            if (_faulted) throw new RuntimeFaultedException();
        }

        private void Fault(in TickContext context)
        {
            _faulted = true;
            Notify(RuntimeEventType.Faulted, in context, _root.Id, _root.ActiveStateId, string.Empty);
        }

        private void Notify(
            RuntimeEventType type,
            in TickContext context,
            string machineId,
            string stateId,
            string transitionId,
            string triggerId = "")
        {
            if (_observers.Count == 0) return;
            var runtimeEvent = new RuntimeEvent(
                type, context, machineId, stateId, transitionId, triggerId);
            var observers = _observers.ToArray();
            for (var index = 0; index < observers.Length; index++)
            {
                try
                {
                    observers[index].OnRuntimeEvent(in runtimeEvent);
                }
                catch
                {
                    /*
                     * 观察异常不能中断模拟或后续观察器的通知。
                     */
                }
            }
        }

        private void ExecuteStateActions(
            List<IStateLifecycleAction<TOwner>> actions,
            string stateId,
            in TickContext context,
            bool entering)
        {
            for (var index = 0; index < actions.Count; index++)
            {
                if (entering) actions[index].OnEnter(_owner, stateId, in context);
                else actions[index].OnExit(_owner, stateId, in context);
            }
        }

        private static string StateKey(string machineId, string stateId) => machineId + "\0" + stateId;

        /// <summary>
        /// 保存已经校验的状态载荷及其对应的恢复参与者。
        /// </summary>
        private sealed class StatePayloadRestore
        {
            public StatePayloadRestore(
                IStateSnapshotParticipant participant,
                StateRuntimeSnapshot snapshot)
            {
                Participant = participant;
                Snapshot = snapshot;
            }

            public IStateSnapshotParticipant Participant { get; }
            public StateRuntimeSnapshot Snapshot { get; }
        }

        /// <summary>
        /// 保存通过恢复预检的机器数据索引与待恢复的状态载荷集合。
        /// </summary>
        private sealed class SnapshotRestorePlan
        {
            public SnapshotRestorePlan(
                Dictionary<string, MachineRuntimeSnapshot> machines,
                List<StatePayloadRestore> statePayloads)
            {
                Machines = machines;
                StatePayloads = statePayloads;
            }

            public Dictionary<string, MachineRuntimeSnapshot> Machines { get; }
            public List<StatePayloadRestore> StatePayloads { get; }
        }
    }
}
