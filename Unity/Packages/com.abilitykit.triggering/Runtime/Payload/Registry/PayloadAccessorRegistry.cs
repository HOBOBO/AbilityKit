using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Payload
{
    /// <summary>
    /// 供运行时按载荷类型及字段标识解析数值读取。
    /// </summary>
    public interface IPayloadAccessorRegistry
    {
        /// <summary>
        /// 通过适用的访问器读取整数字段；以返回值表示有无结果。
        /// </summary>
        bool TryGetInt<TArgs>(in TArgs args, int fieldId, out int value);

        /// <summary>
        /// 通过适用的访问器读取数值字段；以返回值表示有无结果。
        /// </summary>
        bool TryGetDouble<TArgs>(in TArgs args, int fieldId, out double value);

        /// <summary>
        /// 通过适用的访问器读取整数字段；以返回值表示有无结果。
        /// </summary>
        bool TryGetInt(in object args, int fieldId, out int value);

        /// <summary>
        /// 通过适用的访问器读取数值字段；以返回值表示有无结果。
        /// </summary>
        bool TryGetDouble(in object args, int fieldId, out double value);

        /// <summary>
        /// 查询登记的字段支持信息；未提供支持信息时不能据此认定字段不存在。
        /// </summary>
        bool TryIsFieldSupported(Type argsType, int fieldId, out bool supported);
    }

    /// <summary>
    /// 注册类型化数值访问器，并为经过对象边界的载荷提供兼容适配。
    /// </summary>
    public sealed class PayloadAccessorRegistry : IPayloadAccessorRegistry
    {
        private readonly Dictionary<Type, object> _intAccessorsByArgsType = new Dictionary<Type, object>();
        private readonly Dictionary<Type, object> _doubleAccessorsByArgsType = new Dictionary<Type, object>();
        private readonly Dictionary<Type, IBoxedIntAccessor> _boxedIntAccessorsByArgsType = new Dictionary<Type, IBoxedIntAccessor>();
        private readonly Dictionary<Type, IBoxedDoubleAccessor> _boxedDoubleAccessorsByArgsType = new Dictionary<Type, IBoxedDoubleAccessor>();
        private readonly Dictionary<Type, Func<int, bool>> _doubleFieldSupportByArgsType = new Dictionary<Type, Func<int, bool>>();
        private readonly Dictionary<Type, Func<int, bool>> _intFieldSupportByArgsType = new Dictionary<Type, Func<int, bool>>();

        /// <summary>
        /// 为指定载荷类型安装整数访问器，并可声明字段支持情况。
        /// </summary>
        public void RegisterIntAccessor<TArgs>(IPayloadIntAccessor<TArgs> accessor, Func<int, bool> supportsField = null)
        {
            if (accessor == null) throw new ArgumentNullException(nameof(accessor));
            _intAccessorsByArgsType[typeof(TArgs)] = accessor;
            _boxedIntAccessorsByArgsType[typeof(TArgs)] = new BoxedIntAccessor<TArgs>(accessor);
            if (supportsField == null) _intFieldSupportByArgsType.Remove(typeof(TArgs));
            else _intFieldSupportByArgsType[typeof(TArgs)] = supportsField;
        }

        /// <summary>
        /// 为指定载荷类型安装双精度访问器，并可声明字段支持情况。
        /// </summary>
        public void RegisterDoubleAccessor<TArgs>(IPayloadDoubleAccessor<TArgs> accessor, Func<int, bool> supportsField = null)
        {
            if (accessor == null) throw new ArgumentNullException(nameof(accessor));
            _doubleAccessorsByArgsType[typeof(TArgs)] = accessor;
            _boxedDoubleAccessorsByArgsType[typeof(TArgs)] = new BoxedDoubleAccessor<TArgs>(accessor);
            if (supportsField == null) _doubleFieldSupportByArgsType.Remove(typeof(TArgs));
            else _doubleFieldSupportByArgsType[typeof(TArgs)] = supportsField;
        }

        /// <summary>
        /// 通过适用的访问器读取整数字段；以返回值表示有无结果。
        /// </summary>
        public bool TryGetInt<TArgs>(in TArgs args, int fieldId, out int value)
        {
            if (_intAccessorsByArgsType.TryGetValue(typeof(TArgs), out var obj) &&
                obj is IPayloadIntAccessor<TArgs> accessor &&
                accessor.TryGet(in args, fieldId, out value))
            {
                return true;
            }

            if (args is object boxed && boxed.GetType() != typeof(TArgs))
            {
                return TryGetBoxedInt(boxed, fieldId, out value);
            }

            value = default;
            return false;
        }

        /// <summary>
        /// 通过适用的访问器读取数值字段；以返回值表示有无结果。
        /// </summary>
        public bool TryGetDouble<TArgs>(in TArgs args, int fieldId, out double value)
        {
            if (_doubleAccessorsByArgsType.TryGetValue(typeof(TArgs), out var obj) &&
                obj is IPayloadDoubleAccessor<TArgs> accessor &&
                accessor.TryGet(in args, fieldId, out value))
            {
                return true;
            }

            if (args is object boxed &&
                boxed.GetType() != typeof(TArgs) &&
                TryGetBoxedDouble(boxed, fieldId, out value))
            {
                return true;
            }

            if (TryGetInt(in args, fieldId, out var iv))
            {
                value = iv;
                return true;
            }

            value = default;
            return false;
        }

        /// <summary>
        /// 通过适用的访问器读取整数字段；以返回值表示有无结果。
        /// </summary>
        public bool TryGetInt(in object args, int fieldId, out int value)
        {
            return TryGetBoxedInt(args, fieldId, out value);
        }

        /// <summary>
        /// 通过适用的访问器读取数值字段；以返回值表示有无结果。
        /// </summary>
        public bool TryGetDouble(in object args, int fieldId, out double value)
        {
            if (TryGetBoxedDouble(args, fieldId, out value))
            {
                return true;
            }

            if (TryGetInt(in args, fieldId, out var intValue))
            {
                value = intValue;
                return true;
            }

            value = default;
            return false;
        }

        /// <summary>
        /// 仅读取实际载荷类型已登记的整数访问器，不进入 object 或兼容分派；
        /// handled 表示有访问器，而非字段读取成功。
        /// </summary>
        public bool TryGetExactInt(object args, int fieldId, out int value, out bool handled)
        {
            if (args != null && args.GetType() != typeof(object) &&
                _boxedIntAccessorsByArgsType.TryGetValue(args.GetType(), out var accessor))
            {
                handled = true;
                return accessor.TryGet(args, fieldId, out value);
            }

            handled = false;
            value = default;
            return false;
        }

        /// <summary>
        /// 仅读取实际载荷类型已登记的双精度访问器，不进入 object、兼容分派或整数回退。
        /// </summary>
        public bool TryGetExactDouble(object args, int fieldId, out double value, out bool handled)
        {
            if (args != null && args.GetType() != typeof(object) &&
                _boxedDoubleAccessorsByArgsType.TryGetValue(args.GetType(), out var accessor))
            {
                handled = true;
                return accessor.TryGet(args, fieldId, out value);
            }

            handled = false;
            value = default;
            return false;
        }

        private bool TryGetBoxedInt(object args, int fieldId, out int value)
        {
            if (args != null && _boxedIntAccessorsByArgsType.TryGetValue(args.GetType(), out var accessor))
            {
                return accessor.TryGet(args, fieldId, out value);
            }

            /*
             * 计划可经 object 边界接收载荷。优先使用已登记的类型化访问器，
             * 兼容路径再按对象的运行时类型尝试匹配，无需另外为 object 登记别名。
             */
            if (args != null)
            {
                foreach (var candidate in _boxedIntAccessorsByArgsType.Values)
                {
                    if (candidate.TryGet(args, fieldId, out value))
                        return true;
                }
            }

            value = default;
            return false;
        }

        private bool TryGetBoxedDouble(object args, int fieldId, out double value)
        {
            if (args != null
                && _boxedDoubleAccessorsByArgsType.TryGetValue(args.GetType(), out var accessor)
                && accessor.TryGet(args, fieldId, out value))
            {
                return true;
            }

            if (args != null)
            {
                foreach (var candidate in _boxedDoubleAccessorsByArgsType.Values)
                {
                    if (candidate.TryGet(args, fieldId, out value))
                        return true;
                }
            }

            value = default;
            return false;
        }

        /// <summary>
        /// 查询登记的字段支持信息；未提供支持信息时不能据此认定字段不存在。
        /// </summary>
        public bool TryIsFieldSupported(Type argsType, int fieldId, out bool supported)
        {
            supported = false;
            if (argsType == null) return false;
            var hasDouble = _doubleAccessorsByArgsType.ContainsKey(argsType);
            var hasInt = _intAccessorsByArgsType.ContainsKey(argsType);
            var doubleKnown = _doubleFieldSupportByArgsType.TryGetValue(argsType, out var doubleSupport);
            var intKnown = _intFieldSupportByArgsType.TryGetValue(argsType, out var intSupport);
            supported = (doubleKnown && doubleSupport(fieldId)) || (intKnown && intSupport(fieldId));
            return supported || ((hasDouble || hasInt) && (!hasDouble || doubleKnown) && (!hasInt || intKnown));
        }

        /// <summary>
        /// 查询整数读取支持信息，不将双精度读取的支持谓词用于整数契约。
        /// </summary>
        public bool TryIsIntFieldSupported(Type argsType, int fieldId, out bool supported)
        {
            if (argsType != null && _intFieldSupportByArgsType.TryGetValue(argsType, out var supportsField))
            {
                supported = supportsField(fieldId);
                return true;
            }
            supported = false;
            return false;
        }

        /// <summary>
        /// 在对象边界擦除载荷类型后供注册表尝试读取整数。
        /// </summary>
        private interface IBoxedIntAccessor
        {
            bool TryGet(object args, int fieldId, out int value);
        }

        /// <summary>
        /// 在对象边界擦除载荷类型后供注册表尝试读取双精度值。
        /// </summary>
        private interface IBoxedDoubleAccessor
        {
            bool TryGet(object args, int fieldId, out double value);
        }

        /// <summary>
        /// 仅在对象符合登记载荷类型时转发给整数访问器。
        /// </summary>
        private sealed class BoxedIntAccessor<TArgs> : IBoxedIntAccessor
        {
            private readonly IPayloadIntAccessor<TArgs> _accessor;

            public BoxedIntAccessor(IPayloadIntAccessor<TArgs> accessor)
            {
                _accessor = accessor;
            }

            public bool TryGet(object args, int fieldId, out int value)
            {
                if (args is TArgs typed)
                {
                    return _accessor.TryGet(in typed, fieldId, out value);
                }

                value = default;
                return false;
            }
        }

        /// <summary>
        /// 仅在对象符合登记载荷类型时转发给双精度访问器。
        /// </summary>
        private sealed class BoxedDoubleAccessor<TArgs> : IBoxedDoubleAccessor
        {
            private readonly IPayloadDoubleAccessor<TArgs> _accessor;

            public BoxedDoubleAccessor(IPayloadDoubleAccessor<TArgs> accessor)
            {
                _accessor = accessor;
            }

            public bool TryGet(object args, int fieldId, out double value)
            {
                if (args is TArgs typed)
                {
                    return _accessor.TryGet(in typed, fieldId, out value);
                }

                value = default;
                return false;
            }
        }
    }
}
