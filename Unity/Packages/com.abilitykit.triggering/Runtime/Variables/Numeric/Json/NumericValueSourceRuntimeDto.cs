using System;

namespace AbilityKit.Triggering.Variables.Numeric.Json
{
    /// <summary>
    /// 数值来源的可序列化描述，不携带已绑定解析器。
    /// </summary>
    [Serializable]
    public sealed class NumericValueSourceRuntimeDto
    {
        /// <summary>
        /// 读取时用于解释其他字段的来源类别文本。
        /// </summary>
        public string Kind;
        /// <summary>
        /// 常量类别使用的数值字段。
        /// </summary>
        public double ConstValue;
        /// <summary>
        /// 变量类别指定的数值域。
        /// </summary>
        public string DomainId;
        /// <summary>
        /// 变量类别指定的域内键。
        /// </summary>
        public string Key;
        /// <summary>
        /// 表达式类别携带的待求值原文。
        /// </summary>
        public string Expr;
    }

    /// <summary>
    /// 在序列化描述和运行时值来源之间转换，不求值。
    /// </summary>
    public static class NumericValueSourceRuntimeDtoBuilder
    {
        /// <summary>
        /// 按描述类别构造常量、变量或表达式来源；无法识别时返回 false。
        /// </summary>
        public static bool TryBuild(NumericValueSourceRuntimeDto dto, out NumericValueSourceRuntime value)
        {
            value = default;
            if (dto == null) return false;

            if (!Enum.TryParse<ENumericValueSourceKind>(dto.Kind, ignoreCase: true, out var kind))
            {
                return false;
            }

            switch (kind)
            {
                case ENumericValueSourceKind.Const:
                    value = NumericValueSourceRuntime.Const(dto.ConstValue);
                    return true;

                case ENumericValueSourceKind.Var:
                    if (string.IsNullOrEmpty(dto.DomainId) || string.IsNullOrEmpty(dto.Key)) return false;
                    value = NumericValueSourceRuntime.Var(dto.DomainId, dto.Key);
                    return true;

                case ENumericValueSourceKind.Expr:
                    if (string.IsNullOrEmpty(dto.Expr)) return false;
                    value = NumericValueSourceRuntime.ExprText(dto.Expr);
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// 将来源类别和相应数据写入新描述对象。
        /// </summary>
        public static NumericValueSourceRuntimeDto ToDto(in NumericValueSourceRuntime value)
        {
            var dto = new NumericValueSourceRuntimeDto();
            dto.Kind = value.Kind.ToString();
            switch (value.Kind)
            {
                case ENumericValueSourceKind.Const:
                    dto.ConstValue = value.ConstValue;
                    break;

                case ENumericValueSourceKind.Var:
                    dto.DomainId = value.VarRef.DomainId;
                    dto.Key = value.VarRef.Key;
                    break;

                case ENumericValueSourceKind.Expr:
                    dto.Expr = value.Expr;
                    break;
            }

            return dto;
        }
    }
}
