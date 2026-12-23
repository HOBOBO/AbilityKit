using System.Diagnostics;

namespace AbilityKit.Diagnostics;

/// <summary>
/// 同步调用的线程局部测量。由宿主在最外层安装接收器，按栈顺序释放，不跨线程或异步边界。
/// </summary>
public readonly struct ThreadStage : IDisposable
{
    /// <summary>
    /// 接收当前线程已结束的阶段，耗时为秒表计数，分配为含子调用的托管字节数。
    /// </summary>
    public delegate void Receiver(string name, string? parent, long ticks, long bytes);

    [ThreadStatic] private static Receiver? _receiver;
    [ThreadStatic] private static string? _current;
    private readonly Receiver? _previous;
    private readonly string? _parent;
    private readonly string? _name;
    private readonly long _start;
    private readonly long _bytes;
    private readonly bool _binding;

    private ThreadStage(string name, Receiver? receiver, bool binding)
    {
        _previous = _receiver;
        _parent = _current;
        _binding = binding;
        _current = _name = name;
        if (binding) _receiver = receiver;
        else
        {
            _bytes = GC.GetAllocatedBytesForCurrentThread();
            _start = Stopwatch.GetTimestamp();
        }
    }

    /// <summary>
    /// 将本线程后续阶段绑定到宿主窗口，释放后恢复先前接收器。
    /// </summary>
    public static ThreadStage Bind(string parent, Receiver receiver) => new(parent, receiver, true);

    /// <summary>
    /// 开始一段同步测量；未绑定时返回空作用域。
    /// </summary>
    public static ThreadStage Begin(string name) => _receiver == null ? default : new(name, null, false);

    /// <summary>
    /// 先恢复父级，再提交样本。接收器不得抛出异常或执行被测业务。
    /// </summary>
    public void Dispose()
    {
        if (_name == null) return;
        _current = _parent;
        if (_binding) _receiver = _previous;
        else _previous!(_name, _parent, Stopwatch.GetTimestamp() - _start, GC.GetAllocatedBytesForCurrentThread() - _bytes);
    }
}
