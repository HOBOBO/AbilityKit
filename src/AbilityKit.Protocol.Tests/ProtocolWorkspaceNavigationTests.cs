using AbilityKit.ProtocolEditor.UI;
using Xunit;

namespace AbilityKit.Protocol.Tests;

public sealed class ProtocolWorkspaceNavigationTests
{
    [Theory]
    [InlineData(null, null, null, true)]
    [InlineData("    ", "s2c", "response", true)]
    [InlineData(" 加入房间 ", "s2c", "response", true)]
    [InlineData("JOIN-ROOM", null, null, true)]
    [InlineData("joinroomdto", null, null, true)]
    [InlineData("房间管理", null, null, true)]
    [InlineData(" 001002 ", null, null, true)]
    [InlineData("100", null, null, false)]
    [InlineData("4294967296", null, null, false)]
    [InlineData("加入房间", "c2s", "response", false)]
    [InlineData("加入房间", "bidirectional", "response", false)]
    [InlineData("加入房间", "s2c", "request", false)]
    [InlineData("未知", null, null, false)]
    public void MessageSearchCombinesTextDirectionAndKind(string? query, string? direction, string? kind, bool expected) =>
        Assert.Equal(expected, ProtocolWorkspaceNavigation.MatchesMessage(query, direction, kind,
            "join-room.response", "加入房间结果", 1002, "Room.JoinRoomDto", "房间管理", "s2c", "response"));

    [Fact]
    public void MessageSearchAcceptsMissingMetadataAndFullUnsignedOpCode()
    {
        Assert.True(ProtocolWorkspaceNavigation.MatchesMessage("4294967295", null, null,
            null, null, uint.MaxValue, null, null, null, null));
        Assert.False(ProtocolWorkspaceNavigation.MatchesMessage("missing", null, null,
            null, null, uint.MaxValue, null, null, null, null));
    }

    [Theory]
    [InlineData("guest-login.request", "认证")]
    [InlineData("guest-login.response", "认证")]
    [InlineData("join-room.request", "房间管理")]
    [InlineData("report-assets-loaded.response", "加载")]
    [InlineData("subscribe-fixed-baseline-state-sync.request", "状态同步")]
    [InlineData("frame-sync-frame.push", "帧同步")]
    public void RoomUsesBusinessGroupRatherThanPayloadGroup(string messageId, string expected) =>
        Assert.Equal(expected, ProtocolWorkspaceNavigation.MessageGroup("abilitykit.room", messageId, "unrelated-payload", ""));

    [Fact]
    public void OtherCatalogsUseCustomGroupThenPayloadSuggestionOrUngrouped()
    {
        Assert.Equal("库存", ProtocolWorkspaceNavigation.MessageGroup("project.shop", "buy.request", "items", " 库存 "));
        Assert.Equal("新认证", ProtocolWorkspaceNavigation.MessageGroup("abilitykit.room", "guest-login.request", "auth", "新认证"));
        Assert.Equal("载荷组：inventory", ProtocolWorkspaceNavigation.MessageGroup("project.shop", "join-room.request", "inventory", ""));
        Assert.Equal("未分组", ProtocolWorkspaceNavigation.MessageGroup("project.shop", "ping.request", "common", ""));
        Assert.Equal("未分组", ProtocolWorkspaceNavigation.MessageGroup("project.shop", "ping.response", "", ""));
    }

    [Theory]
    [InlineData("inventory.buy.request", "inventory.buy")]
    [InlineData("inventory.buy.response", "inventory.buy")]
    [InlineData("inventory.buy.v2", "inventory.buy.v2")]
    [InlineData("inventory.buy", "inventory.buy")]
    public void MessageFamilyRetainsDomainAndVersion(string messageId, string expected) =>
        Assert.Equal(expected, ProtocolWorkspaceNavigation.MessageFamily(messageId));
}
