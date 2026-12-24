#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 同线程同步调用的具名参数暂存区。嵌套调用独占各自的字典，超大映射不留存。
    /// </summary>
    internal readonly struct NamedArgsLease : IDisposable
    {
        private const int MaxArguments = 32;
        private const int MaxRetained = 8;
        [ThreadStatic] private static Stack<NamedArgsDict>? _available;
        private readonly bool _borrowed;
        internal readonly NamedArgsDict? Args;

        internal NamedArgsLease(int count, bool borrow)
        {
            _borrowed = borrow && count > 0 && count <= MaxArguments;
            if (count == 0) Args = NamedArgsDict.Empty;
            else if (_borrowed && _available != null && _available.Count != 0) Args = _available.Pop();
            else Args = new NamedArgsDict(new Dictionary<string, ActionArgValue>(count));
        }

        /// <summary>
        /// 清除本次调用的键和值后再归还，异常路径也不保留部分求值结果。
        /// </summary>
        public void Dispose()
        {
            if (!_borrowed || Args == null) return;
            Args.InnerDict.Clear();
            var available = _available ??= new Stack<NamedArgsDict>(MaxRetained);
            if (available.Count < MaxRetained) available.Push(Args);
        }
    }

    /// <summary>
    /// PlannedTrigger 的参数解析辅助，统一处理具名参数、位置参数和 NumericValueRef 解析。
    /// </summary>
    internal static class PlannedTriggerArgumentResolver<TArgs, TCtx>
    {
        /// <summary>
        /// 执行时求值具名参数，再交给动作 Schema 解析；不把黑板写入目标误当成待读取的值。
        /// </summary>
        public static NamedArgsLease ResolveNamedArgs(in TArgs args, in ActionCallPlan call, in ExecCtx<TCtx> ctx, bool borrow)
        {
#if NET10_0_OR_GREATER
            using var profile = AbilityKit.Diagnostics.ThreadStage.Begin("trigger.action.namedArgs");
#endif
            var source = call.Arguments.NamedArgs;
            var lease = new NamedArgsLease(source?.Count ?? 0, borrow);
            try
            {
                if (source != null && source.Count != 0)
                    FillNamedArgs(in args, source, in ctx, lease.Args!.InnerDict);
                return lease;
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }

        private static void FillNamedArgs(in TArgs args, Dictionary<string, ActionArgValue> source,
            in ExecCtx<TCtx> ctx, Dictionary<string, ActionArgValue> resolvedArgs)
        {
            foreach (var pair in source)
            {
                var argument = pair.Value;
                /*
                 * 目标参数保留位置与类型供动作写入；只有值引用在调用前解析为快照式参数值。
                 */
                if (argument.Kind == ActionArgKind.BlackboardTarget)
                {
                    resolvedArgs[pair.Key] = argument;
                    continue;
                }

                if (argument.Kind == ActionArgKind.BlackboardValue)
                {
                    resolvedArgs[pair.Key] = ResolveBlackboardValue(in argument, in ctx);
                    continue;
                }

                if (argument.Kind == ActionArgKind.BooleanValue || argument.Kind == ActionArgKind.StringValue)
                {
                    resolvedArgs[pair.Key] = argument;
                    continue;
                }

                var numericRef = argument.Ref;
                var value = ResolveNumeric(in args, in numericRef, in ctx);
                resolvedArgs[pair.Key] = ActionArgValue.OfConst(value, argument.Name);
            }

        }

        private static ActionArgValue ResolveBlackboardValue(
            in ActionArgValue argument,
            in ExecCtx<TCtx> ctx)
        {
            var valueRef = argument.BlackboardValue;
            if (ctx.Blackboards == null ||
                !ctx.Blackboards.TryResolve(valueRef.BoardId, out var board) ||
                board == null)
                throw new InvalidOperationException(
                    $"Blackboard value board was not found. boardId={valueRef.BoardId} argument='{argument.Name}'.");

            if (!(board is IBlackboardSchema schema) ||
                !schema.TryGetKeySchema(valueRef.KeyId, out var keySchema) ||
                !keySchema.CanRead || keySchema.Type != valueRef.KeyType)
                throw new InvalidOperationException(
                    $"Blackboard value is not readable or its type changed. boardId={valueRef.BoardId} keyId={valueRef.KeyId} argument='{argument.Name}'.");

            switch (valueRef.KeyType)
            {
                case BlackboardKeyType.Int:
                case BlackboardKeyType.Float:
                case BlackboardKeyType.Double:
                    if (board.TryGetDouble(valueRef.KeyId, out var numeric))
                        return ActionArgValue.OfConst(numeric, argument.Name);
                    break;
                case BlackboardKeyType.Bool:
                    if (board.TryGetBool(valueRef.KeyId, out var boolean))
                        return ActionArgValue.OfBool(boolean, argument.Name);
                    break;
                case BlackboardKeyType.String:
                    if (board.TryGetString(valueRef.KeyId, out var text))
                        return ActionArgValue.OfString(text, argument.Name);
                    break;
            }

            throw new InvalidOperationException(
                $"Blackboard value was not found. boardId={valueRef.BoardId} keyId={valueRef.KeyId} argument='{argument.Name}'.");
        }

        /// <summary>
        /// 将单个位置参数封装为键为零的参数字典，供统一的动作委托使用。
        /// </summary>
        public static NamedArgsDict CreatePositionalArgs(double v0)
        {
            return new NamedArgsDict(new Dictionary<string, ActionArgValue>
            {
                ["0"] = ActionArgValue.OfConst(v0, "0")
            });
        }

        /// <summary>
        /// 以键零和键一保留两个位置参数的原顺序。
        /// </summary>
        public static NamedArgsDict CreatePositionalArgs(double v0, double v1)
        {
            return new NamedArgsDict(new Dictionary<string, ActionArgValue>
            {
                ["0"] = ActionArgValue.OfConst(v0, "0"),
                ["1"] = ActionArgValue.OfConst(v1, "1")
            });
        }

        /// <summary>
        /// 按当前载荷和上下文求值数值引用；无法解析时附带引用诊断抛出异常，不替换为零。
        /// </summary>
        public static double ResolveNumeric(in TArgs args, in NumericValueRef valueRef, in ExecCtx<TCtx> ctx)
        {
            if (ActionSchemaRegistry.TryResolveNumericRef(in valueRef, in args, in ctx, out var value))
            {
                return value;
            }

            throw new InvalidOperationException(FormatNumericResolveError(in valueRef, in ctx));
        }

        /// <summary>
        /// 仅为诊断补充函数名称；名称缺失时保留数字 ID。
        /// </summary>
        public static string FormatFunctionId(in ExecCtx<TCtx> ctx, FunctionId id)
        {
            var names = ctx.IdNames;
            if (names != null && names.TryGetFunctionName(id, out var name) && !string.IsNullOrEmpty(name))
            {
                return $"{id.Value}('{name}')";
            }

            return id.Value.ToString();
        }

        /// <summary>
        /// 仅为诊断补充动作名称；不以该名称查找动作委托。
        /// </summary>
        public static string FormatActionId(in ExecCtx<TCtx> ctx, ActionId id)
        {
            var names = ctx.IdNames;
            if (names != null && names.TryGetActionName(id, out var name) && !string.IsNullOrEmpty(name))
            {
                return $"{id.Value}('{name}')";
            }

            return id.Value.ToString();
        }

        private static string FormatNumericResolveError(in NumericValueRef valueRef, in ExecCtx<TCtx> ctx)
        {
            string message;
            switch (valueRef.Kind)
            {
                case ENumericValueRefKind.Blackboard:
                    message = $"Numeric blackboard value not found. boardId={FormatBoardId(in ctx, valueRef.BoardId)} keyId={FormatKeyId(in ctx, valueRef.KeyId)}";
                    break;
                case ENumericValueRefKind.PayloadField:
                    message = $"Numeric payload field not found. argsType={typeof(TArgs).Name} fieldId={FormatFieldId(in ctx, valueRef.FieldId)}";
                    break;
                case ENumericValueRefKind.Var:
                    message = $"Numeric var not found. domainId='{valueRef.DomainId}' key='{valueRef.Key}'";
                    break;
                case ENumericValueRefKind.Expr:
                    message = "Numeric expr evaluate failed: " + valueRef.ExprText;
                    break;
                default:
                    message = $"Unsupported NumericValueRef kind: {valueRef.Kind}";
                    break;
            }

            if (!string.IsNullOrEmpty(valueRef.Label)) message += $" label='{valueRef.Label}'";
            if (!string.IsNullOrEmpty(valueRef.Scope)) message += $" scope='{valueRef.Scope}'";
            if (valueRef.Required) message += " required=true";
            if (valueRef.HasFallback) message += $" fallback={valueRef.FallbackValue}";
            if (valueRef.HasScale) message += $" scale={valueRef.Scale}";
            if (valueRef.Offset != 0d) message += $" offset={valueRef.Offset}";
            if (valueRef.HasMin) message += $" min={valueRef.MinValue}";
            if (valueRef.HasMax) message += $" max={valueRef.MaxValue}";
            return message;
        }

        private static string FormatBoardId(in ExecCtx<TCtx> ctx, int id)
        {
            var names = ctx.IdNames;
            if (names != null && names.TryGetBoardName(id, out var name) && !string.IsNullOrEmpty(name))
            {
                return $"{id}('{name}')";
            }

            return id.ToString();
        }

        private static string FormatKeyId(in ExecCtx<TCtx> ctx, int id)
        {
            var names = ctx.IdNames;
            if (names != null && names.TryGetKeyName(id, out var name) && !string.IsNullOrEmpty(name))
            {
                return $"{id}('{name}')";
            }

            return id.ToString();
        }

        private static string FormatFieldId(in ExecCtx<TCtx> ctx, int id)
        {
            var names = ctx.IdNames;
            if (names != null && names.TryGetFieldName(id, out var name) && !string.IsNullOrEmpty(name))
            {
                return $"{id}('{name}')";
            }

            return id.ToString();
        }
    }
}
