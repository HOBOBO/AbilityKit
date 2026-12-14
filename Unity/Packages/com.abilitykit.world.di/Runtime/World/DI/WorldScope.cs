using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.Services;
using AbilityKit.Core.Logging;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 解析世界作用域内的服务，拥有受管的作用域实例，不接管外部播种或瞬时实例。
    /// </summary>
    public sealed class WorldScope : IWorldScope, IServiceProvider
    {
        private readonly WorldContainer _root;

        /*
         * 工厂结果在这里缓存；只有受管实例才按引用进入释放队列。
         */
        private readonly Dictionary<Type, object> _scoped = new Dictionary<Type, object>();

        /*
         * 单独索引外部播种实例，不把它们加入作用域的初始化和释放流程。
         */
        private readonly Dictionary<Type, object> _seeded = new Dictionary<Type, object>();

        private readonly List<object> _disposeOrder = new List<object>(32);
        private readonly HashSet<object> _ownedInstances = new HashSet<object>(ReferenceEqualityComparer.Instance);
        private readonly WorldContainer.InitializationTracker _initialization = new WorldContainer.InitializationTracker();
        private bool _disposing;
        private bool _disposed;

        internal WorldScope(WorldContainer root)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
        }

        /// <summary>
        /// 获取根解析器；释放本作用域不会释放根容器。
        /// </summary>
        public IWorldResolver Root => _root;

        /// <summary>
        /// 优先解析内建入口或本作用域的播种实例，否则按根容器中的注册解析。
        /// </summary>
        public object Resolve(Type serviceType)
        {
            ThrowIfDisposed();
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));

            return ResolveCore(serviceType);
        }

        private object ResolveCore(Type serviceType)
        {
            if (serviceType == typeof(IWorldServiceContainer)) return _root;
            if (serviceType == typeof(IWorldResolver)) return this;
            if (serviceType == typeof(IWorldScope)) return this;
            if (serviceType == typeof(WorldScope)) return this;

            /*
             * 播种实例先于根容器注册命中，因而既能增加新键，也能遮蔽同键注册。
             */
            if (_seeded.TryGetValue(serviceType, out var seeded)) return seeded;

            return _root.ResolveScoped(serviceType, this);
        }

        /// <summary>
        /// 把一个外部构造的实例播种进本 scope（建 scope 时由 seeder 调用）。
        ///
        /// 语义（见 MobaFlowSpec.md 播种机制）：
        /// - 播种=注入外部输入（如 per-battle 的 bootstrapper/gateway），其生命周期归<b>调用方</b>。
        /// - 播种实例写入独立的 <see cref="_seeded"/> 字典，<b>不</b>进 <see cref="_disposeOrder"/>：
        ///   <see cref="Dispose"/> 只释放 scope 自己创建的实例，绝不连带释放仍被别处持有的播种对象。
        /// - 播种会覆盖容器内同类型的 scoped 工厂（解析时 <see cref="_seeded"/> 优先命中）。
        /// </summary>
        internal void SeedInstance(Type serviceType, object instance)
        {
            ThrowIfDisposed();
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            if (!serviceType.IsInstanceOfType(instance))
            {
                throw new ArgumentException(
                    $"Seeded instance of type '{instance.GetType().FullName}' is not assignable to service type '{serviceType.FullName}'.",
                    nameof(instance));
            }

            _seeded[serviceType] = instance;
        }

        /// <summary>
        /// 从本作用域解析服务；空类型返回空值，非空类型沿用 Resolve 的异常行为。
        /// </summary>
        public object GetService(Type serviceType)
        {
            if (serviceType == null) return null;
            return Resolve(serviceType);
        }

        /// <summary>
        /// 按泛型契约解析服务，沿用非泛型入口的解析顺序和异常规则。
        /// </summary>
        public T Resolve<T>()
        {
            return (T)Resolve(typeof(T));
        }

        /// <summary>
        /// 尝试解析服务；未注册或已释放时返回假，循环依赖等无效操作异常仍会传播。
        /// </summary>
        public bool TryResolve(Type serviceType, out object instance)
        {
            if (serviceType == null)
            {
                instance = null;
                return false;
            }

            if (_disposed)
            {
                instance = null;
                return false;
            }

            /*
             * 播种的类型可以不在根容器中登记，必须先于注册检查处理。
             */
            if (_seeded.TryGetValue(serviceType, out instance)) return true;

            if (serviceType != typeof(IWorldServiceContainer)
                && serviceType != typeof(IWorldResolver)
                && serviceType != typeof(IWorldScope)
                && serviceType != typeof(WorldScope)
                && !_root.IsRegistered(serviceType))
            {
                instance = null;
                return false;
            }

            try
            {
                instance = Resolve(serviceType);
                return true;
            }
            catch (ObjectDisposedException)
            {
                instance = null;
                return false;
            }
            catch (InvalidOperationException ex)
            {
                /*
                 * 此分支按消息前缀区分未注册与其他非法操作；循环依赖等错误继续传播。
                 */
                if (ex.Message.StartsWith("Service not registered:"))
                {
                    Log.Warning($"[WorldScope] TryResolve failed (not registered). serviceType={serviceType}");
                    instance = null;
                    return false;
                }

                throw;
            }
            catch (Exception ex)
            {
                Log.Exception(ex, $"[WorldScope] TryResolve failed. serviceType={serviceType}");
                instance = null;
                return false;
            }
        }

        /// <summary>
        /// 尝试解析可赋值给泛型契约的实例，沿用非泛型入口的异常规则。
        /// </summary>
        public bool TryResolve<T>(out T instance)
        {
            if (TryResolve(typeof(T), out var obj) && obj is T t)
            {
                instance = t;
                return true;
            }

            instance = default;
            return false;
        }

        /// <summary>
        /// 命中时直接返回缓存；未命中时使用当前作用域创建实例，并在初始化成功后缓存。
        /// </summary>
        internal object GetOrCreate(Type type, WorldServiceDescriptor descriptor)
        {
            if (_scoped.TryGetValue(type, out var cached)) return cached;
            var ownsInstance = descriptor.Ownership == WorldServiceOwnership.Container;
            var created = descriptor.Factory(this);
            if (ownsInstance) _initialization.EnsureInitialized(created, this);
            _scoped[type] = created;
            if (ownsInstance && created != null && _ownedInstances.Add(created))
                _disposeOrder.Add(created);
            return created;
        }

        /// <summary>
        /// 按引用区分待释放实例，避免相等但不同的实例被合并。
        /// </summary>
        private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();

            public new bool Equals(object x, object y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }

        private void TryDeinit(object instance)
        {
            if (instance == null) return;

            if (instance is IWorldDeinitializable deinit)
            {
                deinit.OnDeinit(this);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(WorldScope));
        }

        /// <summary>
        /// 逆登记顺序释放作用域拥有的实例；不释放播种实例，释放回调重入时直接返回。
        /// </summary>
        public void Dispose()
        {
            if (_disposed || _disposing) return;
            _disposing = true;

            try
            {
                for (int index = _disposeOrder.Count - 1; index >= 0; index--)
                {
                    var instance = _disposeOrder[index];
                    try
                    {
                        TryDeinit(instance);
                    }
                    catch (Exception ex)
                    {
                        Log.Exception(ex, "[WorldScope] scoped deinit failed");
                    }

                    try
                    {
                        if (instance is IDisposable disposable) disposable.Dispose();
                    }
                    catch (Exception ex)
                    {
                        Log.Exception(ex, "[WorldScope] scoped dispose failed");
                    }
                }

                _disposed = true;
                _disposeOrder.Clear();
                _ownedInstances.Clear();
                _initialization.Clear();
                _scoped.Clear();
                _seeded.Clear();
            }
            finally
            {
                _disposing = false;
            }
        }
    }
}
