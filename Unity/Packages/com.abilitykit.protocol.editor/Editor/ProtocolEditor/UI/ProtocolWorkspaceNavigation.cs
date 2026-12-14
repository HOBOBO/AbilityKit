#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;

namespace AbilityKit.ProtocolEditor.UI
{
    /// <summary>
    /// 只计算工作台导航分组，不参与协议目录编译、注册或协商。
    /// </summary>
    internal static class ProtocolWorkspaceNavigation
    {
        internal const string Ungrouped = "未分组";

        private static readonly Dictionary<string, string> RoomMessageGroups = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["guest-login"] = "认证",
            ["account-login"] = "认证",
            ["renew-session"] = "认证",
            ["create-room"] = "房间管理",
            ["join-room"] = "房间管理",
            ["restore-room"] = "房间管理",
            ["list-rooms"] = "房间管理",
            ["leave-room"] = "房间管理",
            ["set-ready"] = "房间管理",
            ["pick-hero"] = "房间管理",
            ["start-battle"] = "房间管理",
            ["room-state-changed"] = "房间管理",
            ["begin-loading"] = "加载",
            ["report-assets-loaded"] = "加载",
            ["report-loading-progress"] = "加载",
            ["cancel-loading"] = "加载",
            ["submit-battle-input"] = "状态同步",
            ["subscribe-state-sync"] = "状态同步",
            ["request-full-state-sync"] = "状态同步",
            ["subscribe-fixed-baseline-state-sync"] = "状态同步",
            ["subscribe-state-sync-movement-proof"] = "状态同步",
            ["state-sync-metrics"] = "状态同步",
            ["state-sync-snapshot"] = "状态同步",
            ["state-sync-delta"] = "状态同步",
            ["get-snapshot"] = "状态同步",
            ["ack-reliable-events"] = "状态同步",
            ["reliable-battle-events"] = "状态同步",
            ["submit-frame-input"] = "帧同步",
            ["subscribe-frame-sync"] = "帧同步",
            ["frame-sync-frame"] = "帧同步"
        };

        internal static bool MatchesMessage(string? query, string? directionFilter, string? kindFilter,
            string? id, string? displayName, uint opCode, string? payloadType, string? group, string? direction, string? kind)
        {
            if (directionFilter != null && !string.Equals(directionFilter, direction, StringComparison.Ordinal)) return false;
            if (kindFilter != null && !string.Equals(kindFilter, kind, StringComparison.Ordinal)) return false;
            var term = query?.Trim();
            if (term == null || term.Length == 0) return true;

            var digitsOnly = true;
            foreach (var character in term)
            {
                if (character >= '0' && character <= '9') continue;
                digitsOnly = false;
                break;
            }
            if (digitsOnly)
                return uint.TryParse(term, NumberStyles.None, CultureInfo.InvariantCulture, out var code) && code == opCode;

            return Contains(id, term) || Contains(displayName, term) || Contains(payloadType, term) || Contains(group, term);
        }

        private static bool Contains(string? value, string term) =>
            value != null && value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;

        internal static string MessageGroup(string catalogId, string messageId, string wireGroup, string customGroup)
        {
            if (!string.IsNullOrWhiteSpace(customGroup)) return customGroup.Trim();
            if (catalogId == "abilitykit.room" && RoomMessageGroups.TryGetValue(MessageFamily(messageId), out var name))
                return name;
            return string.IsNullOrWhiteSpace(wireGroup) || wireGroup == "common" ? Ungrouped : "载荷组：" + wireGroup;
        }

        internal static string MessageFamily(string messageId)
        {
            if (string.IsNullOrEmpty(messageId)) return string.Empty;
            var separator = messageId.LastIndexOf('.');
            if (separator <= 0) return messageId;
            var suffix = messageId.Substring(separator + 1);
            return suffix == "request" || suffix == "response" || suffix == "push" || suffix == "event"
                ? messageId.Substring(0, separator) : messageId;
        }
    }
}
