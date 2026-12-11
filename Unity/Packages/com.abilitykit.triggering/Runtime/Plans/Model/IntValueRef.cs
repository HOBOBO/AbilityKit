using System;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 选择数值引用需要的来源字段及解析服务。
    /// </summary>
    public enum ENumericValueRefKind : byte
    {
        /// <summary>
        /// 直接使用数值，不查找外部来源。
        /// </summary>
        Const = 0,
        /// <summary>
        /// 从板标识和键标识确定的黑板读取。
        /// </summary>
        Blackboard = 1,
        /// <summary>
        /// 通过事件载荷访问器读取字段。
        /// </summary>
        PayloadField = 2,
        /// <summary>
        /// 按域标识和局部键解析变量。
        /// </summary>
        Var = 3,
        /// <summary>
        /// 解释数值表达式源码。
        /// </summary>
        Expr = 4,
    }

    /// <summary>
    /// 不可变的数值来源描述；可组合回退、变换和诊断信息，本身不持有运行时数据。
    /// </summary>
    public readonly struct NumericValueRef : IEquatable<NumericValueRef>
    {
        /// <summary>
        /// 选择解析路径及需要读取的来源字段。
        /// </summary>
        public readonly ENumericValueRefKind Kind;
        /// <summary>
        /// 常量路径使用的原始数值。
        /// </summary>
        public readonly double ConstValue;
        /// <summary>
        /// 黑板路径使用的板标识。
        /// </summary>
        public readonly int BoardId;
        /// <summary>
        /// 黑板路径使用的键标识。
        /// </summary>
        public readonly int KeyId;
        /// <summary>
        /// 载荷路径用于定位字段的标识。
        /// </summary>
        public readonly int FieldId;
        /// <summary>
        /// 变量路径用于查找解析服务的域标识。
        /// </summary>
        public readonly string DomainId;
        /// <summary>
        /// 交给变量域解释的局部键。
        /// </summary>
        public readonly string Key;
        /// <summary>
        /// 在表达式路径编译或求值的源码。
        /// </summary>
        public readonly string ExprText;
        /// <summary>
        /// 声明来源是否必须解析成功；错误与回退的选择由求值路径解释。
        /// </summary>
        public readonly bool Required;
        /// <summary>
        /// 指示是否配置了可区分于默认数字槽的回退值。
        /// </summary>
        public readonly bool HasFallback;
        /// <summary>
        /// 允许回退时使用的数值候选。
        /// </summary>
        public readonly double FallbackValue;
        /// <summary>
        /// 是否启用结果下界。
        /// </summary>
        public readonly bool HasMin;
        /// <summary>
        /// 启用下界时用于限制结果的值。
        /// </summary>
        public readonly double MinValue;
        /// <summary>
        /// 是否启用结果上界。
        /// </summary>
        public readonly bool HasMax;
        /// <summary>
        /// 启用上界时用于限制结果的值。
        /// </summary>
        public readonly double MaxValue;
        /// <summary>
        /// 是否显式应用乘法系数。
        /// </summary>
        public readonly bool HasScale;
        /// <summary>
        /// 启用缩放时使用的乘法系数。
        /// </summary>
        public readonly double Scale;
        /// <summary>
        /// 参与求值后数值变换的加法偏移。
        /// </summary>
        public readonly double Offset;
        /// <summary>
        /// 用于标明引用含义的可选诊断标记。
        /// </summary>
        public readonly string Label;
        /// <summary>
        /// 随引用传递的可选作用域标记。
        /// </summary>
        public readonly string Scope;

        private NumericValueRef(
            ENumericValueRefKind kind,
            double constValue,
            int boardId,
            int keyId,
            int fieldId,
            string domainId,
            string key,
            string exprText,
            bool required,
            bool hasFallback,
            double fallbackValue,
            bool hasMin,
            double minValue,
            bool hasMax,
            double maxValue,
            bool hasScale,
            double scale,
            double offset,
            string label,
            string scope)
        {
            Kind = kind;
            ConstValue = constValue;
            BoardId = boardId;
            KeyId = keyId;
            FieldId = fieldId;
            DomainId = domainId;
            Key = key;
            ExprText = exprText;
            Required = required;
            HasFallback = hasFallback;
            FallbackValue = fallbackValue;
            HasMin = hasMin;
            MinValue = minValue;
            HasMax = hasMax;
            MaxValue = maxValue;
            HasScale = hasScale;
            Scale = scale;
            Offset = offset;
            Label = label;
            Scope = scope;
        }

        /// <summary>
        /// 构造固定值引用，不附加回退或限制。
        /// </summary>
        public static NumericValueRef Const(double value) => new NumericValueRef(ENumericValueRefKind.Const, value, 0, 0, 0, null, null, null, false, false, 0d, false, 0d, false, 0d, false, 1d, 0d, null, null);
        /// <summary>
        /// 构造黑板键引用；不在此处定位黑板实例或校验键。
        /// </summary>
        public static NumericValueRef Blackboard(int boardId, int keyId) => new NumericValueRef(ENumericValueRefKind.Blackboard, 0d, boardId, keyId, 0, null, null, null, false, false, 0d, false, 0d, false, 0d, false, 1d, 0d, null, null);
        /// <summary>
        /// 构造事件字段引用，执行时才查找对应访问器。
        /// </summary>
        public static NumericValueRef PayloadField(int fieldId) => new NumericValueRef(ENumericValueRefKind.PayloadField, 0d, 0, 0, fieldId, null, null, null, false, false, 0d, false, 0d, false, 0d, false, 1d, 0d, null, null);
        /// <summary>
        /// 构造变量域与键的引用，不绑定域实例。
        /// </summary>
        public static NumericValueRef Var(string domainId, string key) => new NumericValueRef(ENumericValueRefKind.Var, 0d, 0, 0, 0, domainId, key, null, false, false, 0d, false, 0d, false, 0d, false, 1d, 0d, null, null);
        /// <summary>
        /// 保存待执行的表达式文本，不提前编译。
        /// </summary>
        public static NumericValueRef Expr(string exprText) => new NumericValueRef(ENumericValueRefKind.Expr, 0d, 0, 0, 0, null, null, exprText, false, false, 0d, false, 0d, false, 0d, false, 1d, 0d, null, null);

        /// <summary>
        /// 返回修改必需标志的副本，保留其他选项。
        /// </summary>
        public NumericValueRef AsRequired(bool required = true) => Copy(required: required);
        /// <summary>
        /// 返回设置了失败回退数值的副本。
        /// </summary>
        public NumericValueRef WithFallback(double value) => Copy(hasFallback: true, fallbackValue: value);
        /// <summary>
        /// 返回移除回退选项的副本。
        /// </summary>
        public NumericValueRef WithoutFallback() => Copy(hasFallback: false, fallbackValue: 0d);
        /// <summary>
        /// 返回启用下界的副本，不修改原引用。
        /// </summary>
        public NumericValueRef WithMin(double minValue) => Copy(hasMin: true, minValue: minValue);
        /// <summary>
        /// 返回启用上界的副本，不修改原引用。
        /// </summary>
        public NumericValueRef WithMax(double maxValue) => Copy(hasMax: true, maxValue: maxValue);
        /// <summary>
        /// 在副本中同时启用上下界，不在构造时调整来源值。
        /// </summary>
        public NumericValueRef WithClamp(double minValue, double maxValue) => Copy(hasMin: true, minValue: minValue, hasMax: true, maxValue: maxValue);
        /// <summary>
        /// 返回使用指定乘法系数的副本。
        /// </summary>
        public NumericValueRef WithScale(double scale) => Copy(hasScale: true, scale: scale);
        /// <summary>
        /// 返回修改加法偏移的副本。
        /// </summary>
        public NumericValueRef WithOffset(double offset) => Copy(offset: offset);
        /// <summary>
        /// 返回附带诊断标签的副本。
        /// </summary>
        public NumericValueRef WithLabel(string label) => Copy(label: label);
        /// <summary>
        /// 返回附带作用域标记的副本。
        /// </summary>
        public NumericValueRef WithScope(string scope) => Copy(scope: scope);

        private NumericValueRef Copy(
            bool? required = null,
            bool? hasFallback = null,
            double? fallbackValue = null,
            bool? hasMin = null,
            double? minValue = null,
            bool? hasMax = null,
            double? maxValue = null,
            bool? hasScale = null,
            double? scale = null,
            double? offset = null,
            string label = null,
            string scope = null)
        {
            return new NumericValueRef(
                Kind,
                ConstValue,
                BoardId,
                KeyId,
                FieldId,
                DomainId,
                Key,
                ExprText,
                required ?? Required,
                hasFallback ?? HasFallback,
                fallbackValue ?? FallbackValue,
                hasMin ?? HasMin,
                minValue ?? MinValue,
                hasMax ?? HasMax,
                maxValue ?? MaxValue,
                hasScale ?? HasScale,
                scale ?? Scale,
                offset ?? Offset,
                label ?? Label,
                scope ?? Scope);
        }

        /// <summary>
        /// 比较来源、回退、变换及诊断字段，而不是比较求值结果。
        /// </summary>
        public bool Equals(NumericValueRef other)
        {
            return Kind == other.Kind
                   && ConstValue == other.ConstValue
                   && BoardId == other.BoardId
                   && KeyId == other.KeyId
                   && FieldId == other.FieldId
                   && Required == other.Required
                   && HasFallback == other.HasFallback
                   && FallbackValue == other.FallbackValue
                   && HasMin == other.HasMin
                   && MinValue == other.MinValue
                   && HasMax == other.HasMax
                   && MaxValue == other.MaxValue
                   && HasScale == other.HasScale
                   && Scale == other.Scale
                   && Offset == other.Offset
                   && string.Equals(DomainId, other.DomainId, StringComparison.Ordinal)
                   && string.Equals(Key, other.Key, StringComparison.Ordinal)
                   && string.Equals(ExprText, other.ExprText, StringComparison.Ordinal)
                   && string.Equals(Label, other.Label, StringComparison.Ordinal)
                   && string.Equals(Scope, other.Scope, StringComparison.Ordinal);
        }

        /// <summary>
        /// 比较来源、回退、变换及诊断字段，而不是比较求值结果。
        /// </summary>
        public override bool Equals(object obj) => obj is NumericValueRef other && Equals(other);
        /// <summary>
        /// 按引用的描述字段计算哈希，不读取来源值。
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                var h = (int)Kind;
                h = (h * 397) ^ ConstValue.GetHashCode();
                h = (h * 397) ^ BoardId;
                h = (h * 397) ^ KeyId;
                h = (h * 397) ^ FieldId;
                h = (h * 397) ^ Required.GetHashCode();
                h = (h * 397) ^ HasFallback.GetHashCode();
                h = (h * 397) ^ FallbackValue.GetHashCode();
                h = (h * 397) ^ HasMin.GetHashCode();
                h = (h * 397) ^ MinValue.GetHashCode();
                h = (h * 397) ^ HasMax.GetHashCode();
                h = (h * 397) ^ MaxValue.GetHashCode();
                h = (h * 397) ^ HasScale.GetHashCode();
                h = (h * 397) ^ Scale.GetHashCode();
                h = (h * 397) ^ Offset.GetHashCode();
                h = (h * 397) ^ (DomainId != null ? DomainId.GetHashCode() : 0);
                h = (h * 397) ^ (Key != null ? Key.GetHashCode() : 0);
                h = (h * 397) ^ (ExprText != null ? ExprText.GetHashCode() : 0);
                h = (h * 397) ^ (Label != null ? Label.GetHashCode() : 0);
                h = (h * 397) ^ (Scope != null ? Scope.GetHashCode() : 0);
                return h;
            }
        }
    }
}
