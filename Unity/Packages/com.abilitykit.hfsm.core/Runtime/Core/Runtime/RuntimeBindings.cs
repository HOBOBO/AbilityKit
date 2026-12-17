#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 为状态行为、条件、转换动作和状态动作维护显式工厂，键按序号比较。
    /// 构建运行时时解析工厂；缺少必要绑定或工厂返回空引用会失败。
    /// </summary>
    public sealed class RuntimeBindings<TOwner>
    {
        private readonly Dictionary<string, Func<IRuntimeState<TOwner>>> _stateFactories =
            new Dictionary<string, Func<IRuntimeState<TOwner>>>(StringComparer.Ordinal);

        private readonly Dictionary<string, Func<ITransitionCondition<TOwner>>> _conditionFactories =
            new Dictionary<string, Func<ITransitionCondition<TOwner>>>(StringComparer.Ordinal);

        private readonly Dictionary<string, Func<ITransitionAction<TOwner>>> _actionFactories =
            new Dictionary<string, Func<ITransitionAction<TOwner>>>(StringComparer.Ordinal);

        private readonly Dictionary<string, Func<IStateLifecycleAction<TOwner>>> _stateActionFactories =
            new Dictionary<string, Func<IStateLifecycleAction<TOwner>>>(StringComparer.Ordinal);

        /// <summary>
        /// 登记状态行为工厂并返回当前注册表；不接受空白键、空工厂或同类重复键。
        /// </summary>
        public RuntimeBindings<TOwner> RegisterState(
            string key,
            Func<IRuntimeState<TOwner>> factory)
        {
            Register(_stateFactories, key, factory, "state");
            return this;
        }

        /// <summary>
        /// 登记转换条件工厂并返回当前注册表；不接受空白键、空工厂或同类重复键。
        /// </summary>
        public RuntimeBindings<TOwner> RegisterCondition(
            string key,
            Func<ITransitionCondition<TOwner>> factory)
        {
            Register(_conditionFactories, key, factory, "condition");
            return this;
        }

        /// <summary>
        /// 登记转换动作工厂并返回当前注册表；不接受空白键、空工厂或同类重复键。
        /// </summary>
        public RuntimeBindings<TOwner> RegisterAction(
            string key,
            Func<ITransitionAction<TOwner>> factory)
        {
            Register(_actionFactories, key, factory, "action");
            return this;
        }

        /// <summary>
        /// 登记状态进入或退出动作工厂并返回当前注册表；不接受空白键、空工厂或同类重复键。
        /// </summary>
        public RuntimeBindings<TOwner> RegisterStateAction(
            string key,
            Func<IStateLifecycleAction<TOwner>> factory)
        {
            Register(_stateActionFactories, key, factory, "state action");
            return this;
        }

        internal IRuntimeState<TOwner> CreateState(string key)
        {
            if (string.IsNullOrEmpty(key)) return new NoOpState();
            return Create(_stateFactories, key, "state");
        }

        internal ITransitionCondition<TOwner>? CreateCondition(string key)
        {
            return string.IsNullOrEmpty(key) ? null : Create(_conditionFactories, key, "condition");
        }

        internal ITransitionAction<TOwner>? CreateAction(string key)
        {
            return string.IsNullOrEmpty(key) ? null : Create(_actionFactories, key, "action");
        }

        internal IStateLifecycleAction<TOwner> CreateStateAction(string key)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("HFSM state action key is required.", nameof(key));
            return Create(_stateActionFactories, key, "state action");
        }

        private static void Register<T>(Dictionary<string, Func<T>> factories, string key, Func<T> factory, string kind)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException($"HFSM {kind} binding key is required.", nameof(key));
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            if (!factories.TryAdd(key, factory))
                throw new InvalidOperationException($"HFSM {kind} binding '{key}' is already registered.");
        }

        private static T Create<T>(Dictionary<string, Func<T>> factories, string key, string kind)
        {
            if (!factories.TryGetValue(key, out var factory))
                throw new InvalidOperationException($"HFSM {kind} binding '{key}' is not registered.");

            var instance = factory();
            if (instance == null)
                throw new InvalidOperationException($"HFSM {kind} binding '{key}' returned null.");
            return instance;
        }

        /// <summary>
        /// 空状态键使用的无操作行为，保留基类默认退出许可。
        /// </summary>
        private sealed class NoOpState : RuntimeStateBase<TOwner>
        {
        }
    }
}
