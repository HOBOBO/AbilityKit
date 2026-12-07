using System;
using AbilityKit.Ability.Flow;
using AbilityKit.Core.Logging;
using AbilityKit.Game.Flow.Dungeons;

namespace AbilityKit.Game.Flow
{
    internal interface IBattleScopeHost
    {
        void SetBattleRequested(bool requested);
        void EnqueueRootEvent(MobaRootEvent evt);
        void TriggerBattleFsm(MobaBattleEvent evt);
        MobaBattleState GetActiveBattle();
        void ClearGatewayConnectionFactory();
        Func<BattleStartPlan, AbilityKit.Network.Abstractions.IConnection> GetGatewayConnectionFactory();
        IBattleSessionFeature CreateBattleSessionFeature(IBattleBootstrapper bootstrapper,
            Func<BattleStartPlan, AbilityKit.Network.Abstractions.IConnection> connectionFactory);
        void DispatchSignal(Action signal);
        void FailBattle(Exception error);
    }

    /// <summary>
    /// 从 <c>GameFlowDomain</c> 提取的 Battle 作用域管理器。
    /// 负责 per-battle 的 BattleWorldScope 管理、BattleSessionFeature 创建、事件处理和 session 推进逻辑。
    /// 纯逻辑，零 Unity 依赖，可独立测试。
    /// </summary>
    internal sealed class BattleScopeManager
    {
        /// <summary>
        /// BattleScopeManager 需要的回调集合，由 Domain 提供。
        /// </summary>
        internal sealed class Callbacks : IBattleScopeHost
        {
            /// <summary>设置 _battleRequested 标志。</summary>
            public Action<bool> SetBattleRequested { get; set; }

            /// <summary>入队 Root 事件，用于触发 HFSM 根状态转移。</summary>
            public Action<MobaRootEvent> EnqueueRootEvent { get; set; }

            /// <summary>触发 Battle 状态机事件，内部做 null 守卫。</summary>
            public Action<MobaBattleEvent> TriggerBattleFsm { get; set; }

            /// <summary>获取当前活跃 Battle 状态。</summary>
            public Func<MobaBattleState> GetActiveBattle { get; set; }

            /// <summary>清除瞬态 gateway 连接工厂。</summary>
            public Action ClearGatewayConnectionFactory { get; set; }

            /// <summary>获取瞬态 gateway 连接工厂，仅在 AttachBattleFeatures 期间有效。</summary>
            public Func<Func<BattleStartPlan, AbilityKit.Network.Abstractions.IConnection>> GetGatewayConnectionFactory { get; set; }

            /// <summary>创建 Battle session feature，由 runtime 层提供具体实现。</summary>
            public Func<IBattleBootstrapper, Func<BattleStartPlan, AbilityKit.Network.Abstractions.IConnection>, IBattleSessionFeature> CreateBattleSessionFeature { get; set; }
            public Action<Action> DispatchSignal { get; set; }
            public Action<Exception> FailBattle { get; set; }

            void IBattleScopeHost.SetBattleRequested(bool requested) => SetBattleRequested(requested);
            void IBattleScopeHost.EnqueueRootEvent(MobaRootEvent evt) => EnqueueRootEvent(evt);
            void IBattleScopeHost.TriggerBattleFsm(MobaBattleEvent evt) => TriggerBattleFsm(evt);
            MobaBattleState IBattleScopeHost.GetActiveBattle() => GetActiveBattle();
            void IBattleScopeHost.ClearGatewayConnectionFactory() => ClearGatewayConnectionFactory();
            Func<BattleStartPlan, AbilityKit.Network.Abstractions.IConnection>
                IBattleScopeHost.GetGatewayConnectionFactory() => GetGatewayConnectionFactory();
            IBattleSessionFeature IBattleScopeHost.CreateBattleSessionFeature(IBattleBootstrapper bootstrapper,
                Func<BattleStartPlan, AbilityKit.Network.Abstractions.IConnection> connectionFactory) =>
                CreateBattleSessionFeature(bootstrapper, connectionFactory);
            void IBattleScopeHost.DispatchSignal(Action signal)
            {
                if (DispatchSignal != null) DispatchSignal(signal);
                else signal();
            }
            void IBattleScopeHost.FailBattle(Exception error) => FailBattle(error);
        }

        private readonly IBattleScopeHost _callbacks;
        private readonly BattleWorldScopeHost _battleWorldScope;
        private readonly MobaBattleAdvanceDecider _advanceDecider;
        private readonly ILogSink _log;

        /// <summary>
        /// 副本解析入口。注入后 <see cref="EnterBattle"/> 才会做副本 dry-run 校验与 scope 播种；
        /// 为 null 时保持原有行为（纯逻辑测试与无配置环境）。
        /// </summary>
        private IBattleDungeonResolver _dungeonResolver;

