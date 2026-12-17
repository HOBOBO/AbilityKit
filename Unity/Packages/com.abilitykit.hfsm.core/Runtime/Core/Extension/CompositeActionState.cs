

namespace AbilityKit.HFSM.Extension
{
    /// <summary>
    /// 决定复合动作状态在根行为终止后如何继续推进。
    /// </summary>
    public enum ActionStateCompletionPolicy
    {
        /// <summary>
        /// 保留本轮完成状态及终止结果，不再推进已完成的根行为。
        /// </summary>
        Hold = 0,
        /// <summary>
        /// 在下次逻辑推进时重置并重新执行已完成的根行为。
        /// </summary>
        Loop = 1,
    }

    /// <summary>
    /// 在旧版状态机的状态钩子中驱动一棵动作行为树，并提供完成通知与退出许可接续。
    /// </summary>
    public class CompositeActionState<TStateId, TEvent> : ActionState<TStateId, TEvent>
    {
        private IActionBehaviour _root;
        private IActionTimeSource _timeSource;
        private ActionStateCompletionPolicy _completionPolicy;
        private float _timeScale = 1f;
        private float _speed = 1f;

        private bool _exitRequested;
        private bool _completed;
        private ActionBehaviourStatus _lastStatus;

        /// <summary>
        /// 根行为结束或未完成即退出时同步报告结果；回调异常向外传播。
        /// </summary>
        public event System.Action<ActionBehaviourStatus> BehaviourCompleted;

        /// <summary>
        /// 创建动作状态并设置旧版状态机的退出等待与幽灵状态标记，不自动装配行为树。
        /// </summary>
        public CompositeActionState(bool needsExitTime, bool isGhostState = false)
            : base(needsExitTime: needsExitTime, isGhostState: isGhostState)
        {
        }

        /// <summary>
        /// 更换根行为引用并返回当前状态；不会重置、取消旧根或重置完成标记。
        /// </summary>
        public CompositeActionState<TStateId, TEvent> SetRoot(IActionBehaviour root)
        {
            _root = root;
            return this;
        }

        /// <summary>
        /// 在循环与保持策略间切换并返回当前状态，不立即重启行为。
        /// </summary>
        public CompositeActionState<TStateId, TEvent> SetLoop(bool loop)
        {
            _completionPolicy = loop ? ActionStateCompletionPolicy.Loop : ActionStateCompletionPolicy.Hold;
            return this;
        }

        /// <summary>
        /// 设置行为完成后的策略并返回当前状态，不重置当前轮。
        /// </summary>
        public CompositeActionState<TStateId, TEvent> SetCompletionPolicy(ActionStateCompletionPolicy policy)
        {
            _completionPolicy = policy;
            return this;
        }

        /// <summary>
        /// 设置应用于根行为时间增量的局部缩放系数并返回当前状态，不限幅。
        /// </summary>
        public CompositeActionState<TStateId, TEvent> SetTimeScale(float timeScale)
        {
            _timeScale = timeScale;
            return this;
        }

        /// <summary>
        /// 设置应用于根行为时间增量的速度倍率并返回当前状态，不限幅。
        /// </summary>
        public CompositeActionState<TStateId, TEvent> SetSpeed(float speed)
        {
            _speed = speed;
            return this;
        }

        /// <summary>
        /// 保存下一次推进使用的时间源并返回当前状态；未提供时两种增量均为零。
        /// </summary>
        public CompositeActionState<TStateId, TEvent> SetTimeSource(IActionTimeSource timeSource)
        {
            _timeSource = timeSource;
            return this;
        }

        /// <summary>
        /// 清除退出请求和完成标记、将结果置为运行中，并重置根行为。
        /// </summary>
        public override void OnEnter()
        {
            _exitRequested = false;
            _completed = false;
            _lastStatus = ActionBehaviourStatus.Running;
            _root?.Reset();
        }

        /// <summary>
        /// 按时间源推进根行为；保持模式下不推进已完成的根，循环模式下先重置再推进。
        /// 没有根行为时直接报告成功。
        /// </summary>
        public override void OnLogic()
        {
            if (_root == null)
            {
                MarkCompleted(ActionBehaviourStatus.Success);
                return;
            }

            if (_completed)
            {
                if (_completionPolicy == ActionStateCompletionPolicy.Loop)
                {
                    _completed = false;
                    _lastStatus = ActionBehaviourStatus.Running;
                    _root.Reset();
                }
                else
                {
                    return;
                }
            }

            var dt = _timeSource != null ? _timeSource.DeltaTime : 0f;
            var udt = _timeSource != null ? _timeSource.UnscaledDeltaTime : 0f;
            var ctx = new ActionBehaviourContext(dt, udt, _timeScale, _speed);
            var status = _root.Tick(in ctx);

            if (status != ActionBehaviourStatus.Running)
            {
                MarkCompleted(status);
            }
        }

