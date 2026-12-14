using System;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 指定同一个服务类型已有注册时的处理方式。
    /// </summary>
    public enum WorldServiceRegistrationPolicy
    {
        /// <summary>
        /// 用本次描述符替换已有注册。
        /// </summary>
        Replace,
        /// <summary>
        /// 保留已有描述符，并在历史中记录此次尝试。
        /// </summary>
        KeepExisting,
        /// <summary>
        /// 记录冲突后抛出异常，已有注册保持不变。
        /// </summary>
        Reject
    }

    /// <summary>
    /// 记录一次注册尝试对生效注册的影响。
    /// </summary>
    public enum WorldServiceRegistrationOutcome
    {
        /// <summary>
        /// 服务类型此前未登记，本次注册生效。
        /// </summary>
        Added,
        /// <summary>
        /// 服务类型已有注册，本次描述符替换原值。
        /// </summary>
        Replaced,
        /// <summary>
        /// 已有描述符仍生效，本次尝试仅进入诊断历史。
        /// </summary>
        KeptExisting,
        /// <summary>
        /// 已有描述符仍生效，本次尝试触发注册异常。
        /// </summary>
        Rejected
    }

    /// <summary>
    /// 表示某个服务入口是否负责管理实例生命周期。
    /// </summary>
    public enum WorldServiceOwnership
    {
        /// <summary>
        /// 按生命周期规则初始化实例；受管的缓存实例进入释放队列，瞬时实例不进入。
        /// </summary>
        Container,
        /// <summary>
        /// 当前注册不初始化或释放实例；实例可由外部调用方或另一个拥有它的注册管理。
        /// </summary>
        External
    }

    /// <summary>
    /// 记录一次注册尝试及其前置状态，用于装配诊断，不参与运行时解析。
    /// </summary>
    public readonly struct WorldServiceRegistration
    {
        /// <summary>
        /// 保存当前尝试和旧注册的诊断信息；未提供的实现类型回退到服务类型。
        /// </summary>
        public WorldServiceRegistration(
            int sequence,
            Type serviceType,
            Type implementationType,
            WorldLifetime lifetime,
            WorldServiceOwnership ownership,
            WorldServiceRegistrationPolicy policy,
            WorldServiceRegistrationOutcome outcome,
            Type sourceModuleType,
            Type previousImplementationType,
            WorldServiceOwnership? previousOwnership,
            Type previousSourceModuleType)
        {
            Sequence = sequence;
            ServiceType = serviceType ?? throw new ArgumentNullException(nameof(serviceType));
            ImplementationType = implementationType ?? serviceType;
            Lifetime = lifetime;
            Ownership = ownership;
            Policy = policy;
            Outcome = outcome;
            SourceModuleType = sourceModuleType;
            PreviousImplementationType = previousImplementationType;
            PreviousOwnership = previousOwnership;
            PreviousSourceModuleType = previousSourceModuleType;
        }

        /// <summary>
        /// 该次尝试在构建器历史中的零基位置。
        /// </summary>
        public int Sequence { get; }
        /// <summary>
        /// 此次尝试使用的服务键类型。
        /// </summary>
        public Type ServiceType { get; }
        /// <summary>
        /// 此次尝试登记的实现类型，不一定是工厂产物的运行时类型。
        /// </summary>
        public Type ImplementationType { get; }
        /// <summary>
        /// 本次尝试声明的缓存层级，即使尝试未生效也保留。
        /// </summary>
        public WorldLifetime Lifetime { get; }
        /// <summary>
        /// 本次尝试声明的实例归属。
        /// </summary>
        public WorldServiceOwnership Ownership { get; }
        /// <summary>
        /// 本次尝试采用的冲突处理策略。
        /// </summary>
        public WorldServiceRegistrationPolicy Policy { get; }
        /// <summary>
        /// 本次尝试实际产生的登记结果。
        /// </summary>
        public WorldServiceRegistrationOutcome Outcome { get; }
        /// <summary>
        /// 写入此次注册的模块类型；直接操作构建器时为空。
        /// </summary>
        public Type SourceModuleType { get; }
        /// <summary>
        /// 同键此前登记的实现类型；没有旧注册时为空。
        /// </summary>
        public Type PreviousImplementationType { get; }
        /// <summary>
        /// 同键此前登记的实例归属；没有旧注册时无值。
        /// </summary>
        public WorldServiceOwnership? PreviousOwnership { get; }
        /// <summary>
        /// 旧注册的模块类型；没有旧注册或旧注册直接写入时为空。
        /// </summary>
        public Type PreviousSourceModuleType { get; }
    }
}
