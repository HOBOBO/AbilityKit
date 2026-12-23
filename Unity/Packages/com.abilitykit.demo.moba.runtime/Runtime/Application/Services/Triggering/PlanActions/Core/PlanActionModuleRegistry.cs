using System;
using System.Collections.Generic;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Reflection;
#endif
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;
using IPlanActionModule = AbilityKit.Triggering.Runtime.Plan.IPlanActionModule;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 为执行服务和诊断目录提供同一组动作模块及其描述信息。
    /// </summary>
    [WorldService(typeof(PlanActionModuleRegistry), isDefault: false)]
    public sealed class PlanActionModuleRegistry : IService
    {
        /// <summary>
        /// 按注册顺序排列的模块实例。
        /// </summary>
        public IPlanActionModule[] Modules { get; }

        /// <summary>
        /// 与模块数组按索引对应的动作元数据。
        /// </summary>
        public MobaPlanActionDescriptor[] Descriptors { get; }

        /// <summary>
        /// 为世界服务加载本程序集的默认动作，模块和描述符按清单顺序一一对应。
        /// </summary>
        public PlanActionModuleRegistry()
        {
            Descriptors = ResolveDefaultDescriptors(MobaGeneratedPlanActionManifest.CreateDescriptors());
            Modules = ExtractModules(Descriptors);
        }

        /// <summary>
        /// 仅采用调用方传入的模块及其顺序，不合并默认清单，也不触发反射发现。
        /// </summary>
        public PlanActionModuleRegistry(IPlanActionModule[] modules)
        {
            Modules = modules ?? Array.Empty<IPlanActionModule>();
            Descriptors = CreateDescriptors(Modules);
        }

        /// <summary>
        /// 非空清单必须直接通过实例校验。仅编辑器和开发构建在清单为空时允许本程序集回退。
        /// </summary>
        internal static MobaPlanActionDescriptor[] ResolveDefaultDescriptors(MobaPlanActionDescriptor[] generated)
        {
            if (generated.Length > 0)
            {
                ValidateDescriptors(generated, "generated manifest");
                return generated;
            }

            const string disabledMessage = "The generated MOBA plan action manifest is empty and reflection fallback is disabled.";
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
            throw new InvalidOperationException(disabledMessage);
#else
            if (AppContext.TryGetSwitch("AbilityKit.Moba.DisablePlanActionReflectionFallback", out var disabled) && disabled)
                throw new InvalidOperationException(disabledMessage);

            var reflected = CreateDescriptorsByReflection();
            if (reflected.Length == 0)
                throw new InvalidOperationException("The MOBA plan action reflection fallback found no modules.");
            ValidateDescriptors(reflected, "reflection fallback");
            return reflected;
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static MobaPlanActionDescriptor[] CreateDescriptorsByReflection()
        {
            var descriptors = new List<MobaPlanActionDescriptor>();
            foreach (var type in typeof(PlanActionModuleRegistry).Assembly.GetTypes())
            {
                var attribute = type.GetCustomAttribute<PlanActionModuleAttribute>(inherit: false);
                if (attribute == null) continue;
                if (type.IsAbstract || type.ContainsGenericParameters || !typeof(IPlanActionModule).IsAssignableFrom(type) ||
                    type.GetConstructor(Type.EmptyTypes) == null)
                {
                    throw new InvalidOperationException(
                        $"Declared MOBA plan action module '{type.FullName}' cannot be instantiated by reflection fallback.");
                }

                if (!(Activator.CreateInstance(type) is IPlanActionModule module))
                    throw new InvalidOperationException($"Reflection fallback created no MOBA plan action module for '{type.FullName}'.");
                descriptors.Add(new MobaPlanActionDescriptor(attribute.Order, type.FullName ?? type.Name, GetActionName(module), module));
            }

            descriptors.Sort(static (left, right) =>
            {
                var order = left.Order.CompareTo(right.Order);
                return order != 0 ? order : string.CompareOrdinal(left.ModuleName, right.ModuleName);
            });
            return descriptors.ToArray();
        }
#endif

        private static void ValidateDescriptors(MobaPlanActionDescriptor[] descriptors, string source)
        {
            var owners = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < descriptors.Length; i++)
            {
                var descriptor = descriptors[i];
                if (descriptor.Module == null)
                {
                    throw new InvalidOperationException(
                        $"MOBA plan action descriptor '{descriptor.ModuleName}' from {source} has no module instance.");
                }

                if (string.IsNullOrWhiteSpace(descriptor.ActionName))
                {
                    throw new InvalidOperationException(
                        $"MOBA plan action module '{descriptor.ModuleName}' from {source} has an empty action name.");
                }

                if (owners.TryGetValue(descriptor.ActionName, out var previousModule))
                {
                    throw new InvalidOperationException(
                        $"Duplicate MOBA plan action name '{descriptor.ActionName}' in {source}: '{previousModule}' and '{descriptor.ModuleName}'.");
                }
                owners.Add(descriptor.ActionName, descriptor.ModuleName);
            }
        }

        private static MobaPlanActionDescriptor[] CreateDescriptors(IPlanActionModule[] modules)
        {
            if (modules == null || modules.Length == 0) return Array.Empty<MobaPlanActionDescriptor>();

            var descriptors = new MobaPlanActionDescriptor[modules.Length];
            for (int i = 0; i < modules.Length; i++)
            {
                var module = modules[i];
                descriptors[i] = new MobaPlanActionDescriptor(0, module?.GetType().FullName ?? string.Empty, GetActionName(module), module);
            }

            return descriptors;
        }

        private static IPlanActionModule[] ExtractModules(MobaPlanActionDescriptor[] descriptors)
        {
            if (descriptors == null || descriptors.Length == 0) return Array.Empty<IPlanActionModule>();

            var modules = new IPlanActionModule[descriptors.Length];
            for (int i = 0; i < descriptors.Length; i++)
            {
                modules[i] = descriptors[i].Module;
            }

            return modules;
        }

        private static string GetActionName(IPlanActionModule module)
        {
            return module is IMobaPlanActionMetadata metadata ? metadata.ActionName : null;
        }

        /// <summary>
        /// 使用当前程序集的默认发现策略创建注册表。
        /// </summary>
        public static PlanActionModuleRegistry CreateDefault()
        {
            return new PlanActionModuleRegistry();
        }

        /// <summary>
        /// 注册表不持有需要单独释放的资源。
        /// </summary>
        public void Dispose()
        {
        }
    }
}
