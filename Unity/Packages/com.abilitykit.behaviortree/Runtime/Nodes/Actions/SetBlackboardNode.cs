using System;
using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 将常量或另一黑板键的当前值写入已声明的目标键；类型由目标键声明决定。
    /// </summary>
    public class SetBlackboardNode : ActionNodeBase
    {
        /// <summary>
        /// 配置要写入的目标黑板键名。
        /// </summary>
        public const string KeyProperty = "key";
        /// <summary>
        /// 配置值来源；1 表示读取来源黑板键，其他值使用常量。
        /// </summary>
        public const string ValueKindProperty = "valueKind";
        /// <summary>
        /// 配置来源黑板键名；复制模式下必须已声明且类型与目标一致。
        /// </summary>
        public const string FromKeyProperty = "fromKey";
        /// <summary>
        /// 目标为布尔类型时使用的常量字段，默认值为假。
        /// </summary>
        public const string ConstBoolProperty = "constBool";
        /// <summary>
        /// 目标为六十四位整数时使用的常量字段，默认值为零。
        /// </summary>
        public const string ConstInt64Property = "constInt64";
        /// <summary>
        /// 目标为定点数时使用的常量字段，默认值为定点零值。
        /// </summary>
        public const string ConstFixed64Property = "constFixed64";
        /// <summary>
        /// 目标为字符串时使用的常量字段，默认值为空字符串。
        /// </summary>
        public const string ConstStringProperty = "constString";

        private string _key = "";
        private bool _copyFrom;
        private string _fromKey = "";
        private AbilityKit.BehaviorTree.Definition.ValueType _type;
        private PropertyReader _properties;

        /// <summary>
        /// 解析目标键并确定写入类型；复制模式还会验证来源键存在且类型一致。
        /// </summary>
        /// <exception cref="InvalidOperationException">目标键为空或未声明，或复制来源键未声明或类型不匹配。</exception>
        public override void OnInit(in NodeInitContext context)
        {
            _key = context.Properties.GetString(KeyProperty, "");
            _copyFrom = context.Properties.GetInt64(ValueKindProperty, 0) == 1;
            _fromKey = context.Properties.GetString(FromKeyProperty, "");
            _properties = context.Properties;

            if (string.IsNullOrEmpty(_key))
                throw new InvalidOperationException($"行为树节点 '{context.Definition.Id}'：设置黑板值时必须指定目标键。");
            if (!context.Context.Blackboard.Schema.TryGetType(_key, out _type))
                throw new InvalidOperationException($"行为树节点 '{context.Definition.Id}'：目标黑板键 '{_key}' 未声明。");
            if (_copyFrom)
            {
                if (string.IsNullOrEmpty(_fromKey)
                    || !context.Context.Blackboard.Schema.TryGetType(_fromKey, out var fromType)
                    || fromType != _type)
                    throw new InvalidOperationException(
                        $"行为树节点 '{context.Definition.Id}'：来源黑板键 '{_fromKey}' 不存在或类型不匹配。");
            }
        }

        /// <summary>
        /// 复制来源键的当前值，或按目标类型读取配置常量；写入后返回成功。
        /// </summary>
        public override NodeState OnTick(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            var blackboard = context.Blackboard;
            if (_copyFrom)
            {
                switch (_type)
                {
                    case AbilityKit.BehaviorTree.Definition.ValueType.Bool: blackboard.SetBool(_key, blackboard.GetBool(_fromKey)); break;
                    case AbilityKit.BehaviorTree.Definition.ValueType.Int64: blackboard.SetInt64(_key, blackboard.GetInt64(_fromKey)); break;
                    case AbilityKit.BehaviorTree.Definition.ValueType.Fixed64: blackboard.SetFixed64(_key, blackboard.GetFixed64(_fromKey)); break;
                    case AbilityKit.BehaviorTree.Definition.ValueType.String: blackboard.SetString(_key, blackboard.GetString(_fromKey)); break;
                }
                return NodeState.Success;
            }

            switch (_type)
            {
                case AbilityKit.BehaviorTree.Definition.ValueType.Bool: blackboard.SetBool(_key, _properties.GetBool(ConstBoolProperty, false)); break;
                case AbilityKit.BehaviorTree.Definition.ValueType.Int64: blackboard.SetInt64(_key, _properties.GetInt64(ConstInt64Property, 0)); break;
                case AbilityKit.BehaviorTree.Definition.ValueType.Fixed64: blackboard.SetFixed64(_key, _properties.GetFixed64(ConstFixed64Property, Fixed64.Zero)); break;
                case AbilityKit.BehaviorTree.Definition.ValueType.String: blackboard.SetString(_key, _properties.GetString(ConstStringProperty, "")); break;
            }
            return NodeState.Success;
        }
    }
}
