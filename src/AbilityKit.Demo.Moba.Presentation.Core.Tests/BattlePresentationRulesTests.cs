using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Presentation;
using Xunit;

namespace AbilityKit.Demo.Moba.Presentation.Core.Tests;

public sealed class BattlePresentationRulesTests
{
    [Theory]
    [InlineData(-12.5f, false, "-13", 255, 51)]
    [InlineData(0.4f, true, "+0.4", 51, 255)]
    public void DamageTextAndWorldFloatingTextShareFormatting(
        float amount, bool isHeal, string expected, int red, int green)
    {
        var text = new BattleDamageTextFormatter();
        var floatingText = new BattleDamageFloatingTextFormatter(text);

        Assert.True(text.TryFormat(amount, isHeal, out string hudText));
        Assert.True(floatingText.TryFormat(amount, isHeal, out var spec));
        Assert.Equal(expected, hudText);
        Assert.Equal(hudText, spec.Text);
        Assert.Equal(new MobaColor32((byte)red, (byte)green, 51, 255), spec.Color);
        Assert.False(floatingText.TryFormat(0f, isHeal, out _));
    }

    [Theory]
    [InlineData(ProjectilePresentationEventKind.Spawn, 20, false, 20)]
    [InlineData(ProjectilePresentationEventKind.Spawn, 0, false, 10)]
    [InlineData(ProjectilePresentationEventKind.Hit, 20, false, 30)]
    [InlineData(ProjectilePresentationEventKind.Hit, 20, true, 0)]
    [InlineData(ProjectilePresentationEventKind.Exit, 20, true, 40)]
    [InlineData(ProjectilePresentationEventKind.Unknown, 20, false, 0)]
    public void SnapshotVfxKeepsConfiguredIdsAndSkipsCueOwnedHits(
        ProjectilePresentationEventKind kind, int spawnVfxId, bool usesHitOrdinalCue, int expected)
    {
        Assert.Equal(expected, BattleProjectileVfxPolicy.ResolveSnapshotVfxId(
            kind, 10, spawnVfxId, 30, 40, usesHitOrdinalCue));
    }

    [Theory]
    [InlineData(15, 60, 0.25)]
    [InlineData(15, 0, 0.5)]
    public void ViewSampleTimeUsesTickRateOrTheExistingFallback(int frame, int tickRate, double expected)
    {
        Assert.Equal(expected, BattleViewSampleTimeResolver.Resolve(frame, tickRate));
    }
}