        /// <summary>
        /// 未完成时记录等待退出请求，已完成时立即向所属状态机报告可以退出。
        /// </summary>
        public override void OnExitRequest()
        {
            if (!_completed)
            {
                _exitRequested = true;
                return;
            }

            fsm.StateCanExit();
        }

        /// <summary>
        /// 若尚未完成，通知支持中断的根行为停止，再报告取消；已完成时不重复发送终止结果。
        /// </summary>
        public override void OnExit()
        {
            if (!_completed)
            {
                var dt = _timeSource != null ? _timeSource.DeltaTime : 0f;
                var udt = _timeSource != null ? _timeSource.UnscaledDeltaTime : 0f;
                var ctx = new ActionBehaviourContext(dt, udt, _timeScale, _speed);
                if (_root is IInterruptibleActionBehaviour interruptible)
                {
                    interruptible.Abort(in ctx);
                }

                MarkCompleted(ActionBehaviourStatus.Cancelled);
            }
        }

        private void MarkCompleted(ActionBehaviourStatus status)
        {
            _completed = true;
            _lastStatus = status;
            BehaviourCompleted?.Invoke(status);

            if (!needsExitTime) return;

            if (_exitRequested || fsm.HasPendingTransition)
            {
                fsm.StateCanExit();
            }
        }

        /// <summary>
        /// 捕获退出请求、完成结果及根行为载荷；根不支持回滚时抛出异常。
        /// </summary>
        public CompositeActionStateSnapshot CaptureRuntimeSnapshot()
        {
            if (!(_root is IRollbackActionBehaviour rollbackRoot))
            {
                throw new System.InvalidOperationException(
                    $"Root action '{_root?.GetType().FullName ?? "null"}' does not support rollback.");
            }

            return new CompositeActionStateSnapshot(
                _exitRequested,
                _completed,
                _lastStatus,
                rollbackRoot.CaptureSnapshot());
        }

        /// <summary>
        /// 先导入根行为载荷，再恢复状态标记；不触发进入、退出或完成通知，根导入失败不保证原子性。
        /// </summary>
        public void RestoreRuntimeSnapshot(CompositeActionStateSnapshot snapshot)
        {
            if (snapshot == null) throw new System.ArgumentNullException(nameof(snapshot));
            if (!(_root is IRollbackActionBehaviour rollbackRoot))
            {
                throw new System.InvalidOperationException(
                    $"Root action '{_root?.GetType().FullName ?? "null"}' does not support rollback.");
            }

            rollbackRoot.RestoreSnapshot(snapshot.Root);
            _exitRequested = snapshot.ExitRequested;
            _completed = snapshot.Completed;
            _lastStatus = snapshot.LastStatus;
        }

        /// <summary>
        /// 指示当前轮是否已取得终止结果。
        /// </summary>
        public bool IsCompleted => _completed;
        /// <summary>
        /// 返回最近记录的行为结果；进入或开始新一轮时设置为运行中。
        /// </summary>
        public ActionBehaviourStatus LastStatus => _lastStatus;
        /// <summary>
        /// 返回当前根行为完成策略。
        /// </summary>
        public ActionStateCompletionPolicy CompletionPolicy => _completionPolicy;
    }


    /// <summary>
    /// 使用自定义状态标识类型和字符串事件的复合动作状态。
    /// </summary>
    public sealed class CompositeActionState<TStateId> : CompositeActionState<TStateId, string>
    {
        /// <summary>
        /// 按指定退出与幽灵状态设置构造状态，事件标识使用字符串。
        /// </summary>
        public CompositeActionState(bool needsExitTime, bool isGhostState = false)
            : base(needsExitTime: needsExitTime, isGhostState: isGhostState)
        {
        }
    }


    /// <summary>
    /// 状态与事件标识均使用字符串的复合动作状态。
    /// </summary>
    public sealed class CompositeActionState : CompositeActionState<string, string>
    {
        /// <summary>
        /// 按指定退出与幽灵状态设置构造状态，状态和事件标识均使用字符串。
        /// </summary>
        public CompositeActionState(bool needsExitTime, bool isGhostState = false)
            : base(needsExitTime: needsExitTime, isGhostState: isGhostState)
        {
        }
    }
}
