using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host.Builder.Components;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.Host.WorldBlueprints;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Builder
{
    /// <summary>
    /// 选择世界构造工厂、可选宿主组件与模块，统一装配为世界宿主。
    /// </summary>
    public interface IWorldHostBuilder
    {
        /// <summary>
        /// 指定创建世界时实际使用的构造工厂；蓝图只配置选项，不能替代该工厂。
        /// </summary>
        IWorldHostBuilder SetWorldFactory(IWorldFactory factory);

        /// <summary>
        /// 选择构建时附加到宿主的连接管理器，不负责启动传输。
        /// </summary>
        IWorldHostBuilder SetConnectionManager(IConnectionManager connectionManager);

        /// <summary>
        /// 选择构建时绑定的时间驱动，不指定启动时机。
        /// </summary>
        IWorldHostBuilder SetTimeDriver(ITimeDriver timeDriver);

        /// <summary>
        /// 选择构建时绑定的输入驱动；驱动器的存在不决定同步模式。
        /// </summary>
        IWorldHostBuilder SetInputDriver(IInputDriver inputDriver);

        /// <summary>
        /// 选择登记到宿主功能表的快照入口，不指定各世界的快照服务。
        /// </summary>
        IWorldHostBuilder SetSnapshotProvider(ISnapshotProvider snapshotProvider);

        /// <summary>
        /// 指定世界构造前用于查找配置蓝图的注册表。
        /// </summary>
        IWorldHostBuilder SetBlueprintRegistry(IWorldBlueprintRegistry blueprintRegistry);

        /// <summary>
        /// 追加构建时安装的宿主模块，不在登记时执行安装回调。
        /// </summary>
        IWorldHostBuilder AddModule(IHostRuntimeModule module);

        /// <summary>
        /// 将多个模块按枚举顺序加入装配列表。
        /// </summary>
        IWorldHostBuilder AddModules(IEnumerable<IHostRuntimeModule> modules);

        /// <summary>
        /// 完成组件附加及模块安装，仅返回宿主，不隐式创建世界。
        /// </summary>
        IWorldHost Build();

        /// <summary>
        /// 返回装配完成的宿主和它实际使用的回调选项，供后续绑定同一实例。
        /// </summary>
        (IWorldHost Host, HostRuntimeOptions Options) BuildWithOptions();
    }
}