        private IBattleSessionFeature _battleSessionFeature;
        private Action _sessionStartedHandler;
        private Action _worldReadyHandler;
        private Action _firstFrameReceivedHandler;
        private Action<Exception> _sessionFailedHandler;
        private Action _assetsLoadCompletedHandler;

        internal BattleScopeManager(
            IBattleScopeHost callbacks,
            BattleWorldScopeHost battleWorldScope,
            MobaBattleAdvanceDecider advanceDecider,
            ILogSink log)
        {
            _callbacks = callbacks ?? throw new ArgumentNullException(nameof(callbacks));
            _battleWorldScope = battleWorldScope ?? throw new ArgumentNullException(nameof(battleWorldScope));
            _advanceDecider = advanceDecider ?? throw new ArgumentNullException(nameof(advanceDecider));
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        // --- Battle 作用域生命周期 ---

        /// <summary>注入副本解析器；必须在首次进入副本前设置。</summary>
        public void SetDungeonResolver(IBattleDungeonResolver resolver) =>
            _dungeonResolver = resolver;

        /// <summary>
        /// 解析并全量校验副本。校验不通过时抛异常，
        /// 使调用方在创建 scope 之前就失败，不会留下半开局的副本。
        /// </summary>
        public MobaDungeonDef ResolveAndValidateDungeon(IBattleBootstrapper bootstrapper, string hostMode)
        {
            if (_dungeonResolver == null) return null;
            if (!(bootstrapper is IBattleDungeonProvider provider)) return null;

            var dungeon = _dungeonResolver.Resolve(provider.DungeonId);
            if (dungeon == null)
                throw new InvalidOperationException(
                    $"副本定义不存在：{provider.DungeonId}");

            var playerCount = (bootstrapper as IBattlePlayerCountProvider)?.PlayerCount ?? 1;
            if (playerCount <= 0) playerCount = 1;
            var validator = new MobaDungeonValidator(
                _dungeonResolver.CreateRegistry(),
                profileId => ProfileExists(profileId));
            validator.ValidateOrThrow(dungeon, hostMode, playerCount);
            return dungeon;
        }

        private static bool ProfileExists(string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId)) return false;
            try { MobaBattleFlowProfileCatalog.Default.Get(profileId); return true; }
            catch (InvalidOperationException) { return false; }
        }

        public void EnterBattle(IBattleBootstrapper bootstrapper)
            => EnterBattle(bootstrapper, null, 1);

        public void EnterBattle(IBattleBootstrapper bootstrapper, string hostMode, int playerCount)
        {
            // 副本先解析并全量校验；失败时不创建 scope、不建连接。
            var dungeon = ResolveAndValidateDungeon(
                bootstrapper, hostMode ?? (bootstrapper as IBattleFlowModeProvider)?.FlowHostMode);
            EnterBattle(bootstrapper, hostMode, playerCount, dungeon);
        }

        /// <summary>
        /// 已在上层解析并校验过副本的入场路径。副本定义在进入流程装配时就要用到，
        /// 因此这里复用同一个结果，避免二次解析。
        /// </summary>
        public void EnterBattle(IBattleBootstrapper bootstrapper, string hostMode, int playerCount,
            MobaDungeonDef dungeon)
        {
            _callbacks.SetBattleRequested(true);
            // 每局输入在评估根状态转移之前播种。
            // bootstrapper 可以通过实现 IFlowGateProvider 覆盖模块的本地/默认闸门策略；
            // 播种进来的服务生命周期仍归调用方所有。
            if (bootstrapper != null)
            {
                _battleWorldScope.BeginBattle(seeder =>
                {
                    seeder.Seed<IBattleBootstrapper>(bootstrapper);
                    if (dungeon != null) seeder.Seed(dungeon);
                    if (bootstrapper is IFlowGateProvider gates)
                    {
                        seeder.Seed<IFlowGateProvider>(gates);
                    }
                });
                _battleWorldScope.SeedPlayerCount(playerCount);
            }
            else
            {
                _battleWorldScope.BeginBattle();
            }
            _callbacks.EnqueueRootEvent(MobaRootEvent.EnterBattle);
        }

        public void ReturnToBoot()
        {
            _callbacks.SetBattleRequested(false);
            _callbacks.ClearGatewayConnectionFactory();
            _callbacks.EnqueueRootEvent(MobaRootEvent.ReturnLobby);
        }

        internal void EndBattleScope()
        {
            _battleWorldScope.EndBattle();
        }

#if UNITY_EDITOR
        internal BattleSessionFeature EditorSession => _battleSessionFeature as BattleSessionFeature;
#endif

