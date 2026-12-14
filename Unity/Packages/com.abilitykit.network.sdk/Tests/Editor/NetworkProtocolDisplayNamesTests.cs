using System.Linq;
using AbilityKit.Protocol;
using AbilityKit.Protocol.Catalog;
using AbilityKit.Protocol.Generated;
using NUnit.Framework;

namespace AbilityKit.Network.Sdk.Editor.Tests
{
    public sealed class NetworkProtocolDisplayNamesTests
    {
        [Test]
        public void BuiltInConfiguredLabelsAreShown()
        {
            foreach (var catalog in BuiltInProtocolCatalogs.All)
            {
                foreach (var message in catalog.Messages)
                    Assert.That(NetworkTrafficMonitorWindow.FormatMessageTitle(message),
                        Is.EqualTo(message.DisplayName ?? message.Id), $"{catalog.CatalogId}/{message.Id}");
            }
        }

        [TestCase("abilitykit.room", "renew-session.request", "续签会话 · 请求")]
        [TestCase("abilitykit.room", "renew-session.response", "续签会话 · 响应")]
        [TestCase("abilitykit.moba.battle", "state-hash.push", "MOBA 战斗状态哈希 · 推送")]
        [TestCase("abilitykit.shooter.battle", "state-hash.push", "射击战斗状态哈希 · 推送")]
        public void DisplayNamesComeFromEachCatalogDefinition(string catalogId, string messageId, string expected)
        {
            var message = BuiltInProtocolCatalogs.All.Single(catalog => catalog.CatalogId == catalogId)
                .Messages.Single(entry => entry.Id == messageId);
            Assert.That(NetworkTrafficMonitorWindow.FormatMessageTitle(message), Is.EqualTo(expected));
        }

        [Test]
        public void OmittedDisplayNameFallsBackToOriginalId()
        {
            var message = new ProtocolMessageDefinition("custom.push", 1, ProtocolDirection.ServerToClient,
                ProtocolPacketKind.Push, "CustomPayload", "memorypack");
            Assert.That(NetworkTrafficMonitorWindow.FormatMessageTitle(message), Is.EqualTo("custom.push"));
        }
    }
}
