using System;
using AbilityKit.Demo.Moba.Share;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 按来源路由绑定时钟与玩法投影模块，路由退役后立即停止消费。
    /// </summary>
    public sealed class BattleGameplayPresentationFeature : IGamePhaseFeature
    {
        private readonly GameplayPresentationProfileCatalog _profiles;
        private readonly GameplayPresentationModuleRegistry _modules;
        private IBattleGameplayPresentationSource _context;
        private BattleGameplayPresentationState _state;
        private readonly BattleSubscriptionGroup _subscriptions = new BattleSubscriptionGroup();
        private BattleSnapshotBinding _binding;
        private BattleSnapshotSubscriptionScope _scope;
        private bool _hasBoundDispatcher;

        /// <summary>
        /// 使用标准玩法资料与模块注册表创建投影入口。
        /// </summary>
        public BattleGameplayPresentationFeature()
            : this(null, null)
        {
        }

        internal BattleGameplayPresentationFeature(
            GameplayPresentationProfileCatalog profiles = null,
            GameplayPresentationModuleRegistry modules = null)
        {
            _profiles = profiles ?? UnityGameplayPresentationProfileCatalogLoader.Default;
            _modules = modules ?? GameplayPresentationModuleRegistry.Default;
        }

        /// <summary>
        /// 取得纯投影来源并尝试建立绑定；相同来源和状态的重复挂载复用订阅。
        /// 更换任一目标时先撤销旧绑定，避免回调继续写入旧状态。
        /// </summary>
        public void OnAttach(in GamePhaseContext ctx)
        {
            var source = ctx.RequireFeature<IBattleGameplayPresentationSource>(nameof(BattleGameplayPresentationFeature));
            if (!ReferenceEquals(_context, source) || !ReferenceEquals(_state, ctx.GameplayPresentation))
            {
                ClearSubscriptions();
                if (!ReferenceEquals(_state, ctx.GameplayPresentation)) _hasBoundDispatcher = false;
            }
            _context = source;
            _state = ctx.GameplayPresentation;
            TryBind();
        }

        /// <summary>
        /// 检查路由更换或换代，建立新绑定；绑定失败继续传给阶段宿主。
        /// </summary>
        public void Tick(in GamePhaseContext ctx, float deltaTime)
        {
            TryBind();
        }

        private void TryBind()
        {
            if (_state == null || _context == null) return;
            if (!_context.TryGetFrameSnapshots(out var snapshots))
            {
                ClearSubscriptions();
                return;
            }
            if (_scope != null && _binding.IsFor(_context)) return;
            ClearSubscriptions();
            var binding = new BattleSnapshotBinding(_context, snapshots);
            try
            {
                var launch = _context.LaunchSpec;
                if (_hasBoundDispatcher && !IsSameMatch(launch.GameplayId, launch.MatchId))
                    _state.Reset();
                if (launch.GameplayId > 0)
                {
                    _state.SetLaunch(launch.GameplayId, launch.Players,
                        _context.ResolveLocalControlPlayerId(), launch.TickRate, launch.MatchId);
                    var profile = _profiles.Get(launch.GameplayId);
                    _state.SelectModules(launch.GameplayId, profile.HudModuleId,
                        profile.ProjectionModuleId, profile.SettlementModuleId);
                }
                _hasBoundDispatcher = true;
                _scope = _subscriptions.Add(new BattleSnapshotSubscriptionScope(in binding));
                var state = _state;
                _scope.Subscribe<GameplayClockData>(GameplayClockSnapshotRoute.OpCode,
                    (_, value) => state.Apply(in value));
                if (launch.GameplayId > 0)
                {
                    var projection = _subscriptions.Add(_modules.CreateProjection(_state.ProjectionModuleId));
                    projection.Bind(_scope, state);
                }
                _binding = binding;
            }
            catch
            {
                ClearSubscriptions();
                throw;
            }
        }

        /// <summary>
        /// 撤销本入口全部订阅，释放模块并丢弃来源引用。
        /// </summary>
        public void OnDetach(in GamePhaseContext ctx)
        {
            ClearSubscriptions();
            _context = null;
            _state = null;
            _hasBoundDispatcher = false;
        }

        private bool IsSameMatch(int gameplayId, string matchId) =>
            gameplayId > 0 && gameplayId == _state.GameplayId &&
            !string.IsNullOrEmpty(matchId) &&
            string.Equals(matchId, _state.MatchId, StringComparison.Ordinal);

        private void ClearSubscriptions()
        {
            _binding = default;
            var scope = _scope;
            _scope = null;
            /*
             * 容器按逆序释放；先关闭作用域，避免模块释放时再次派发写入状态。
             */
            try { scope?.Dispose(); }
            finally { _subscriptions.Clear(); }
        }
    }
}
