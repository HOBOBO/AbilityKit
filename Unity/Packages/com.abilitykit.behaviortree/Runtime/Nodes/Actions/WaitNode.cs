using System;
using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 等待宿主时间或帧号达到绝对截止值。
    /// 节点快照保存截止时间或目标帧，而不是剩余时长；恢复时应沿用相同的宿主时钟基准。
    /// </summary>
    public class WaitNode : ActionNodeBase, NodeStateful
    {
        /// <summary>
        /// 配置等待模式；1 表示按帧等待，其他值按定点秒数等待。
        /// </summary>
        public const string ModeProperty = "mode";
        /// <summary>
        /// 时间模式的定点秒数，默认 1 秒；启用此模式时要求大于零。
        /// </summary>
        public const string DurationSecondsProperty = "durationSeconds";
        /// <summary>
        /// 帧模式的帧数，默认 30 帧；启用此模式时要求大于零。
        /// </summary>
        public const string DurationFramesProperty = "durationFrames";

        private bool _byFrames;
        private Fixed64 _duration = Fixed64.One;
        private long _frames = 30;
        private Fixed64 _deadline;
        private long _endFrame;

        /// <summary>
        /// 读取模式和时长，仅检查当前模式选用的时长是否为正数。
        /// </summary>
        public override void OnInit(in NodeInitContext context)
        {
            _byFrames = context.Properties.GetInt64(ModeProperty, 0) == 1;
            _duration = context.Properties.GetFixed64(DurationSecondsProperty, Fixed64.One);
            _frames = context.Properties.GetInt64(DurationFramesProperty, 30);
            if (!_byFrames && _duration <= Fixed64.Zero)
                throw new InvalidOperationException($"BT node '{context.Definition.Id}': wait duration must be > 0.");
            if (_byFrames && _frames <= 0)
                throw new InvalidOperationException($"BT node '{context.Definition.Id}': wait frames must be > 0.");
        }

        /// <summary>
        /// 从当前宿主帧号或时间计算本轮执行的绝对截止值。
        /// </summary>
        public override void OnStart(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            if (_byFrames)
            {
                _endFrame = context.Frame + _frames;
            }
            else
            {
                _deadline = context.Time + _duration;
            }
        }

        /// <summary>
        /// 到达或超过当前模式的截止值时返回成功，否则返回运行中。
        /// </summary>
        public override NodeState OnTick(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            if (_byFrames) return context.Frame >= _endFrame ? NodeState.Success : NodeState.Running;
            return context.Time >= _deadline ? NodeState.Success : NodeState.Running;
        }

        /// <summary>
        /// 保存当前模式的绝对截止值；载荷以 f 标识目标帧，以 t 标识定点时间原始编码。
        /// </summary>
        public string CaptureState() => _byFrames
            ? "f" + _endFrame.ToString()
            : "t" + _deadline.RawValue.ToString();

        /// <summary>
        /// 从已识别的前缀恢复对应截止值，不改变配置的等待模式；空载荷或未知前缀保持原样。
        /// </summary>
        public void RestoreState(string payload)
        {
            if (string.IsNullOrEmpty(payload)) return;
            if (payload[0] == 'f') _endFrame = long.Parse(payload.AsSpan(1));
            else if (payload[0] == 't') _deadline = Fixed64.FromRaw(long.Parse(payload.AsSpan(1)));
        }
    }
}
