using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.Services;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 收集按服务类型索引的注册及诊断历史；构建前不创建服务，修改需由装配方串行进行。
    /// </summary>
    public sealed class WorldContainerBuilder
    {
        private readonly Dictionary<Type, WorldServiceDescriptor> _map = new Dictionary<Type, WorldServiceDescriptor>();
        private readonly Dictionary<Type, Type> _registrationSources = new Dictionary<Type, Type>();
        private readonly List<WorldServiceRegistration> _registrations = new List<WorldServiceRegistration>();
        private Type _currentSourceModuleType;

        /// <summary>
        /// 按调用顺序记录注册尝试，包含保留旧值或拒绝的尝试；返回实时视图而非快照。
        /// </summary>
        public IReadOnlyList<WorldServiceRegistration> Registrations => _registrations;

        /// <summary>
        /// 立即配置模块并标记注册来源；配置异常向调用方传播，已经写入的注册不回滚。
        /// </summary>
        public WorldContainerBuilder AddModule(IWorldModule module)
        {
            if (module == null) throw new ArgumentNullException(nameof(module));

            var previousSource = _currentSourceModuleType;
            _currentSourceModuleType = module.GetType();
            try
            {
                module.Configure(this);
            }
            finally
            {
                _currentSourceModuleType = previousSource;
            }

            return this;
        }

        /// <summary>
        /// 注册按类型索引的工厂并替换同键注册；诊断中的实现类型记为服务类型。
        /// </summary>
        public WorldContainerBuilder Register(Type serviceType, WorldLifetime lifetime, Func<IWorldResolver, object> factory)
        {
            return Register(
                serviceType,
                serviceType,
                lifetime,
                factory,
                WorldServiceRegistrationPolicy.Replace);
        }

        /// <summary>
        /// 注册工厂并替换旧注册；实现类型用于登记，实际实例由工厂返回。
        /// </summary>
        public WorldContainerBuilder Register(Type serviceType, Type implType, WorldLifetime lifetime, Func<IWorldResolver, object> factory)
        {
            return Register(
                serviceType,
                implType,
                lifetime,
                factory,
                WorldServiceRegistrationPolicy.Replace);
        }

        /// <summary>
        /// 按指定冲突策略注册由容器管理的工厂；拒绝重复时记录尝试后抛出异常。
        /// </summary>
        public WorldContainerBuilder Register(
            Type serviceType,
            Type implType,
            WorldLifetime lifetime,
            Func<IWorldResolver, object> factory,
            WorldServiceRegistrationPolicy policy)
        {
            return RegisterCore(
                serviceType,
                implType,
                lifetime,
                factory,
                WorldServiceOwnership.Container,
                policy);
        }

        /// <summary>
        /// 仅当契约尚未登记时注册工厂；已有注册保持不变。
        /// </summary>
        public WorldContainerBuilder TryRegister(Type serviceType, WorldLifetime lifetime, Func<IWorldResolver, object> factory)
        {
            return Register(
                serviceType,
                serviceType,
                lifetime,
                factory,
                WorldServiceRegistrationPolicy.KeepExisting);
        }

        /// <summary>
        /// 带实现类型信息注册默认工厂；同键已有注册时不覆盖。
        /// </summary>
        public WorldContainerBuilder TryRegister(Type serviceType, Type implType, WorldLifetime lifetime, Func<IWorldResolver, object> factory)
        {
            return Register(
                serviceType,
                implType,
                lifetime,
                factory,
                WorldServiceRegistrationPolicy.KeepExisting);
        }

        /// <summary>
        /// 用指定生命周期注册泛型工厂，覆盖已有的同类型注册。
        /// </summary>
        public WorldContainerBuilder Register<TService>(WorldLifetime lifetime, Func<IWorldResolver, TService> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            return Register(typeof(TService), lifetime, r => factory(r));
        }

        /// <summary>
        /// 用指定生命周期和冲突策略注册泛型工厂；策略决定重复注册的处理方式。
        /// </summary>
        public WorldContainerBuilder Register<TService>(
            WorldLifetime lifetime,
            Func<IWorldResolver, TService> factory,
            WorldServiceRegistrationPolicy policy)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            return Register(typeof(TService), typeof(TService), lifetime, r => factory(r), policy);
        }

        /// <summary>
        /// 用指定生命周期注册泛型默认工厂，保留已有注册。
        /// </summary>
        public WorldContainerBuilder TryRegister<TService>(WorldLifetime lifetime, Func<IWorldResolver, TService> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            return TryRegister(typeof(TService), lifetime, r => factory(r));
        }

        /// <summary>
        /// 替换服务键为转发到目标类型的非拥有别名；目标类型须能从创建该别名的解析层级解析。
        /// </summary>
        public WorldContainerBuilder RegisterAlias(Type serviceType, Type implType, WorldLifetime lifetime)
        {
            return RegisterCore(serviceType, implType, lifetime,
                r => r.Resolve(implType), WorldServiceOwnership.External,
                WorldServiceRegistrationPolicy.Replace);
        }

        /// <summary>
        /// 仅在服务键未注册时加入非拥有别名；不会自动注册目标类型。
        /// </summary>
        public WorldContainerBuilder TryRegisterAlias(Type serviceType, Type implType, WorldLifetime lifetime)
        {
            return RegisterCore(serviceType, implType, lifetime,
                r => r.Resolve(implType), WorldServiceOwnership.External,
                WorldServiceRegistrationPolicy.KeepExisting);
        }

        /// <summary>
        /// 在未注册时加入工厂，其返回实例不归当前注册初始化或释放；缓存层级仍由生命周期决定。
        /// </summary>
        public WorldContainerBuilder TryRegisterNonOwning<TService>(
            WorldLifetime lifetime, Func<IWorldResolver, TService> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            return RegisterCore(typeof(TService), typeof(TService), lifetime,
                r => factory(r), WorldServiceOwnership.External,
                WorldServiceRegistrationPolicy.KeepExisting);
        }

        /// <summary>
        /// 替换为返回指定实例的单例工厂；首次解析后由根容器按单例规则跟踪实例，未解析前不接管释放。
        /// </summary>
        public WorldContainerBuilder RegisterInstance<TService>(TService instance)
        {
            return Register(typeof(TService), WorldLifetime.Singleton, _ => instance);
        }

        /// <summary>
        /// 替换为指定的非空外部单例；要求实例可赋值给服务类型，不接管初始化或释放。
        /// </summary>
        public WorldContainerBuilder RegisterExternalInstance(Type serviceType, object instance)
        {
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            if (!serviceType.IsInstanceOfType(instance))
            {
                throw new ArgumentException(
                    $"External instance type '{instance.GetType().FullName}' is not assignable to service type '{serviceType.FullName}'.",
                    nameof(instance));
            }

            return RegisterCore(
                serviceType,
                instance.GetType(),
                WorldLifetime.Singleton,
                _ => instance,
                WorldServiceOwnership.External,
                WorldServiceRegistrationPolicy.Replace);
        }

        /// <summary>
        /// 用泛型类型作为键登记外部单例，覆盖旧注册但不接管实例生命周期。
        /// </summary>
        public WorldContainerBuilder RegisterExternalInstance<TService>(TService instance)
        {
            return RegisterExternalInstance(typeof(TService), instance);
        }

        /// <summary>
        /// 用作用域生命周期注册泛型工厂，替换同键注册。
        /// </summary>
        public WorldContainerBuilder Register<TService>(Func<IWorldResolver, TService> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            return Register(typeof(TService), WorldLifetime.Scoped, r => factory(r));
        }

        /// <summary>
        /// 注册作用域的默认泛型工厂，不覆盖已有注册。
        /// </summary>
        public WorldContainerBuilder TryRegister<TService>(Func<IWorldResolver, TService> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            return TryRegister(typeof(TService), WorldLifetime.Scoped, r => factory(r));
        }

        /// <summary>
        /// 为泛型契约注册反射构造工厂；实例按指定层级缓存并在解析时创建。
        /// </summary>
        public WorldContainerBuilder RegisterType<TService, TImpl>(WorldLifetime lifetime)
            where TImpl : TService
        {
            return Register(typeof(TService), typeof(TImpl), lifetime, r => WorldActivator.Create(typeof(TImpl), r));
        }

        /// <summary>
        /// 注册用反射构造的作用域实现，替换同契约注册。
        /// </summary>
        public WorldContainerBuilder RegisterType<TService, TImpl>()
            where TImpl : TService
        {
            return RegisterType<TService, TImpl>(WorldLifetime.Scoped);
        }

        /// <summary>
        /// 用运行时类型注册反射构造工厂并覆盖旧注册；在解析时选择构造函数和注入成员。
        /// </summary>
        public WorldContainerBuilder RegisterType(Type serviceType, Type implType, WorldLifetime lifetime)
        {
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));
            if (implType == null) throw new ArgumentNullException(nameof(implType));
            return Register(serviceType, implType, lifetime, r => WorldActivator.Create(implType, r));
        }

        /// <summary>
        /// 按运行时类型注册作用域实现，替换原契约注册。
        /// </summary>
        public WorldContainerBuilder RegisterType(Type serviceType, Type implType)
        {
            return RegisterType(serviceType, implType, WorldLifetime.Scoped);
        }

        /// <summary>
        /// 注册按指定生命周期反射构造的默认实现；保留已有泛型契约注册。
        /// </summary>
        public WorldContainerBuilder TryRegisterType<TService, TImpl>(WorldLifetime lifetime)
            where TImpl : TService
        {
            return TryRegister(typeof(TService), typeof(TImpl), lifetime, r => WorldActivator.Create(typeof(TImpl), r));
        }

        /// <summary>
        /// 注册默认作用域实现，仅在泛型契约未登记时生效。
        /// </summary>
        public WorldContainerBuilder TryRegisterType<TService, TImpl>()
            where TImpl : TService
        {
            return TryRegisterType<TService, TImpl>(WorldLifetime.Scoped);
        }

        /// <summary>
        /// 按运行时类型注册默认反射构造工厂，同一服务类型已有注册时不覆盖。
        /// </summary>
        public WorldContainerBuilder TryRegisterType(Type serviceType, Type implType, WorldLifetime lifetime)
        {
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));
            if (implType == null) throw new ArgumentNullException(nameof(implType));
            return TryRegister(serviceType, implType, lifetime, r => WorldActivator.Create(implType, r));
        }

        /// <summary>
        /// 为未注册的运行时契约补入默认作用域实现。
        /// </summary>
        public WorldContainerBuilder TryRegisterType(Type serviceType, Type implType)
        {
            return TryRegisterType(serviceType, implType, WorldLifetime.Scoped);
        }

        /// <summary>
        /// 为受服务标记约束的契约注册反射构造工厂，并替换原注册。
        /// </summary>
        public WorldContainerBuilder RegisterService<TService, TImpl>(WorldLifetime lifetime)
            where TService : class, IService
            where TImpl : class, TService
        {
            return RegisterType<TService, TImpl>(lifetime);
        }

        /// <summary>
        /// 为受服务标记约束的契约注册作用域实现，并替换原注册。
        /// </summary>
        public WorldContainerBuilder RegisterService<TService, TImpl>()
            where TService : class, IService
            where TImpl : class, TService
        {
            return RegisterService<TService, TImpl>(WorldLifetime.Scoped);
        }

        /// <summary>
        /// 为受服务标记约束的契约补入默认实现，保留已有注册。
        /// </summary>
        public WorldContainerBuilder TryRegisterService<TService, TImpl>(WorldLifetime lifetime)
            where TService : class, IService
            where TImpl : class, TService
        {
            return TryRegisterType<TService, TImpl>(lifetime);
        }

        /// <summary>
        /// 为未注册且受服务标记约束的契约补入默认作用域实现。
        /// </summary>
        public WorldContainerBuilder TryRegisterService<TService, TImpl>()
            where TService : class, IService
            where TImpl : class, TService
        {
            return TryRegisterService<TService, TImpl>(WorldLifetime.Scoped);
        }

        /// <summary>
        /// 覆盖受服务标记约束的契约，使其转发到已登记的目标类型，不接管目标实例。
        /// </summary>
        public WorldContainerBuilder RegisterServiceAlias<TService, TImpl>(WorldLifetime lifetime)
            where TService : class, IService
            where TImpl : class, TService
        {
            return RegisterAlias(typeof(TService), typeof(TImpl), lifetime);
        }

        /// <summary>
        /// 为受服务标记约束的契约设置作用域别名，覆盖旧注册但不接管目标实例。
        /// </summary>
        public WorldContainerBuilder RegisterServiceAlias<TService, TImpl>()
            where TService : class, IService
            where TImpl : class, TService
        {
            return RegisterServiceAlias<TService, TImpl>(WorldLifetime.Scoped);
        }

        /// <summary>
        /// 为未注册且受服务标记约束的契约加入非拥有别名。
        /// </summary>
        public WorldContainerBuilder TryRegisterServiceAlias<TService, TImpl>(WorldLifetime lifetime)
            where TService : class, IService
            where TImpl : class, TService
        {
            return TryRegisterAlias(typeof(TService), typeof(TImpl), lifetime);
        }

        /// <summary>
        /// 为未注册且受服务标记约束的契约加入作用域非拥有别名。
        /// </summary>
        public WorldContainerBuilder TryRegisterServiceAlias<TService, TImpl>()
            where TService : class, IService
            where TImpl : class, TService
        {
            return TryRegisterServiceAlias<TService, TImpl>(WorldLifetime.Scoped);
        }

        /// <summary>
        /// 按指定生命周期注册反射构造实现，不要求契约带服务标记；覆盖旧注册。
        /// </summary>
        public WorldContainerBuilder RegisterServiceType<TService, TImpl>(WorldLifetime lifetime)
            where TImpl : TService
        {
            return RegisterType<TService, TImpl>(lifetime);
        }

        /// <summary>
        /// 注册作用域实现并覆盖旧注册，不要求契约带服务标记。
        /// </summary>
        public WorldContainerBuilder RegisterServiceType<TService, TImpl>()
            where TImpl : TService
        {
            return RegisterServiceType<TService, TImpl>(WorldLifetime.Scoped);
        }

        /// <summary>
        /// 注册不要求服务标记的默认实现，保留已有注册。
        /// </summary>
        public WorldContainerBuilder TryRegisterServiceType<TService, TImpl>(WorldLifetime lifetime)
            where TImpl : TService
        {
            return TryRegisterType<TService, TImpl>(lifetime);
        }

        /// <summary>
        /// 为尚未注册的契约加入默认作用域实现，不要求服务标记。
        /// </summary>
        public WorldContainerBuilder TryRegisterServiceType<TService, TImpl>()
            where TImpl : TService
        {
            return TryRegisterServiceType<TService, TImpl>(WorldLifetime.Scoped);
        }

        /// <summary>
        /// 复制当前生效的注册并创建独立根容器；不执行工厂，调用方负责释放返回的容器。
        /// </summary>
        public WorldContainer Build()
        {
            return new WorldContainer(_map.Values);
        }

        private WorldContainerBuilder RegisterCore(
            Type serviceType,
            Type implType,
            WorldLifetime lifetime,
            Func<IWorldResolver, object> factory,
            WorldServiceOwnership ownership,
            WorldServiceRegistrationPolicy policy)
        {
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));
            if (implType == null) throw new ArgumentNullException(nameof(implType));
            if (factory == null) throw new ArgumentNullException(nameof(factory));

            _map.TryGetValue(serviceType, out var previous);
            _registrationSources.TryGetValue(serviceType, out var previousSource);

            var outcome = WorldServiceRegistrationOutcome.Added;
            if (previous != null)
            {
                switch (policy)
                {
                    case WorldServiceRegistrationPolicy.Replace:
                        outcome = WorldServiceRegistrationOutcome.Replaced;
                        break;
                    case WorldServiceRegistrationPolicy.KeepExisting:
                        outcome = WorldServiceRegistrationOutcome.KeptExisting;
                        break;
                    case WorldServiceRegistrationPolicy.Reject:
                        outcome = WorldServiceRegistrationOutcome.Rejected;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(policy), policy, null);
                }
            }

            _registrations.Add(new WorldServiceRegistration(
                _registrations.Count,
                serviceType,
                implType,
                lifetime,
                ownership,
                policy,
                outcome,
                _currentSourceModuleType,
                previous?.ImplType,
                previous?.Ownership,
                previousSource));

            if (outcome == WorldServiceRegistrationOutcome.Rejected)
            {
                throw new InvalidOperationException(
                    $"World service registration rejected: service={serviceType.FullName}, " +
                    $"implementation={implType.FullName}, source={FormatSource(_currentSourceModuleType)}, " +
                    $"existingImplementation={previous.ImplType.FullName}, existingSource={FormatSource(previousSource)}");
            }

            if (outcome != WorldServiceRegistrationOutcome.KeptExisting)
            {
                _map[serviceType] = new WorldServiceDescriptor(
                    serviceType,
                    implType,
                    lifetime,
                    factory,
                    ownership);
                _registrationSources[serviceType] = _currentSourceModuleType;
            }

            return this;
        }

        private static string FormatSource(Type sourceModuleType)
        {
            return sourceModuleType?.FullName ?? "<root>";
        }
    }
}
