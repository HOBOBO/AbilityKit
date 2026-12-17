using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 比较黑板值与常量或另一黑板值，由左侧键的声明决定比较类型。
    /// 布尔与字符串只支持相等或不等，字符串采用序号比较。
    /// </summary>
    public class BlackboardCompareNode : ConditionNodeBase, ConditionDependencyProvider
    {
        /// <summary>
        /// 配置左操作数的黑板键；该键必须已声明，并决定操作数类型。
        /// </summary>
        public const string LeftKeyProperty = "leftKey";
        /// <summary>
        /// 配置比较运算：0 到 5 依次表示等于、不等于、小于、小于等于、大于、大于等于。
        /// </summary>
        public const string OpProperty = "op";
        /// <summary>
        /// 配置右操作数来源；1 表示另一黑板键，其他值表示常量。
        /// </summary>
        public const string RightKindProperty = "rightKind";
        /// <summary>
        /// 配置右操作数的键名；从黑板读取时要求类型与左键相同。
        /// </summary>
        public const string RightKeyProperty = "rightKey";
        /// <summary>
        /// 左键为布尔类型时使用的右侧常量字段，默认值为假。
        /// </summary>
        public const string RightBoolProperty = "rightBool";
        /// <summary>
        /// 左键为六十四位整数时使用的右侧常量字段，默认值为零。
        /// </summary>
        public const string RightInt64Property = "rightInt64";
        /// <summary>
        /// 左键为定点数时使用的定点常量字段；读取时保留原始整数编码用于比较。
        /// </summary>
        public const string RightFixed64RawProperty = "rightFixed64Raw";
        /// <summary>
        /// 左键为字符串时使用的右侧常量字段，默认值为空字符串。
        /// </summary>
        public const string RightStringProperty = "rightString";

        private string _leftKey = "";
        private int _op;
        private bool _rightIsKey;
        private string _rightKey = "";
        private AbilityKit.BehaviorTree.Definition.ValueType _type;
        private bool _rightBool;
        private long _rightInt64;
        private long _rightFixed64Raw;
        private string _rightString = "";
        private string[] _blackboardDependencies = Array.Empty<string>();

        /// <summary>
        /// 返回重评估所需的键名；常量比较只登记左键，键间比较同时登记右键。
        /// </summary>
        public IReadOnlyList<string> BlackboardDependencies => _blackboardDependencies;

        /// <summary>
        /// 校验键声明、操作数类型和运算符，登记依赖并缓存常量。
        /// </summary>
        /// <exception cref="InvalidOperationException">键名、类型或运算符不符合比较规则。</exception>
        public override void OnInit(in NodeInitContext context)
        {
            _leftKey = context.Properties.GetString(LeftKeyProperty, "");
            _op = context.Properties.GetInt32(OpProperty, 0);
            _rightIsKey = context.Properties.GetInt64(RightKindProperty, 0) == 1;
            _rightKey = context.Properties.GetString(RightKeyProperty, "");
            _blackboardDependencies = _rightIsKey
                ? new[] { _leftKey, _rightKey }
                : new[] { _leftKey };

            if (string.IsNullOrEmpty(_leftKey))
                throw new InvalidOperationException($"行为树节点 '{context.Definition.Id}'：黑板值比较必须指定左侧黑板键。");
            if (_op is < 0 or > 5)
                throw new InvalidOperationException($"行为树节点 '{context.Definition.Id}'：比较运算符 {_op} 无效。");
            if (_rightIsKey && string.IsNullOrEmpty(_rightKey))
                throw new InvalidOperationException($"行为树节点 '{context.Definition.Id}'：右操作数来自黑板时必须指定右侧黑板键。");
            if (!_contextBlackboard(context).Schema.TryGetType(_leftKey, out _type))
                throw new InvalidOperationException($"行为树节点 '{context.Definition.Id}'：左侧黑板键 '{_leftKey}' 未声明。");
            if (_rightIsKey)
            {
                if (!_contextBlackboard(context).Schema.TryGetType(_rightKey, out var rightType) || rightType != _type)
                    throw new InvalidOperationException(
                        $"行为树节点 '{context.Definition.Id}'：右侧黑板键 '{_rightKey}' 不存在或类型不匹配。");
            }
            else
            {
                /*
                 * 仅使用与左键声明类型对应的常量字段，避免各类型之间隐式转换。
                 */
                switch (_type)
                {
                    case AbilityKit.BehaviorTree.Definition.ValueType.Bool:
                        _rightBool = context.Properties.GetBool(RightBoolProperty, false);
                        break;
                    case AbilityKit.BehaviorTree.Definition.ValueType.Int64:
                        _rightInt64 = context.Properties.GetInt64(RightInt64Property, 0);
                        break;
                    case AbilityKit.BehaviorTree.Definition.ValueType.Fixed64:
                        _rightFixed64Raw = context.Properties.GetFixed64(RightFixed64RawProperty, Fixed64.Zero).RawValue;
                        break;
                    case AbilityKit.BehaviorTree.Definition.ValueType.String:
                        _rightString = context.Properties.GetString(RightStringProperty, "");
                        break;
                }
            }
            if (_type is AbilityKit.BehaviorTree.Definition.ValueType.Bool or AbilityKit.BehaviorTree.Definition.ValueType.String && _op is 2 or 3 or 4 or 5)
                throw new InvalidOperationException(
                    $"BT node '{context.Definition.Id}': bool/string compare only supports eq/ne.");
        }

        private static AbilityKit.BehaviorTree.Blackboard.Blackboard _contextBlackboard(in NodeInitContext context) => context.Context.Blackboard;

        /// <summary>
        /// 读取参与比较的黑板值并应用配置的运算。定点数比较原始编码，字符串按序号比较。
        /// </summary>
        protected override bool Validate(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            var blackboard = context.Blackboard;
            return _type switch
            {
                AbilityKit.BehaviorTree.Definition.ValueType.Bool => Compare(blackboard.GetBool(_leftKey), ReadRightBool(blackboard)),
                AbilityKit.BehaviorTree.Definition.ValueType.Int64 => Compare(blackboard.GetInt64(_leftKey), ReadRightInt64(blackboard)),
                AbilityKit.BehaviorTree.Definition.ValueType.Fixed64 => Compare(blackboard.GetFixed64(_leftKey).RawValue, ReadRightFixedRaw(blackboard)),
                AbilityKit.BehaviorTree.Definition.ValueType.String => CompareOrdinal(blackboard.GetString(_leftKey), ReadRightString(blackboard)),
                _ => false,
            };
        }

        private bool ReadRightBool(AbilityKit.BehaviorTree.Blackboard.Blackboard blackboard) => _rightIsKey ? blackboard.GetBool(_rightKey) : _rightBool;
        private long ReadRightInt64(AbilityKit.BehaviorTree.Blackboard.Blackboard blackboard) => _rightIsKey ? blackboard.GetInt64(_rightKey) : _rightInt64;
        private long ReadRightFixedRaw(AbilityKit.BehaviorTree.Blackboard.Blackboard blackboard)
            => _rightIsKey ? blackboard.GetFixed64(_rightKey).RawValue : _rightFixed64Raw;
        private string ReadRightString(AbilityKit.BehaviorTree.Blackboard.Blackboard blackboard) => _rightIsKey ? blackboard.GetString(_rightKey) : _rightString;

        private bool Compare(long left, long right) => _op switch
        {
            0 => left == right,
            1 => left != right,
            2 => left < right,
            3 => left <= right,
            4 => left > right,
            _ => left >= right,
        };

        private bool Compare(bool left, bool right) => _op == 0 ? left == right : left != right;

        private bool CompareOrdinal(string left, string right) => _op == 0
            ? string.Equals(left, right, StringComparison.Ordinal)
            : !string.Equals(left, right, StringComparison.Ordinal);
    }
}
