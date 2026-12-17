using AbilityKit.Core.Logging;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 通过框架日志服务输出带节点标识的消息，输出后返回成功。
    /// </summary>
    public class LogNode : ActionNodeBase
    {
        /// <summary>
        /// 配置要输出的消息正文；未配置时为空字符串。
        /// </summary>
        public const string MessageProperty = "message";
        /// <summary>
        /// 配置日志级别：0 为跟踪、2 为警告、3 为错误，其余值为信息。
        /// </summary>
        public const string LevelProperty = "level";

        private string _message = "";
        private int _level = 1;

        /// <summary>
        /// 读取消息与日志级别，缺失时使用空正文和信息级别。
        /// </summary>
        public override void OnInit(in NodeInitContext context)
        {
            _message = context.Properties.GetString(MessageProperty, "");
            _level = context.Properties.GetInt32(LevelProperty, 1);
        }

        /// <summary>
        /// 输出带当前节点标识前缀的消息，然后返回成功。
        /// </summary>
        public override NodeState OnTick(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            var line = $"[BT:{NodeId}] {_message}";
            switch (_level)
            {
                case 0: Log.Trace(line); break;
                case 2: Log.Warning(line); break;
                case 3: Log.Error(line); break;
                default: Log.Info(line); break;
            }
            return NodeState.Success;
        }
    }
}
