#nullable enable

using System;
using System.Collections.Generic;
using AbilityKit.Network.Abstractions;

namespace AbilityKit.Network.Runtime.Conditioning
{
    /// <summary>
    /// 将弱网调理绑定到一个由宿主管理的连接，在重连时恢复配置。
    /// 应由连接所有者在驱动连接的线程上调用，并在会话结束前解除绑定。
    /// </summary>
    public class NetworkConditionBinding
    {
        private static readonly List<NetworkConditionBinding> DiagnosticTargets = new List<NetworkConditionBinding>();
        private static readonly object DiagnosticTargetsLock = new object();
        private string _diagnosticLabel = string.Empty;
        private ConnectionManager? _connectionManager;
        private NetworkConditioningMiddleware? _middleware;
        private NetworkPipeline? _installedPipeline;
        private NetworkConditionProfile _activeProfile;
        private NetworkConditionScenario? _scenario;
        private bool _enabled;
        private int _seed;

        /// <summary>
        /// 项目为工具中这个连接设置的显示名称，未主动接入诊断时为空。
        /// </summary>
        public string DiagnosticLabel => _diagnosticLabel;

        /// <summary>
        /// 用于区分同名诊断目标的连接标识。
        /// </summary>
        public string ConnectionId => _connectionManager?.ConnectionId ?? string.Empty;

        /// <summary>
        /// 标识绑定的逻辑连接；同一连接的物理重连不会改变此值。
        /// </summary>
        public int AttachmentVersion { get; private set; }

        /// <summary>
        /// 当前连接是否已建立管线并可挂载模拟规则。
        /// </summary>
        public bool HasPipeline => _connectionManager?.Pipeline != null;

        /// <summary>
        /// 枚举项目明确注册的诊断目标。不扫描其他连接，不控制连接的打开或关闭。
        /// </summary>
        public static NetworkConditionBinding[] SnapshotDiagnosticTargets()
        {
            lock (DiagnosticTargetsLock) return DiagnosticTargets.ToArray();
        }

        /// <summary>
        /// 绑定项目自己的测试连接，并允许网络模拟窗口配置它。
        /// 宿主仍须调用 <see cref="Detach"/>，重连不会更换诊断目标。
        /// </summary>
        public bool AttachForDiagnostics(IConnection connection, string label)
        {
            if (string.IsNullOrWhiteSpace(label)) throw new ArgumentException("诊断目标名称不能为空。", nameof(label));
            if (!Attach(connection)) return false;
            lock (DiagnosticTargetsLock)
            {
                if (_diagnosticLabel.Length == 0) DiagnosticTargets.Add(this);
                _diagnosticLabel = label;
            }
            return true;
        }

        /// <summary>
        /// 当前是否已启用网络模拟。启用后上下行流量都会经过调理中间件。
        /// </summary>
        public bool IsEnabled => _enabled;

        /// <summary>
        /// 是否已绑定支持模拟的连接，不代表该连接已创建管线。
        /// </summary>
        public bool IsAttached => _connectionManager != null;

        /// <summary>
        /// 当前配置的随机种子。
        /// </summary>
        public int Seed => _seed;

        /// <summary>
        /// 当前生效的网络条件档案。
        /// </summary>
        public NetworkConditionProfile ActiveProfile => _activeProfile;

        /// <summary>
        /// 当前配置的场景；单一档案模式下为空。
        /// </summary>
        public NetworkConditionScenario? ActiveScenario => _scenario;

        /// <summary>
        /// 当前挂载的调理中间件实例；未挂载或已卸载时为 null。
        /// </summary>
        public NetworkConditioningMiddleware? Middleware => _middleware;

        /// <summary>
        /// 绑定到指定连接。仅当连接底层为 <see cref="ConnectionManager"/> 时才能注入调理中间件。
        /// 可重复调用：若已绑定到同一连接则幂等；绑定到不同连接会先卸载旧的。
        /// </summary>
        /// <param name="connection">项目管理的网络连接。</param>
        /// <returns>是否成功绑定（底层不是 ConnectionManager 时返回 false）。</returns>
        public bool Attach(IConnection connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));

            var manager = connection as ConnectionManager;
            if (manager == null)
            {
                return false;
            }

            if (ReferenceEquals(_connectionManager, manager))
            {
                return true;
            }

            Detach();
            _connectionManager = manager;
            AttachmentVersion++;
            _connectionManager.PipelineCreated += OnPipelineCreated;
            _connectionManager.MiddlewareTick += OnMiddlewareTick;

            if (_enabled)
            {
                InstallMiddleware(_connectionManager.Pipeline);
            }

