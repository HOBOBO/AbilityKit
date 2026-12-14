using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host.Builder.Components;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.Host.WorldBlueprints;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.Management;

namespace AbilityKit.Ability.Host.Builder
{
    /// <summary>
    /// 按当前配置创建宿主；组件和模块实例按引用复用，不替调用方管理装卸生命周期。
    /// </summary>
    public sealed class WorldHostBuilder : IWorldHostBuilder
    {
        private IWorldFactory _worldFactory;
        private IConnectionManager _connectionManager;
        private ITimeDriver _timeDriver;
        private IInputDriver _inputDriver;
        private ISnapshotProvider _snapshotProvider;
        private IWorldBlueprintRegistry _blueprintRegistry;
        private readonly List<IHostRuntimeModule> _modules = new List<IHostRuntimeModule>();

        private WorldHostBuilder()
        {
        }

        /// <summary>
        /// 返回未选择工厂、组件或模块的空构建器。
        /// </summary>
        public static WorldHostBuilder Create() => new WorldHostBuilder();

        /// <summary>
        /// 替换实际世界构造工厂，参数不得为空；若同时配置蓝图，将先应用蓝图再构造。
        /// </summary>
        public IWorldHostBuilder SetWorldFactory(IWorldFactory factory)
        {
            _worldFactory = factory ?? throw new ArgumentNullException(nameof(factory));
            return this;
        }

        /// <summary>
        /// 选择构建时附加的连接管理器；传空可取消附加，不启动监听。
        /// </summary>
        public IWorldHostBuilder SetConnectionManager(IConnectionManager connectionManager)
        {
            _connectionManager = connectionManager;
            return this;
        }

        /// <summary>
        /// 选择构建时绑定的时间驱动；传空可取消绑定，不启动推进。
        /// </summary>
        public IWorldHostBuilder SetTimeDriver(ITimeDriver timeDriver)
        {
            _timeDriver = timeDriver;
            return this;
        }

        /// <summary>
        /// 选择构建时绑定的输入驱动；传空可取消绑定，此设置不决定会话的同步模式。
        /// </summary>
        public IWorldHostBuilder SetInputDriver(IInputDriver inputDriver)
        {
            _inputDriver = inputDriver;
            return this;
        }

        /// <summary>
        /// 指定构建时注册的宿主级快照入口；传空可清除配置，不会把它登记到各世界的服务容器中。
        /// </summary>
        public IWorldHostBuilder SetSnapshotProvider(ISnapshotProvider snapshotProvider)
        {
            _snapshotProvider = snapshotProvider;
            return this;
        }

        /// <summary>
        /// 设置创建世界前使用的蓝图表；传空可取消该步骤。
        /// </summary>
        public IWorldHostBuilder SetBlueprintRegistry(IWorldBlueprintRegistry blueprintRegistry)
        {
            _blueprintRegistry = blueprintRegistry;
            return this;
        }

        /// <summary>
        /// 把非空模块追加到安装列表；忽略空值，允许重复，不立即安装。
        /// </summary>
        public IWorldHostBuilder AddModule(IHostRuntimeModule module)
        {
            if (module != null)
            {
                _modules.Add(module);
            }
            return this;
        }

        /// <summary>
        /// 立即枚举并按原顺序追加非空模块；枚举异常传播，已追加条目不撤销。
        /// </summary>
        public IWorldHostBuilder AddModules(IEnumerable<IHostRuntimeModule> modules)
        {
            if (modules != null)
            {
                foreach (var m in modules)
                {
                    if (m != null)
                    {
                        _modules.Add(m);
                    }
                }
            }
            return this;
        }

        /// <summary>
        /// 执行与带选项构建相同的装配，仅返回宿主；不创建世界或自行启动驱动。
        /// </summary>
        public IWorldHost Build()
        {
            var (host, _) = BuildWithOptions();
            return host;
        }

        /// <summary>
        /// 创建新宿主和实际使用的回调选项，依次附加连接、时间、输入组件，注册快照入口，再按追加顺序安装模块。
        /// 组件或模块抛出异常时不自动拆除已完成装配；构建器不保证外部组件可重复附加。
        /// </summary>
        public (IWorldHost Host, HostRuntimeOptions Options) BuildWithOptions()
        {
            IWorldFactory worldFactory = _worldFactory;

            if (worldFactory == null)
            {
                worldFactory = new DefaultWorldFactory(_blueprintRegistry);
            }
            else if (_blueprintRegistry != null)
            {
                worldFactory = new WorldBlueprintWorldFactory(worldFactory, _blueprintRegistry);
            }

            var worldManager = new WorldManager(worldFactory);

            var options = new HostRuntimeOptions();

            var runtime = new HostRuntime(worldManager, options);

            /*
             * 先接好基础组件和功能，再安装依赖它们的模块；失败时已完成的装配不自动撤销。
             */
            if (_connectionManager != null)
            {
                _connectionManager.Attach(runtime);
            }

            if (_timeDriver != null)
            {
                _timeDriver.Attach(runtime, options);
            }

            if (_inputDriver != null)
            {
                _inputDriver.Attach(runtime, options);
            }

            if (_snapshotProvider != null)
            {
                _snapshotProvider.Register(runtime.Features);
            }

            foreach (var module in _modules)
            {
                module.Install(runtime, options);
            }

            return (runtime, options);
        }
    }
}
