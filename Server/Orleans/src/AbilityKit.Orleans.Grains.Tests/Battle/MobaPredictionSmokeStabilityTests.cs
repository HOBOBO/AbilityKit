using System.Text;
using System.Text.Json;
using Xunit;

namespace AbilityKit.Orleans.Grains.Tests.Battle;

public sealed class MobaPredictionSmokeStabilityTests
{
    [Fact]
    public void CorrectionWaitsForCompletedPredictionAndDoesNotCloseDuringReplay()
    {
        var delivery = new MobaPredictionDeliveryGate(100, 105);
        Assert.Equal(99, delivery.MaximumDeliverableFrame(99, false));
        Assert.Equal(99, delivery.MaximumDeliverableFrame(104, false));
        Assert.Equal(99, delivery.MaximumDeliverableFrame(105, true));
        Assert.Null(delivery.ReleasedAtPredictedFrame);
        Assert.Equal(int.MaxValue, delivery.MaximumDeliverableFrame(105, false));
        Assert.Equal(105, delivery.ReleasedAtPredictedFrame);
        // 恢复使预测帧回退后，不能再次扣留已释放的真实权威记录。
        Assert.Equal(int.MaxValue, delivery.MaximumDeliverableFrame(99, true));
        Assert.Equal(105, delivery.ReleasedAtPredictedFrame);
    }

    [Fact]
    public async Task EvidenceCanBeReadWhileWriterIsOpenAndWaitsForWholeLine()
    {
        var path = EvidencePath();
        await using var writer = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        await writer.WriteAsync(Encoding.UTF8.GetBytes("{\"Frame\":0}\n{\"Frame\":"));
        await writer.FlushAsync();
        var reading = MobaFrameEvidenceReader.ReadThroughAsync(path, 1, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.False(reading.IsCompleted);
        await writer.WriteAsync(Encoding.UTF8.GetBytes("1}\r\n{unfinished-next-frame"));
        await writer.FlushAsync();
        var lines = await reading;
        Assert.Equal(new[] { "{\"Frame\":0}", "{\"Frame\":1}" }, lines);
        // 读者结束不要求服务器关闭文件，也不要求随后一行完整。
        Assert.True(writer.CanWrite);
    }

    [Theory]
    [InlineData("{\"Frame\":0}\n{\"Frame\":2}\n")]
    [InlineData("{\"Frame\":0}\n{\"Frame\":0}\n")]
    public async Task EvidenceRejectsMissingOrDuplicateFrames(string content)
    {
        var path = EvidencePath();
        await File.WriteAllTextAsync(path, content);
        await Assert.ThrowsAsync<InvalidDataException>(() => MobaFrameEvidenceReader.ReadThroughAsync(
            path, 1, TimeSpan.FromSeconds(5), CancellationToken.None));
    }

    [Fact]
    public async Task EvidenceRejectsMalformedCompleteLine()
    {
        var path = EvidencePath();
        await File.WriteAllTextAsync(path, "broken\n");
        await Assert.ThrowsAnyAsync<JsonException>(() => MobaFrameEvidenceReader.ReadThroughAsync(
            path, 0, TimeSpan.FromSeconds(5), CancellationToken.None));
    }

    [Fact]
    public async Task TruncatedEvidenceTimesOutWithCompletedFrameDiagnostic()
    {
        var path = EvidencePath();
        await File.WriteAllTextAsync(path, "{\"Frame\":0}\n{\"Frame\":1}");
        var error = await Assert.ThrowsAsync<TimeoutException>(() => MobaFrameEvidenceReader.ReadThroughAsync(
            path, 1, TimeSpan.FromMilliseconds(150), CancellationToken.None));
        Assert.Contains("complete through 0", error.Message);
        Assert.Contains("expected frames 0..1", error.Message);
    }

    [Fact]
    public async Task MissingEvidenceTimesOutAndCallerCancellationIsPreserved()
    {
        var path = EvidencePath();
        await Assert.ThrowsAsync<TimeoutException>(() => MobaFrameEvidenceReader.ReadThroughAsync(
            path, 0, TimeSpan.FromMilliseconds(100), CancellationToken.None));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MobaFrameEvidenceReader.ReadThroughAsync(
            path, 0, TimeSpan.FromSeconds(5), cancel.Token));
    }

    private static string EvidencePath()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !Directory.Exists(Path.Combine(root.FullName, "Unity"))) root = root.Parent;
        if (root == null) throw new DirectoryNotFoundException("Cannot locate repository artifact root.");
        var directory = Environment.GetEnvironmentVariable("ABILITYKIT_TEST_ARTIFACT_ROOT") ??
            Path.Combine(root.FullName, "local", "Logs", "moba-prediction", "evidence-reader-tests");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, Guid.NewGuid().ToString("N") + ".jsonl");
    }
}
