using System;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Room;
using AbilityKit.Protocol.Moba;

namespace AbilityKit.Game.Flow
{
    public readonly struct BattleStartPlanWorldOptions
    {
        public readonly string WorldId;
        public readonly string WorldType;
        public readonly string ClientId;
        public readonly string PlayerId;
        public readonly int TickRate;
        public readonly int InputDelayFrames;
        /// <summary>
        /// 此次启动是否装配 Trace 诊断模块，不参与同步配置。
        /// </summary>
        public readonly bool EnableTraceDiagnostics;
        /// <summary>
        /// 显式开启本机 GM 工具及可预测操作；不授予服务器权限。
        /// </summary>
        public readonly bool EnableGmTools;
        /// <summary>
        /// 宿主显式装配的可选世界模块；默认空，不从网络启动数据授予调试能力。
        /// </summary>
        public readonly AbilityKit.Ability.World.DI.IWorldModule[] AdditionalWorldModules;

        public BattleStartPlanWorldOptions(
            string worldId,
            string worldType,
            string clientId,
            string playerId,
            int tickRate,
            int inputDelayFrames,
            bool enableTraceDiagnostics = false, AbilityKit.Ability.World.DI.IWorldModule[] additionalWorldModules = null,
            bool enableGmTools = false)
        {
            WorldId = worldId;
            WorldType = worldType;
            ClientId = clientId;
            PlayerId = playerId;
            TickRate = tickRate;
            InputDelayFrames = inputDelayFrames;
            EnableTraceDiagnostics = enableTraceDiagnostics;
            EnableGmTools = enableGmTools;
            AdditionalWorldModules = additionalWorldModules;
        }
    }

    public readonly struct BattleStartPlanSyncOptions
    {
        public readonly BattleSyncMode SyncMode;
        public readonly BattleViewEventSourceMode ViewEventSourceMode;
        public readonly string[] EnabledSnapshotRegistryIds;

        public BattleStartPlanSyncOptions(
            BattleSyncMode syncMode,
            BattleViewEventSourceMode viewEventSourceMode,
            string[] enabledSnapshotRegistryIds)
        {
            SyncMode = syncMode;
            ViewEventSourceMode = viewEventSourceMode;
            EnabledSnapshotRegistryIds = enabledSnapshotRegistryIds;
        }
    }

    public readonly struct BattleStartPlanAuthorityOptions
    {
        public readonly bool EnableClientPrediction;
        public readonly bool EnableConfirmedAuthorityWorld;

        public BattleStartPlanAuthorityOptions(bool enableClientPrediction, bool enableConfirmedAuthorityWorld)
        {
            EnableClientPrediction = enableClientPrediction;
            EnableConfirmedAuthorityWorld = enableConfirmedAuthorityWorld;
        }
    }

    /// <summary>
    /// 开战时解析并固定的传输配置。工厂每次调用必须创建新实例，包括断线重连。
    /// </summary>
    public sealed class BattleWireTransport
    {
        public string Name { get; }
        public int Port { get; }
        public Func<ITransport> CreateTransport { get; }

