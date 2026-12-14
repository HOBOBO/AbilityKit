#if UNITY_EDITOR

#nullable enable

using System;
using System.Text;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Protocol;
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
    public sealed partial class NetworkTrafficMonitorWindow
    {
        private const string SplitPreference = "AbilityKit.NetworkTraffic.Split";
        private const string TrafficSearchControl = "AbilityKit.NetworkTraffic.Search";
        private const int BucketCount = 20;
        private const int TimelineSeconds = 30;
        private const long BucketTicks = TimelineSeconds * TimeSpan.TicksPerSecond / BucketCount;
        private static readonly int SplitControlHint = "AbilityKit.NetworkTraffic.SplitControl".GetHashCode();
        private static readonly string[] TimelineModes = { "按包数", "按字节" };
        private static readonly Color UnmappedColor = new Color(0.76f, 0.21f, 0.22f);
        private static readonly Color AttentionColor = new Color(0.65f, 0.38f, 0.07f);

        private readonly TrafficBucket[] _timeline = new TrafficBucket[BucketCount];
        private bool _showTimeline = true;
        private bool _timelineDirty = true;
        private int _timelineMode;
        private long _timelineStart;
        private long _timelineEnd;
        private long _peakPackets;
        private long _peakBytes;
        private float _split = 0.48f;
        private (string Id, int Generation, uint? Sequence)? _connectionScope;

        private struct TrafficBucket
        {
            public int Sent;
            public int Received;
            public long SentBytes;
            public long ReceivedBytes;
            public int NextSentIndex;
            public int NextReceivedIndex;
            public int Unmapped;
            public int Ambiguous;
        }

        private float TrafficListWidth => Mathf.Clamp(position.width * _split, 310f, Mathf.Max(310f, position.width - 335f));

        private void LoadLayoutPreferences() => _split = EditorPrefs.GetFloat(SplitPreference, 0.48f);

        private void DrawTrafficSplitter()
        {
            var rect = GUILayoutUtility.GetRect(7f, 7f, 0f, 10000f, GUILayout.ExpandHeight(true));
            var id = GUIUtility.GetControlID(SplitControlHint, FocusType.Passive, rect);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeHorizontal, id);
            var input = Event.current;
            switch (input.GetTypeForControl(id))
            {
                case EventType.Repaint:
                    EditorGUI.DrawRect(new Rect(rect.center.x - 0.5f, rect.y, 1f, rect.height),
                        new Color(0.5f, 0.5f, 0.5f, rect.Contains(input.mousePosition) ? 0.7f : 0.26f));
                    break;
                case EventType.MouseDown when input.button == 0 && rect.Contains(input.mousePosition):
                    GUIUtility.hotControl = id;
                    input.Use();
                    if (input.clickCount == 2)
                    {
                        _split = 0.48f;
                        SaveTrafficSplit();
                    }
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    _split = Mathf.Clamp01((input.mousePosition.x - 4f) / position.width);
                    input.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    SaveTrafficSplit();
                    input.Use();
                    break;
            }
        }

        private void SaveTrafficSplit() => EditorPrefs.SetFloat(SplitPreference, _split);

        private void SelectTraffic(int index, bool scroll)
        {
            if (index < 0 || index >= _visible.Count) return;
            _selectedIndex = index;
            _selectedTraffic = _visible[index].Traffic;
            _selectionEvicted = false;
            _followLatest = false;
            _scrollToSelection = scroll;
            GUIUtility.keyboardControl = 0;
            Repaint();
        }

        private void HandleTrafficShortcuts()
        {
            var input = Event.current;
            if (input.type != EventType.KeyDown) return;
            if ((input.control || input.command) && input.keyCode == KeyCode.F)
            {
                EditorGUI.FocusTextInControl(TrafficSearchControl);
                input.Use();
                return;
            }
            if (GUIUtility.keyboardControl != 0 || _visible.Count == 0 || input.control || input.command || input.alt)
                return;

            var index = input.keyCode switch
            {
                KeyCode.UpArrow => _selectedIndex < 0 ? _visible.Count - 1 : Mathf.Max(0, _selectedIndex - 1),
                KeyCode.DownArrow => Mathf.Min(_visible.Count - 1, _selectedIndex + 1),
                KeyCode.Home => 0,
                KeyCode.End => _visible.Count - 1,
                _ => -1
            };
            if (index < 0) return;
            SelectTraffic(index, scroll: true);
            input.Use();
            GUIUtility.ExitGUI();
        }

        private void ResetFilters()
        {
            _search = _roleFilter = string.Empty;
            _protocolFilter = null;
            _connectionScope = null;
            _packetFilter = null;
            _favoritesOnly = false;
            _directionFilter = DirectionFilter.All;
            _mappingFilter = MappingFilter.All;
        }

        private void LocateConnection(string id, int generation, uint? sequence)
        {
            ResetFilters();
            _dataView = DataView.Traffic;
            _connectionScope = (id, generation, sequence);
            _followLatest = false;
            RefreshSnapshot(force: false);
            RebuildVisible();
            if (_visible.Count != 0) SelectTraffic(_selectedIndex >= 0 ? _selectedIndex : _visible.Count - 1, scroll: true);
            GUIUtility.ExitGUI();
        }

        private bool MatchesConnectionScope(NetworkTrafficEvent traffic) =>
            _connectionScope is not { } scope ||
            (traffic.ConnectionId == scope.Id && traffic.Generation == scope.Generation &&
             (!scope.Sequence.HasValue || scope.Sequence.Value == traffic.Sequence));

        private string FormatConnectionScope() => _connectionScope is { } scope
            ? $"连接：{scope.Id} · 第 {scope.Generation} 代" + (scope.Sequence.HasValue ? $" · 序号 {scope.Sequence}" : string.Empty)
            : string.Empty;

        private void DrawTrafficDetailActions(NetworkTrafficInspectionRow row)
        {
            var traffic = row.Traffic;
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(traffic.ConnectionId)))
            {
                if (GUILayout.Button(new GUIContent("同连接", "查看同一连接及代次的所有已采集记录，替换当前筛选。"), EditorStyles.miniButtonLeft))
                    LocateConnection(traffic.ConnectionId, traffic.Generation, null);
                using (new EditorGUI.DisabledScope(traffic.Sequence == 0))
                    if (GUILayout.Button(new GUIContent("同序号", "在同一连接及代次查找该序号。不保证请求与响应一一对应。"), EditorStyles.miniButtonMid))
                        LocateConnection(traffic.ConnectionId, traffic.Generation, traffic.Sequence);
            }
            if (GUILayout.Button(new GUIContent("复制摘要", "复制包头摘要，不含正文或原始字节。"), EditorStyles.miniButtonRight))
                EditorGUIUtility.systemCopyBuffer = $"时间：{traffic.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff}\n" +
                    $"{FormatPacketSummary(traffic)}\n协议：{MessageTitle(row)}\n" +
                    $"协议 ID：{row.Message?.Id ?? "—"}\n协议目录：{DisplayCatalogId(row)}\n连接：{traffic.ConnectionId} · 第 {traffic.Generation} 代";
            EditorGUILayout.EndHorizontal();
        }

        private void RebuildTimeline()
        {
            _timelineDirty = false;
            _peakPackets = _peakBytes = 0;
            _timelineEnd = 0;
            Array.Clear(_timeline, 0, _timeline.Length);
            foreach (var row in _visible)
                _timelineEnd = Math.Max(_timelineEnd, row.Traffic.TimestampUtc.UtcDateTime.Ticks);
            _timelineStart = Math.Max(0, _timelineEnd - TimeSpan.TicksPerSecond * TimelineSeconds + 1);

            for (var index = 0; index < _visible.Count; index++)
            {
                var row = _visible[index];
                var packet = row.Traffic;
                var bucketIndex = GetTimelineBucket(packet.TimestampUtc.UtcDateTime.Ticks);
                if (bucketIndex < 0) continue;
                ref var bucket = ref _timeline[bucketIndex];
                if (row.IsAmbiguous) bucket.Ambiguous++;
                else if (!row.IsKnown && !row.IsHeartbeat) bucket.Unmapped++;
                if (packet.Direction == NetworkTrafficDirection.Outbound)
                {
                    bucket.Sent++;
                    bucket.SentBytes += packet.PayloadLength;
                    bucket.NextSentIndex = index + 1;
                }
                else
                {
                    bucket.Received++;
                    bucket.ReceivedBytes += packet.PayloadLength;
                    bucket.NextReceivedIndex = index + 1;
                }
                _peakPackets = Math.Max(_peakPackets, Math.Max(bucket.Sent, bucket.Received));
                _peakBytes = Math.Max(_peakBytes, Math.Max(bucket.SentBytes, bucket.ReceivedBytes));
            }
        }

        private int GetTimelineBucket(long ticks) => ticks < _timelineStart || ticks > _timelineEnd
            ? -1 : Mathf.Clamp((int)((ticks - _timelineStart) / BucketTicks), 0, BucketCount - 1);

        private void DrawTrafficTimeline()
        {
            if (!_showTimeline || _visible.Count == 0) return;
            if (_timelineDirty) RebuildTimeline();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("最近 30 秒 · 当前筛选", "以最新匹配记录的时间为右端；仅统计已采集且仍在视图中的包。"), EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            DrawTimelineLegend("发送", NetworkTrafficDirection.Outbound);
            DrawTimelineLegend("接收", NetworkTrafficDirection.Inbound);
            _timelineMode = GUILayout.Toolbar(_timelineMode, TimelineModes, EditorStyles.miniButton, GUILayout.Width(112f));
            EditorGUILayout.EndHorizontal();

            var plot = GUILayoutUtility.GetRect(0f, 58f, GUILayout.ExpandWidth(true));
            var step = plot.width / BucketCount;
            var peak = _timelineMode == 0 ? _peakPackets : _peakBytes;
            var selectedBucket = _selectedIndex >= 0 && _selectedTraffic != null
                ? GetTimelineBucket(_selectedTraffic.TimestampUtc.UtcDateTime.Ticks) : -1;
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(new Rect(plot.x, plot.yMax - 1f, plot.width, 1f), new Color(0.6f, 0.6f, 0.6f, 0.4f));

            for (var index = 0; index < BucketCount; index++)
            {
                var column = new Rect(plot.x + index * step, plot.y, step, plot.height);
                var bucket = _timeline[index];
                if (Event.current.type == EventType.Repaint)
                {
                    if (index == selectedBucket || column.Contains(Event.current.mousePosition))
                        EditorGUI.DrawRect(column, new Color(0.55f, 0.63f, 0.77f, index == selectedBucket ? 0.3f : 0.14f));
                    var bars = new Rect(column.x, column.y + 8f, column.width, column.height - 8f);
                    DrawTimelineBar(bars, false, _timelineMode == 0 ? bucket.Sent : bucket.SentBytes, peak, bucket.Sent > 0);
                    DrawTimelineBar(bars, true, _timelineMode == 0 ? bucket.Received : bucket.ReceivedBytes, peak, bucket.Received > 0);
                    if (bucket.Unmapped > 0)
                        EditorGUI.DrawRect(new Rect(column.x + 1f, column.y + 1f, Mathf.Max(0f, column.width - 2f), 3f), UnmappedColor);
                    if (bucket.Ambiguous > 0)
                        EditorGUI.DrawRect(new Rect(column.x + 1f, column.y + 5f, Mathf.Max(0f, column.width - 2f), 2f), AttentionColor);
                }
                if (bucket.Sent == 0 && bucket.Received == 0) continue;
                if (Event.current.type == EventType.Repaint && column.Contains(Event.current.mousePosition))
                {
                    var stamp = new DateTime(_timelineStart + index * BucketTicks, DateTimeKind.Utc).ToLocalTime();
                    GUI.Label(column, new GUIContent(string.Empty, $"{stamp:HH:mm:ss.fff} 起 · 1.5 秒\n" +
                        $"发送 {bucket.Sent} 包 · {FormatBytes(bucket.SentBytes)}\n接收 {bucket.Received} 包 · {FormatBytes(bucket.ReceivedBytes)}\n" +
                        $"未匹配 {bucket.Unmapped} 包 · 匹配多义 {bucket.Ambiguous} 包\n点击查看对应方向的最后一条记录"));
                }
                EditorGUIUtility.AddCursorRect(column, MouseCursor.Link);
                if (Event.current.type != EventType.MouseDown || Event.current.button != 0 || !column.Contains(Event.current.mousePosition)) continue;
                var next = Event.current.mousePosition.x < column.center.x ? bucket.NextSentIndex : bucket.NextReceivedIndex;
                if (next == 0) next = Math.Max(bucket.NextSentIndex, bucket.NextReceivedIndex);
                SelectTraffic(next - 1, scroll: true);
                Event.current.Use();
                GUIUtility.ExitGUI();
            }

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new DateTime(_timelineStart, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss"), _mutedStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label(_timelineMode == 0 ? $"单向峰值 {peak} 包 / 1.5 秒" : $"单向峰值 {FormatBytes(peak)} / 1.5 秒", _mutedStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label(new DateTime(_timelineEnd, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss"), _mutedStyle);
            EditorGUILayout.EndHorizontal();
            GUILayout.Label("顶部红线：未匹配 · 黄线：匹配多义（均不代表丢包）", _mutedStyle);
            EditorGUILayout.EndVertical();
        }

        private void DrawStatusBadge(Rect rect, string text, Color color, string tooltip)
        {
            if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(rect, color);
            GUI.Label(rect, new GUIContent(text, tooltip), _directionStyle);
        }

        private static void DrawTimelineBar(Rect column, bool received, long value, long peak, bool hasPackets)
        {
            if (!hasPackets) return;
            var height = Mathf.Max(2f, (column.height - 3f) * value / Math.Max(1, peak));
            var x = received ? column.center.x : column.x;
            EditorGUI.DrawRect(new Rect(x + 1f, column.yMax - height, Mathf.Max(1f, column.width * 0.5f - 2f), height),
                DirectionColor(received ? NetworkTrafficDirection.Inbound : NetworkTrafficDirection.Outbound));
        }

        private void DrawTimelineLegend(string label, NetworkTrafficDirection direction)
        {
            var swatch = GUILayoutUtility.GetRect(9f, 18f, GUILayout.Width(9f));
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(new Rect(swatch.x, swatch.y + 5f, 8f, 8f), DirectionColor(direction));
            GUILayout.Label(label, _mutedStyle, GUILayout.Width(29f));
        }

        private static bool TrySearchField(string search, string localized, string legacy, out string value)
        {
            var separator = search.IndexOf(':');
            if (separator < 0) separator = search.IndexOf('：');
            if (separator > 0)
            {
                var field = search.Substring(0, separator).Trim();
                if (field == localized || field.Equals(legacy, StringComparison.OrdinalIgnoreCase))
                {
                    value = search.Substring(separator + 1).Trim();
                    return true;
                }
            }
            value = string.Empty;
            return false;
        }

        private static string FormatPacketSummary(NetworkTrafficEvent traffic) =>
            $"{(traffic.Direction == NetworkTrafficDirection.Inbound ? "接收" : "发送")} · 操作码 {traffic.OpCode} · 序号 {traffic.Sequence} · {FormatBytes(traffic.PayloadLength)}";

        private static string FormatBytes(long bytes) => bytes switch
        {
            >= 1024 * 1024 => $"{bytes / (1024d * 1024d):0.##} MiB",
            >= 1024 => $"{bytes / 1024d:0.##} KiB",
            _ => $"{bytes} 字节"
        };

        private static string FormatConnectionState(ConnectionState state) => state switch
        {
            ConnectionState.Disconnected => "未连接",
            ConnectionState.Connecting => "连接中",
            ConnectionState.Connected => "已连接",
            ConnectionState.Reconnecting => "重连中",
            _ => "未知状态"
        };

        private static string FormatDispatchKind(NetworkPacketDispatchKind kind) => kind switch
        {
            NetworkPacketDispatchKind.Request => "请求",
            NetworkPacketDispatchKind.Response => "响应",
            NetworkPacketDispatchKind.ServerPush => "服务端推送",
            _ => "未知分发类型"
        };

        private static string FormatMappingStatus(NetworkRouteCatalogMappingStatus status) => status switch
        {
            NetworkRouteCatalogMappingStatus.Mapped => "已匹配",
            NetworkRouteCatalogMappingStatus.Ambiguous => "匹配不唯一",
            _ => "未匹配"
        };

        private static string FormatDirection(ProtocolDirection? direction) => direction switch
        {
            ProtocolDirection.ClientToServer => "客户端 → 服务端",
            ProtocolDirection.ServerToClient => "服务端 → 客户端",
            ProtocolDirection.Bidirectional => "双向",
            _ => "未识别方向"
        };

        private static string FormatPacketKind(ProtocolPacketKind? kind) => kind switch
        {
            ProtocolPacketKind.Request => "请求",
            ProtocolPacketKind.Response => "响应",
            ProtocolPacketKind.Push => "推送",
            ProtocolPacketKind.Event => "事件",
            _ => "未识别包类型"
        };

        private static string FormatReliability(ProtocolReliability reliability) => reliability switch
        {
            ProtocolReliability.Reliable => "可靠",
            ProtocolReliability.Realtime => "实时",
            _ => "未知"
        };

        private static string FormatFlags(NetworkPacketFlags flags)
        {
            if (flags == NetworkPacketFlags.None) return "无";
            var text = new StringBuilder();
            AppendFlag(text, ref flags, NetworkPacketFlags.Compressed, "已压缩");
            AppendFlag(text, ref flags, NetworkPacketFlags.Encrypted, "已加密");
            AppendFlag(text, ref flags, NetworkPacketFlags.Heartbeat, "心跳");
            AppendFlag(text, ref flags, NetworkPacketFlags.Request, "请求");
            AppendFlag(text, ref flags, NetworkPacketFlags.Response, "响应");
            AppendFlag(text, ref flags, NetworkPacketFlags.ServerPush, "服务端推送");
            if (flags != NetworkPacketFlags.None)
                AppendFlag(text, ref flags, flags, $"未知标志 0x{(ushort)flags:X4}");
            return text.ToString();
        }

        private static void AppendFlag(StringBuilder text, ref NetworkPacketFlags flags, NetworkPacketFlags flag, string name)
        {
            if ((flags & flag) == 0) return;
            if (text.Length > 0) text.Append("、");
            text.Append(name);
            flags &= ~flag;
        }

        private static string FormatDecodeFailure(ProtocolDecodeFailureKind reason) => reason switch
        {
            ProtocolDecodeFailureKind.DecoderNotRegistered => "未注册该协议的解码器。请核对本地会话的解码器注册。",
            ProtocolDecodeFailureKind.UnsupportedSchemaVersion => "当前解码器不支持此模式版本。",
            ProtocolDecodeFailureKind.PayloadTooLarge => "载荷超过协议允许的长度。",
            ProtocolDecodeFailureKind.DecoderException => "解码器执行异常。可复制原始诊断定位原因。",
            ProtocolDecodeFailureKind.UnknownMessage => "没有匹配的协议定义。请核对本地会话的协议目录。",
            ProtocolDecodeFailureKind.AmbiguousMessage => "协议匹配不唯一。请在「包头与协议」页查看候选。",
            ProtocolDecodeFailureKind.PayloadPreviewTruncated => "采集预览已截断，无法解码完整正文。",
            ProtocolDecodeFailureKind.MalformedPayload => "载荷格式无效或不符合协议定义。",
            _ => "无法解码此正文。可复制原始诊断进一步定位。"
        };
    }
}

#endif
