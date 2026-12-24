using System;
using System.Collections.Generic;
using AbilityKit.Core.Logging;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /*
     * 具名参数 Action 执行使用的共享委托类型
     * 同时供触发器运行时（PlannedTrigger）与业务包（PlanActionModule 实现）使用
     */

    /// <summary>
    /// 无参数的具名 Action 委托
    /// </summary>
    public delegate void NamedAction0<TTriggerArgs, TActionArgs, TCtx>(TTriggerArgs triggerArgs, TActionArgs actionArgs, ExecCtx<TCtx> ctx);

    /// <summary>
    /// 单参数的具名 Action 委托
    /// </summary>
    public delegate void NamedAction1<TTriggerArgs, TActionArgs, TCtx>(TTriggerArgs triggerArgs, TActionArgs actionArgs, ExecCtx<TCtx> ctx);

    /// <summary>
    /// 双参数的具名 Action 委托
    /// </summary>
    public delegate void NamedAction2<TTriggerArgs, TActionArgs, TCtx>(TTriggerArgs triggerArgs, TActionArgs actionArgs, ExecCtx<TCtx> ctx);

    /// <summary>
    /// 具名参数字典的只读包装器（避免直接暴露 Dictionary）
    /// </summary>
    public sealed class NamedArgsDict
    {
        /// <summary>
        /// 供无具名参数调用复用的空参数映射。
        /// </summary>
        public static readonly NamedArgsDict Empty = new NamedArgsDict(new Dictionary<string, ActionArgValue>());

        /// <summary>
        /// 封装使用的原始字典引用，不是拷贝。
        /// </summary>
        public readonly Dictionary<string, ActionArgValue> InnerDict;

        /// <summary>
        /// 包装已准备好的参数映射供委托读取。
        /// </summary>
        public NamedArgsDict(Dictionary<string, ActionArgValue> inner)
        {
            InnerDict = inner ?? new Dictionary<string, ActionArgValue>();
        }

        /// <summary>
        /// 当前具名参数的数量，不等同于位置参数元数。
        /// </summary>
        public int Count => InnerDict.Count;
        /// <summary>
        /// 遍历内部具名映射，不承诺排序。
        /// </summary>
        public Dictionary<string, ActionArgValue>.Enumerator GetEnumerator() => InnerDict.GetEnumerator();
        /// <summary>
        /// 按名称获取实参，缺失时返回 false。
        /// </summary>
        public bool TryGetValue(string key, out ActionArgValue value) => InnerDict.TryGetValue(key, out value);
    }

    /*
     * 业务包实现动作模块，Triggering 定义 IPlanActionModule 契约并负责执行时的参数解析。
     */

    /// <summary>
    /// 基于具名参数 Schema 的 PlanAction Module 基类
    /// 子类定义强类型参数 struct（TActionArgs）和对应的 Schema
    /// 运行时从具名参数字典解析为强类型 struct 后调用 Execute
    /// </summary>
    /// <typeparam name="TActionArgs">强类型参数结构体（如 GiveDamageArgs）</typeparam>
    /// <typeparam name="TCtx">执行上下文类型（通常是 IWorldResolver）</typeparam>
    /// <typeparam name="TModule">实现类类型，用于 IPlanActionModule.Register</typeparam>
    public abstract class NamedArgsPlanActionModuleBase<TActionArgs, TCtx, TModule> : IPlanActionModule
        where TModule : NamedArgsPlanActionModuleBase<TActionArgs, TCtx, TModule>
    {
        /// <summary>
        /// Action ID（必须与 Schema 中的 ActionId 一致）
        /// </summary>
        protected abstract ActionId ActionId { get; }

        /// <summary>
        /// 参数 Schema（定义解析和验证逻辑）
        /// </summary>
        protected abstract IActionSchema<TActionArgs, TCtx> Schema { get; }

        /// <summary>
        /// 仅当解析器和动作均同步读取、不修改也不保留参数字典及其视图时才可开启。
        /// 默认每次交付独立快照；开启后字典仅在本次回调期间有效。
        /// </summary>
        protected virtual bool BorrowNamedArgs => false;

        /// <summary>
        /// 子类实现具体的 Action 执行逻辑
        /// </summary>
        /// <param name="triggerArgs">Trigger 的事件 payload（用于解析 caster/target 等上下文信息）</param>
        /// <param name="actionArgs">强类型参数结构体（从具名字典解析而来）</param>
        /// <param name="ctx">执行上下文</param>
        protected abstract void Execute(object triggerArgs, TActionArgs actionArgs, ExecCtx<TCtx> ctx);

        /// <summary>
        /// 把该模块声明的动作和参数解析器装配到指定注册入口。
        /// </summary>
        public void Register(ActionRegistry actions, IWorldResolver services)
        {
            if (actions == null || ActionId.Value == 0)
                return;

            /*
             * 注册具名参数 Action 委托
             * 同时注册 Arity=0/1/2 版本，PlannedTrigger 根据 ActionCallPlan.Arity 选择
             * 注意：TTriggerArgs=object（来自 PlannedTrigger<object>），TActionArgs=object（Schema 在运行时解析）
             * 因为 PlannedTrigger<object, TCtx> 中的 NamedAction 数组类型是 NamedAction2<object, object, TCtx>
             */
            var borrow = BorrowNamedArgs;
            actions.Register(ActionId, CreateHandler0(), isDeterministic: true, borrowNamedArgs: borrow);
            actions.Register(ActionId, CreateHandler1(), isDeterministic: true, borrowNamedArgs: borrow);
            actions.Register(ActionId, CreateHandler2(), isDeterministic: true, borrowNamedArgs: borrow);

            /*
             * 注册 Schema（供 PlannedTrigger 解析时使用）
             */
            ActionSchemaRegistry.Register<TActionArgs, TCtx>(Schema);
        }

        private NamedAction0<object, object, TCtx> CreateHandler0()
        {
            return (triggerArgs, actionArgs, ctx) =>
            {
                try
                {
                    if (ctx.Context == null)
                    {
                        Log.Warning($"[Plan] Action {ActionId.Value} ({typeof(TActionArgs).Name}) skipped. ctx.Context is null");
                        return;
                    }

                    var parsedArgs = ParseActionArgs(ctx, triggerArgs, actionArgs);
                    Execute(triggerArgs, parsedArgs, ctx);
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, $"[Plan] Action {ActionId.Value} ({typeof(TActionArgs).Name}) executed failed");
                    throw;
                }
            };
        }

        private NamedAction1<object, object, TCtx> CreateHandler1()
        {
            return (triggerArgs, actionArgs, ctx) =>
            {
                try
                {
                    if (ctx.Context == null)
                    {
                        Log.Warning($"[Plan] Action {ActionId.Value} ({typeof(TActionArgs).Name}) skipped. ctx.Context is null");
                        return;
                    }

                    var parsedArgs = ParseActionArgs(ctx, triggerArgs, actionArgs);
                    Execute(triggerArgs, parsedArgs, ctx);
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, $"[Plan] Action {ActionId.Value} ({typeof(TActionArgs).Name}) executed failed");
                    throw;
                }
            };
        }

        private NamedAction2<object, object, TCtx> CreateHandler2()
        {
            return (triggerArgs, actionArgs, ctx) =>
            {
                try
                {
                    if (ctx.Context == null)
                    {
                        Log.Warning($"[Plan] Action {ActionId.Value} ({typeof(TActionArgs).Name}) skipped. ctx.Context is null");
                        return;
                    }

                    var parsedArgs = ParseActionArgs(ctx, triggerArgs, actionArgs);
                    Execute(triggerArgs, parsedArgs, ctx);
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, $"[Plan] Action {ActionId.Value} ({typeof(TActionArgs).Name}) executed failed");
                    throw;
                }
            };
        }

        private TActionArgs ParseActionArgs(ExecCtx<TCtx> ctx, object triggerArgs, object rawArgs)
        {
#if NET10_0_OR_GREATER
            using var profile = AbilityKit.Diagnostics.ThreadStage.Begin("trigger.action.schema");
#endif
            if (rawArgs is TActionArgs typed)
            {
                return typed;
            }

            if (rawArgs is NamedArgsDict dict)
            {
                return ParseNamedArgs(ctx, triggerArgs, dict.InnerDict);
            }

            if (rawArgs is Dictionary<string, ActionArgValue> namedArgs)
            {
                return ParseNamedArgs(ctx, triggerArgs, namedArgs);
            }

            return default;
        }

        private TActionArgs ParseNamedArgs(ExecCtx<TCtx> ctx, object triggerArgs, Dictionary<string, ActionArgValue> namedArgs)
        {
            var parseContext = new TriggerActionParseContext(triggerArgs);
            if (Schema is ITriggerActionParseContextAwareSchema<TActionArgs, TCtx> parseContextAwareSchema)
            {
                return parseContextAwareSchema.ParseArgs(namedArgs, ctx, in parseContext);
            }

            if (Schema is ITriggerArgsAwareActionSchema<TActionArgs, TCtx> triggerArgsAwareSchema)
            {
                return triggerArgsAwareSchema.ParseArgs(namedArgs, ctx, triggerArgs);
            }

            return (TActionArgs)ActionSchemaRegistry.ParseArgs<TActionArgs, TCtx>(ActionId, namedArgs, ctx);
        }
    }
}
