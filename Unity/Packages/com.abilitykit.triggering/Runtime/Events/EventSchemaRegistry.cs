using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Eventing
{
    /// <summary>
    /// 登记事件 ID 对应的载荷类型和可选名称，不负责创建订阅。
    /// </summary>
    public interface IEventSchemaRegistry
    {
        /// <summary>
        /// 声明非零事件 ID 的载荷类型，可同时提供用于识别的名称。
        /// </summary>
        void Register<TArgs>(int eventId, string name = null);
        /// <summary>
        /// 查找事件已声明的载荷类型，未登记时返回 false。
        /// </summary>
        bool TryGetArgsType(int eventId, out Type argsType);
        /// <summary>
        /// 查找事件的名称；只有类型而未命名时也返回 false。
        /// </summary>
        bool TryGetName(int eventId, out string name);
    }

    /// <summary>
    /// 在当前实例中约束同一事件 ID 只能对应一种载荷类型；不参与总线派发。
    /// </summary>
    public sealed class EventSchemaRegistry : IEventSchemaRegistry
    {
        private readonly Dictionary<int, Type> _argsTypes = new Dictionary<int, Type>();
        private readonly Dictionary<int, string> _names = new Dictionary<int, string>();

        /// <summary>
        /// 拒绝零 ID 和同 ID 的类型冲突；相同类型可重复登记，非空新名称覆盖旧名。
        /// </summary>
        public void Register<TArgs>(int eventId, string name = null)
        {
            if (eventId == 0) throw new ArgumentOutOfRangeException(nameof(eventId), "eventId must not be 0");

            var t = typeof(TArgs);
            if (_argsTypes.TryGetValue(eventId, out var existing) && existing != t)
            {
                throw new InvalidOperationException($"EventSchemaRegistry argsType mismatch for eventId={eventId}: existing={existing.FullName}, new={t.FullName}");
            }

            _argsTypes[eventId] = t;
            if (!string.IsNullOrEmpty(name))
            {
                _names[eventId] = name;
            }
        }

        /// <summary>
        /// 读取已登记的载荷类型；查找不会隐式登记事件。
        /// </summary>
        public bool TryGetArgsType(int eventId, out Type argsType)
        {
            return _argsTypes.TryGetValue(eventId, out argsType);
        }

        /// <summary>
        /// 读取最近一次登记的非空名称；不从载荷类型推导名称。
        /// </summary>
        public bool TryGetName(int eventId, out string name)
        {
            return _names.TryGetValue(eventId, out name);
        }
    }
}
