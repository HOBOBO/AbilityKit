#if UNITY_EDITOR

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AbilityKit.Network.Runtime;
using AbilityKit.Network.Runtime.Observability;
using AbilityKit.Network.Sdk.Diagnostics;
using AbilityKit.Network.Sdk.Observability;
using AbilityKit.Protocol;
using AbilityKit.Protocol.Catalog;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Network.Sdk.Editor
{
    /// <summary>
    /// 在同一 Unity 窗口中查看自有会话的流量、连接诊断和待处理发送包。
    /// </summary>
    public sealed partial class NetworkTrafficMonitorWindow : EditorWindow
    {
        private enum DirectionFilter { All, Inbound, Outbound }
        private enum MappingFilter { All, Known, Unresolved, Heartbeat }
        private enum DataView { Connections, Routes, ProtocolMap, Traffic, Intercept }
        private enum DetailView { Payload, Metadata, Raw }
        private const string FavoritesPreference = "AbilityKit.NetworkTraffic.Favorites";
        private const float RowHeight = 42f;
        private static readonly string[] Tabs = { "收发记录", "协议概览", "拦截队列", "连接", "路由" };
        private static readonly DataView[] TabViews =
            { DataView.Traffic, DataView.ProtocolMap, DataView.Intercept, DataView.Connections, DataView.Routes };
        private static readonly string[] Directions = { "全部方向", "仅接收", "仅发送" };
        private static readonly string[] MappingFilters = { "全部协议", "已匹配", "未匹配或多义", "仅心跳" };
        private static readonly string[] DetailTabs = { "解码正文", "包头与协议", "原始预览" };

        private readonly List<NetworkTrafficInspectionRow> _visible =
            new List<NetworkTrafficInspectionRow>();
        private readonly NetworkTrafficJsonExporter _exporter = new NetworkTrafficJsonExporter();
        private readonly HashSet<string> _favorites = new HashSet<string>(StringComparer.Ordinal);

        private IReadOnlyList<NetworkTrafficInspectionRow> _snapshot =
            Array.Empty<NetworkTrafficInspectionRow>();
        private IReadOnlyList<NetworkClientDiagnosticsSnapshot> _diagnostics =
            Array.Empty<NetworkClientDiagnosticsSnapshot>();
        [SerializeField] private DataView _dataView = DataView.Traffic;
        private Vector2 _diagnosticsScroll;
        private Vector2 _listScroll;
        private Vector2 _detailScroll;
        private Vector2 _protocolScroll;
        private Vector2 _pendingListScroll;
        private Vector2 _pendingDetailScroll;
        private string _search = string.Empty;
        private string _roleFilter = string.Empty;
        private DirectionFilter _directionFilter;
        private MappingFilter _mappingFilter;
        private bool _paused;
        private bool _followLatest = true;
        private bool _includeRawPayload;
        private bool _allowSensitiveRawPayload;
        private bool _favoritesOnly;
        private bool _pendingFavoritesOnly;
        private string _pendingSearch = string.Empty;
        private bool _armedHere;
        private List<ProtocolGroup>? _groups;
        private ProtocolGroup? _protocolFilter;
        private (uint OpCode, uint Sequence)? _packetFilter;
        private NetworkTrafficInspector? _inspector;
        private long? _trafficRevision;
        private NetworkTrafficEvent? _selectedTraffic;
        private NetworkTrafficInspectionRow? _detailRow;
        private DetailView _detailView;
        private string? _detailText;
        private bool _selectionEvicted;
        private bool _scrollToSelection;
        private string _pendingOriginalHex = string.Empty;
        private string _pendingNotice = string.Empty;
        private IReadOnlyList<PendingNetworkPacket> _pendingPackets = Array.Empty<PendingNetworkPacket>();
        private long _selectedPendingId;
        private string _pendingHex = string.Empty;
        private string _pendingError = string.Empty;
        private int _selectedIndex = -1;
        private double _nextRefreshAt;
        private GUIStyle? _monoStyle;
        private GUIStyle? _rowTitleStyle;
        private GUIStyle? _mutedStyle;
        private GUIStyle? _directionStyle;

        /// <summary>
        /// 打开共享网络协议工作台。
        /// </summary>
        [MenuItem("Window/AbilityKit/网络诊断")]
        [MenuItem("Window/AbilityKit/网络流量监视器")]
        public static void Open()
        {
            var window = GetWindow<NetworkTrafficMonitorWindow>();
            window.Show();
        }

        /// <summary>
        /// 从示例菜单直接打开协议概览。
        /// </summary>
        [MenuItem("Tools/AbilityKit/示例/MOBA/网络/协议监视器")]
        public static void OpenMoba()
        {
            Open();
            var window = GetWindow<NetworkTrafficMonitorWindow>();
            window._dataView = DataView.ProtocolMap;
            window.Repaint();
        }

        /// <summary>
        /// 按方向、操作码和序号查看本地采集候选，不推断连接或投递结果。
        /// </summary>
        public static void OpenPacketCandidates(bool inbound, uint opCode, uint sequence)
        {
            var window = GetWindow<NetworkTrafficMonitorWindow>();
            window.ResetFilters();
            window._dataView = DataView.Traffic;
            window._directionFilter = inbound ? DirectionFilter.Inbound : DirectionFilter.Outbound;
            window._packetFilter = (opCode, sequence);
            window._followLatest = false;
            window._selectedTraffic = null;
            window._selectionEvicted = false;
            window._detailRow = null;
            window._listScroll = Vector2.zero;
            if (window._paused) window.RebuildVisible();
            else window.RefreshSnapshot(force: true);
            if (window._visible.Count > 0) window.SelectTraffic(window._visible.Count - 1, scroll: true);
            window.Show();
            window.Focus();
            window.Repaint();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("网络协议工作台");
            minSize = new Vector2(760f, 420f);
            wantsMouseMove = true;
            LoadLayoutPreferences();
            _favorites.Clear();
            foreach (var key in EditorPrefs.GetString(FavoritesPreference, string.Empty).Split('|'))
                if (!string.IsNullOrWhiteSpace(key)) _favorites.Add(key);
            EditorApplication.update += OnEditorUpdate;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            var monitor = NetworkTrafficMonitor.Default;
            _inspector = new NetworkTrafficInspector(monitor.Catalogs, monitor.Decoders);
            RefreshSnapshot(force: true);
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            StopOwnedInterception();
            NetworkTrafficMonitor.Default.BypassCatalogSampling = false;
        }

        private void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.ExitingPlayMode) return;
            StopOwnedInterception();
            NetworkTrafficMonitor.Default.BypassCatalogSampling = false;
        }

        private void StopOwnedInterception()
        {
            if (!_armedHere) return;
            NetworkPacketInterception.Default.Enabled = false;
            _armedHere = false;
        }

        private void OnEditorUpdate()
        {
            if (EditorApplication.timeSinceStartup < _nextRefreshAt) return;
            RefreshSnapshot(force: false);
            Repaint();
        }

        private void RefreshSnapshot(bool force)
        {
            _nextRefreshAt = EditorApplication.timeSinceStartup + 0.2d;
            if (_dataView == DataView.Connections || _dataView == DataView.Routes)
                _diagnostics = NetworkSdkDiagnosticsMonitor.Default.Snapshot();
            if (_dataView == DataView.Intercept)
                RefreshPending();
            if ((_paused && !force) || (_dataView != DataView.Traffic && _dataView != DataView.ProtocolMap && !force))
                return;

            var monitor = NetworkTrafficMonitor.Default;
            if (force) _trafficRevision = null;
            var events = monitor.SnapshotIfChanged(ref _trafficRevision);
            if (events == null) return;
            _snapshot = _inspector!.InspectDeferred(events);
            if (_selectedTraffic != null && !HasCapturedSelection())
            {
                _selectedTraffic = null;
                _selectionEvicted = true;
            }
            RebuildVisible();
        }

        private bool HasCapturedSelection()
        {
            foreach (var row in _snapshot)
                if (ReferenceEquals(row.Traffic, _selectedTraffic)) return true;
            return false;
        }

        private void OnGUI()
        {
            if (Event.current.type == EventType.MouseMove && _dataView == DataView.Traffic && _showTimeline) Repaint();
            EnsureStyles();
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("网络协议工作台", EditorStyles.boldLabel, GUILayout.Width(103f));
            var nextView = TabViews[GUILayout.Toolbar(Math.Max(0, Array.IndexOf(TabViews, _dataView)), Tabs, EditorStyles.toolbarButton)];
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("网络状态模拟器", EditorStyles.toolbarButton)) NetworkSimulationWindow.Open();
            var interception = NetworkPacketInterception.Default;
            var pending = interception.PendingCount;
            using (new EditorGUI.DisabledScope(_dataView == DataView.Intercept || (!interception.Enabled && pending == 0)))
            {
                if (GUILayout.Button(interception.Enabled ? $"拦截开启 · {pending} 待处理" : $"拦截关闭 · {pending} 待处理",
                        EditorStyles.toolbarButton, GUILayout.Width(145f))) nextView = DataView.Intercept;
            }
            EditorGUILayout.EndHorizontal();
            if (nextView != _dataView)
            {
                _dataView = nextView;
                _diagnosticsScroll = Vector2.zero;
                RebuildVisible();
                RefreshSnapshot(force: false);
                GUIUtility.ExitGUI();
            }
            if (_dataView == DataView.Connections)
            {
                DrawConnections();
                return;
            }

            if (_dataView == DataView.Routes)
            {
                DrawRoutes();
                return;
            }

            if (_dataView == DataView.ProtocolMap)
            {
                DrawToolbar();
                DrawFilterBar();
                DrawProtocolMap();
                return;
            }

            if (_dataView == DataView.Intercept)
            {
                DrawIntercept();
                return;
            }

            DrawToolbar();
            DrawFilterBar();
            HandleTrafficShortcuts();
            DrawTrafficTimeline();
            EditorGUILayout.BeginHorizontal();
            DrawTrafficList(TrafficListWidth);
            DrawTrafficSplitter();
            DrawDetails();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawConnections()
        {
            _diagnosticsScroll = EditorGUILayout.BeginScrollView(_diagnosticsScroll);
            if (_diagnostics.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    "未发现已登记的 SDK 客户端。启动接入诊断中心的自有本地会话。",
                    MessageType.Info);
            }

            for (var i = 0; i < _diagnostics.Count; i++)
            {
                var client = _diagnostics[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField(client.Key.ToString(), EditorStyles.boldLabel);
                DrawField("项目", client.Key.ProjectId);
                DrawField("角色 / 实例", $"{client.Key.Role} / {client.Key.InstanceId}");
                DrawField("租用数", client.LeaseCount.ToString(CultureInfo.InvariantCulture));
                if (!client.Connection.HasValue)
                {
                    EditorGUILayout.LabelField("此客户端未提供连接诊断。", _mutedStyle);
                    EditorGUILayout.EndVertical();
                    continue;
                }

                var connection = client.Connection.Value;
                DrawField("状态", FormatConnectionState(connection.State));
                DrawField("端点", $"{connection.Host}:{connection.Port}");
                DrawField("连接标识", $"{connection.ConnectionId} · 第 {connection.Generation} 代");
                DrawField("已连接", connection.IsConnected ? "是" : "否");
                DrawField("重连", FormatReconnect(connection));
                DrawField("中间件数", connection.PipelineMiddlewareCount.ToString(CultureInfo.InvariantCulture));
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(connection.ConnectionId)))
                    if (GUILayout.Button("查看此连接的收发记录", EditorStyles.miniButton, GUILayout.Width(155f)))
                        LocateConnection(connection.ConnectionId, connection.Generation, null);
                if (connection.PacketRouter.HasValue)
                {
                    var router = connection.PacketRouter.Value;
                    DrawField("路由计数", $"分发 {router.DispatchedCount} · 处理 {router.HandledCount} · " +
                        $"未知 {router.UnknownCount} · 异常 {router.ExceptionCount} · 边界拒绝 {router.BoundaryRejectedCount}");
                }
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawRoutes()
        {
            _diagnosticsScroll = EditorGUILayout.BeginScrollView(_diagnosticsScroll);
            if (_diagnostics.Count == 0)
            {
                EditorGUILayout.HelpBox("未发现 SDK 客户端路由。先在连接页确认客户端已登记。", MessageType.Info);
            }

            for (var clientIndex = 0; clientIndex < _diagnostics.Count; clientIndex++)
            {
                var client = _diagnostics[clientIndex];
                EditorGUILayout.LabelField(
                    $"{client.Key}（{client.Routes.Count} 条路由）",
                    EditorStyles.boldLabel);
                for (var routeIndex = 0; routeIndex < client.Routes.Count; routeIndex++)
                {
                    DrawRoute(client.Routes[routeIndex]);
                }
                EditorGUILayout.Space(6f);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawProtocolMap()
        {
            _protocolScroll = EditorGUILayout.BeginScrollView(_protocolScroll);
            var groups = _groups ??= BuildProtocolGroups();
            var uploadPackets = CountDirection(groups, NetworkTrafficDirection.Outbound);
            var downloadPackets = CountDirection(groups, NetworkTrafficDirection.Inbound);
            EditorGUILayout.BeginHorizontal();
            if (_directionFilter != DirectionFilter.Inbound)
                DrawFlowSummary("发送", uploadPackets, NetworkTrafficDirection.Outbound);
            if (_directionFilter != DirectionFilter.Outbound)
                DrawFlowSummary("接收", downloadPackets, NetworkTrafficDirection.Inbound);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField(
                "协议类型（点击一项查看对应收发包）",
                EditorStyles.boldLabel);

            if (groups.Count == 0)
            {
                EditorGUILayout.HelpBox("没有符合筛选条件的协议记录。概览只统计已采集的流量。", MessageType.Info);
            }
            else
            {
                if (_directionFilter != DirectionFilter.Inbound)
                    DrawProtocolGroupSection("发送 / 客户端 → 服务端", groups, NetworkTrafficDirection.Outbound);
                if (_directionFilter == DirectionFilter.All) EditorGUILayout.Space(8f);
                if (_directionFilter != DirectionFilter.Outbound)
                    DrawProtocolGroupSection("接收 / 服务端 → 客户端", groups, NetworkTrafficDirection.Inbound);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawFlowSummary(string title, int packetCount, NetworkTrafficDirection direction)
        {
            var color = DirectionColor(direction);
            var rect = GUILayoutUtility.GetRect(0f, 62f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, new Color(color.r, color.g, color.b, 0.16f));
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, 5f, rect.height), color);
            }
            GUI.Label(new Rect(rect.x + 14f, rect.y + 8f, rect.width - 24f, 24f), title, _rowTitleStyle);
            GUI.Label(new Rect(rect.x + 14f, rect.y + 32f, rect.width - 24f, 20f),
                $"{packetCount} 条记录", _mutedStyle);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && rect.Contains(Event.current.mousePosition))
            {
                _dataView = DataView.Traffic;
                _directionFilter = direction == NetworkTrafficDirection.Outbound ? DirectionFilter.Outbound : DirectionFilter.Inbound;
                _protocolFilter = null;
                _connectionScope = null;
                _packetFilter = null;
                RebuildVisible();
                Event.current.Use();
                GUIUtility.ExitGUI();
            }
        }

        private void DrawProtocolGroupSection(
            string title,
            IReadOnlyList<ProtocolGroup> groups,
            NetworkTrafficDirection direction)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            var color = DirectionColor(direction);
            GUILayout.Label(title, _rowTitleStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{CountDirection(groups, direction)} 条记录", _mutedStyle);
            EditorGUILayout.EndHorizontal();

            var found = false;
            for (var i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                if (group.Direction != direction) continue;
                found = true;
                var rect = GUILayoutUtility.GetRect(0f, 46f, GUILayout.ExpandWidth(true));
                if (Event.current.type == EventType.Repaint)
                    EditorGUI.DrawRect(rect, new Color(color.r, color.g, color.b, i % 2 == 0 ? 0.08f : 0.035f));
                GUI.Label(new Rect(rect.x + 10f, rect.y + 5f, rect.width - 160f, 18f),
                    new GUIContent(group.Title, group.MessageId), _rowTitleStyle);
                GUI.Label(new Rect(rect.x + 10f, rect.y + 24f, rect.width - 160f, 16f),
                    $"{group.CatalogId}  ·  操作码 {group.OpCode}  ·  {group.PacketCount} 条  ·  {FormatBytes(group.ByteCount)}",
                    _mutedStyle);
                GUI.Label(new Rect(rect.xMax - 145f, rect.y + 14f, 135f, 18f),
                    $"最新 {group.LastSeen.ToLocalTime():HH:mm:ss.fff}", _mutedStyle);
                if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && rect.Contains(Event.current.mousePosition))
                {
                    _dataView = DataView.Traffic;
                    _protocolFilter = group;
                    _connectionScope = null;
                    _packetFilter = null;
                    _selectedTraffic = null;
                    _followLatest = true;
                    RebuildVisible();
                    Event.current.Use();
                    GUIUtility.ExitGUI();
                }
            }
            if (!found) GUILayout.Label("此方向无匹配记录", _mutedStyle);
            EditorGUILayout.EndVertical();
        }

        private List<ProtocolGroup> BuildProtocolGroups()
        {
            var groups = new List<ProtocolGroup>();
            var byIdentity = new Dictionary<(NetworkTrafficDirection, string, uint, string), ProtocolGroup>();
            for (var i = 0; i < _snapshot.Count; i++)
            {
                var row = _snapshot[i];
                if (!Matches(row)) continue;
                var traffic = row.Traffic;
                var identity = GroupIdentity(row);
                if (!byIdentity.TryGetValue(identity, out var group))
                {
                    group = new ProtocolGroup(traffic.Direction, DisplayCatalogId(row), traffic.OpCode,
                        MessageTitle(row), row.Message?.Id, identity);
                    byIdentity.Add(identity, group);
                    groups.Add(group);
                }
                group.PacketCount++;
                group.ByteCount += traffic.PayloadLength;
                if (traffic.TimestampUtc > group.LastSeen) group.LastSeen = traffic.TimestampUtc;
            }
            groups.Sort((left, right) =>
            {
                var direction = left.Direction.CompareTo(right.Direction);
                if (direction != 0) return direction;
                return string.Compare(left.MessageId ?? left.Title, right.MessageId ?? right.Title, StringComparison.Ordinal);
            });
            return groups;
        }

        private static int CountDirection(IReadOnlyList<ProtocolGroup> groups, NetworkTrafficDirection direction)
        {
            var count = 0;
            foreach (var group in groups)
                if (group.Direction == direction) count += group.PacketCount;
            return count;
        }

        private static (NetworkTrafficDirection, string, uint, string) GroupIdentity(NetworkTrafficInspectionRow row) =>
            (row.Traffic.Direction, DisplayCatalogId(row), row.Traffic.OpCode,
                row.Message != null ? ":" + row.Message.Id : row.IsHeartbeat ? "heartbeat" : row.IsAmbiguous ? "ambiguous" : "unknown");

        private static string DisplayCatalogId(NetworkTrafficInspectionRow row) =>
            row.ResolvedCatalogId ?? row.Traffic.CatalogId;

        private static string MessageTitle(NetworkTrafficInspectionRow row) =>
            row.Message is { } message ? FormatMessageTitle(message)
                : row.IsHeartbeat ? "传输心跳" : row.IsAmbiguous ? "协议不唯一" : "未知协议";

        internal static string FormatMessageTitle(ProtocolMessageDefinition message) => message.DisplayName ?? message.Id;

        private sealed class ProtocolGroup
        {
            public ProtocolGroup(NetworkTrafficDirection direction, string catalogId, uint opCode, string title, string? messageId,
                (NetworkTrafficDirection, string, uint, string) identity)
            {
                Direction = direction;
                CatalogId = catalogId;
                OpCode = opCode;
                Title = title;
                MessageId = messageId;
                Identity = identity;
            }

            public NetworkTrafficDirection Direction { get; }
            public string CatalogId { get; }
            public uint OpCode { get; }
            public string Title { get; }
            public string? MessageId { get; }
            public (NetworkTrafficDirection, string, uint, string) Identity { get; }
            public int PacketCount { get; set; }
            public long ByteCount { get; set; }
            public DateTimeOffset LastSeen { get; set; }
        }

        private void DrawRoute(NetworkRouteDiagnosticsSnapshot snapshot)
        {
            var route = snapshot.Route;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(
                $"操作码 {route.OpCode} · {FormatDispatchKind(route.Kind)}",
                EditorStyles.boldLabel,
                GUILayout.MinWidth(180f));
            GUILayout.FlexibleSpace();
            GUILayout.Label(FormatMappingStatus(snapshot.MappingStatus), EditorStyles.miniBoldLabel);
            EditorGUILayout.EndHorizontal();
            DrawField("协议", $"{FormatDirection(snapshot.Direction)} / {FormatPacketKind(snapshot.PacketKind)}");
            DrawField("处理器数", route.HandlerCount.ToString(CultureInfo.InvariantCulture));
            DrawField("分发计数", $"分发 {route.DispatchCount} · 处理 {route.HandledCount} · " +
                $"未知 {route.UnknownCount} · 异常 {route.ExceptionCount}");
            DrawField("最近分发", route.LastDispatchUnixTimeMilliseconds == 0
                ? "尚未分发"
                : DateTimeOffset.FromUnixTimeMilliseconds(route.LastDispatchUnixTimeMilliseconds)
                    .ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            for (var i = 0; i < snapshot.Candidates.Count; i++)
            {
                var candidate = snapshot.Candidates[i];
                NetworkTrafficMonitor.Default.Catalogs.TryGetMessage(candidate.CatalogId, candidate.MessageId, out var message);
                var title = message?.DisplayName;
                DrawField(
                    i == 0 ? "协议目录" : string.Empty,
                    (title == null || title == candidate.MessageId ? string.Empty : $"{title} · ") +
                    $"{candidate.CatalogProjectId}/{candidate.CatalogId} :: {candidate.MessageId}  " +
                    $"{candidate.PayloadType} [{candidate.Codec}] · 采样率 {candidate.CaptureSampleRate:P1}");
            }
            EditorGUILayout.EndVertical();
        }

        private static string FormatReconnect(NetworkConnectionDiagnosticsSnapshot connection)
        {
            if (connection.ReconnectExhausted)
                return $"重试次数已用尽（{connection.ReconnectAttemptsStarted}/{connection.ReconnectMaxAttempts}）";
            if (connection.ReconnectPending)
                return $"等待第 {connection.NextReconnectAttempt} 次重试，剩余 {connection.RemainingReconnectDelaySeconds:0.###} 秒";
            return $"未等待重连（{connection.ReconnectAttemptsStarted}/{connection.ReconnectMaxAttempts}）";
        }

        private void DrawToolbar()
        {
            var monitor = NetworkTrafficMonitor.Default;
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button(new GUIContent(_paused ? "恢复刷新" : "暂停刷新", "只暂停视图；后台继续采集。"),
                    EditorStyles.toolbarButton, GUILayout.Width(68f)))
            {
                _paused = !_paused;
                if (!_paused) RefreshSnapshot(force: true);
                GUIUtility.ExitGUI();
            }

            if (_dataView == DataView.Traffic)
            {
                var follow = GUILayout.Toggle(_followLatest, new GUIContent("跟随最新", "自动选中并滚动到最新匹配项，点击记录或使用滚轮时关闭。"),
                    EditorStyles.toolbarButton, GUILayout.Width(68f));
                if (follow != _followLatest)
                {
                    _followLatest = follow;
                    RebuildVisible();
                    _scrollToSelection = follow;
                }
            }

            var favoritesOnly = GUILayout.Toggle(_favoritesOnly, "仅收藏", EditorStyles.toolbarButton, GUILayout.Width(54f));
            if (favoritesOnly != _favoritesOnly)
            {
                _favoritesOnly = favoritesOnly;
                RebuildVisible();
                GUIUtility.ExitGUI();
            }
            GUILayout.Label(new GUIContent($"{(_paused ? "已暂停" : "实时")} · {_visible.Count}/{_snapshot.Count} 条",
                $"后台缓冲 {monitor.Count}/{monitor.Capacity} 条，已覆盖 {monitor.DroppedCount} 条，采样跳过 {monitor.SamplingMetrics.GetSnapshot().SampledOut} 条。"),
                EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            if (_dataView == DataView.Traffic)
            {
                var showTimeline = GUILayout.Toggle(_showTimeline, "流量图", EditorStyles.toolbarButton, GUILayout.Width(52f));
                if (showTimeline != _showTimeline)
                {
                    _showTimeline = showTimeline;
                    _scrollToSelection = _selectedIndex >= 0;
                    GUIUtility.ExitGUI();
                }
                _includeRawPayload = GUILayout.Toggle(_includeRawPayload, new GUIContent("带原始字节", "导出时附带采集到的原始预览。"),
                    EditorStyles.toolbarButton, GUILayout.Width(78f));
                using (new EditorGUI.DisabledScope(!_includeRawPayload))
                    _allowSensitiveRawPayload = GUILayout.Toggle(_allowSensitiveRawPayload, "含敏感", EditorStyles.toolbarButton, GUILayout.Width(55f));
                using (new EditorGUI.DisabledScope(_visible.Count == 0))
                    if (GUILayout.Button("导出 JSON", EditorStyles.toolbarButton, GUILayout.Width(75f))) ExportVisible();
            }
            if (GUILayout.Button("清空", EditorStyles.toolbarButton, GUILayout.Width(42f)) &&
                EditorUtility.DisplayDialog("清空收发记录", "清空共享缓冲区的全部采集记录，而不是当前筛选结果。不影响连接和拦截队列。", "清空", "取消"))
            {
                monitor.Clear();
                _snapshot = Array.Empty<NetworkTrafficInspectionRow>();
                _selectedTraffic = null;
                _selectionEvicted = false;
                _listScroll = Vector2.zero;
                RebuildVisible();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawFilterBar()
        {
            var monitor = NetworkTrafficMonitor.Default;
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying))
            {
                var bypassSampling = EditorGUILayout.ToggleLeft(new GUIContent("临时跳过协议目录采样",
                    "仅影响使用此监视器采样过滤器的新记录。不会补回此前漏采、模拟丢弃或仍被拦截的包。"),
                    monitor.BypassCatalogSampling);
                if (bypassSampling != monitor.BypassCatalogSampling)
                {
                    monitor.BypassCatalogSampling = bypassSampling;
                    GUIUtility.ExitGUI();
                }
            }
            if (monitor.BypassCatalogSampling)
                EditorGUILayout.HelpBox("协议目录采样已临时关闭。高频流量可能更快覆盖历史；退出运行模式或关闭窗口后恢复采样。", MessageType.Warning);
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(new GUIContent("搜索", "按中文协议名、原始 ID、连接或端点查找。也可输入：操作码:42、序号:99。"), EditorStyles.miniLabel);
            GUI.SetNextControlName(TrafficSearchControl);
            var search = GUILayout.TextField(_search, EditorStyles.toolbarSearchField, GUILayout.MinWidth(150f));
            GUILayout.Label("角色", EditorStyles.miniLabel, GUILayout.Width(30f));
            var role = GUILayout.TextField(_roleFilter, EditorStyles.toolbarSearchField, GUILayout.Width(92f));
            var direction = (DirectionFilter)GUILayout.Toolbar((int)_directionFilter, Directions,
                EditorStyles.toolbarButton, GUILayout.Width(190f));
            var mapping = (MappingFilter)EditorGUILayout.Popup((int)_mappingFilter, MappingFilters,
                EditorStyles.toolbarPopup, GUILayout.Width(105f));
            if (search != _search || role != _roleFilter || direction != _directionFilter || mapping != _mappingFilter)
            {
                if (direction != _directionFilter)
                {
                    _packetFilter = null;
                    if (_protocolFilter != null && !MatchesDirection(direction, _protocolFilter.Direction))
                        _protocolFilter = null;
                }
                _search = search;
                _roleFilter = role;
                _directionFilter = direction;
                _mappingFilter = mapping;
                RebuildVisible();
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button("重置筛选", EditorStyles.toolbarButton, GUILayout.Width(68f)))
            {
                ResetFilters();
                RebuildVisible();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
            if (_dataView != DataView.Traffic || (_protocolFilter == null && _connectionScope == null && _packetFilter == null)) return;
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            var filterLabel = _packetFilter is { } packet
                ? $"协议候选：操作码 {packet.OpCode} · 序号 {packet.Sequence} · {_visible.Count} 条"
                : _protocolFilter != null
                    ? $"协议：{_protocolFilter.Title} · {_protocolFilter.CatalogId} · 操作码 {_protocolFilter.OpCode}"
                    : FormatConnectionScope();
            GUILayout.Label(new GUIContent(filterLabel, _packetFilter.HasValue
                ? "同一操作码和序号可能出现在不同连接中。请核对角色、连接、代次和时间；采样或拦截也可能使记录缺失。"
                : filterLabel), _mutedStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("清除定位筛选", EditorStyles.toolbarButton))
            {
                _protocolFilter = null;
                _connectionScope = null;
                _packetFilter = null;
                RebuildVisible();
                _scrollToSelection = _selectedIndex >= 0;
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawTrafficList(float width)
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(width), GUILayout.ExpandHeight(true));
            DrawColumnHeader();
            if (_visible.Count == 0)
            {
                EditorGUILayout.HelpBox(_snapshot.Count == 0
                    ? "暂无收发记录。启动接入流量采集的自有本地会话，再触发一次网络操作。"
                    : "有采集记录，但没有匹配项。试试重置筛选。", MessageType.Info);
                GUILayout.FlexibleSpace();
            }
            else DrawVirtualizedTraffic();
            EditorGUILayout.EndVertical();
        }

        private void DrawVirtualizedTraffic()
        {
            var viewport = GUILayoutUtility.GetRect(0f, 0f, 100f, 10000f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            var contentHeight = _visible.Count * RowHeight;
            if (Event.current.type == EventType.ScrollWheel && viewport.Contains(Event.current.mousePosition))
            {
                _followLatest = false;
                _scrollToSelection = false;
            }
            if (_scrollToSelection && viewport.height > 16f && Event.current.type == EventType.Repaint)
            {
                var top = _selectedIndex * RowHeight;
                _listScroll.y = Mathf.Clamp(_listScroll.y, top + RowHeight - viewport.height, top);
                _scrollToSelection = false;
            }
            var lastScroll = _listScroll.y;
            var maximumScroll = Mathf.Max(0f, contentHeight - viewport.height);
            if (Event.current.type != EventType.Layout) _listScroll.y = Mathf.Clamp(_listScroll.y, 0f, maximumScroll);
            var contentWidth = Mathf.Max(0f, viewport.width - (maximumScroll > 0f ? 16f : 0f));
            _listScroll = GUI.BeginScrollView(viewport, _listScroll, new Rect(0f, 0f, contentWidth, contentHeight));
            if (Event.current.type != EventType.Layout && !Mathf.Approximately(lastScroll, _listScroll.y) && GUIUtility.hotControl != 0)
                _followLatest = false;
            var first = Mathf.Clamp(Mathf.FloorToInt(_listScroll.y / RowHeight), 0, _visible.Count - 1);
            var last = Mathf.Min(_visible.Count, first + Mathf.CeilToInt(viewport.height / RowHeight) + 2);
            for (var index = first; index < last; index++)
                DrawRow(new Rect(0f, index * RowHeight, contentWidth, RowHeight), index, _visible[index]);
            GUI.EndScrollView();
        }

        private static void DrawColumnHeader()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("时间", EditorStyles.miniLabel, GUILayout.Width(82f));
            GUILayout.Label("方向", EditorStyles.miniLabel, GUILayout.Width(55f));
            GUILayout.Label("操作码", EditorStyles.miniLabel, GUILayout.Width(48f));
            GUILayout.Label("消息 / 连接", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        private void DrawRow(Rect rect, int index, NetworkTrafficInspectionRow row)
        {
            var selected = index == _selectedIndex;
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, selected
                    ? new Color(0.18f, 0.36f, 0.55f, 0.58f)
                    : new Color(1f, 1f, 1f, index % 2 == 0 ? 0.025f : 0.01f));
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, 3f, rect.height), ResolutionColor(row));
            }

            var traffic = row.Traffic;
            GUI.Label(new Rect(rect.x + 7f, rect.y + 4f, 78f, 18f),
                traffic.TimestampUtc.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture), _mutedStyle);
            var directionLabel = traffic.Direction == NetworkTrafficDirection.Inbound ? "接收" : "发送";
            var directionRect = new Rect(rect.x + 88f, rect.y + 4f, 52f, 18f);
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(directionRect, DirectionColor(traffic.Direction));
            GUI.Label(directionRect, directionLabel, _directionStyle);
            GUI.Label(new Rect(rect.x + 145f, rect.y + 4f, 46f, 18f), traffic.OpCode.ToString(), _monoStyle);
            GUI.Label(new Rect(rect.x + 196f, rect.y + 4f, rect.width - 202f, 18f),
                new GUIContent(MessageTitle(row), row.Message?.Id), _rowTitleStyle);
            var unresolved = !row.IsKnown && !row.IsHeartbeat;
            GUI.Label(new Rect(rect.x + 88f, rect.y + 23f, rect.width - (unresolved ? 160f : 94f), 16f),
                $"{traffic.Role}  {traffic.ConnectionId}  序号 {traffic.Sequence}  {FormatBytes(traffic.PayloadLength)}", _mutedStyle);
            if (unresolved)
                DrawStatusBadge(new Rect(rect.xMax - 66f, rect.y + 23f, 59f, 16f),
                    row.IsAmbiguous ? "匹配多义" : "未匹配", ResolutionColor(row), "协议目录匹配状态，不代表投递结果。详情见「包头与协议」。");

            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && rect.Contains(Event.current.mousePosition))
            {
                SelectTraffic(index, scroll: false);
                Event.current.Use();
                GUIUtility.ExitGUI();
            }
        }

        private void DrawDetails()
        {
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (_selectedIndex < 0 || _selectedIndex >= _visible.Count)
            {
                EditorGUILayout.HelpBox(_selectionEvicted ? "选中的记录已不在采集缓冲区中。"
                    : _selectedTraffic != null ? "选中的记录已被当前筛选隐藏。" : "从左侧选一条记录查看详情。", MessageType.Info);
                EditorGUILayout.EndVertical();
                return;
            }

            var row = _visible[_selectedIndex];
            var traffic = row.Traffic;
            if (!ReferenceEquals(_detailRow?.Traffic, traffic) || !ReferenceEquals(_detailRow?.Message, row.Message))
            {
                _detailRow = row;
                _detailText = null;
                _detailScroll = Vector2.zero;
            }
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(MessageTitle(row), EditorStyles.boldLabel);
            DrawFavoriteButton(DisplayCatalogId(row), traffic.OpCode);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField(FormatPacketSummary(traffic), _mutedStyle);
            DrawTrafficDetailActions(row);
            var nextDetail = (DetailView)GUILayout.Toolbar((int)_detailView, DetailTabs, EditorStyles.toolbarButton);
            if (nextDetail != _detailView)
            {
                _detailView = nextDetail;
                _detailText = null;
                _detailScroll = Vector2.zero;
                GUIUtility.ExitGUI();
            }
            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll);
            if (_detailView == DetailView.Metadata) DrawMetadata(row);
            else DrawPayload(_detailRow ?? row);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private static void DrawMetadata(NetworkTrafficInspectionRow row)
        {
            var traffic = row.Traffic;
            DrawField("时间", traffic.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            DrawField("连接主目录", traffic.CatalogId);
            if (traffic.Connection.AdditionalCatalogIds.Count != 0)
                DrawField("连接附加目录", string.Join("、", traffic.Connection.AdditionalCatalogIds));
            if (row.ResolvedCatalogId != null) DrawField("匹配目录", row.ResolvedCatalogId);
            DrawField("连接", $"{traffic.ConnectionId} · 第 {traffic.Generation} 代");
            DrawField("角色", traffic.Role);
            DrawField("端点", traffic.Endpoint);
            DrawField("传输方式", traffic.Transport);
            DrawField("方向", traffic.Direction == NetworkTrafficDirection.Outbound
                ? "发送 / 客户端 → 服务端"
                : "接收 / 服务端 → 客户端");
            DrawField("操作码", traffic.OpCode.ToString(CultureInfo.InvariantCulture));
            DrawField("序号", traffic.Sequence.ToString(CultureInfo.InvariantCulture));
            DrawField("标志位", FormatFlags(traffic.Flags));
            DrawField("载荷", $"{traffic.PayloadLength} 字节" + (traffic.IsPayloadPreviewTruncated ? "（采集预览已截断）" : string.Empty));
            if (row.Message != null)
            {
                EditorGUILayout.Space(6f);
                EditorGUILayout.LabelField("协议", EditorStyles.boldLabel);
                DrawField("协议 ID", row.Message.Id);
                DrawField("载荷类型", row.Message.PayloadType);
                DrawField("编解码器", row.Message.Codec);
                DrawField("可靠性", FormatReliability(row.Message.Reliability));
                DrawField("模式版本", $"{row.Message.MinimumSchemaVersion}–{row.Message.MaximumSchemaVersion}");
            }

            if (row.IsAmbiguous)
                foreach (var candidate in row.Candidates) DrawField("候选", $"{candidate.Id} · {FormatPacketKind(candidate.Kind)}");
        }

        private void DrawPayload(NetworkTrafficInspectionRow row)
        {
            if (row.IsHeartbeat)
            {
                EditorGUILayout.HelpBox("这是传输层心跳，没有业务协议正文可解码。", MessageType.Info);
                return;
            }
            if (_detailView == DetailView.Raw)
            {
                if (row.Message == null || row.Message.SensitiveFields.Count != 0)
                {
                    EditorGUILayout.HelpBox("协议未知、不唯一或含敏感字段时，窗口不显示原始字节。", MessageType.Info);
                    return;
                }
                var traffic = row.Traffic;
                EditorGUILayout.LabelField($"采集预览：{traffic.PayloadPreview.Length}/{traffic.PayloadLength} 字节"
                    + (traffic.IsPayloadPreviewTruncated ? "（已截断）" : string.Empty));
                _detailText ??= FormatHexPreview(traffic.PayloadPreview.ToArray());
            }
            else
            {
                if (!row.Decode.Success)
                {
                    EditorGUILayout.HelpBox(FormatDecodeFailure(row.Decode.FailureKind), MessageType.Info);
                    if (!string.IsNullOrEmpty(row.Decode.Error) && GUILayout.Button("复制原始诊断", EditorStyles.miniButton, GUILayout.Width(94f)))
                        EditorGUIUtility.systemCopyBuffer = row.Decode.Error;
                    return;
                }
                EditorGUILayout.LabelField("解码正文（按协议目录脱敏）", _mutedStyle);
                _detailText ??= _exporter.FormatDecodedPayload(row);
            }

            if (GUILayout.Button("复制", EditorStyles.miniButton, GUILayout.Width(48f)))
                EditorGUIUtility.systemCopyBuffer = _detailText;
            var width = Mathf.Max(160f, position.width - TrafficListWidth - 35f);
            var height = _monoStyle!.CalcHeight(new GUIContent(_detailText), width);
            EditorGUILayout.SelectableLabel(_detailText, _monoStyle, GUILayout.Height(Mathf.Max(36f, height + 16f)));
        }

        private static string FormatHexPreview(byte[] bytes)
        {
            if (bytes.Length == 0) return "（空载荷）";
            var text = new StringBuilder(bytes.Length * 3);
            for (var index = 0; index < bytes.Length; index++)
            {
                if (index != 0) text.Append(index % 16 == 0 ? '\n' : ' ');
                text.Append(bytes[index].ToString("X2", CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }

        private static void DrawField(string name, string value)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(name, EditorStyles.miniLabel, GUILayout.Width(92f));
            EditorGUILayout.SelectableLabel(value ?? string.Empty, EditorStyles.label, GUILayout.Height(18f));
            EditorGUILayout.EndHorizontal();
        }

        private void RebuildVisible()
        {
            _groups = null;
            _timelineDirty = true;
            _selectedIndex = -1;
            _visible.Clear();
            for (var i = 0; i < _snapshot.Count; i++)
            {
                var row = _snapshot[i];
                if (!Matches(row) || (_dataView == DataView.Traffic &&
                    ((_protocolFilter != null && GroupIdentity(row) != _protocolFilter.Identity) ||
                     !MatchesConnectionScope(row.Traffic) ||
                     (_packetFilter is { } packet &&
                      (row.Traffic.OpCode != packet.OpCode || row.Traffic.Sequence != packet.Sequence))))) continue;
                if (ReferenceEquals(row.Traffic, _selectedTraffic)) _selectedIndex = _visible.Count;
                _visible.Add(row);
            }

            if (_followLatest && _visible.Count > 0)
            {
                _selectedIndex = _visible.Count - 1;
                _selectedTraffic = _visible[_selectedIndex].Traffic;
                _selectionEvicted = false;
                _scrollToSelection = true;
            }
        }

        private bool Matches(NetworkTrafficInspectionRow row)
        {
            var traffic = row.Traffic;
            if (_favoritesOnly && !_favorites.Contains(FavoriteKey(DisplayCatalogId(row), traffic.OpCode))) return false;
            if (!MatchesDirection(_directionFilter, traffic.Direction)) return false;
            if (_mappingFilter == MappingFilter.Known && !row.IsKnown) return false;
            if (_mappingFilter == MappingFilter.Unresolved && (row.IsKnown || row.IsHeartbeat)) return false;
            if (_mappingFilter == MappingFilter.Heartbeat && !row.IsHeartbeat) return false;
            if (_roleFilter.Length != 0 && !Contains(traffic.Role, _roleFilter.Trim())) return false;
            var search = _search.Trim();
            if (search.Length == 0) return true;
            if (TrySearchField(search, "操作码", "opcode", out var fieldValue))
                return uint.TryParse(fieldValue, out var opcode) && opcode == traffic.OpCode;
            if (TrySearchField(search, "序号", "seq", out fieldValue))
                return uint.TryParse(fieldValue, out var sequence) && sequence == traffic.Sequence;
            return Contains(MessageTitle(row), search) || Contains(row.Message?.Id, search) || Contains(row.Message?.PayloadType, search) ||
                   Contains(traffic.CatalogId, search) || Contains(row.ResolvedCatalogId, search) ||
                   Contains(traffic.ConnectionId, search) || Contains(traffic.Endpoint, search) ||
                   search == traffic.OpCode.ToString(CultureInfo.InvariantCulture) || search == traffic.Sequence.ToString(CultureInfo.InvariantCulture);
        }

        private static bool MatchesDirection(DirectionFilter filter, NetworkTrafficDirection direction) =>
            filter == DirectionFilter.All || (filter == DirectionFilter.Inbound
                ? direction == NetworkTrafficDirection.Inbound
                : direction == NetworkTrafficDirection.Outbound);

        private void ExportVisible()
        {
            if (_visible.Count == 0) return;
            if (_includeRawPayload &&
                !EditorUtility.DisplayDialog(
                    "导出原始预览", "原始字节不经过脱敏，可能包含凭据或个人数据。仅保存在受控位置。", "导出", "取消"))
                return;

            var path = EditorUtility.SaveFilePanel(
                "导出收发记录", string.Empty,
                $"网络收发记录-{DateTime.Now:yyyyMMdd-HHmmss}.json", "json");
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                var json = _exporter.Export(
                    _visible,
                    new NetworkTrafficExportOptions
                    {
                        IncludeDecodedPayload = true,
                        IncludeRawPayloadPreview = _includeRawPayload,
                        AllowSensitiveRawPayloadPreview = _allowSensitiveRawPayload,
                        PrettyPrint = true
                    });
                File.WriteAllText(path, json, new UTF8Encoding(false));
                EditorUtility.RevealInFinder(path);
            }
            catch (Exception exception)
            {
                if (EditorUtility.DisplayDialog("导出失败", "未能生成导出文件。请检查文件访问权限及导出选项。", "复制原始诊断", "关闭"))
                    EditorGUIUtility.systemCopyBuffer = exception.Message;
            }
        }

        private void EnsureStyles()
        {
            _monoStyle ??= new GUIStyle(EditorStyles.label) { font = EditorStyles.textArea.font, wordWrap = true };
            _rowTitleStyle ??= new GUIStyle(EditorStyles.miniBoldLabel) { clipping = TextClipping.Clip };
            _directionStyle ??= new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white }
            };
            _mutedStyle ??= new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = EditorGUIUtility.isProSkin
                    ? new Color(0.68f, 0.7f, 0.73f)
                    : new Color(0.32f, 0.34f, 0.37f) },
                clipping = TextClipping.Clip
            };
        }

        private static Color ResolutionColor(NetworkTrafficInspectionRow row)
        {
            if (row.IsHeartbeat) return DirectionColor(row.Traffic.Direction);
            if (row.IsKnown) return new Color(0.25f, 0.72f, 0.42f);
            return row.IsAmbiguous ? AttentionColor : UnmappedColor;
        }

        private static Color DirectionColor(NetworkTrafficDirection direction) =>
            direction == NetworkTrafficDirection.Outbound
                ? new Color(0.12f, 0.48f, 0.72f)
                : new Color(0.2f, 0.58f, 0.38f);

        private static bool Contains(string? value, string search) =>
            value?.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

        private void RefreshPending()
        {
            _pendingPackets = NetworkPacketInterception.Default.Snapshot();
            if (_selectedPendingId == 0) return;
            foreach (var packet in _pendingPackets)
                if (packet.Id == _selectedPendingId) return;
            ClearPendingSelection();
            _pendingNotice = "所选包已离开队列，可能已处理或连接已结束。";
        }

        private void ClearPendingSelection()
        {
            _selectedPendingId = 0;
            _pendingHex = _pendingOriginalHex = _pendingError = string.Empty;
            _pendingDetailScroll = Vector2.zero;
        }

        private void DrawIntercept()
        {
            var interception = NetworkPacketInterception.Default;
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            using (new EditorGUI.DisabledScope(!interception.Enabled && !EditorApplication.isPlaying))
            {
                if (GUILayout.Button(interception.Enabled ? "停止拦截新包" : "开启发送拦截", EditorStyles.toolbarButton, GUILayout.Width(105f)))
                {
                    if (interception.Enabled)
                    {
                        interception.Enabled = false;
                        _armedHere = false;
                        _pendingNotice = "已停止拦截新包，已有待处理包仍留在队列中。";
                    }
                    else if (EditorUtility.DisplayDialog("开启发送拦截",
                        "仅用于自有本地测试会话。所有已接入拦截的连接都会挂起新发送包，可能造成请求超时。", "开启", "取消"))
                    {
                        interception.Enabled = true;
                        _armedHere = true;
                        _pendingNotice = string.Empty;
                    }
                    GUIUtility.ExitGUI();
                }
            }
            var pendingCount = _pendingPackets.Count;
            DrawStatusBadge(GUILayoutUtility.GetRect(108f, 17f, GUILayout.Width(108f)), $"挂起 {pendingCount} 包",
                pendingCount > 0 ? AttentionColor : new Color(0.33f, 0.36f, 0.42f), "整个拦截队列中的待处理发送包，不受筛选影响。");
            var favoritesOnly = GUILayout.Toggle(_pendingFavoritesOnly, "仅收藏", EditorStyles.toolbarButton, GUILayout.Width(54f));
            if (favoritesOnly != _pendingFavoritesOnly)
            {
                _pendingFavoritesOnly = favoritesOnly;
                GUIUtility.ExitGUI();
            }
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(_pendingPackets.Count == 0))
            {
                if (GUILayout.Button("全部丢弃…", EditorStyles.toolbarButton, GUILayout.Width(82f)) &&
                    EditorUtility.DisplayDialog("丢弃整个拦截队列", "丢弃所有挂起的发送包，包括列表中被筛选隐藏的包？这些包不会发送。", "全部丢弃", "取消"))
                {
                    _pendingNotice = $"已丢弃 {interception.DiscardAll()} 个挂起包。";
                    ClearPendingSelection();
                    RefreshPending();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(new GUIContent("搜索挂起包", "可按消息、连接标识查找，或输入：操作码:42、序号:99。"), EditorStyles.miniLabel);
            var search = GUILayout.TextField(_pendingSearch, EditorStyles.toolbarSearchField);
            if (search != _pendingSearch)
            {
                _pendingSearch = search;
                _pendingListScroll = Vector2.zero;
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button("重置筛选", EditorStyles.toolbarButton))
            {
                _pendingSearch = string.Empty;
                _pendingFavoritesOnly = false;
                _pendingListScroll = Vector2.zero;
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.HelpBox(interception.Enabled
                ? "已开启：仅挂起发送包。挂起期间请求计时继续，可能超时。"
                : EditorApplication.isPlaying ? "已关闭：不会挂起新包。停止拦截不会自动释放或丢弃已有队列。"
                : "进入运行模式并启动自有本地会话后，可对已接入的连接开启发送拦截。", MessageType.Info);
            if (!string.IsNullOrEmpty(_pendingNotice)) EditorGUILayout.HelpBox(_pendingNotice, MessageType.Info);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(GUILayout.Width(Mathf.Clamp(position.width * 0.42f, 300f, 500f)));
            _pendingListScroll = EditorGUILayout.BeginScrollView(_pendingListScroll);
            PendingNetworkPacket? selected = null;
            var shown = 0;
            var now = DateTimeOffset.UtcNow;
            foreach (var packet in _pendingPackets)
            {
                if (!MatchesPending(packet)) continue;
                shown++;
                if (packet.Id == _selectedPendingId) selected = packet;
                EditorGUILayout.BeginHorizontal();
                var age = Math.Max(0, (now - packet.QueuedAtUtc).TotalSeconds);
                var ageLabel = age < 60 ? $"{age:0.#} 秒" : age < 6000 ? $"{Math.Floor(age / 60):0} 分钟" : "超过百分钟";
                DrawStatusBadge(GUILayoutUtility.GetRect(62f, 17f, GUILayout.Width(62f)), ageLabel, AttentionColor,
                    "已挂起的时间，不代表该请求的超时倒计时。");
                var name = PendingMessageName(packet, out var messageId);
                var label = $"{packet.QueuedAtUtc.ToLocalTime():HH:mm:ss.fff}  {name}  ·  序号 {packet.Header.Seq}";
                var title = new GUIContent(label, $"{messageId ?? name}\n{packet.ConnectionId} · 操作码 {packet.Header.OpCode} · {FormatBytes(packet.Payload.Length)}");
                if (GUILayout.Toggle(_selectedPendingId == packet.Id, title, EditorStyles.miniButton) && _selectedPendingId != packet.Id)
                {
                    if (_selectedPendingId == 0 || _pendingOriginalHex == _pendingHex || EditorUtility.DisplayDialog(
                        "放弃当前修改？", "切换待处理包会丢弃当前尚未应用的草稿。原包仍留在队列中。", "切换", "继续编辑"))
                    {
                        _selectedPendingId = packet.Id;
                        _pendingHex = _pendingOriginalHex = BitConverter.ToString(packet.Payload).Replace('-', ' ');
                        _pendingError = _pendingNotice = string.Empty;
                        _pendingDetailScroll = Vector2.zero;
                        GUIUtility.ExitGUI();
                    }
                }
                DrawFavoriteButton(packet.CatalogId, packet.Header.OpCode);
                EditorGUILayout.EndHorizontal();
            }
            if (shown == 0) GUILayout.Label(_pendingPackets.Count == 0 ? "没有待处理包" : "没有符合当前筛选的挂起包", _mutedStyle);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();

            _pendingDetailScroll = EditorGUILayout.BeginScrollView(_pendingDetailScroll, GUILayout.ExpandWidth(true));
            if (selected == null)
                EditorGUILayout.HelpBox(_selectedPendingId != 0 ? "所选包被当前筛选隐藏，清除筛选可继续查看。" : "从左侧选择待处理包。", MessageType.Info);
            else
                DrawPendingDetails(interception, selected);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndHorizontal();
        }

        private bool MatchesPending(PendingNetworkPacket packet)
        {
            if (_pendingFavoritesOnly && !_favorites.Contains(FavoriteKey(packet.CatalogId, packet.Header.OpCode))) return false;
            var search = _pendingSearch.Trim();
            if (search.Length == 0) return true;
            if (TrySearchField(search, "操作码", "opcode", out var value))
                return uint.TryParse(value, out var opCode) && opCode == packet.Header.OpCode;
            if (TrySearchField(search, "序号", "seq", out value))
                return uint.TryParse(value, out var sequence) && sequence == packet.Header.Seq;
            var name = PendingMessageName(packet, out var messageId);
            return Contains(name, search) || Contains(messageId, search) || Contains(packet.ConnectionId, search) || Contains(packet.CatalogId, search);
        }

        private void DrawPendingDetails(NetworkPacketInterception interception, PendingNetworkPacket selected)
        {
            EditorGUILayout.LabelField(PendingMessageName(selected, out var messageId), EditorStyles.boldLabel);
            if (messageId != null) DrawField("协议 ID", messageId);
            DrawField("包头", $"操作码 {selected.Header.OpCode} · 序号 {selected.Header.Seq} · {FormatFlags(selected.Header.Flags)}");
            DrawField("连接", $"{selected.ConnectionId} · 第 {selected.Generation} 代");
            DrawField("入队时间", selected.QueuedAtUtc.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture));
            EditorGUILayout.LabelField($"载荷编辑 · 原始 {FormatBytes(selected.Payload.Length)} · 仅修改正文，不修改操作码、序号或标志位");
            var draft = EditorGUILayout.TextArea(_pendingHex, GUILayout.MinHeight(140f));
            if (draft != _pendingHex)
            {
                _pendingHex = draft;
                _pendingError = string.Empty;
            }
            var changed = _pendingHex != _pendingOriginalHex;
            EditorGUILayout.LabelField(changed ? "有未应用的修改 · 释放前校验十六进制格式" : "未修改 · 释放时发送原包", _mutedStyle);
            if (!string.IsNullOrEmpty(_pendingError)) EditorGUILayout.HelpBox(_pendingError, MessageType.Error);

            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!changed))
            {
                if (GUILayout.Button("还原原始字节", GUILayout.Width(102f)))
                {
                    _pendingHex = _pendingOriginalHex;
                    _pendingError = string.Empty;
                    GUI.FocusControl(null);
                    GUIUtility.ExitGUI();
                }
            }
            if (GUILayout.Button(changed ? "确认并释放…" : "释放原包", GUILayout.Width(102f)))
            {
                try
                {
                    var bytes = changed ? ParseHex(_pendingHex) : null;
                    if (!changed || EditorUtility.DisplayDialog("释放已修改的包",
                        $"将通过原连接发送该包。载荷：{selected.Payload.Length} → {bytes!.Length} 字节。仅校验格式，不保证业务协议接受。", "释放", "继续编辑"))
                    {
                        var released = interception.Release(selected.Id, bytes);
                        ClearPendingSelection();
                        _pendingNotice = released ? "已将该包交回原发送链；这不代表服务端已收到或接受。" : "该包已不在队列中，或原连接已结束。";
                    }
                }
                catch (FormatException)
                {
                    _pendingError = "十六进制必须由成对的 0–9、A–F 组成，可以用空格或连字符分隔。";
                }
                catch (Exception exception) when (!(exception is ExitGUIException))
                {
                    _pendingError = "释放失败：原发送链返回异常。请检查本地会话状态。";
                    if (EditorUtility.DisplayDialog("释放失败", _pendingError, "复制原始诊断", "关闭"))
                        EditorGUIUtility.systemCopyBuffer = exception.Message;
                }
                RefreshPending();
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button("丢弃…", GUILayout.Width(70f)) && EditorUtility.DisplayDialog(
                "丢弃所选包", "该包不会发送，是否继续？", "丢弃", "取消"))
            {
                _pendingNotice = interception.Discard(selected.Id) ? "已丢弃所选包。" : "该包已不在队列中。";
                ClearPendingSelection();
                RefreshPending();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawFavoriteButton(string catalogId, uint opCode)
        {
            var key = FavoriteKey(catalogId, opCode);
            var favorite = _favorites.Contains(key);
            if (!GUILayout.Button(new GUIContent(favorite ? "★" : "☆", favorite ? "取消收藏协议" : "收藏协议"),
                    EditorStyles.miniButton, GUILayout.Width(26f))) return;
            if (favorite) _favorites.Remove(key);
            else _favorites.Add(key);
            EditorPrefs.SetString(FavoritesPreference, string.Join("|", _favorites));
            RebuildVisible();
            GUIUtility.ExitGUI();
        }

        private static string FavoriteKey(string catalogId, uint opCode) =>
            (catalogId ?? string.Empty) + ":" + opCode.ToString(CultureInfo.InvariantCulture);

        private static string PendingMessageName(PendingNetworkPacket packet, out string? messageId)
        {
            var kind = (packet.Header.Flags & AbilityKit.Network.Protocol.NetworkPacketFlags.Request) != 0
                ? ProtocolPacketKind.Request : (ProtocolPacketKind?)null;
            var messages = NetworkTrafficMonitor.Default.Catalogs.FindMessages(
                packet.CatalogId, packet.Header.OpCode, ProtocolDirection.ClientToServer, kind);
            var message = messages.Count == 1 ? messages[0] : null;
            messageId = message?.Id;
            return message != null ? FormatMessageTitle(message) : $"操作码 {packet.Header.OpCode}";
        }

        private static byte[] ParseHex(string value)
        {
            var digits = new StringBuilder(value.Length);
            foreach (var c in value)
                if (!char.IsWhiteSpace(c) && c != '-') digits.Append(c);
            if ((digits.Length & 1) != 0) throw new FormatException("十六进制载荷必须由成对的数字组成。");
            var result = new byte[digits.Length / 2];
            for (var i = 0; i < result.Length; i++)
                result[i] = Convert.ToByte(digits.ToString(i * 2, 2), 16);
            return result;
        }
    }
}

#endif
