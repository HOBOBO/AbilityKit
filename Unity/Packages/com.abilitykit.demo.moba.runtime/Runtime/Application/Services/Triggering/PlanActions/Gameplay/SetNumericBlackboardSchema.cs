using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public sealed class SetNumericBlackboardSchema : MobaPlanActionSchemaBase<SetNumericBlackboardArgs>
    {
        public static readonly SetNumericBlackboardSchema Instance = new SetNumericBlackboardSchema();
        protected override string ActionName => "set_num_var";

        /// <summary>
        /// 解析要设置的目标和双精度数值，拒绝缺失或无效参数。
        /// </summary>
        public override SetNumericBlackboardArgs ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            var (target, value) = ReadNumericBlackboardWriteArgs(namedArgs, ctx);
            return new SetNumericBlackboardArgs(in target, value);
        }

        /// <summary>
        /// 校验设置动作的目标和数值类型，不求值数值引用。
        /// </summary>
        public override bool TryValidateArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            return TryValidateNumericBlackboardWriteArgs(args, out error);
        }
    }
}
