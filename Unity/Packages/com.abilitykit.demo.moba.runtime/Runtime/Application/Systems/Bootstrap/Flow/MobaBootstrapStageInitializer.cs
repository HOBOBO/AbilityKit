using System;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
#endif

namespace AbilityKit.Demo.Moba.Systems.Bootstrap.Flow
{
    /// <summary>
    /// 首次使用时注册启动阶段，生成清单未接入时才允许开发构建回退。
    /// </summary>
    public static class MobaBootstrapStageInitializer
    {
        private static bool _initialized;
        internal static bool IsInitializing { get; private set; }

        /// <summary>
        /// 重复调用保留原实例。初始化失败时只撤销本批注册，允许后续重试。
        /// </summary>
        public static void Initialize()
        {
            lock (MobaBootstrapStageRegistry.Sync)
            {
                if (_initialized) return;
                if (IsInitializing)
                {
                    throw new InvalidOperationException("Recursive MOBA bootstrap stage initialization is not supported.");
                }

                IsInitializing = true;
                var registeredBefore = MobaBootstrapStageRegistry.Count;
                try
                {
                    var generated = MobaGeneratedBootstrapStageManifest.RegisterAll();
                    var added = MobaBootstrapStageRegistry.Count - registeredBefore;
                    if (generated != added)
                    {
                        throw new InvalidOperationException(
                            $"MOBA bootstrap stage manifest count mismatch: generated={generated}, registered={added}.");
                    }
                    if (generated == 0) RegisterFallback();
                    _initialized = true;
                }
                catch
                {
                    MobaBootstrapStageRegistry.RollbackPendingTo(registeredBefore);
                    throw;
                }
                finally
                {
                    IsInitializing = false;
                }
            }
        }

        private static void RegisterFallback()
        {
            const string disabledMessage = "The generated MOBA bootstrap stage manifest is empty and reflection fallback is disabled.";
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
            throw new InvalidOperationException(disabledMessage);
#else
            if (AppContext.TryGetSwitch("AbilityKit.Moba.DisableBootstrapStageReflectionFallback", out var disabled) && disabled)
                throw new InvalidOperationException(disabledMessage);

            foreach (var stage in CreateReflectedStages(typeof(MobaBootstrapStageInitializer).Assembly.GetTypes()))
                MobaBootstrapStageRegistry.Register(stage);
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal static MobaBootstrapStageBase[] CreateReflectedStages(IEnumerable<Type> types)
        {
            var declared = types.Where(type => type.IsDefined(typeof(MobaBootstrapStageAttribute), false))
                .OrderBy(type => type.FullName.Replace('+', '.'), StringComparer.Ordinal)
                .ToArray();
            if (declared.Length == 0)
                throw new InvalidOperationException("No MOBA bootstrap stages were discovered.");

            return declared.Select(type => MobaManifestActivation.Create<MobaBootstrapStageBase>(type, "bootstrap stage")).ToArray();
        }
#endif
    }

    /// <summary>
    /// 为世界模块和控制台提供同一个可重试的启动阶段入口。
    /// </summary>
    public static class MobaBootstrapFlowModule
    {
        /// <summary>
        /// 确保启动阶段已注册，不在此处冻结依赖计划。
        /// </summary>
        public static void EnsureInitialized()
        {
            MobaBootstrapStageInitializer.Initialize();
        }
    }
}
