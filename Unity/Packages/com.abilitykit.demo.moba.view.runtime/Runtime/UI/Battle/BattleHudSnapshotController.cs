using System;
using AbilityKit.Ability.Host;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba;

namespace AbilityKit.Game.Flow
{
    internal readonly struct BattleHudSnapshotHandlers
    {
        public BattleHudSnapshotHandlers(
            Action<BattleEnterGameSnapshot> enterGame,
            Action<DamageEventData[]> damageEvents,
            Action<SkillStateData[]> skillStates,
            Action<ShieldStateData[]> shieldStates,
            Action<PresentationCueData[]> presentationCues,
            Action<GameplayClockData> gameplayClock,
            Action<GameplayMatchData> gameplayMatch,
            Action<GameplayRespawnData[]> gameplayRespawn)
        {
            EnterGame = enterGame;
            DamageEvents = damageEvents;
            SkillStates = skillStates;
            ShieldStates = shieldStates;
            PresentationCues = presentationCues;
            GameplayClock = gameplayClock;
            GameplayMatch = gameplayMatch;
            GameplayRespawn = gameplayRespawn;
        }

        public Action<BattleEnterGameSnapshot> EnterGame { get; }
        public Action<DamageEventData[]> DamageEvents { get; }
        public Action<SkillStateData[]> SkillStates { get; }
        public Action<ShieldStateData[]> ShieldStates { get; }
        public Action<PresentationCueData[]> PresentationCues { get; }
        public Action<GameplayClockData> GameplayClock { get; }
        public Action<GameplayMatchData> GameplayMatch { get; }
        public Action<GameplayRespawnData[]> GameplayRespawn { get; }
    }

    /// <summary>
    /// 按当前来源与路由代际持有 HUD 快照订阅，完整释放失败绑定和退役绑定。
    /// </summary>
    internal sealed class BattleHudSnapshotController : IDisposable
    {
        private readonly BattleHudSnapshotControllerFactory _factory;
        private readonly BattleSubscriptionGroup _subscriptions;
        private BattleSnapshotBinding _binding;

        public BattleHudSnapshotController(BattleHudSnapshotControllerFactory factory = null)
        {
            _factory = factory ?? new BattleHudSnapshotControllerFactory();
            _subscriptions = _factory.CreateSubscriptions();
        }

        public bool IsBound { get; private set; }

        /// <summary>
        /// 核对来源身份和当前路由绑定，失效订阅不计为已绑定。
        /// </summary>
        public bool IsBoundTo(IBattleGameplayPresentationSource ctx) =>
            IsBound && _binding.IsFor(ctx);

        public bool Bind(
            IBattleGameplayPresentationSource ctx,
            Action<BattleEnterGameSnapshot> enterGameReceived,
            Action<DamageEventData[]> damageEventsReceived,
            Action<SkillStateData[]> skillStatesReceived,
            Action<PresentationCueData[]> presentationCuesReceived,
            Action<GameplayClockData> gameplayClockReceived = null,
            Action<GameplayMatchData> gameplayMatchReceived = null,
            Action<GameplayRespawnData[]> gameplayRespawnReceived = null)
        {
            return Bind(ctx, enterGameReceived, damageEventsReceived, skillStatesReceived, null,
                presentationCuesReceived, gameplayClockReceived, gameplayMatchReceived, gameplayRespawnReceived);
        }

        public bool Bind(
            IBattleGameplayPresentationSource ctx,
            Action<BattleEnterGameSnapshot> enterGameReceived,
            Action<DamageEventData[]> damageEventsReceived,
            Action<SkillStateData[]> skillStatesReceived,
            Action<ShieldStateData[]> shieldStatesReceived = null,
            Action<PresentationCueData[]> presentationCuesReceived = null,
            Action<GameplayClockData> gameplayClockReceived = null,
            Action<GameplayMatchData> gameplayMatchReceived = null,
            Action<GameplayRespawnData[]> gameplayRespawnReceived = null)
        {
            return Bind(ctx, new BattleHudSnapshotHandlers(
                enterGameReceived, damageEventsReceived, skillStatesReceived,
                shieldStatesReceived,
                presentationCuesReceived, gameplayClockReceived, gameplayMatchReceived,
                gameplayRespawnReceived));
        }

        /// <summary>
        /// 替换当前 HUD 订阅；缺少来源时返回假，注册异常则清理部分订阅并重新抛出。
        /// </summary>
        public bool Bind(IBattleGameplayPresentationSource ctx, in BattleHudSnapshotHandlers handlers)
        {
            ClearSubscriptions();
            if (ctx == null || !ctx.TryGetFrameSnapshots(out var snapshots)) return false;

            _binding = new BattleSnapshotBinding(ctx, snapshots);
            try
            {
                _factory.BindSnapshots(_subscriptions, in _binding, in handlers);
            }
            catch
            {
                ClearSubscriptions();
                throw;
            }
            IsBound = true;
            return true;
        }

