using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Registry;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 区分执行期求值、直接字面值与黑板写入位置。
    /// </summary>
    public enum ActionArgKind
    {
        /// <summary>
        /// 由数值引用求值后传入动作。
        /// </summary>
        NumericValue = 0,
        /// <summary>
        /// 保留黑板写入地址，不能当作读值。
        /// </summary>
        BlackboardTarget = 1,
        /// <summary>
        /// 直接传入布尔字面值。
        /// </summary>
        BooleanValue = 2,
        /// <summary>
        /// 直接传入字符串字面值。
        /// </summary>
        StringValue = 3,
        /// <summary>
        /// 按声明类型读取黑板值，再把值交给动作。
        /// </summary>
        BlackboardValue = 4
    }

    /// <summary>
    /// 黑板只读参数的板、键和预期类型，不持有已解析的值。
    /// </summary>
    public readonly struct BlackboardValueRef : IEquatable<BlackboardValueRef>
    {
        /// <summary>
        /// 用于解析黑板实例的板标识。
        /// </summary>
        public readonly int BoardId;
        /// <summary>
        /// 用于定位板内槽的键标识。
        /// </summary>
        public readonly int KeyId;
        /// <summary>
        /// 用于校验读取或写入的目标声明类型。
        /// </summary>
        public readonly BlackboardKeyType KeyType;

        /// <summary>
        /// 保存读取位置及预期类型，后续调用时才解析板和值。
        /// </summary>
        public BlackboardValueRef(int boardId, int keyId, BlackboardKeyType keyType)
        {
            BoardId = boardId;
            KeyId = keyId;
            KeyType = keyType;
        }

        /// <summary>
        /// 比较参数或目标的描述字段，不访问实际黑板值。
        /// </summary>
        public bool Equals(BlackboardValueRef other) =>
            BoardId == other.BoardId && KeyId == other.KeyId && KeyType == other.KeyType;

        /// <summary>
        /// 比较参数或目标的描述字段，不访问实际黑板值。
        /// </summary>
        public override bool Equals(object obj) => obj is BlackboardValueRef other && Equals(other);
        /// <summary>
        /// 基于描述中的比较字段生成哈希，不访问黑板。
        /// </summary>
        public override int GetHashCode() => unchecked((((BoardId * 397) ^ KeyId) * 397) ^ (int)KeyType);
        /// <summary>
        /// 返回参数或目标的诊断表示，不承诺可往返序列化。
        /// </summary>
        public override string ToString() => $"board={BoardId}, key={KeyId}, type={KeyType}";
    }

    /// <summary>
    /// 动作输出指向的黑板位置与目标声明，不在构造时写入。
    /// </summary>
    public readonly struct BlackboardWriteTarget : IEquatable<BlackboardWriteTarget>
    {
        /// <summary>
        /// 用于解析黑板实例的板标识。
        /// </summary>
        public readonly int BoardId;
        /// <summary>
        /// 用于定位板内槽的键标识。
        /// </summary>
        public readonly int KeyId;
        /// <summary>
        /// 用于校验读取或写入的目标声明类型。
        /// </summary>
        public readonly BlackboardKeyType KeyType;
        /// <summary>
        /// 随写入位置传递的范围描述，并参与目标比较。
        /// </summary>
        public readonly string Scope;

        /// <summary>
        /// 保存写入位置、类型和作用域，后续调用时才校验目标。
        /// </summary>
        public BlackboardWriteTarget(int boardId, int keyId, BlackboardKeyType keyType, string scope)
        {
            BoardId = boardId;
            KeyId = keyId;
            KeyType = keyType;
            Scope = scope ?? string.Empty;
        }

        /// <summary>
        /// 比较参数或目标的描述字段，不访问实际黑板值。
        /// </summary>
        public bool Equals(BlackboardWriteTarget other) =>
            BoardId == other.BoardId && KeyId == other.KeyId && KeyType == other.KeyType && Scope == other.Scope;

        /// <summary>
        /// 比较参数或目标的描述字段，不访问实际黑板值。
        /// </summary>
        public override bool Equals(object obj) => obj is BlackboardWriteTarget other && Equals(other);
        /// <summary>
        /// 基于描述中的比较字段生成哈希，不访问黑板。
        /// </summary>
        public override int GetHashCode() => unchecked(
            (((((BoardId * 397) ^ KeyId) * 397) ^ (int)KeyType) * 397) ^
            (Scope != null ? Scope.GetHashCode() : 0));
        /// <summary>
        /// 返回参数或目标的诊断表示，不承诺可往返序列化。
        /// </summary>
        public override string ToString() => $"board={BoardId}, key={KeyId}, type={KeyType}, scope={Scope}";
    }

    /// <summary>
    /// Action 调用中的单个具名参数值
    /// </summary>
    public readonly struct ActionArgValue : IEquatable<ActionArgValue>
    {
        /// <summary>
        /// 决定本参数使用哪个值槽或引用槽。
        /// </summary>
        public readonly ActionArgKind Kind;

        /// <summary>
        /// 参数的值引用（常量、黑板、Payload 等）
        /// </summary>
        public readonly NumericValueRef Ref;

        /// <summary>
        /// 写入目标类别下读取的目标位置，不是参数值。
        /// </summary>
        public readonly BlackboardWriteTarget BlackboardTarget;
        /// <summary>
        /// 用于执行期读值的黑板位置和预期类型。
        /// </summary>
        public readonly BlackboardValueRef BlackboardValue;
        /// <summary>
        /// 布尔类别下向动作传递的值。
        /// </summary>
        public readonly bool BooleanValue;
        /// <summary>
        /// 字符串类别下向动作传递的文本。
        /// </summary>
        public readonly string StringValue;

        /// <summary>
        /// 参数名（用于调试信息和 Schema 匹配）
        /// </summary>
        public readonly string Name;

        /// <summary>
        /// 用指定的名称和数值引用创建参数，不求值。
        /// </summary>
        public ActionArgValue(NumericValueRef @ref, string name)
        {
            Kind = ActionArgKind.NumericValue;
            Ref = @ref;
            BlackboardTarget = default;
            BlackboardValue = default;
            BooleanValue = false;
            StringValue = null;
            Name = name ?? string.Empty;
        }

        private ActionArgValue(in BlackboardWriteTarget target, string name)
        {
            Kind = ActionArgKind.BlackboardTarget;
            Ref = default;
            BlackboardTarget = target;
            BlackboardValue = default;
            BooleanValue = false;
            StringValue = null;
            Name = name ?? string.Empty;
        }

        private ActionArgValue(bool value, string name)
        {
            Kind = ActionArgKind.BooleanValue;
            Ref = default;
            BlackboardTarget = default;
            BlackboardValue = default;
            BooleanValue = value;
            StringValue = null;
            Name = name ?? string.Empty;
        }

        private ActionArgValue(string value, string name)
        {
            Kind = ActionArgKind.StringValue;
            Ref = default;
            BlackboardTarget = default;
            BlackboardValue = default;
            BooleanValue = false;
            StringValue = value ?? string.Empty;
            Name = name ?? string.Empty;
        }

        private ActionArgValue(in BlackboardValueRef value, string name)
        {
            Kind = ActionArgKind.BlackboardValue;
            Ref = default;
            BlackboardTarget = default;
            BlackboardValue = value;
            BooleanValue = false;
            StringValue = null;
            Name = name ?? string.Empty;
        }

        /// <summary>
        /// 封装待执行期求值的数值引用。
        /// </summary>
        public static ActionArgValue Of(NumericValueRef @ref, string name)
            => new ActionArgValue(@ref, name);

        /// <summary>
        /// 将双精度值封装为常量参数。
        /// </summary>
        public static ActionArgValue OfConst(double value, string name)
            => new ActionArgValue(NumericValueRef.Const(value), name);

        /// <summary>
        /// 封装写入位置参数，不读取黑板当前值。
        /// </summary>
        public static ActionArgValue OfBlackboardTarget(in BlackboardWriteTarget target, string name)
            => new ActionArgValue(in target, name);

        /// <summary>
        /// 封装黑板读值引用，不创建黑板。
        /// </summary>
        public static ActionArgValue OfBlackboardValue(in BlackboardValueRef value, string name)
            => new ActionArgValue(in value, name);

        /// <summary>
        /// 封装布尔实参，不转换为数值。
        /// </summary>
        public static ActionArgValue OfBool(bool value, string name)
            => new ActionArgValue(value, name);

        /// <summary>
        /// 封装字符串实参，不解析文本。
        /// </summary>
        public static ActionArgValue OfString(string value, string name)
            => new ActionArgValue(value, name);

        /// <summary>
        /// 比较参数或目标的描述字段，不访问实际黑板值。
        /// </summary>
        public bool Equals(ActionArgValue other) =>
            Kind == other.Kind && Ref.Equals(other.Ref) && BlackboardTarget.Equals(other.BlackboardTarget) &&
            BlackboardValue.Equals(other.BlackboardValue) &&
            BooleanValue == other.BooleanValue && StringValue == other.StringValue && Name == other.Name;
        /// <summary>
        /// 比较参数或目标的描述字段，不访问实际黑板值。
        /// </summary>
        public override bool Equals(object obj) => obj is ActionArgValue other && Equals(other);
        /// <summary>
        /// 基于描述中的比较字段生成哈希，不访问黑板。
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Kind;
                hash = (hash * 397) ^ Ref.GetHashCode();
                hash = (hash * 397) ^ BlackboardTarget.GetHashCode();
                hash = (hash * 397) ^ BlackboardValue.GetHashCode();
                hash = (hash * 397) ^ (BooleanValue ? 1 : 0);
                hash = (hash * 397) ^ (StringValue != null ? StringValue.GetHashCode() : 0);
                return (hash * 397) ^ (Name != null ? Name.GetHashCode() : 0);
            }
        }
        /// <summary>
        /// 返回参数或目标的诊断表示，不承诺可往返序列化。
        /// </summary>
        public override string ToString() => Kind == ActionArgKind.BlackboardTarget
            ? $"[{Name}]=>{BlackboardTarget}"
            : Kind == ActionArgKind.BlackboardValue
                ? $"[{Name}]<={BlackboardValue}"
            : Kind == ActionArgKind.BooleanValue
                ? $"[{Name}]={BooleanValue}"
                : Kind == ActionArgKind.StringValue
                    ? $"[{Name}]='{StringValue}'"
                    : $"[{Name}]={Ref}";
    }

    /// <summary>
    /// Action 参数 Schema 接口
    /// 每个 Action 模块实现此接口，定义自己的参数结构体和解析逻辑
    /// TActionArgs: 该 Action 的强类型参数结构体
    /// TCtx: 执行上下文类型
    /// </summary>
    public interface IActionSchema<TActionArgs, TCtx>
    {
        /// <summary>
        /// 该 Schema 对应的 Action ID
        /// </summary>
        ActionId ActionId { get; }

        /// <summary>
        /// 参数结构体的运行时类型
        /// </summary>
        Type ArgsType { get; }

        /// <summary>
        /// 将具名参数字典解析为强类型结构体对象
        /// </summary>
        /// <param name="namedArgs">参数字典，key 为参数名（如 "damage_value"）</param>
        /// <param name="ctx">执行上下文，用于解析变量引用</param>
        /// <returns>强类型参数结构体实例</returns>
        TActionArgs ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<TCtx> ctx);

        /// <summary>
        /// 验证参数是否合法（必填项、类型范围等）
        /// </summary>
        /// <param name="args">参数字典</param>
        /// <param name="error">错误信息（验证失败时输出）</param>
        /// <returns>验证是否通过</returns>
        bool TryValidateArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error);
    }

    /// <summary>
    /// 将当前触发载荷提供给支持上下文的动作参数解析器。
    /// </summary>
    public readonly struct TriggerActionParseContext
    {
        /// <summary>
        /// 保存当前事件载荷的对象引用，可不存在。
        /// </summary>
        public TriggerActionParseContext(object triggerArgs)
        {
            TriggerArgs = triggerArgs;
        }

        /// <summary>
        /// 当前触发载荷对象，不是动作解析后的参数。
        /// </summary>
        public object TriggerArgs { get; }
        /// <summary>
        /// 判断是否有非空事件载荷可供参数解析。
        /// </summary>
        public bool HasTriggerArgs => TriggerArgs != null;
    }

    /// <summary>
    /// 允许类型化 Schema 在解析参数时读取本次触发上下文。
    /// </summary>
    public interface ITriggerActionParseContextAwareSchema<TActionArgs, TCtx> : IActionSchema<TActionArgs, TCtx>
    {
        /// <summary>
        /// 使用传入的实参及上下文生成动作签名所需的参数对象。
        /// </summary>
        TActionArgs ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<TCtx> ctx, in TriggerActionParseContext parseContext);
    }

    /// <summary>
    /// 允许类型化 Schema 在解析参数时直接接收触发器载荷。
    /// </summary>
    public interface ITriggerArgsAwareActionSchema<TActionArgs, TCtx> : IActionSchema<TActionArgs, TCtx>
    {
        /// <summary>
        /// 使用传入的实参及上下文生成动作签名所需的参数对象。
        /// </summary>
        TActionArgs ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<TCtx> ctx, object triggerArgs);
    }

    /// <summary>
    /// 非泛型 IActionSchema 基接口（用于注册表存储）
    /// </summary>
    public interface IActionSchema
    {
        /// <summary>
        /// 与此参数 Schema 对应的动作注册标识。
        /// </summary>
        ActionId ActionId { get; }
        /// <summary>
        /// 解析后动作参数对象的声明类型。
        /// </summary>
        Type ArgsType { get; }
        /// <summary>
        /// 使用传入的实参及上下文生成动作签名所需的参数对象。
        /// </summary>
        object ParseArgs(Dictionary<string, ActionArgValue> namedArgs, object ctx);
        /// <summary>
        /// 预检实参是否满足 Schema；用诊断描述拒绝原因，不执行动作。
        /// </summary>
        bool TryValidateArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error);
    }

    /// <summary>
    /// Plan Action 模块注册接口
    /// 所有 PlanAction Module（无论位置参数版还是具名参数版）都需要实现此接口
    /// </summary>
    public interface IPlanActionModule
    {
        /// <summary>
        /// 将模块提供的执行委托及参数解析规则装配到注册表。
        /// </summary>
        void Register(ActionRegistry actions, IWorldResolver services);
    }
}
