using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 枚举规则可能执行的动作及诊断路径。有执行根时不纳入同一规则的扁平动作。
    /// 不求值条件、不展开循环次数，只访问两侧分支及各包装节点下的动作声明。
    /// </summary>
    internal static class MobaEffectiveTriggerActions
    {
        internal static IEnumerable<(ActionCallPlan Action, string Path)> Enumerate(
            TriggerPlanJsonDatabase.Record record, string planPath)
        {
            if (record.ExecutionRoot != null)
            {
                foreach (var leaf in EnumerateTree(record.ExecutionRoot, planPath + ".executionRoot"))
                    yield return leaf;
                yield break;
            }

            var actions = record.Plan.Actions;
            if (actions == null) yield break;
            for (var index = 0; index < actions.Length; index++)
                yield return (actions[index], $"{planPath}.actions[{index}]");
        }

        private static IEnumerable<(ActionCallPlan Action, string Path)> EnumerateTree(
            ITriggerPlanExecutable node, string path)
        {
            switch (node)
            {
                case ActionCallTriggerPlanExecutable leaf:
                    yield return (leaf.Action, path);
                    yield break;
                case CompositeTriggerPlanExecutableBase composite:
                    for (var index = 0; index < composite.Children.Count; index++)
                    {
                        foreach (var child in EnumerateTree(composite.Children[index], $"{path}.children[{index}]"))
                            yield return child;
                    }
                    yield break;
                case IfTriggerPlanExecutable branch:
                    foreach (var child in EnumerateTree(branch.ThenBranch, path + ".then"))
                        yield return child;
                    foreach (var child in EnumerateTree(branch.ElseBranch, path + ".else"))
                        yield return child;
                    yield break;
            }

            var wrapped = node switch
            {
                RepeatTriggerPlanExecutable repeat => repeat.Child,
                UntilTriggerPlanExecutable until => until.Child,
                ForEachTriggerPlanExecutable forEach => forEach.Child,
                ScheduledTriggerPlanExecutable scheduled => scheduled.Child,
                InvertTriggerPlanExecutable invert => invert.Child,
                SucceedTriggerPlanExecutable succeed => succeed.Child,
                FailTriggerPlanExecutable fail => fail.Child,
                MetadataTriggerPlanExecutable metadata => metadata.Child,
                _ => null,
            };
            if (wrapped == null) yield break;
            foreach (var child in EnumerateTree(wrapped, path + ".child"))
                yield return child;
        }
    }
}
