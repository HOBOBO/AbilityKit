using AbilityKit.Ability.World.Diagnostics;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 将模块规划及服务注册历史转换为装配诊断报告，不解析服务。
    /// </summary>
    public static class WorldCompositionReportBuilder
    {
        /// <summary>
        /// 复制非空计划及构建器的诊断条目，保留相应顺序；后续装配变更不反映到报告。
        /// </summary>
        public static WorldCompositionReport Create(
            string worldId,
            string worldType,
            WorldModulePlan modulePlan,
            WorldContainerBuilder containerBuilder)
        {
            var report = new WorldCompositionReport(worldId, worldType);
            if (modulePlan != null)
            {
                for (var i = 0; i < modulePlan.Entries.Count; i++)
                {
                    var entry = modulePlan.Entries[i];
                    report.AddModule(new WorldCompositionReport.ModuleEntry(
                        i,
                        entry.SourceIndex,
                        entry.Order,
                        entry.Id,
                        entry.ModuleType.FullName));
                }
            }

            if (containerBuilder != null)
            {
                for (var i = 0; i < containerBuilder.Registrations.Count; i++)
                {
                    var registration = containerBuilder.Registrations[i];
                    report.AddServiceRegistration(
                        new WorldCompositionReport.ServiceRegistrationEntry(
                            registration.Sequence,
                            registration.ServiceType.FullName,
                            registration.ImplementationType.FullName,
                            registration.Lifetime.ToString(),
                            registration.Ownership.ToString(),
                            registration.Policy.ToString(),
                            registration.Outcome.ToString(),
                            registration.SourceModuleType?.FullName,
                            registration.PreviousImplementationType?.FullName,
                            registration.PreviousOwnership?.ToString(),
                            registration.PreviousSourceModuleType?.FullName));
                }
            }

            return report;
        }
    }
}
