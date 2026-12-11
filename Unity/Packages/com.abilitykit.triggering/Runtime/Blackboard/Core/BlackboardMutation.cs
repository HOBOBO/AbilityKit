using System;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 按目标类型和权限校验动作输出，再访问底层黑板；不同于直接写入字典槽。
    /// </summary>
    public static class BlackboardMutation
    {
        /// <summary>
        /// 按动作实参值类型分派写入，拒绝不能作为输出值的引用种类。
        /// </summary>
        public static bool TrySetValue(
            IBlackboardResolver resolver,
            in BlackboardWriteTarget target,
            in ActionArgValue value,
            out string error)
        {
            switch (value.Kind)
            {
                case ActionArgKind.NumericValue:
                    if (value.Ref.Kind != ENumericValueRefKind.Const)
                    {
                        error = "Typed Blackboard writes require a resolved numeric value.";
                        return false;
                    }
                    return TrySetNumeric(resolver, in target, value.Ref.ConstValue, out error);
                case ActionArgKind.BooleanValue:
                    return TrySetBool(resolver, in target, value.BooleanValue, out error);
                case ActionArgKind.StringValue:
                    return TrySetString(resolver, in target, value.StringValue, out error);
                default:
                    error = $"Action argument kind {value.Kind} is not a writable Blackboard value.";
                    return false;
            }
        }

        /// <summary>
        /// 校验可写的布尔目标后写入，不把数值目标隐式转换为布尔目标。
        /// </summary>
        public static bool TrySetBool(
            IBlackboardResolver resolver,
            in BlackboardWriteTarget target,
            bool value,
            out string error)
        {
            if (!TryResolveWritable(resolver, in target, BlackboardKeyType.Bool, out var board, out error))
                return false;
            board.SetBool(target.KeyId, value);
            error = null;
            return true;
        }

        /// <summary>
        /// 校验可写的字符串目标后写入，不将非字符串格式化为文本。
        /// </summary>
        public static bool TrySetString(
            IBlackboardResolver resolver,
            in BlackboardWriteTarget target,
            string value,
            out string error)
        {
            if (!TryResolveWritable(resolver, in target, BlackboardKeyType.String, out var board, out error))
                return false;
            board.SetString(target.KeyId, value ?? string.Empty);
            error = null;
            return true;
        }

        /// <summary>
        /// 校验可写数值目标，将输入转换到目标声明类型；失败时返回诊断。
        /// </summary>
        public static bool TrySetNumeric(
            IBlackboardResolver resolver,
            in BlackboardWriteTarget target,
            double value,
            out string error)
        {
            if (!TryResolveWritable(resolver, in target, target.KeyType, out var board, out error))
                return false;

            if (target.KeyType != BlackboardKeyType.Int && target.KeyType != BlackboardKeyType.Float && target.KeyType != BlackboardKeyType.Double)
            {
                error = $"Blackboard key type {target.KeyType} is not numeric.";
                return false;
            }

            if (!((IBlackboardSchema)board).TryGetKeySchema(target.KeyId, out var schema))
            {
                error = $"Blackboard key schema was not found. boardId={target.BoardId} keyId={target.KeyId}.";
                return false;
            }

            switch (schema.Type)
            {
                case BlackboardKeyType.Int:
                    if (double.IsNaN(value) || double.IsInfinity(value) || value < int.MinValue || value > int.MaxValue)
                    {
                        error = $"Numeric value {value} cannot be represented as Int32.";
                        return false;
                    }
                    board.SetInt(target.KeyId, (int)Math.Round(value));
                    break;
                case BlackboardKeyType.Float:
                    if (double.IsNaN(value) || double.IsInfinity(value) || value < -float.MaxValue || value > float.MaxValue)
                    {
                        error = $"Numeric value {value} cannot be represented as Single.";
                        return false;
                    }
                    board.SetFloat(target.KeyId, (float)value);
                    break;
                case BlackboardKeyType.Double:
                    board.SetDouble(target.KeyId, value);
                    break;
                default:
                    error = $"Blackboard key type {schema.Type} is not numeric.";
                    return false;
            }

            error = null;
            return true;
        }

        /// <summary>
        /// 按目标读取当前数值并尝试写回加法结果；底层不提供并发原子性。
        /// </summary>
        public static bool TryAddNumeric(
            IBlackboardResolver resolver,
            in BlackboardWriteTarget target,
            double delta,
            out string error)
        {
            if (!TryResolveWritable(resolver, in target, target.KeyType, out var board, out error))
                return false;
            if (target.KeyType != BlackboardKeyType.Int && target.KeyType != BlackboardKeyType.Float && target.KeyType != BlackboardKeyType.Double)
            {
                error = $"Blackboard key type {target.KeyType} is not numeric.";
                return false;
            }
            if (!board.TryGetDouble(target.KeyId, out var current))
            {
                if (board is IDynamicBlackboardSchema)
                {
                    current = 0d;
                }
                else
                {
                    error = $"Blackboard key has no numeric value. boardId={target.BoardId} keyId={target.KeyId}.";
                    return false;
                }
            }

            return TrySetNumeric(resolver, in target, current + delta, out error);
        }

        private static bool TryResolveWritable(
            IBlackboardResolver resolver,
            in BlackboardWriteTarget target,
            BlackboardKeyType expectedType,
            out IBlackboard board,
            out string error)
        {
            board = null;
            if (resolver == null || !resolver.TryResolve(target.BoardId, out board) || board == null)
            {
                error = $"Blackboard was not found. boardId={target.BoardId}.";
                return false;
            }
            if (!(board is IBlackboardSchema schemaProvider))
            {
                error = $"Blackboard key schema was not found. boardId={target.BoardId} keyId={target.KeyId}.";
                return false;
            }
            if (!schemaProvider.TryGetKeySchema(target.KeyId, out var schema))
            {
                if (!(board is IDynamicBlackboardSchema dynamicSchema) ||
                    !dynamicSchema.TryDefineKey(target.KeyId, target.KeyType) ||
                    !schemaProvider.TryGetKeySchema(target.KeyId, out schema))
                {
                    error = $"Blackboard key schema was not found. boardId={target.BoardId} keyId={target.KeyId}.";
                    return false;
                }
            }
            if (!schema.CanWrite)
            {
                error = $"Blackboard key is read-only. boardId={target.BoardId} keyId={target.KeyId}.";
                return false;
            }
            if (schema.Type != expectedType || schema.Type != target.KeyType)
            {
                error = $"Blackboard target type mismatch. schema={schema.Type} target={target.KeyType} value={expectedType}.";
                return false;
            }
            error = null;
            return true;
        }
    }

    /// <summary>
    /// 为动作输出参数提供统一的黑板写回入口，复用声明、类型及权限检查。
    /// </summary>
    public static class TriggerActionOutput
    {
        /// <summary>
        /// 通过当前执行上下文的黑板解析器写入动作输出；不直接修改参数描述。
        /// </summary>
        public static bool TryWrite<TCtx>(
            in ExecCtx<TCtx> ctx,
            in BlackboardWriteTarget target,
            double value,
            out string error)
        {
            return BlackboardMutation.TrySetNumeric(ctx.Blackboards, in target, value, out error);
        }

        /// <summary>
        /// 通过当前执行上下文的黑板解析器写入动作输出；不直接修改参数描述。
        /// </summary>
        public static bool TryWrite<TCtx>(
            in ExecCtx<TCtx> ctx,
            in BlackboardWriteTarget target,
            bool value,
            out string error)
        {
            return BlackboardMutation.TrySetBool(ctx.Blackboards, in target, value, out error);
        }

        /// <summary>
        /// 通过当前执行上下文的黑板解析器写入动作输出；不直接修改参数描述。
        /// </summary>
        public static bool TryWrite<TCtx>(
            in ExecCtx<TCtx> ctx,
            in BlackboardWriteTarget target,
            string value,
            out string error)
        {
            return BlackboardMutation.TrySetString(ctx.Blackboards, in target, value, out error);
        }
    }
}