        public void Dispose() => ClearSubscriptions();

        /// <summary>
        /// 指示器保留帧号与 Actor 生命周期边界，与其他 HUD 订阅一并释放。
        /// </summary>
        public void BindOverhead(IBattleGameplayPresentationSource ctx,
            Action<int, ActorIndicatorStateData[]> indicators,
            Action<int, ActorSpawnData[]> spawns,
            Action<int, ActorDespawnData[]> despawns,
            Action<int, ShieldStateData[]> shields = null)
        {
            if (!IsBoundTo(ctx)) return;
            _subscriptions.Subscribe<ActorIndicatorStateData[]>(in _binding, MobaOpCodes.Snapshot.ActorIndicatorState,
                (envelope, data) => { if (envelope is FramePacket packet) indicators(packet.Frame.Value, data); });
            _subscriptions.Subscribe<ActorSpawnData[]>(in _binding, MobaOpCodes.Snapshot.ActorSpawn,
                (envelope, data) => { if (envelope is FramePacket packet) spawns(packet.Frame.Value, data); });
            _subscriptions.Subscribe<ActorDespawnData[]>(in _binding, MobaOpCodes.Snapshot.ActorDespawn,
                (envelope, data) => { if (envelope is FramePacket packet) despawns(packet.Frame.Value, data); });
            if (shields != null)
                _subscriptions.Subscribe<ShieldStateData[]>(in _binding, MobaOpCodes.Snapshot.ShieldState,
                    (envelope, data) => { if (envelope is FramePacket packet) shields(packet.Frame.Value, data); });
        }

        private void ClearSubscriptions()
        {
            _binding = default;
            IsBound = false;
            _subscriptions.Clear();
        }
    }

    /// <summary>
    /// 将已有 HUD 通道接入同一绑定检查，不改变快照解码与派发顺序。
    /// </summary>
    internal sealed class BattleHudSnapshotControllerFactory
    {
        public BattleSubscriptionGroup CreateSubscriptions() => new BattleSubscriptionGroup(7);

        /// <summary>
        /// 仅注册调用方提供的处理器，订阅令牌交由调用方容器持有。
        /// </summary>
        public void BindSnapshots(
            BattleSubscriptionGroup subscriptions,
            in BattleSnapshotBinding binding,
            in BattleHudSnapshotHandlers handlers)
        {
            if (subscriptions == null || binding.Snapshots == null) return;
            var callbacks = handlers;

            if (callbacks.EnterGame != null)
                subscriptions.Subscribe<BattleEnterGameSnapshot>(in binding,
                    MobaOpCodes.Snapshot.EnterGame, (_, data) => callbacks.EnterGame(data));
            if (callbacks.DamageEvents != null)
                subscriptions.Subscribe<DamageEventData[]>(in binding,
                    MobaOpCodes.Snapshot.DamageEvent, (_, data) => callbacks.DamageEvents(data));
            if (callbacks.SkillStates != null)
                subscriptions.Subscribe<SkillStateData[]>(in binding,
                    MobaOpCodes.Snapshot.SkillState, (_, data) => callbacks.SkillStates(data));
            if (callbacks.ShieldStates != null)
                subscriptions.Subscribe<ShieldStateData[]>(in binding,
                    MobaOpCodes.Snapshot.ShieldState, (_, data) => callbacks.ShieldStates(data));
            if (callbacks.PresentationCues != null)
                subscriptions.Subscribe<PresentationCueData[]>(in binding,
                    MobaOpCodes.Snapshot.PresentationCue, (_, data) => callbacks.PresentationCues(data));
            if (callbacks.GameplayClock != null)
                subscriptions.Subscribe<GameplayClockData>(in binding,
                    GameplayClockSnapshotRoute.OpCode, (_, data) => callbacks.GameplayClock(data));
            if (callbacks.GameplayMatch != null)
                subscriptions.Subscribe<GameplayMatchData>(in binding,
                    GameplayMatchSnapshotRoute.OpCode, (_, data) => callbacks.GameplayMatch(data));
            if (callbacks.GameplayRespawn != null)
                subscriptions.Subscribe<GameplayRespawnData[]>(in binding,
                    GameplayRespawnSnapshotRoute.OpCode, (_, data) => callbacks.GameplayRespawn(data));
        }
    }
}
