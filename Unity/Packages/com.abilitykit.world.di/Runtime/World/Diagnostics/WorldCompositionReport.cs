using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.World.Diagnostics
{
    /// <summary>
    /// 记录一次装配的诊断信息；列表按追加顺序暴露实时视图，发布后不宜继续修改。
    /// </summary>
    public sealed class WorldCompositionReport
    {
        /// <summary>
        /// 用指定世界信息和当前 UTC 时间创建空报告。
        /// </summary>
        public WorldCompositionReport(string worldId, string worldType)
        {
            WorldId = worldId;
            WorldType = worldType;
            CreatedUtc = DateTime.UtcNow;
        }

        /// <summary>
        /// 报告关联的世界标识。
        /// </summary>
        public string WorldId { get; }
        /// <summary>
        /// 报告关联的世界实现类型标识。
        /// </summary>
        public string WorldType { get; }
        /// <summary>
        /// 创建报告时的 UTC 墙钟时间，不用于世界推进。
        /// </summary>
        public DateTime CreatedUtc { get; }

        /// <summary>
        /// 按追加顺序访问已记录的装配模块。
        /// </summary>
        public IReadOnlyList<ModuleEntry> Modules => _modules;
        /// <summary>
        /// 按追加顺序访问已记录的安装器类型名。
        /// </summary>
        public IReadOnlyList<string> Installers => _installers;
        /// <summary>
        /// 按追加顺序访问已记录的服务名，不发起容器查询。
        /// </summary>
        public IReadOnlyList<string> RegisteredServices => _registeredServices;
        /// <summary>
        /// 按追加顺序访问注册尝试，包含未生效的条目。
        /// </summary>
        public IReadOnlyList<ServiceRegistrationEntry> ServiceRegistrations => _serviceRegistrations;

        private readonly List<ModuleEntry> _modules = new List<ModuleEntry>(32);
        private readonly List<string> _installers = new List<string>(16);
        private readonly List<string> _registeredServices = new List<string>(128);
        private readonly List<ServiceRegistrationEntry> _serviceRegistrations = new List<ServiceRegistrationEntry>(128);

        /// <summary>
        /// 在末尾追加模块记录，不排序或去重。
        /// </summary>
        public void AddModule(ModuleEntry entry) => _modules.Add(entry);
        /// <summary>
        /// 在末尾追加安装器名称，不解析类型。
        /// </summary>
        public void AddInstaller(string installerType) => _installers.Add(installerType);
        /// <summary>
        /// 在末尾追加服务名称，不修改实际服务注册。
        /// </summary>
        public void AddRegisteredService(string serviceType) => _registeredServices.Add(serviceType);
        /// <summary>
        /// 在末尾追加一次注册尝试的诊断记录，不要求尝试成功。
        /// </summary>
        public void AddServiceRegistration(ServiceRegistrationEntry entry) => _serviceRegistrations.Add(entry);

        /// <summary>
        /// 描述一项计划中的模块及其位置，不持有模块实例。
        /// </summary>
        public readonly struct ModuleEntry
        {
            /// <summary>
            /// 保存计划位置、输入位置和诊断标识，不执行校验。
            /// </summary>
            public ModuleEntry(int index, int sourceIndex, int order, string id, string type)
            {
                Index = index;
                SourceIndex = sourceIndex;
                Order = order;
                Id = id;
                Type = type;
            }

            /// <summary>
            /// 模块在规划结果中的零基位置。
            /// </summary>
            public int Index { get; }
            /// <summary>
            /// 模块在规划输入中的零基位置。
            /// </summary>
            public int SourceIndex { get; }
            /// <summary>
            /// 模块的原始排序值，不等同于计划位置。
            /// </summary>
            public int Order { get; }
            /// <summary>
            /// 模块的可选逻辑标识。
            /// </summary>
            public string Id { get; }
            /// <summary>
            /// 模块的类型名，用于诊断展示。
            /// </summary>
            public string Type { get; }
        }

        /// <summary>
        /// 以可展示值保存一次注册尝试及被比较的旧注册信息。
        /// </summary>
        public readonly struct ServiceRegistrationEntry
        {
            /// <summary>
            /// 保存注册尝试的诊断字段，不执行注册或解析。
            /// </summary>
            public ServiceRegistrationEntry(
                int sequence,
                string serviceType,
                string implementationType,
                string lifetime,
                string ownership,
                string policy,
                string outcome,
                string sourceModuleType,
                string previousImplementationType,
                string previousOwnership,
                string previousSourceModuleType)
            {
                Sequence = sequence;
                ServiceType = serviceType;
                ImplementationType = implementationType;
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
            /// 尝试在原始注册历史中的零基序号。
            /// </summary>
            public int Sequence { get; }
            /// <summary>
            /// 此次尝试的服务键类型名。
            /// </summary>
            public string ServiceType { get; }
            /// <summary>
            /// 此次尝试登记的实现类型名，不代表已解析的对象类型。
            /// </summary>
            public string ImplementationType { get; }
            /// <summary>
            /// 此次尝试声明的缓存层级名称。
            /// </summary>
            public string Lifetime { get; }
            /// <summary>
            /// 此次尝试声明的实例归属名称。
            /// </summary>
            public string Ownership { get; }
            /// <summary>
            /// 重复注册的处理策略名称。
            /// </summary>
            public string Policy { get; }
            /// <summary>
            /// 此次注册尝试的结果名称。
            /// </summary>
            public string Outcome { get; }
            /// <summary>
            /// 本次登记来源的模块类型名；直接注册时可能无值。
            /// </summary>
            public string SourceModuleType { get; }
            /// <summary>
            /// 旧注册的实现类型名；没有旧注册时无值。
            /// </summary>
            public string PreviousImplementationType { get; }
            /// <summary>
            /// 旧注册的实例归属名称；没有旧注册时无值。
            /// </summary>
            public string PreviousOwnership { get; }
            /// <summary>
            /// 旧注册来源的模块类型名；没有来源模块时无值。
            /// </summary>
            public string PreviousSourceModuleType { get; }
        }
    }
}
