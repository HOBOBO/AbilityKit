using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public sealed class AddNumericBlackboardSchema : MobaPlanActionSchemaBase<AddNumericBlackboardArgs>
    {
        public static readonly AddNumericBlackboardSchema Instance = new AddNumericBlackboardSchema();
        protected override string ActionName => "add_num_var";

        /// <summary>
        /// 解析要累加的目标和双精度增量，拒绝缺失或无效参数。
        /// </summary>
        public override AddNumericBlackboardArgs ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            var (target, value) = ReadNumericBlackboardWriteArgs(namedArgs, ctx);
            return new AddNumericBlackboardArgs(in target, value);
        }

        /// <summary>
        /// 校验累加动作的目标和数值类型，不求值数值引用。
        /// </summary>
        public override bool TryValidateArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            return TryValidateNumericBlackboardWriteArgs(args, out error);
        }
    }
}