        // --- BattleSessionFeature 工厂 ---

        internal IBattleSessionFeature CreateBattleSessionFeature()
        {
            ClearBattleSessionEvents();

            // bootstrapper 从 per-battle scope 取回；取不到则传 null，与迁移前 _pendingBootstrapper 为 null 行为等价。
            _battleWorldScope.TryResolve<IBattleBootstrapper>(out var bootstrapper);
            var generation = _battleWorldScope.ScopeGeneration;
            _battleSessionFeature = _callbacks.CreateBattleSessionFeature(bootstrapper, _callbacks.GetGatewayConnectionFactory());
            _sessionStartedHandler = () => Dispatch(() => OnBattleSessionStarted(generation));
            _worldReadyHandler = () => Dispatch(() => OnBattleWorldReady(generation));
            _firstFrameReceivedHandler = () => Dispatch(() => OnBattleFirstFrameReceived(generation));
            _sessionFailedHandler = ex => Dispatch(() => OnBattleSessionFailed(generation, ex));
            _assetsLoadCompletedHandler = () => Dispatch(() => OnBattleAssetsLoadCompleted(generation));
            _battleSessionFeature.SessionStarted += _sessionStartedHandler;
            _battleSessionFeature.WorldReady += _worldReadyHandler;
            _battleSessionFeature.FirstFrameReceived += _firstFrameReceivedHandler;
            _battleSessionFeature.SessionFailed += _sessionFailedHandler;
            _battleSessionFeature.AssetsLoadCompleted += _assetsLoadCompletedHandler;
            return _battleSessionFeature;
        }

        internal void ClearBattleSessionEvents()
        {
            if (_battleSessionFeature != null)
            {
                if (_sessionStartedHandler != null)
                    _battleSessionFeature.SessionStarted -= _sessionStartedHandler;
                if (_worldReadyHandler != null)
                    _battleSessionFeature.WorldReady -= _worldReadyHandler;
                if (_firstFrameReceivedHandler != null)
                    _battleSessionFeature.FirstFrameReceived -= _firstFrameReceivedHandler;
                if (_sessionFailedHandler != null)
                    _battleSessionFeature.SessionFailed -= _sessionFailedHandler;
                if (_assetsLoadCompletedHandler != null)
                    _battleSessionFeature.AssetsLoadCompleted -= _assetsLoadCompletedHandler;
            }

            _battleSessionFeature = null;
            _sessionStartedHandler = null;
            _worldReadyHandler = null;
            _firstFrameReceivedHandler = null;
            _sessionFailedHandler = null;
            _assetsLoadCompletedHandler = null;
        }

        private void Dispatch(Action signal)
        {
            _callbacks.DispatchSignal(signal);
        }

        // --- Session 事件处理 ---

        internal void OnBattleSessionStarted()
        {
            OnBattleSessionStarted(_battleWorldScope.ScopeGeneration);
        }

        private void OnBattleSessionStarted(int generation)
        {
            if (!IsCurrentBattleGeneration(generation, nameof(IBattleSessionFeature.SessionStarted))) return;

            _battleWorldScope.Resolve<IBattleRuntimeState>().SessionStarted = true;
            _log.Info($"[BattleScopeManager] SessionStarted, activeBattle={_callbacks.GetActiveBattle()}");
            var next = _advanceDecider.OnSessionStarted(_callbacks.GetActiveBattle());
            if (next.HasValue) _callbacks.TriggerBattleFsm(next.Value);
        }

        internal void OnBattleWorldReady()
        {
            OnBattleWorldReady(_battleWorldScope.ScopeGeneration);
        }

        private void OnBattleWorldReady(int generation)
        {
            if (!IsCurrentBattleGeneration(generation, nameof(IBattleSessionFeature.WorldReady))) return;

            _battleWorldScope.Resolve<IBattleRuntimeState>().WorldReady = true;
            _log.Info($"[BattleScopeManager] WorldReady, activeBattle={_callbacks.GetActiveBattle()}");
            var next = _advanceDecider.OnWorldReady(_callbacks.GetActiveBattle());
            if (next.HasValue) _callbacks.TriggerBattleFsm(next.Value);
        }

        internal void OnBattleFirstFrameReceived()
        {
            OnBattleFirstFrameReceived(_battleWorldScope.ScopeGeneration);
        }

        private void OnBattleFirstFrameReceived(int generation)
        {
            if (!IsCurrentBattleGeneration(generation, nameof(IBattleSessionFeature.FirstFrameReceived))) return;

            var state = _battleWorldScope.Resolve<IBattleRuntimeState>();
            state.WorldReady = true;
            state.FirstFrameReceived = true;
            _log.Info($"[BattleScopeManager] FirstFrameReceived, activeBattle={_callbacks.GetActiveBattle()}");
            var next = _advanceDecider.OnFirstFrameReceived(_callbacks.GetActiveBattle());
            if (next.HasValue) _callbacks.TriggerBattleFsm(next.Value);
        }