            return true;
        }

        /// <summary>
        /// 应用指定的网络条件档案。若当前未启用，会自动启用。
        /// 切换档案会重建中间件（保留种子以保证可重放性）。
        /// </summary>
        /// <param name="profile">要应用的网络条件。</param>
        public void ApplyProfile(NetworkConditionProfile profile)
        {
            _scenario = null;
            _activeProfile = profile;
            _enabled = true;

            if (_connectionManager != null)
            {
                RebuildMiddleware();
            }
        }

        /// <summary>
        /// 一次应用档案和种子，只切换一次中间件。
        /// </summary>
        public void ApplyProfile(NetworkConditionProfile profile, int seed)
        {
            _seed = seed;
            ApplyProfile(profile);
        }

        /// <summary>
        /// 热切换双向档案；排队包按原计划投递，新包使用新规则。
        /// </summary>
        public void UpdateProfile(NetworkConditionProfile profile, int seed) => UpdateRules(profile, null, seed);

        /// <summary>
        /// 热切换场景；排队包按原计划投递，新包使用新规则。
        /// </summary>
        public void UpdateScenario(NetworkConditionScenario scenario, int seed)
        {
            if (scenario == null) throw new ArgumentNullException(nameof(scenario));
            UpdateRules(scenario.Baseline, scenario, seed);
        }

        private void UpdateRules(NetworkConditionProfile profile, NetworkConditionScenario? scenario, int seed)
        {
            _activeProfile = profile;
            _scenario = scenario;
            _seed = seed;
            _enabled = true;
            if (_middleware != null && ReferenceEquals(_installedPipeline, _connectionManager?.Pipeline))
                _middleware.UpdateRules(profile, scenario, seed);
            else
                RebuildMiddleware();
        }

        /// <summary>
        /// 应用场景并保留当前种子；场景支持按时段、方向和操作码设置模拟条件。
        /// </summary>
        public void ApplyScenario(NetworkConditionScenario scenario)
        {
            ApplyScenario(scenario, _seed);
        }

        /// <summary>
        /// 一次应用场景和种子，只切换一次中间件。
        /// </summary>
        public void ApplyScenario(NetworkConditionScenario scenario, int seed)
        {
            if (scenario == null) throw new ArgumentNullException(nameof(scenario));
            _seed = seed;
            _scenario = scenario;
            _activeProfile = scenario.Baseline;
            _enabled = true;
            if (_connectionManager != null) RebuildMiddleware();
        }

        /// <summary>
        /// 设置确定性随机种子，用于抖动 / 丢包 / 乱序的可重放模拟。
        /// 修改种子会重建中间件。
        /// </summary>
        public void SetSeed(int seed)
        {
            _seed = seed;
            if (_connectionManager != null && _enabled)
            {
                RebuildMiddleware();
            }
        }

        /// <summary>
        /// 禁用网络模拟：移除调理中间件，恢复直通。
        /// 连接本身保持不变。
        /// </summary>
        public void Disable()
        {
            if (!_enabled) return;

            _enabled = false;
            RemoveMiddlewareFromPipeline();
            _middleware = null;
        }

        /// <summary>
        /// 卸载控制器：移除中间件并解除与连接的绑定。
        /// </summary>
        public void Detach()
        {
            if (_connectionManager == null) return;

            lock (DiagnosticTargetsLock)
            {
                if (_diagnosticLabel.Length != 0) DiagnosticTargets.Remove(this);
                _diagnosticLabel = string.Empty;
            }

            RemoveMiddlewareFromPipeline();
            _connectionManager.PipelineCreated -= OnPipelineCreated;
            _connectionManager.MiddlewareTick -= OnMiddlewareTick;
            _middleware = null;
            _connectionManager = null;
        }

        /// <summary>
        /// 获取当前调理统计（收发 / 投递 / 丢弃 / 乱序 / 待投递计数）。
        /// 未挂载中间件时返回全零统计。
        /// </summary>
        public NetworkConditioningStats GetStats()
        {
            return _middleware?.GetStats() ?? default;
        }

        /// <summary>
        /// 复制当前管线保留的模拟决策；不保证记录对应的包已实际投递。
        /// </summary>
        public NetworkConditionDecision[] SnapshotDecisions()
        {
            return _middleware?.SnapshotDecisions() ?? Array.Empty<NetworkConditionDecision>();
        }

        private void RebuildMiddleware()
        {
            if (_connectionManager == null || !_enabled) return;

            InstallMiddleware(_connectionManager.Pipeline);
        }

        private void InstallMiddleware(NetworkPipeline? pipeline)
        {
            if (pipeline == null || !_enabled) return;

            var next = _scenario == null
                ? new NetworkConditioningMiddleware(_activeProfile, clockMs: null, seed: _seed,
                    decisionCapacity: 1024, maxPendingPackets: 4096, preserveOrder: true)
                : new NetworkConditioningMiddleware(_scenario, clockMs: null, seed: _seed,
                    decisionCapacity: 1024, maxPendingPackets: 4096, preserveOrder: true);
            var previous = _middleware;
            previous?.Retire();
            if (_installedPipeline != null && !ReferenceEquals(_installedPipeline, pipeline))
                _installedPipeline.ReplaceConditioning(previous, null);
            pipeline.ReplaceConditioning(previous, next);
            _installedPipeline = pipeline;
            _middleware = next;
        }

        private void RemoveMiddlewareFromPipeline()
        {
            _middleware?.Retire();
            _installedPipeline?.ReplaceConditioning(_middleware, null);
            _installedPipeline = null;
        }

        private void OnPipelineCreated(NetworkPipeline pipeline)
        {
            RemoveMiddlewareFromPipeline();
            _middleware = null;
            InstallMiddleware(pipeline);
        }

        private void OnMiddlewareTick(long nowMs)
        {
            _middleware?.Advance(nowMs);
        }
    }
}
