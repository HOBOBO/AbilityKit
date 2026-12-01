#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using AbilityKit.Core.Markers;

namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 按整数标识登记规则类型或创建工厂；同一标识以首次注册为准。
    /// </summary>
    public sealed class TargetRuleRegistry : IMarkerRegistry
    {
        /// <summary>
        /// 获取当前应用域共享的注册表实例；注册不会随查询结束清除。
        /// </summary>
        public static TargetRuleRegistry Instance { get; } = new TargetRuleRegistry();

        private readonly Dictionary<int, Type> _idToType = new Dictionary<int, Type>();
        private readonly Dictionary<Type, int> _typeToId = new Dictionary<Type, int>();
        private readonly Dictionary<int, Func<ITargetRule?>> _factories = new Dictionary<int, Func<ITargetRule?>>();
        private readonly object _syncRoot = new object();
        private bool _scanned;

        private TargetRuleRegistry() { }

        /// <summary>
        /// 同步扫描指定程序集中的标记；首次正常返回后，后续扫描调用不再执行。
        /// </summary>
        /// <remarks>
        /// 请一次传入完整程序集列表；空列表也会标记完成。异常允许重试，但已经完成的登记不会回滚。
        /// </remarks>
        public void Scan(params System.Reflection.Assembly[]? assemblies)
        {
            lock (_syncRoot)
            {
                if (_scanned) return;
                MarkerScanner<TargetRuleAttribute>.Scan(assemblies ?? Array.Empty<System.Reflection.Assembly>(), this);
                _scanned = true;
            }
        }

        /// <summary>
        /// 登记带对应特性的具体规则类型；不匹配的类型、重复类型或已占用的标识被忽略。
        /// </summary>
        public void Register(Type? implType)
        {
            if (!IsValidType(implType)) return;
            var attr = implType.GetCustomAttributes(typeof(TargetRuleAttribute), false);
            if (attr.Length == 0) return;
            RegisterByAttribute((TargetRuleAttribute)attr[0], implType);
        }

        internal void RegisterByAttribute(TargetRuleAttribute? attr, Type? implType)
        {
            if (attr == null || !IsValidType(implType)) return;
            lock (_syncRoot)
            {
                if (_idToType.ContainsKey(attr.Id) || _factories.ContainsKey(attr.Id) ||
                    _typeToId.ContainsKey(implType)) return;

                _idToType[attr.Id] = implType;
                _typeToId[implType] = attr.Id;
            }
        }

        private static bool IsValidType([NotNullWhen(true)] Type? implType)
        {
            return implType != null && !implType.IsAbstract && !implType.IsInterface &&
                   typeof(ITargetRule).IsAssignableFrom(implType);
        }

        /// <summary>
        /// 查找类型登记；仅登记工厂或未登记时返回失败和空引用。
        /// </summary>
        public bool TryGet(int id, [NotNullWhen(true)] out Type? type)
        {
            lock (_syncRoot) return _idToType.TryGetValue(id, out type);
        }

        /// <summary>
        /// 为未占用的标识登记非空创建委托；不会覆盖已有类型或工厂。
        /// </summary>
        /// <remarks>
        /// 参数化实现应先登记工厂，再扫描可能占用同一标识的类型。
        /// </remarks>
        public void RegisterFactory(int id, Func<ITargetRule?> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            lock (_syncRoot)
            {
                if (!_idToType.ContainsKey(id) && !_factories.ContainsKey(id)) _factories[id] = factory;
            }
        }

        /// <summary>
        /// 调用已登记工厂或反射调用公开无参构造；未登记或没有公开无参构造的类型登记返回空引用。
        /// </summary>
        /// <remarks>
        /// 只在锁内读取登记，实际创建在锁外执行。工厂返回值原样传递，创建异常不转换为空引用。
        /// </remarks>
        public ITargetRule? Create(int id)
        {
            Func<ITargetRule?>? factory;
            Type? type = null;
            lock (_syncRoot)
            {
                if (!_factories.TryGetValue(id, out factory))
                {
                    _idToType.TryGetValue(id, out type);
                }
            }

            if (factory != null) return factory();
            if (type == null || type.GetConstructor(Type.EmptyTypes) == null) return null;
            return Activator.CreateInstance(type) as ITargetRule;
        }

        /// <summary>
        /// 获取类型登记和工厂登记的总数，包括当前无法构造实例的类型登记。
        /// </summary>
        public int Count
        {
            get
            {
                lock (_syncRoot) return _idToType.Count + _factories.Count;
            }
        }
    }

    /// <summary>
    /// 按整数标识登记评分器类型或创建工厂；同一标识以首次注册为准。
    /// </summary>
    public sealed class TargetScorerRegistry : IMarkerRegistry
    {
        /// <summary>
        /// 获取当前应用域共享的注册表实例；注册不会随查询结束清除。
        /// </summary>
        public static TargetScorerRegistry Instance { get; } = new TargetScorerRegistry();

        private readonly Dictionary<int, Type> _idToType = new Dictionary<int, Type>();
        private readonly Dictionary<Type, int> _typeToId = new Dictionary<Type, int>();
        private readonly Dictionary<int, Func<ITargetScorer?>> _factories = new Dictionary<int, Func<ITargetScorer?>>();
        private readonly object _syncRoot = new object();
        private bool _scanned;

        private TargetScorerRegistry() { }

        /// <summary>
        /// 同步扫描指定程序集中的标记；首次正常返回后，后续扫描调用不再执行。
        /// </summary>
        /// <remarks>
        /// 请一次传入完整程序集列表；空列表也会标记完成。异常允许重试，但已经完成的登记不会回滚。
        /// </remarks>
        public void Scan(params System.Reflection.Assembly[]? assemblies)
        {
            lock (_syncRoot)
            {
                if (_scanned) return;
                MarkerScanner<TargetScorerAttribute>.Scan(assemblies ?? Array.Empty<System.Reflection.Assembly>(), this);
                _scanned = true;
            }
        }

        /// <summary>
        /// 登记带对应特性的具体评分器类型；不匹配的类型、重复类型或已占用的标识被忽略。
        /// </summary>
        public void Register(Type? implType)
        {
            if (!IsValidType(implType)) return;
            var attr = implType.GetCustomAttributes(typeof(TargetScorerAttribute), false);
            if (attr.Length == 0) return;
            RegisterByAttribute((TargetScorerAttribute)attr[0], implType);
        }

        internal void RegisterByAttribute(TargetScorerAttribute? attr, Type? implType)
        {
            if (attr == null || !IsValidType(implType)) return;
            lock (_syncRoot)
            {
                if (_idToType.ContainsKey(attr.Id) || _factories.ContainsKey(attr.Id) ||
                    _typeToId.ContainsKey(implType)) return;
                _idToType[attr.Id] = implType;
                _typeToId[implType] = attr.Id;
            }
        }

        private static bool IsValidType([NotNullWhen(true)] Type? implType)
        {
            return implType != null && !implType.IsAbstract && !implType.IsInterface &&
                   typeof(ITargetScorer).IsAssignableFrom(implType);
        }

        /// <summary>
        /// 查找类型登记；仅登记工厂或未登记时返回失败和空引用。
        /// </summary>
        public bool TryGet(int id, [NotNullWhen(true)] out Type? type)
        {
            lock (_syncRoot) return _idToType.TryGetValue(id, out type);
        }

        /// <summary>
        /// 为未占用的标识登记非空创建委托；不会覆盖已有类型或工厂。
        /// </summary>
        /// <remarks>
        /// 参数化实现应先登记工厂，再扫描可能占用同一标识的类型。
        /// </remarks>
        public void RegisterFactory(int id, Func<ITargetScorer?> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            lock (_syncRoot)
            {
                if (!_idToType.ContainsKey(id) && !_factories.ContainsKey(id)) _factories[id] = factory;
            }
        }

        /// <summary>
        /// 调用已登记工厂或反射调用公开无参构造；未登记或没有公开无参构造的类型登记返回空引用。
        /// </summary>
        /// <remarks>
        /// 只在锁内读取登记，实际创建在锁外执行。工厂返回值原样传递，创建异常不转换为空引用。
        /// </remarks>
        public ITargetScorer? Create(int id)
        {
            Func<ITargetScorer?>? factory;
            Type? type = null;
            lock (_syncRoot)
            {
                if (!_factories.TryGetValue(id, out factory))
                {
                    _idToType.TryGetValue(id, out type);
                }
            }

            if (factory != null) return factory();
            if (type == null || type.GetConstructor(Type.EmptyTypes) == null) return null;
            return Activator.CreateInstance(type) as ITargetScorer;
        }

        /// <summary>
        /// 获取类型登记和工厂登记的总数，包括当前无法构造实例的类型登记。
        /// </summary>
        public int Count
        {
            get
            {
                lock (_syncRoot) return _idToType.Count + _factories.Count;
            }
        }
    }

    /// <summary>
    /// 按整数标识登记选择器类型或创建工厂；同一标识以首次注册为准。
    /// </summary>
    public sealed class TargetSelectorRegistry : IMarkerRegistry
    {
        /// <summary>
        /// 获取当前应用域共享的注册表实例；注册不会随查询结束清除。
        /// </summary>
        public static TargetSelectorRegistry Instance { get; } = new TargetSelectorRegistry();

        private readonly Dictionary<int, Type> _idToType = new Dictionary<int, Type>();
        private readonly Dictionary<Type, int> _typeToId = new Dictionary<Type, int>();
        private readonly Dictionary<int, Func<ITargetSelector?>> _factories = new Dictionary<int, Func<ITargetSelector?>>();
        private readonly object _syncRoot = new object();
        private bool _scanned;

        private TargetSelectorRegistry() { }

        /// <summary>
        /// 同步扫描指定程序集中的标记；首次正常返回后，后续扫描调用不再执行。
        /// </summary>
        /// <remarks>
        /// 请一次传入完整程序集列表；空列表也会标记完成。异常允许重试，但已经完成的登记不会回滚。
        /// </remarks>
        public void Scan(params System.Reflection.Assembly[]? assemblies)
        {
            lock (_syncRoot)
            {
                if (_scanned) return;
                MarkerScanner<TargetSelectorAttribute>.Scan(assemblies ?? Array.Empty<System.Reflection.Assembly>(), this);
                _scanned = true;
            }
        }

        /// <summary>
        /// 登记带对应特性的具体选择器类型；不匹配的类型、重复类型或已占用的标识被忽略。
        /// </summary>
        public void Register(Type? implType)
        {
            if (!IsValidType(implType)) return;
            var attr = implType.GetCustomAttributes(typeof(TargetSelectorAttribute), false);
            if (attr.Length == 0) return;
            RegisterByAttribute((TargetSelectorAttribute)attr[0], implType);
        }

        internal void RegisterByAttribute(TargetSelectorAttribute? attr, Type? implType)
        {
            if (attr == null || !IsValidType(implType)) return;
            lock (_syncRoot)
            {
                if (_idToType.ContainsKey(attr.Id) || _factories.ContainsKey(attr.Id) ||
                    _typeToId.ContainsKey(implType)) return;
                _idToType[attr.Id] = implType;
                _typeToId[implType] = attr.Id;
            }
        }

        private static bool IsValidType([NotNullWhen(true)] Type? implType)
        {
            return implType != null && !implType.IsAbstract && !implType.IsInterface &&
                   typeof(ITargetSelector).IsAssignableFrom(implType);
        }

        /// <summary>
        /// 查找类型登记；仅登记工厂或未登记时返回失败和空引用。
        /// </summary>
        public bool TryGet(int id, [NotNullWhen(true)] out Type? type)
        {
            lock (_syncRoot) return _idToType.TryGetValue(id, out type);
        }

        /// <summary>
        /// 为未占用的标识登记非空创建委托；不会覆盖已有类型或工厂。
        /// </summary>
        /// <remarks>
        /// 参数化实现应先登记工厂，再扫描可能占用同一标识的类型。
        /// </remarks>
        public void RegisterFactory(int id, Func<ITargetSelector?> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            lock (_syncRoot)
            {
                if (!_idToType.ContainsKey(id) && !_factories.ContainsKey(id)) _factories[id] = factory;
            }
        }

        /// <summary>
        /// 调用已登记工厂或反射调用公开无参构造；未登记或没有公开无参构造的类型登记返回空引用。
        /// </summary>
        /// <remarks>
        /// 只在锁内读取登记，实际创建在锁外执行。工厂返回值原样传递，创建异常不转换为空引用。
        /// </remarks>
        public ITargetSelector? Create(int id)
        {
            Func<ITargetSelector?>? factory;
            Type? type = null;
            lock (_syncRoot)
            {
                if (!_factories.TryGetValue(id, out factory))
                {
                    _idToType.TryGetValue(id, out type);
                }
            }

            if (factory != null) return factory();
            if (type == null || type.GetConstructor(Type.EmptyTypes) == null) return null;
            return Activator.CreateInstance(type) as ITargetSelector;
        }

        /// <summary>
        /// 获取类型登记和工厂登记的总数，包括当前无法构造实例的类型登记。
        /// </summary>
        public int Count
        {
            get
            {
                lock (_syncRoot) return _idToType.Count + _factories.Count;
            }
        }
    }
}