        public BattleWireTransport(string name, int port, Func<ITransport> createTransport)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("战斗传输名称不能为空。", nameof(name));
            if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port), "战斗端口必须在 1 到 65535 之间。");
            Name = name;
            Port = port;
            CreateTransport = createTransport ?? throw new ArgumentNullException(nameof(createTransport));
        }
    }

    public readonly struct BattleStartPlanGatewayOptions
    {
        public readonly bool UseGatewayTransport;
        public readonly string Host;
        public readonly int Port;
        public readonly BattleWireTransport BattleTransport;
        public readonly ulong NumericRoomId;
        public readonly string SessionToken;
        public readonly string Region;
        public readonly string ServerId;
        public readonly bool AutoCreateRoom;
        public readonly bool AutoJoinRoom;
        public readonly string JoinRoomId;
        public readonly uint CreateRoomOpCode;
        public readonly uint JoinRoomOpCode;
        public readonly string BattleId;
        public readonly int MaxPlayers;
        /// <summary>
        /// 双端已部署时显式启用状态同步输入代际入口，默认保留原路径。
        /// </summary>
        public readonly bool UseScopedStateSyncInput;

        /// <summary>
        /// 显式订阅可选技能恢复；实际领域准入仍由同次权威截面和候选装配验证。
        /// </summary>
        public readonly bool UseStateSyncSkillRecovery;
        /// <summary>
        /// 在技能恢复订阅前必须协商 v4 和批输入能力。
        /// </summary>
        public readonly bool UseStateSyncInputBatch;

        public BattleStartPlanGatewayOptions(
            bool useGatewayTransport,
            string host,
            int port,
            ulong numericRoomId,
            string sessionToken,
            string region,
            string serverId,
            bool autoCreateRoom,
            bool autoJoinRoom,
            string joinRoomId,
            uint createRoomOpCode,
            uint joinRoomOpCode,
            string battleId = "",
            int maxPlayers = 2,
            bool useScopedStateSyncInput = false, bool useStateSyncSkillRecovery = false,
            BattleWireTransport battleTransport = null, bool useStateSyncInputBatch = false)
        {
            if (maxPlayers <= 0) throw new System.ArgumentOutOfRangeException(nameof(maxPlayers));
            UseGatewayTransport = useGatewayTransport;
            Host = host;
            Port = port;
            BattleTransport = battleTransport;
            NumericRoomId = numericRoomId;
            SessionToken = sessionToken;
            Region = region;
            ServerId = serverId;
            AutoCreateRoom = autoCreateRoom;
            AutoJoinRoom = autoJoinRoom;
            JoinRoomId = joinRoomId;
            CreateRoomOpCode = createRoomOpCode;
            JoinRoomOpCode = joinRoomOpCode;
            BattleId = battleId ?? string.Empty;
            MaxPlayers = maxPlayers;
            UseScopedStateSyncInput = useScopedStateSyncInput;
            if (useStateSyncSkillRecovery && !useScopedStateSyncInput)
                throw new System.ArgumentException("技能恢复需要独立状态同步输入代际。");
            UseStateSyncSkillRecovery = useStateSyncSkillRecovery;
            if (useStateSyncInputBatch && !useStateSyncSkillRecovery)
                throw new System.ArgumentException("状态同步批输入需要技能恢复订阅。");
            UseStateSyncInputBatch = useStateSyncInputBatch;
        }
    }

    public readonly struct BattleStartPlanAutoOptions
    {
        public readonly bool AutoConnect;
        public readonly bool AutoCreateWorld;
        public readonly bool AutoJoin;
        public readonly bool AutoReady;

        public BattleStartPlanAutoOptions(bool autoConnect, bool autoCreateWorld, bool autoJoin, bool autoReady)
        {
            AutoConnect = autoConnect;
            AutoCreateWorld = autoCreateWorld;
            AutoJoin = autoJoin;
            AutoReady = autoReady;
        }
    }

    public readonly struct BattleStartPlanRunModeOptions
    {
        public readonly BattleRunMode RunMode;
        public readonly bool EnableInputRecording;
        public readonly string InputRecordOutputPath;
        public readonly bool EnableInputReplay;
        public readonly string InputReplayPath;
        /// <summary>
        /// 录制时允许写入的轨道范围。
        /// </summary>
        public readonly BattleRecordCoverage RecordCoverage;

        public BattleStartPlanRunModeOptions(
            BattleRunMode runMode,
            bool enableInputRecording,
            string inputRecordOutputPath,
            bool enableInputReplay,
            string inputReplayPath)
            : this(runMode, enableInputRecording, inputRecordOutputPath, enableInputReplay, inputReplayPath,
                BattleRecordCoverage.InputsAndHashes)
        {
        }

        /// <summary>
        /// 将明确选择的录制范围复制到启动计划。
        /// </summary>
        public BattleStartPlanRunModeOptions(
            BattleRunMode runMode,
            bool enableInputRecording,
            string inputRecordOutputPath,
            bool enableInputReplay,
            string inputReplayPath,
            BattleRecordCoverage recordCoverage)
        {
            RunMode = runMode;
            EnableInputRecording = enableInputRecording;
            InputRecordOutputPath = inputRecordOutputPath;
            EnableInputReplay = enableInputReplay;
            InputReplayPath = inputReplayPath;
            RecordCoverage = recordCoverage;
        }
    }

    public readonly struct BattleStartPlanCreateWorldOptions
    {
        public readonly int OpCode;
        public readonly byte[] Payload;

        public BattleStartPlanCreateWorldOptions(int opCode, byte[] payload)
        {
            OpCode = opCode;
            Payload = payload;
        }
    }

    public readonly struct BattleStartPlanTimeSyncOptions
    {
        public readonly uint OpCode;
        public readonly int IntervalMs;
        public readonly double Alpha;
        public readonly int TimeoutMs;

        public readonly int IdealFrameSafetyConstMarginFrames;
        public readonly double IdealFrameSafetyRttFactor;
        public readonly int IdealFrameSafetyMinMarginFrames;
        public readonly int IdealFrameSafetyMaxMarginFrames;

        public BattleStartPlanTimeSyncOptions(
            uint opCode,
            int intervalMs,
            double alpha,
            int timeoutMs,
            int idealFrameSafetyConstMarginFrames,
            double idealFrameSafetyRttFactor,
            int idealFrameSafetyMinMarginFrames,
            int idealFrameSafetyMaxMarginFrames)
        {
            OpCode = opCode;
            IntervalMs = intervalMs;
            Alpha = alpha;
            TimeoutMs = timeoutMs;
            IdealFrameSafetyConstMarginFrames = idealFrameSafetyConstMarginFrames;
            IdealFrameSafetyRttFactor = idealFrameSafetyRttFactor;
            IdealFrameSafetyMinMarginFrames = idealFrameSafetyMinMarginFrames;
            IdealFrameSafetyMaxMarginFrames = idealFrameSafetyMaxMarginFrames;
        }
    }

    public readonly struct BattleStartPlanOptions
    {
        public readonly BattleStartPlanWorldOptions World;
        public readonly BattleStartPlanSyncOptions Sync;
        public readonly BattleStartPlanAuthorityOptions Authority;

        public readonly string WorldId;
        public readonly string WorldType;
        public readonly string ClientId;
        public readonly string PlayerId;

        public readonly int TickRate;
        public readonly int InputDelayFrames;

        public readonly BattleHostMode HostMode;
        public readonly BattleSyncMode SyncMode;
        public readonly BattleViewEventSourceMode ViewEventSourceMode;

        public readonly bool EnableClientPrediction;
        public readonly bool EnableConfirmedAuthorityWorld;

        public readonly string[] EnabledSnapshotRegistryIds;

        public readonly BattleStartPlanGatewayOptions Gateway;
        public readonly BattleStartPlanAutoOptions Auto;
        public readonly BattleStartPlanRunModeOptions RunMode;
        public readonly BattleStartPlanCreateWorldOptions CreateWorld;
        public readonly BattleStartPlanTimeSyncOptions TimeSync;
        public readonly MobaBattleLaunchSpec LaunchSpec;
        public readonly MobaReliableBattleEventCheckpoint ReliableEventCheckpoint;
        public readonly RoomGatewayNetworkSyncCapabilities RemoteSyncCapabilities;

        public BattleStartPlanOptions(
            in BattleStartPlanWorldOptions world,
            BattleHostMode hostMode,
            in BattleStartPlanSyncOptions sync,
            in BattleStartPlanAuthorityOptions authority,
            in BattleStartPlanGatewayOptions gateway,
            in BattleStartPlanAutoOptions auto,
            in BattleStartPlanRunModeOptions runMode,
            in BattleStartPlanCreateWorldOptions createWorld,
            in BattleStartPlanTimeSyncOptions timeSync,
            MobaBattleLaunchSpec launchSpec = default,
            MobaReliableBattleEventCheckpoint reliableEventCheckpoint = default,
            RoomGatewayNetworkSyncCapabilities remoteSyncCapabilities = null)
        {
            World = world;
            Sync = sync;
            Authority = authority;
            WorldId = world.WorldId;
            WorldType = world.WorldType;
            ClientId = world.ClientId;
            PlayerId = world.PlayerId;
            TickRate = world.TickRate;
            InputDelayFrames = world.InputDelayFrames;
            HostMode = hostMode;
            SyncMode = sync.SyncMode;
            ViewEventSourceMode = sync.ViewEventSourceMode;
            EnableClientPrediction = authority.EnableClientPrediction;
            EnableConfirmedAuthorityWorld = authority.EnableConfirmedAuthorityWorld;
            EnabledSnapshotRegistryIds = sync.EnabledSnapshotRegistryIds;
            Gateway = gateway;
            Auto = auto;
            RunMode = runMode;
            CreateWorld = createWorld;
            TimeSync = timeSync;
            LaunchSpec = launchSpec;
            ReliableEventCheckpoint = reliableEventCheckpoint;
            RemoteSyncCapabilities = remoteSyncCapabilities;
        }

        public BattleStartPlanOptions(
            string worldId,
            string worldType,
            string clientId,
            string playerId,
            int tickRate,
            int inputDelayFrames,
            BattleHostMode hostMode,
            BattleSyncMode syncMode,
            BattleViewEventSourceMode viewEventSourceMode,
            bool enableClientPrediction,
            bool enableConfirmedAuthorityWorld,
            string[] enabledSnapshotRegistryIds,
            BattleStartPlanGatewayOptions gateway,
            BattleStartPlanAutoOptions auto,
            BattleStartPlanRunModeOptions runMode,
            BattleStartPlanCreateWorldOptions createWorld,
            BattleStartPlanTimeSyncOptions timeSync,
            MobaBattleLaunchSpec launchSpec = default,
            MobaReliableBattleEventCheckpoint reliableEventCheckpoint = default,
            RoomGatewayNetworkSyncCapabilities remoteSyncCapabilities = null)
            : this(
                new BattleStartPlanWorldOptions(
                    worldId,
                    worldType,
                    clientId,
                    playerId,
                    tickRate,
                    inputDelayFrames),
                hostMode,
                new BattleStartPlanSyncOptions(syncMode, viewEventSourceMode, enabledSnapshotRegistryIds),
                new BattleStartPlanAuthorityOptions(enableClientPrediction, enableConfirmedAuthorityWorld),
                gateway,
                auto,
                runMode,
                createWorld,
                timeSync,
                launchSpec,
                reliableEventCheckpoint,
                remoteSyncCapabilities)
        {
        }
    }
}
