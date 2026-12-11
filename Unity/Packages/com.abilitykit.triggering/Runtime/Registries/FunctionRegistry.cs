using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Registry
{
    /// <summary>
    /// 每个函数 ID 只保存一份委托及其类型；与按签名区分的动作注册表不同。
    /// 注册与读取不做并发同步。
    /// </summary>
    public sealed class FunctionRegistry
    {
        private readonly Dictionary<int, Entry> _functions = new Dictionary<int, Entry>();

        /// <summary>
        /// 获取当前实例的注册代次；不能作为委托内容的版本，不提供计划热更新或执行期同步。
        /// </summary>
        public long RegistrationVersion { get; private set; }

        /// <summary>
        /// 保存函数委托、准确委托类型与确定性声明。
        /// </summary>
        private readonly struct Entry
        {
            public readonly Delegate Delegate;
            public readonly Type DelegateType;
            public readonly bool IsDeterministic;

            public Entry(Delegate @delegate, Type delegateType, bool isDeterministic)
            {
                Delegate = @delegate;
                DelegateType = delegateType;
                IsDeterministic = isDeterministic;
            }
        }

        /// <summary>
        /// 覆盖同一 ID 的函数，包括原有委托类型；确定性标志由注册方声明。
        /// </summary>
        public void Register<TDelegate>(FunctionId id, TDelegate function, bool isDeterministic)
            where TDelegate : Delegate
        {
            if (function == null) throw new ArgumentNullException(nameof(function));
            _functions[id.Value] = new Entry(function, typeof(TDelegate), isDeterministic);
            RegistrationVersion++;
        }

        /// <summary>
        /// 只有 ID 命中且登记类型与请求类型完全相同时才返回委托和确定性声明。
        /// </summary>
        public bool TryGet<TDelegate>(FunctionId id, out TDelegate function, out bool isDeterministic)
            where TDelegate : Delegate
        {
            if (_functions.TryGetValue(id.Value, out var entry) && entry.DelegateType == typeof(TDelegate))
            {
                function = (TDelegate)entry.Delegate;
                isDeterministic = entry.IsDeterministic;
                return true;
            }

            function = null;
            isDeterministic = default;
            return false;
        }
    }
}
