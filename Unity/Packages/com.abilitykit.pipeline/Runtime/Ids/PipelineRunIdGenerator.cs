using System.Threading;

namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 以进程内原子计数分配非零运行编号，不作为持久身份。
    /// </summary>
    internal static class PipelineRunIdGenerator
    {
        private static int _nextId;

        public static int Next()
        {
            var id = Interlocked.Increment(ref _nextId);
            return id != 0 ? id : Interlocked.Increment(ref _nextId);
        }
    }
}
