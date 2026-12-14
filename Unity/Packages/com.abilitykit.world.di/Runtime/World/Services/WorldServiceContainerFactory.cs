using System;
using System.Reflection;
using AbilityKit.Core.Logging;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services.Attributes;

namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 创建可选默认模块和特性扫描的装配构建器，不创建容器或解析服务。
    /// </summary>
    public static class WorldServiceContainerFactory
    {
        /// <summary>
        /// 默认模块可用时通过反射添加它；模块缺失时仍返回构建器，配置异常记录后不回滚已写入的注册。
        /// </summary>
        public static WorldContainerBuilder CreateDefaultOnly()
        {
            var builder = new WorldContainerBuilder();
            var type = Type.GetType("AbilityKit.Ability.World.Services.DefaultWorldServicesModule, AbilityKit.Ability");
            if (type != null && typeof(IWorldModule).IsAssignableFrom(type))
            {
                try
                {
                    var module = Activator.CreateInstance(type) as IWorldModule;
                    if (module != null)
                    {
                        builder.AddModule(module);
                    }
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, "[WorldServiceContainerFactory] create DefaultWorldServicesModule failed");
                }
            }
            return builder;
        }

        /// <summary>
        /// 在默认模块之后扫描显式程序集，可按命名空间前缀筛选；空程序集列表不扫描。
        /// </summary>
        public static WorldContainerBuilder CreateWithAttributes(WorldServiceProfile profile, Assembly[] scanAssemblies, string[] namespacePrefixes = null)
        {
            var builder = CreateDefaultOnly();
            builder.AddModule(new AttributeWorldServicesModule(profile, scanAssemblies, namespacePrefixes));
            return builder;
        }

        /// <summary>
        /// 在默认模块之后按需扫描当前已加载的程序集，可按命名空间前缀筛选。
        /// </summary>
        public static WorldContainerBuilder CreateWithAttributes(WorldServiceProfile profile, bool scanAllLoadedAssemblies, string[] namespacePrefixes = null)
        {
            var builder = CreateDefaultOnly();
            builder.AddModule(new AttributeWorldServicesModule(profile, scanAllLoadedAssemblies, namespacePrefixes));
            return builder;
        }

        /// <summary>
        /// 使用显式程序集列表补充特性注册，不筛选命名空间。
        /// </summary>
        public static WorldContainerBuilder Create(WorldServiceProfile profile, params Assembly[] scanAssemblies)
        {
            return CreateWithAttributes(profile, scanAssemblies, null);
        }

        /// <summary>
        /// 按开关决定是否扫描当前已加载程序集，不筛选命名空间。
        /// </summary>
        public static WorldContainerBuilder Create(WorldServiceProfile profile, bool scanAllLoadedAssemblies)
        {
            return CreateWithAttributes(profile, scanAllLoadedAssemblies, null);
        }
    }
}
