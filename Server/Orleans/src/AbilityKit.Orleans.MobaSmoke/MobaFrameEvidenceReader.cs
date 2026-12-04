using System.Text;
using System.Text.Json;

// 只读服务器旁路证据。目标帧之外的追加内容不参与本次验收，也不驱动客户端模拟。
internal static class MobaFrameEvidenceReader
{
    internal static async Task<string[]> ReadThroughAsync(string path, int lastFrame, TimeSpan timeout,
        CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lastFrame);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        var lines = new List<string>();
        var partial = new StringBuilder();
        try
        {
            while (!File.Exists(path)) await Task.Delay(10, deadline.Token);
            // File.ReadAllLines 的 FileShare.Read 会与仍持有写句柄的服务器冲突。
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[4096];
            while (true)
            {
                var count = await reader.ReadAsync(buffer.AsMemory(), deadline.Token);
                if (count == 0)
                {
                    // EOF 可能只是服务器尚未写完当前行；不反序列化半行，不吞坏数据。
                    await Task.Delay(10, deadline.Token);
                    continue;
                }
                for (var index = 0; index < count; index++)
                {
                    if (buffer[index] != '\n') { partial.Append(buffer[index]); continue; }
                    var line = partial.ToString().TrimEnd('\r');
                    partial.Clear();
                    using var record = JsonDocument.Parse(line);
                    var frame = record.RootElement.GetProperty("Frame").GetInt32();
                    if (frame != lines.Count)
                        throw new InvalidDataException($"Authority evidence expected frame {lines.Count}, received {frame}.");
                    lines.Add(line);
                    if (frame == lastFrame) return lines.ToArray();
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException($"Authority evidence incomplete: expected frames 0..{lastFrame}, " +
                $"complete through {lines.Count - 1}, partial characters={partial.Length}, path={path}.");
        }
    }
}
