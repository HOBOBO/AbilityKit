using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 描述多类型黑板写入动作的必填目标和值参数。
    /// </summary>
    public sealed class SetBlackboardVariableSchema : MobaPlanActionSchemaBase<SetBlackboardVariableArgs>
    {
        /// <summary>
        /// 供动作注册和解析复用的无状态 Schema 实例。
        /// </summary>
        public static readonly SetBlackboardVariableSchema Instance = new SetBlackboardVariableSchema();
        protected override string ActionName => "set_var";

        /// <summary>
        /// 先读取写入目标，再读取数值、布尔或字符串参数；黑板值引用由调用方物化。
        /// </summary>
        public override SetBlackboardVariableArgs ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            var target = ReadRequiredBlackboardWriteTarget(namedArgs);
            if (!TryReadTypedValue(namedArgs, "value", out var value))
                throw new InvalidOperationException("set_var requires a numeric, Boolean, or String value.");
            return new SetBlackboardVariableArgs(in target, in value);
        }

        /// <summary>
        /// 按目标、值的顺序检查参数种类，不读取黑板或执行写入。
        /// </summary>
        public override bool TryValidateArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            if (!TryValidateBlackboardWriteTarget(args, out error)) return false;
            foreach (var pair in args)
            {
                if (!string.Equals(pair.Key, "value", StringComparison.OrdinalIgnoreCase)) continue;
                if (pair.Value.Kind == ActionArgKind.NumericValue ||
                    pair.Value.Kind == ActionArgKind.BooleanValue ||
                    pair.Value.Kind == ActionArgKind.StringValue)
                {
                    error = null;
                    return true;
                }
                error = "set_var value must be numeric, Boolean, or String.";
                return false;
            }
            error = "set_var is missing required parameter 'value'.";
            return false;
        }

        private static bool TryReadTypedValue(
            Dictionary<string, ActionArgValue> namedArgs,
            string name,
            out ActionArgValue value)
        {
            value = default;
            if (namedArgs == null) return false;
            foreach (var pair in namedArgs)
            {
                if (!string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (pair.Value.Kind != ActionArgKind.NumericValue &&
                    pair.Value.Kind != ActionArgKind.BooleanValue &&
                    pair.Value.Kind != ActionArgKind.StringValue) return false;
                value = pair.Value;
                return true;
            }
            return false;
        }
    }
}
