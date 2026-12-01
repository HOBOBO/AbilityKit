#nullable enable

using System;
using System.Collections.Generic;

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 校验场景结构与执行时间边界，不解析载体参数、项目动作或断言。
    /// </summary>
    public static class TestScenarioValidator
    {
        /// <summary>
        /// 收集可检测的结构错误；列表条目的诊断使用原始下标，无错误时返回空列表。
        /// </summary>
        public static IReadOnlyList<string> Validate(TestScenario scenario)
        {
            if (scenario is null) throw new ArgumentNullException(nameof(scenario));
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(scenario.CaseId)) errors.Add("caseId is required");
            if (string.IsNullOrWhiteSpace(scenario.WorldProfileId)) errors.Add("worldProfileId is required");

            var execution = scenario.ResolveExecution();
            ValidateExecution(execution, errors);
            ValidateActors(scenario.Actors, errors);
            ValidateObstacles(scenario.Obstacles, errors);
            ValidateTimeline(scenario.Timeline, execution, errors);
            ValidateCommands(scenario.Commands, execution, errors);
            ValidateRequiredEntries("setup", scenario.Setup, errors);
            ValidateRequiredEntries("networkWatches", scenario.NetworkWatches, errors);
            if (scenario.WorldParameters == null) errors.Add("worldParameters is required");
            return errors;
        }

        /// <summary>
        /// 发现结构错误时，在一个异常中报告全部诊断。
        /// </summary>
        public static void ThrowIfInvalid(TestScenario scenario)
        {
            var errors = Validate(scenario);
            if (errors.Count > 0) throw new InvalidOperationException("Invalid test scenario: " + string.Join("; ", errors));
        }

        private static void ValidateExecution(TestExecutionSpec execution, List<string> errors)
        {
            if (execution.TickRate is < 1 or > 240) errors.Add("execution.tickRate must be between 1 and 240");
            if (execution.MaxDurationMs <= 0) errors.Add("execution.maxDurationMs must be positive");
            if (execution.SettleDurationMs < 0) errors.Add("execution.settleDurationMs must be non-negative");
            var end = execution.EndCondition;
            if (end == null)
            {
                errors.Add("execution.endCondition is required");
            }
            else if (end.Kind == TestEndConditionKinds.Duration)
            {
                if (end.DurationMs <= 0)
                    errors.Add("execution.endCondition.durationMs must be positive");
                else if ((long)end.DurationMs + execution.SettleDurationMs > execution.MaxDurationMs)
                    errors.Add("execution duration plus settleDurationMs must not exceed maxDurationMs");
            }
            else if (end.Kind != TestEndConditionKinds.TimelineComplete)
            {
                errors.Add($"unsupported execution.endCondition.kind '{end.Kind}'");
            }
        }

        private static void ValidateActors(IReadOnlyList<TestActor>? actors, List<string> errors)
        {
            if (actors == null)
            {
                errors.Add("actors is required");
                return;
            }

            var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < actors.Count; index++)
            {
                var actor = actors[index];
                if (actor == null)
                {
                    errors.Add($"actors[{index}] is required");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(actor.Alias)) errors.Add("actor alias is required");
                else if (!aliases.Add(actor.Alias)) errors.Add($"duplicate actor alias '{actor.Alias}'");
                if (actor.TeamId < 0) errors.Add($"actor '{actor.Alias}' has invalid teamId");
                if (actor.Position is { } position && !IsFinite(position))
                    errors.Add($"actors[{index}].position must be finite");
                if (actor.Facing is { } facing && !IsFinite(facing))
                    errors.Add($"actors[{index}].facing must be finite");
            }
        }

        private static void ValidateObstacles(IReadOnlyList<TestObstacle>? obstacles, List<string> errors)
        {
            if (obstacles == null)
            {
                errors.Add("obstacles is required");
                return;
            }

            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < obstacles.Count; index++)
            {
                var obstacle = obstacles[index];
                if (obstacle == null)
                {
                    errors.Add($"obstacles[{index}] is required");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(obstacle.Id)) errors.Add("obstacle id is required");
                else if (!ids.Add(obstacle.Id)) errors.Add($"duplicate obstacle id '{obstacle.Id}'");
                if (!IsFinite(obstacle.Position)) errors.Add($"obstacles[{index}].position must be finite");
                if (!IsFinite(obstacle.Size)) errors.Add($"obstacles[{index}].size must be finite");
                else if (obstacle.Size.X < 0 || obstacle.Size.Y < 0 || obstacle.Size.Z < 0)
                    errors.Add($"obstacle '{obstacle.Id}' has invalid size");
            }
        }

        private static bool IsFinite(TestVector3 vector) =>
            float.IsFinite(vector.X) && float.IsFinite(vector.Y) && float.IsFinite(vector.Z);

        private static void ValidateTimeline(IReadOnlyList<TestTimelineStep>? timeline, TestExecutionSpec execution, List<string> errors)
        {
            if (timeline == null)
            {
                errors.Add("timeline is required");
                return;
            }

            for (var index = 0; index < timeline.Count; index++)
            {
                var step = timeline[index];
                if (step == null)
                {
                    errors.Add($"timeline[{index}] is required");
                    continue;
                }

                if (step.AtMs < 0) errors.Add($"timeline[{index}].atMs must be non-negative");
                if (step.DurationMs < 0) errors.Add($"timeline[{index}].durationMs must be non-negative");
                ValidateUpperTimeBounds("timeline", index, step.AtMs, execution, errors);
            }
        }

        private static void ValidateCommands(IReadOnlyList<TestCommand>? commands, TestExecutionSpec execution, List<string> errors)
        {
            if (commands == null)
            {
                errors.Add("commands is required");
                return;
            }

            for (var index = 0; index < commands.Count; index++)
            {
                var command = commands[index];
                if (command == null)
                {
                    errors.Add($"commands[{index}] is required");
                    continue;
                }

                if (command.AtMs < 0) errors.Add($"commands[{index}].atMs must be non-negative");
                ValidateUpperTimeBounds("commands", index, command.AtMs, execution, errors);
                if (string.IsNullOrWhiteSpace(command.Name)) errors.Add($"commands[{index}].name is required");
            }
        }

        private static void ValidateRequiredEntries<T>(string section, IReadOnlyList<T>? entries, List<string> errors)
            where T : class
        {
            if (entries == null)
            {
                errors.Add($"{section} is required");
                return;
            }

            for (var index = 0; index < entries.Count; index++)
            {
                if (entries[index] == null) errors.Add($"{section}[{index}] is required");
            }
        }

        private static void ValidateUpperTimeBounds(string section, int index, int atMs, TestExecutionSpec execution, List<string> errors)
        {
            if (atMs > execution.MaxDurationMs)
                errors.Add($"{section}[{index}].atMs exceeds execution.maxDurationMs");
            if (execution.EndCondition?.Kind == TestEndConditionKinds.Duration && atMs > execution.EndCondition.DurationMs)
                errors.Add($"{section}[{index}].atMs exceeds duration end condition");
        }
    }
}
