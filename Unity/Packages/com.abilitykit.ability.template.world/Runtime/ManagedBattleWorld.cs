#nullable enable
using System;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.Template.World
{
    /// <summary>
    /// 将单场战斗纳入宿主管理；拥有战斗和本局服务，不自行累积实际时间。
    /// </summary>
    public sealed class ManagedBattleWorld : IWorld
    {
        private WorldCreateOptions? _pendingOptions;
        private BattleWorldSetup? _pendingSetup;
        private WorldContainer? _container;
        private WorldScope? _scope;
        private BattleWorld? _battle;
        private bool _initializing, _ready, _ticking, _disposed;

        internal ManagedBattleWorld(WorldCreateOptions options, BattleWorldSetup setup)
        {
            (_pendingOptions, _pendingSetup) = (options, setup);
            (Id, WorldType, FixedDeltaTime) = (options.Id, options.WorldType, setup.FixedDeltaTime);
        }

        /// <summary>
        /// 创建时确定的稳定对局 ID。
        /// </summary>
        public WorldId Id { get; }

        /// <summary>
        /// 创建时采用的世界类型名。
        /// </summary>
        public string WorldType { get; }

        /// <summary>
        /// 此世界单步接受的固定时间增量，单位为秒。
        /// </summary>
        public float FixedDeltaTime { get; }

        /// <summary>
        /// 已初始化的每局服务解析器；由适配器管理生命周期。
        /// </summary>
        public IWorldResolver Services { get { EnsureReady(); return _scope!; } }

        /// <summary>
        /// 借用战斗入口提交指令和读取结果；调用方不得自行推进或释放。
        /// </summary>
        public BattleWorld Battle { get { EnsureReady(); return _battle!; } }

        /// <summary>
        /// 装配每局服务，解析目标筛选一次，再创建战斗并执行开局回调；失败实例由管理器补偿释放。
        /// </summary>
        public void Initialize()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ManagedBattleWorld));
            var options = _pendingOptions ?? throw new InvalidOperationException("World initialization was already started.");
            var setup = _pendingSetup!;
            _pendingOptions = null;
            _pendingSetup = null;
            _initializing = true;
            try
            {
                var builder = options.ServiceBuilder ?? new WorldContainerBuilder();
                var modules = WorldModulePlanner.Create(options.Modules, $"BattleWorld[{Id}/{WorldType}]");
                foreach (var entry in modules.Entries) builder.AddModule(entry.Module);
                builder.RegisterInstance(Id);
                builder.RegisterExternalInstance(setup.Definition);

                _container = builder.Build();
                _scope = _container.CreateScope();
                IBattleTargetFilter? filter = null;
                var filterType = typeof(IBattleTargetFilter);
                if (_container.IsRegistered(filterType))
                {
                    if (_container.GetDescriptor(filterType).Lifetime == WorldLifetime.Transient)
                        throw new InvalidOperationException("The battle target filter must have singleton or scoped lifetime.");
                    filter = _scope.Resolve<IBattleTargetFilter>() ??
                        throw new InvalidOperationException("The registered battle target filter returned null.");
                }
                _battle = setup.Definition.CreateWorld(filter);
                setup.Initialize?.Invoke(_battle, _scope);
                _ready = true;
            }
            finally { _initializing = false; }
        }

        /// <summary>
        /// 只在 deltaTime 等于 FixedDeltaTime 时推进一步；不累计时间，不接受渲染帧增量。
        /// </summary>
        public void Tick(float deltaTime)
        {
            EnsureReady();
            if (deltaTime != FixedDeltaTime)
                throw new ArgumentOutOfRangeException(nameof(deltaTime), "Use the world's FixedDeltaTime to advance exactly one step.");
            if (_ticking) throw new InvalidOperationException("Cannot tick a battle world recursively.");
            _ticking = true;
            try { _battle!.Step(); }
            finally { _ticking = false; }
        }

        /// <summary>
        /// 依次释放战斗、作用域和根容器；可补偿部分初始化，可重复调用，不可在初始化或推进回调中调用。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            if (_initializing || _ticking) throw new InvalidOperationException("Cannot dispose a world during initialization or ticking.");
            _disposed = true;
            _ready = false;
            _pendingOptions = null;
            _pendingSetup = null;
            var battle = _battle;
            var scope = _scope;
            var container = _container;
            _battle = null;
            _scope = null;
            _container = null;
            try { battle?.Dispose(); }
            finally
            {
                try { scope?.Dispose(); }
                finally { container?.Dispose(); }
            }
        }

        private void EnsureReady()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ManagedBattleWorld));
            if (!_ready) throw new InvalidOperationException("The battle world is not initialized.");
        }
    }
}
