using System.Collections.Generic;
using System;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Core.Recording.FrameRecord;
using AbilityKit.Core.Snapshots.Routing;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Requests;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.Game.Flow.Battle.Modules;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba;
using RoutingFrameSnapshotDispatcher = AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher;
using ViewEventSink = AbilityKit.Game.Flow.Battle.ViewEvents.IBattleViewEventSink;
using EC = AbilityKit.World.ECS;

namespace AbilityKit.Game.Flow
{
    internal interface IBattleGameplayPresentationSource
    {
        MobaBattleLaunchSpec LaunchSpec { get; }
        bool TryGetFrameSnapshots(out RoutingFrameSnapshotDispatcher snapshots);
        string ResolveLocalControlPlayerId();
    }

    /// <summary>
    /// 可选的会话持久 HUD 初始化来源。只向请求消费者定向投递，
    /// 每个通道前核验消费者是否仍有效，不经全局快照分发器。
    /// </summary>
    internal interface IBattleHudCommittedStateSource
    {
        /// <summary>
        /// 初始化当前消费者；恢复、预测或绑定不匹配时返回假。
        /// 返回假也可能表示回调重入失效后终止了剩余通道。
        /// </summary>
        bool TryInitializeCommittedHud(Func<bool> isCurrent, Action<int, WorldStateSnapshot> receive);
    }

    /// <summary>
    /// 会话运行期只读上下文契约，避免功能模块直接依赖完整的 BattleContext 大对象。
    /// </summary>
    public interface IBattleRuntimeContext
    {
        BattleLogicSession Session { get; }
        BattleStartPlan Plan { get; }
        int LastFrame { get; }
        double LogicTimeSeconds { get; }
        int LocalActorId { get; }
        BattleSessionHooks Hooks { get; }
    }

    internal interface IBattleCharacterActionReadPort
    {
        bool TryGetCharacterAction(int actorId, out CharacterActionData action);
    }

    internal interface IBattleTriggerViewEventSource
    {
        IDisposable Subscribe(ViewEventSink sink);
    }

    /// <summary>
    /// 表现实体层上下文契约。
    /// </summary>
    public interface IBattleEntityContext
    {
        WorldId RuntimeWorldId { get; }
        bool HasRuntimeWorldId { get; }
        EC.IEntity EntityNode { get; }
        EC.IECWorld EntityWorld { get; }
        BattleEntityLookup EntityLookup { get; }
        BattleEntityFactory EntityFactory { get; }
        IBattleEntityQuery EntityQuery { get; }
        List<EC.IEntityId> DirtyEntities { get; set; }
    }

    /// <summary>
    /// 输入层上下文契约。
    /// </summary>
    public interface IBattleInputContext
    {
        IFrameRecordWriter InputRecordWriter { get; }
        BattleLocalInputQueue LocalInputQueue { get; }
    }

    internal interface IBattleInputSessionIdentityPort
    {
        BattleHostMode HostMode { get; }
        string ResolveLocalControlPlayerId();
        MobaPlayerLoadout[] BuildEffectivePlayerLoadouts();
    }

    internal interface IBattleHudInputReadPort
    {
        bool TryReadMove(out float dx, out float dz);
        bool TryConsumeSkillClick(out int slot);
        bool TryConsumeSkillAimSubmit(out BattleSkillAimSubmitInput input);
    }

    internal interface IBattleInputSubmissionPort
    {
        bool Submit(
            in PlayerInputCommand command,
            PlayerId playerId,
            WorldId worldId);
    }

    internal interface IBattleHudAimPreviewReadPort
    {
        bool TryReadAimPreview(
            out int slot,
            out float dx,
            out float dz,
            out int submissionVersion);

        bool TryResolveLocalActorWorldPosition(
            out float x,
            out float y,
            out float z);
    }

    internal interface IBattleEntityRuntimeBindingPort
    {
        long BindEntityRuntime(
            EC.IEntity node,
            EC.IECWorld world,
            BattleEntityLookup lookup,
            BattleEntityFactory factory,
            IBattleEntityQuery query);
        bool ClearEntityRuntime(long bindingGeneration);
    }

    internal interface IBattleHudPresentationPort :
        IBattleGameplayPresentationSource,
        IBattleEntityContext,
        IBattleHudAimPreviewReadPort
    {
        BattleStartPlan Plan { get; }
        int LocalActorId { get; set; }
        string LocalControlPlayerId { get; }
        int RuntimePlayerLoadoutRevision { get; }
        MobaPlayerLoadout[] BuildEffectivePlayerLoadouts();
    }

    /// <summary>
    /// 快照路由上下文契约。
    /// </summary>
    public interface IBattleSnapshotRoutingContext
    {
        RoutingFrameSnapshotDispatcher FrameSnapshots { get; }
        SnapshotPipeline SnapshotPipeline { get; }
        SnapshotCmdHandler CmdHandler { get; }
    }
}
