using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.Runtime;
using AbilityKit.Demo.Moba.Session;
using Xunit;

namespace AbilityKit.Demo.Moba.View.Runtime.Tests;

/// <summary>
/// Pins the caller-buffer snapshot contract at the runtime and host boundaries.
/// </summary>
public sealed class MobaViewSnapshotConsumptionContractTests
{
    [Theory]
    [InlineData(typeof(IMobaBattleRuntimePort))]
    [InlineData(typeof(ILogicWorldDriverHost))]
    public void Snapshot_boundary_exposes_buffer_fill_collect_snapshots(Type portType)
    {
        var collect = portType.GetMethod(nameof(IMobaBattleRuntimePort.CollectSnapshots));
        Assert.NotNull(collect);
        var parameters = collect.GetParameters();
        Assert.Equal(typeof(FrameIndex), parameters[0].ParameterType);
        Assert.Equal(typeof(IList<WorldStateSnapshot>), parameters[1].ParameterType);
        Assert.Equal(typeof(int), collect.ReturnType);
    }
}
