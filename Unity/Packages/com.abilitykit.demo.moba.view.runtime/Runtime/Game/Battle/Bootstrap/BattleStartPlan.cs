using System;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Network.Room;
using AbilityKit.Protocol.Moba;

namespace AbilityKit.Game.Flow
{
    public readonly struct BattleStartPlan
    {
        public readonly BattleStartPlanWorldOptions World;
        public readonly BattleStartPlanSyncOptions Sync;
        public readonly BattleStartPlanAuthorityOptions Authority;
        public readonly BattleStartPlanGatewayOptions Gateway;
        public readonly BattleStartPlanAutoOptions Auto;
        public readonly BattleStartPlanRunModeOptions RunModeOptions;
        public readonly BattleStartPlanCreateWorldOptions CreateWorld;
        public readonly BattleStartPlanTimeSyncOptions TimeSync;
        public readonly MobaReliableBattleEventCheckpoint ReliableEventCheckpoint;
        /// <summary>Gateway 为当前战斗代际声明的远端同步能力。</summary>
        public readonly RoomGatewayNetworkSyncCapabilities RemoteSyncCapabilities;

        /// <summary>
        /// 仅由房间权威同步能力声明选择结算帧协议，不使用本地启动意图推断。
        /// </summary>
        internal bool UsesSettledFrames => !UsesStateSyncAuthority && RemoteSyncCapabilities?.ProfileName ==
            AbilityKit.Protocol.Moba.SettledFrames.SettledFrameProtocol.CapabilityProfile;

        /// <summary>
        /// 仅主同步模式决定世界时钟；帧同步附带的状态推送不改变该模式。
        /// </summary>
        internal bool UsesStateSyncAuthority => Sync.SyncMode == BattleSyncMode.SnapshotAuthority;

        public readonly BattleHostMode HostMode;
        public readonly MobaBattleLaunchSpec LaunchSpec;

        public BattleStartPlan(in BattleStartPlanOptions options)
        {
            World = options.World;
            Sync = options.Sync;
            Authority = options.Authority;
            Gateway = options.Gateway;
            Auto = options.Auto;
            RunModeOptions = options.RunMode;
            CreateWorld = options.CreateWorld;
            TimeSync = options.TimeSync;
            ReliableEventCheckpoint = options.ReliableEventCheckpoint;
            RemoteSyncCapabilities = options.RemoteSyncCapabilities;
            HostMode = options.HostMode;
            LaunchSpec = options.LaunchSpec;
        }

        public bool HasCanonicalLaunchSpec => !string.IsNullOrEmpty(LaunchSpec.MatchId) || LaunchSpec.Players != null;

        public MobaBattleLaunchSpec GetCanonicalLaunchSpec()
        {
            if (!HasCanonicalLaunchSpec)
            {
                throw new InvalidOperationException("BattleStartPlan requires a canonical MobaBattleLaunchSpec before runtime world startup.");
            }

            return LaunchSpec;
        }

        public MobaBattleStartPlan ToCanonicalStartPlan()
        {
            return GetCanonicalLaunchSpec().ToStartPlan();
        }

        public MobaGameStartSpec ToGameStartSpec()
        {
            return GetCanonicalLaunchSpec().ToGameStartSpec();
        }

        public BattleStartPlan WithGatewaySessionToken(string gatewaySessionToken)
        {
            var gateway = new BattleStartPlanGatewayOptions(
                Gateway.UseGatewayTransport, Gateway.Host, Gateway.Port, Gateway.NumericRoomId,
                gatewaySessionToken, Gateway.Region, Gateway.ServerId, Gateway.AutoCreateRoom,
                Gateway.AutoJoinRoom, Gateway.JoinRoomId, Gateway.CreateRoomOpCode,
                Gateway.JoinRoomOpCode, Gateway.BattleId, Gateway.MaxPlayers, Gateway.UseScopedStateSyncInput,
                Gateway.UseStateSyncSkillRecovery, Gateway.BattleTransport, Gateway.UseStateSyncInputBatch);
            return Rebuild(World, gateway, Sync, Authority, RunModeOptions);
        }

        public BattleStartPlan WithGatewayRoom(string worldId, ulong numericRoomId)
        {
            var world = new BattleStartPlanWorldOptions(
                worldId, World.WorldType, World.ClientId, World.PlayerId,
                World.TickRate, World.InputDelayFrames, World.EnableTraceDiagnostics, World.AdditionalWorldModules, World.EnableGmTools);
            var gateway = new BattleStartPlanGatewayOptions(
                Gateway.UseGatewayTransport, Gateway.Host, Gateway.Port, numericRoomId,
                Gateway.SessionToken, Gateway.Region, Gateway.ServerId, Gateway.AutoCreateRoom,
                Gateway.AutoJoinRoom, Gateway.JoinRoomId, Gateway.CreateRoomOpCode,
                Gateway.JoinRoomOpCode, Gateway.BattleId, Gateway.MaxPlayers, Gateway.UseScopedStateSyncInput,
                Gateway.UseStateSyncSkillRecovery, Gateway.BattleTransport, Gateway.UseStateSyncInputBatch);
            return Rebuild(world, gateway, Sync, Authority, RunModeOptions);
        }

        public BattleStartPlan WithInputReplay(string inputReplayPath)
        {
            var gateway = new BattleStartPlanGatewayOptions(
                false, Gateway.Host, Gateway.Port, Gateway.NumericRoomId,
                Gateway.SessionToken, Gateway.Region, Gateway.ServerId, false, false,
                Gateway.JoinRoomId, Gateway.CreateRoomOpCode, Gateway.JoinRoomOpCode,
                Gateway.BattleId, Gateway.MaxPlayers);
            var sync = new BattleStartPlanSyncOptions(
                BattleSyncMode.Lockstep, Sync.ViewEventSourceMode, Sync.EnabledSnapshotRegistryIds);
            var authority = new BattleStartPlanAuthorityOptions(false, false);
            var runMode = new BattleStartPlanRunModeOptions(
                BattleRunMode.Replay, false, string.Empty, true, inputReplayPath);
            return Rebuild(World, gateway, sync, authority, runMode);
        }

        /// <summary>
        /// 显式选择是否装配 Trace；保留原有的玩法和同步选项。
        /// </summary>
        public BattleStartPlan WithTraceDiagnostics(bool enabled = true)
        {
            var world = new BattleStartPlanWorldOptions(
                World.WorldId, World.WorldType, World.ClientId, World.PlayerId,
                World.TickRate, World.InputDelayFrames, enabled, World.AdditionalWorldModules, World.EnableGmTools);
            return Rebuild(world, Gateway, Sync, Authority, RunModeOptions);
        }

        internal BattleStartPlan WithConfirmedAuthorityWorld(bool enabled)
        {
            var authority = new BattleStartPlanAuthorityOptions(
                Authority.EnableClientPrediction,
                enabled);
            return Rebuild(World, Gateway, Sync, authority, RunModeOptions);
        }

        private BattleStartPlan Rebuild(
            in BattleStartPlanWorldOptions world,
            in BattleStartPlanGatewayOptions gateway,
            in BattleStartPlanSyncOptions sync,
            in BattleStartPlanAuthorityOptions authority,
            in BattleStartPlanRunModeOptions runMode)
        {
            var options = new BattleStartPlanOptions(
                in world, HostMode, in sync, in authority, in gateway, in Auto,
                in runMode, in CreateWorld, in TimeSync, LaunchSpec,
                ReliableEventCheckpoint, RemoteSyncCapabilities);
            return new BattleStartPlan(in options);
        }
        public BattleStartPlan(
            string worldId,
            string worldType,
            string clientId,
            string playerId,
            int tickRate,
            int inputDelayFrames,
            BattleHostMode hostMode,
            bool useGatewayTransport,
            string gatewayHost,
            int gatewayPort,
            ulong numericRoomId,
            string gatewaySessionToken,
            string gatewayRegion,
            string gatewayServerId,
            bool gatewayAutoCreateRoom,
            bool gatewayAutoJoinRoom,
            string gatewayJoinRoomId,
            uint gatewayCreateRoomOpCode,
            uint gatewayJoinRoomOpCode,
            bool autoConnect,
            bool autoCreateWorld,
            bool autoJoin,
            bool autoReady,
            BattleSyncMode syncMode,
            BattleViewEventSourceMode viewEventSourceMode,
            bool enableClientPrediction,
            bool enableConfirmedAuthorityWorld,
            bool enableInputRecording,
            string inputRecordOutputPath,
            bool enableInputReplay,
            string inputReplayPath,
            BattleRunMode runMode,
            int createWorldOpCode,
            byte[] createWorldPayload,
            uint timeSyncOpCode = 1300,
            int timeSyncIntervalMs = 1000,
            double timeSyncAlpha = 0.20,
            int timeSyncTimeoutMs = 2000,
            int idealFrameSafetyConstMarginFrames = 2,
            double idealFrameSafetyRttFactor = 1.0,
            int idealFrameSafetyMinMarginFrames = 0,
            int idealFrameSafetyMaxMarginFrames = 30,
            string[] enabledSnapshotRegistryIds = null,
            MobaBattleLaunchSpec launchSpec = default,
            string gatewayBattleId = "",
            MobaReliableBattleEventCheckpoint reliableEventCheckpoint = default,
            RoomGatewayNetworkSyncCapabilities remoteSyncCapabilities = null,
            int gatewayMaxPlayers = 2)
            : this(new BattleStartPlanOptions(
                new BattleStartPlanWorldOptions(worldId, worldType, clientId, playerId, tickRate, inputDelayFrames),
                hostMode,
                new BattleStartPlanSyncOptions(syncMode, viewEventSourceMode, enabledSnapshotRegistryIds),
                new BattleStartPlanAuthorityOptions(enableClientPrediction, enableConfirmedAuthorityWorld),
                new BattleStartPlanGatewayOptions(
                    useGatewayTransport, gatewayHost, gatewayPort, numericRoomId, gatewaySessionToken,
                    gatewayRegion, gatewayServerId, gatewayAutoCreateRoom, gatewayAutoJoinRoom,
                    gatewayJoinRoomId, gatewayCreateRoomOpCode, gatewayJoinRoomOpCode,
                    gatewayBattleId, gatewayMaxPlayers),
                new BattleStartPlanAutoOptions(autoConnect, autoCreateWorld, autoJoin, autoReady),
                new BattleStartPlanRunModeOptions(
                    runMode, enableInputRecording, inputRecordOutputPath, enableInputReplay, inputReplayPath),
                new BattleStartPlanCreateWorldOptions(createWorldOpCode, createWorldPayload),
                new BattleStartPlanTimeSyncOptions(
                    timeSyncOpCode, timeSyncIntervalMs, timeSyncAlpha, timeSyncTimeoutMs,
                    idealFrameSafetyConstMarginFrames, idealFrameSafetyRttFactor,
                    idealFrameSafetyMinMarginFrames, idealFrameSafetyMaxMarginFrames),
                launchSpec, reliableEventCheckpoint, remoteSyncCapabilities))
        {
        }

        public BattleStartPlan(
            string worldId,
            string worldType,
            string clientId,
            string playerId,
            int tickRate,
            int inputDelayFrames,
            bool useGatewayTransport,
            string gatewayHost,
            int gatewayPort,
            ulong numericRoomId,
            string gatewaySessionToken,
            string gatewayRegion,
            string gatewayServerId,
            bool gatewayAutoCreateRoom,
            bool gatewayAutoJoinRoom,
            string gatewayJoinRoomId,
            uint gatewayCreateRoomOpCode,
            uint gatewayJoinRoomOpCode,
            bool autoConnect,
            bool autoCreateWorld,
            bool autoJoin,
            bool autoReady,
            BattleSyncMode syncMode,
            BattleViewEventSourceMode viewEventSourceMode,
            bool enableConfirmedAuthorityWorld,
            bool enableInputRecording,
            string inputRecordOutputPath,
            bool enableInputReplay,
            string inputReplayPath,
            int createWorldOpCode,
            byte[] createWorldPayload,
            uint timeSyncOpCode = 1300,
            int timeSyncIntervalMs = 1000,
            double timeSyncAlpha = 0.20,
            int timeSyncTimeoutMs = 2000,
            int idealFrameSafetyConstMarginFrames = 2,
            double idealFrameSafetyRttFactor = 1.0,
            int idealFrameSafetyMinMarginFrames = 0,
            int idealFrameSafetyMaxMarginFrames = 30,
            string[] enabledSnapshotRegistryIds = null)
            : this(
                worldId,
                worldType,
                clientId,
                playerId,
                tickRate,
                inputDelayFrames,
                BattleHostMode.Local,
                useGatewayTransport,
                gatewayHost,
                gatewayPort,
                numericRoomId,
                gatewaySessionToken,
                gatewayRegion,
                gatewayServerId,
                gatewayAutoCreateRoom,
                gatewayAutoJoinRoom,
                gatewayJoinRoomId,
                gatewayCreateRoomOpCode,
                gatewayJoinRoomOpCode,
                autoConnect,
                autoCreateWorld,
                autoJoin,
                autoReady,
                syncMode,
                viewEventSourceMode,
                true,
                enableConfirmedAuthorityWorld,
                enableInputRecording,
                inputRecordOutputPath,
                enableInputReplay,
                inputReplayPath,
                enableInputReplay ? BattleRunMode.Replay : (enableInputRecording ? BattleRunMode.Record : BattleRunMode.Normal),
                createWorldOpCode,
                createWorldPayload,
                timeSyncOpCode,
                timeSyncIntervalMs,
                timeSyncAlpha,
                timeSyncTimeoutMs,
                idealFrameSafetyConstMarginFrames,
                idealFrameSafetyRttFactor,
                idealFrameSafetyMinMarginFrames,
                idealFrameSafetyMaxMarginFrames,
                enabledSnapshotRegistryIds)
        {
        }
    }
}