        internal void OnBattleSessionFailed(Exception ex)
        {
            OnBattleSessionFailed(_battleWorldScope.ScopeGeneration, ex);
        }

        private void OnBattleSessionFailed(int generation, Exception ex)
        {
            if (!IsCurrentBattleGeneration(generation, nameof(IBattleSessionFeature.SessionFailed))) return;

            // 当前契约中 runtime state 仅跟踪 session start / first frame
            _log.Error($"[BattleScopeManager] Battle session failed: {ex}");
            if (_callbacks.GetActiveBattle() != MobaBattleState.End)
                _callbacks.FailBattle(ex);
        }

        /// <summary>
        /// 阶段 7a：真实资源加载完成（manifest barrier）。
        /// 由 BattleSessionFeature.AssetsLoadCompleted 事件或 <see cref="NotifyAssetsLoadCompleted"/> 触发，
        /// 仅在 LoadAssets 状态推进为 AssetsLoadCompleted。
        /// </summary>
        internal void OnBattleAssetsLoadCompleted()
        {
            OnBattleAssetsLoadCompleted(_battleWorldScope.ScopeGeneration);
        }

        private void OnBattleAssetsLoadCompleted(int generation)
        {
            if (!IsCurrentBattleGeneration(generation, nameof(IBattleSessionFeature.AssetsLoadCompleted))) return;

            _battleWorldScope.Resolve<IBattleRuntimeState>().AssetsLoadCompleted = true;
            _log.Info($"[BattleScopeManager] AssetsLoadCompleted, activeBattle={_callbacks.GetActiveBattle()}");
            var next = _advanceDecider.OnAssetsLoadCompleted(_callbacks.GetActiveBattle());
            if (next.HasValue) _callbacks.TriggerBattleFsm(next.Value);
        }

        /// <summary>
        /// 阶段 7a：供外部（资源加载协调器）在 manifest barrier 通过后调用，
        /// 推进 LoadAssets → InMatch。首帧不再代表资源加载完成。
        /// </summary>
        internal void NotifyAssetsLoadCompleted()
        {
            OnBattleAssetsLoadCompleted();
        }

        // --- 抽取的推进判断 ---

        internal void TryAdvanceOnConnectEnter()
        {
            var state = _battleWorldScope.Resolve<IBattleRuntimeState>();
            var next = _advanceDecider.OnStateEntered(
                MobaBattleState.Connect,
                state.SessionStarted,
                state.WorldReady,
                state.FirstFrameReceived);
            if (next.HasValue) _callbacks.TriggerBattleFsm(next.Value);
        }

        internal void TryAdvanceOnCreateOrJoinWorldEnter()
        {
            var state = _battleWorldScope.Resolve<IBattleRuntimeState>();
            var next = _advanceDecider.OnStateEntered(
                MobaBattleState.CreateOrJoinWorld,
                state.SessionStarted,
                state.WorldReady,
                state.FirstFrameReceived);
            if (next.HasValue) _callbacks.TriggerBattleFsm(next.Value);
        }

        internal void TryAdvanceOnLoadAssetsEnter()
        {
            var state = _battleWorldScope.Resolve<IBattleRuntimeState>();
            var next = _advanceDecider.OnStateEntered(
                MobaBattleState.LoadAssets,
                state.SessionStarted,
                state.WorldReady,
                state.FirstFrameReceived,
                state.AssetsLoadCompleted);
            if (next.HasValue) _callbacks.TriggerBattleFsm(next.Value);
        }

        internal void ResetBattleSessionRuntimeState()
        {
            _battleWorldScope.Resolve<IBattleRuntimeState>().Reset();
        }

        internal void ReturnLobbyAfterBattleEnd()
        {
            _callbacks.SetBattleRequested(false);
            _callbacks.ClearGatewayConnectionFactory();
            _callbacks.EnqueueRootEvent(MobaRootEvent.ReturnLobby);
        }

        private bool IsCurrentBattleGeneration(int generation, string eventName)
        {
            if (_battleWorldScope.HasActiveScope &&
                _battleWorldScope.ScopeGeneration == generation)
            {
                return true;
            }

            _log.Info(
                $"[BattleScopeManager] Ignored stale {eventName}: " +
                $"eventGeneration={generation}, currentGeneration={_battleWorldScope.ScopeGeneration}, " +
                $"hasActiveScope={_battleWorldScope.HasActiveScope}");
            return false;
        }
    }
}


