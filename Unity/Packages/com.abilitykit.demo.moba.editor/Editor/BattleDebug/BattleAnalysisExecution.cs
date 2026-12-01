using System;
using System.IO;
using System.Threading.Tasks;
using AbilityKit.Demo.Moba.Editor.BattleScenario;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 战斗分析的单任务协调器。页签只展示自己的回执，不拥有后台任务。
    /// 在编辑器主线程启用和轮询；窗口关闭时保留当前编辑器域内的任务与回执。
    /// </summary>
    internal sealed class BattleAnalysisExecution
    {
        internal enum Mode { LatestEvidence, BatchHistory }

        internal static BattleAnalysisExecution Shared { get; } = new BattleAnalysisExecution();

        private Func<bool> _tryComplete;
        internal Mode? RunningMode { get; private set; }
        internal bool IsRunning => RunningMode.HasValue;
        internal Completion<MobaBattleScenarioRunner.LatestEvidenceExecution> LastLatest { get; private set; }
        internal Completion<MobaBattleScenarioRunner.ArchiveBatchExecution> LastBatch { get; private set; }

        internal bool TryStartLatest(string output, Func<Task<MobaBattleScenarioRunner.LatestEvidenceExecution>> launch)
        {
            if (!TryStart(Mode.LatestEvidence, output, launch, completion => LastLatest = completion)) return false;
            LastLatest = null;
            return true;
        }

        internal bool TryStartBatch(string output, Func<Task<MobaBattleScenarioRunner.ArchiveBatchExecution>> launch)
        {
            if (!TryStart(Mode.BatchHistory, output, launch, completion => LastBatch = completion)) return false;
            LastBatch = null;
            return true;
        }

        private bool TryStart<TResult>(Mode mode, string output, Func<Task<TResult>> launch,
            Action<Completion<TResult>> publish) where TResult : class
        {
            if (IsRunning) return false;
            var outputRoot = NormalizeDirectory(output);
            var task = launch() ?? throw new InvalidOperationException("Console 未返回后台任务。");
            _tryComplete = () =>
            {
                if (!task.IsCompleted) return false;
                TResult result = null;
                string error = null;
                try
                {
                    result = task.GetAwaiter().GetResult();
                    if (result == null) error = "Console 未返回执行结果。";
                }
                catch (Exception exception) { error = exception.Message; }
                publish(new Completion<TResult>(outputRoot, result, error));
                return true;
            };
            RunningMode = mode;
            return true;
        }

        internal bool Poll()
        {
            if (_tryComplete == null || !_tryComplete()) return false;
            _tryComplete = null;
            RunningMode = null;
            return true;
        }

        private static string NormalizeDirectory(string path)
        {
            var full = Path.GetFullPath(path);
            var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var root = Path.GetPathRoot(full);
            return trimmed.Length < root.Length ? root : trimmed;
        }

        /// <summary>
        /// 回执绑定启动时的输出目录，不能投影为其他目录的本次结果。
        /// </summary>
        internal sealed class Completion<TResult> where TResult : class
        {
            internal readonly string OutputRoot;
            internal readonly TResult Result;
            internal readonly string Error;

            internal Completion(string outputRoot, TResult result, string error)
            {
                OutputRoot = outputRoot;
                Result = result;
                Error = error;
            }

            internal bool IsForDirectory(string path) => string.Equals(OutputRoot, NormalizeDirectory(path),
                Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
    }
}
