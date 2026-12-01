namespace AbilityKit.BehaviorTree.Diagnostics
{
    /// <summary>
    /// 标识一次进程内登记，供调用方注销；不持有行为树视图。
    /// </summary>
    public sealed class DebugHandle
    {
        internal long Id { get; }

        internal DebugHandle(long id) => Id = id;
    }
}
