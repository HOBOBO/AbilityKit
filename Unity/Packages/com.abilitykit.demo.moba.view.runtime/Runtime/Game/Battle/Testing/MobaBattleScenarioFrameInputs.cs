using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.BattleScenario;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Scenario;

namespace AbilityKit.Game.Battle.Testing
{
    /// <summary>
    /// 技能预览与本地联网验收共用的配方校验、帧零布置和正式输入转换。
    /// 不驱动世界，不包含预测或恢复策略。
    /// </summary>
    public static class MobaBattleScenarioFrameInputs
    {
        /// <summary>
        /// 校验技能预览支持的确定性布置与输入范围；不支持的配置明确拒绝。
        /// </summary>
        public static void Validate(TestScenario scenario)
        {
            TestScenarioValidator.ThrowIfInvalid(scenario);
            if (scenario.Seed == 0)
                throw new NotSupportedException("技能预览必须指定非零随机种子。");
            if (scenario.Obstacles.Count != 0 ||
                scenario.NetworkWatches.Count != 0 || scenario.WorldParameters.Count != 0 ||
                !string.IsNullOrEmpty(scenario.EnvironmentProfileId) || !string.IsNullOrEmpty(scenario.NavigationProfileId) ||
                scenario.WorldProfileId != "default")
                throw new NotSupportedException("Unity 技能预览仅支持默认环境下的角色布置与本地技能输入。");
            if (scenario.Actors.Count(actor => !string.IsNullOrEmpty(actor.PlayerId)) != 1 ||
                scenario.Actors.Any(actor => actor.TeamId != 1 && actor.TeamId != 2 || actor.Position == null ||
                    actor.HeroId <= 0 || actor.Facing != null))
                throw new NotSupportedException("预览需一个有 PlayerId 的施法者，所有角色需指定队伍、正式英雄和坐标；暂不支持初始朝向覆盖。");
            var aliases = new HashSet<string>(scenario.Actors.Select(actor => actor.Alias), StringComparer.Ordinal);
            foreach (var command in scenario.Commands)
                if (!aliases.Contains(command.ActorAlias) || !MobaScenarioInput.TryBind(command, out _))
                    throw new NotSupportedException($"不支持的 GM 命令或参数：{command.Name}。");
            foreach (var action in scenario.Setup)
            {
                if (!aliases.Contains(action.ActorAlias))
                    throw new NotSupportedException($"预览布置引用了未布置的角色：{action.ActorAlias}。");
                if (action.Action == "set_skill_level" && action.Slot > 0 && action.Level > 0 ||
                    action.Action == "set_attr" && TryResolvePreviewAttribute(action.Property, out _) && float.IsFinite((float)action.Value))
                    continue;
                throw new NotSupportedException($"预览布置不支持该动作或参数：{action.ActorAlias}.{action.Action}（槽位={action.Slot}，等级={action.Level}）。");
            }
            if (scenario.Timeline.Count + scenario.Commands.Count == 0 || scenario.Timeline.Any(step =>
                step.Action == "move_to" ? step.Position == null || !aliases.Contains(step.ActorAlias) :
                step.Action == "move_direction" ? step.Direction == null || !aliases.Contains(step.ActorAlias) :
                step.Action != "wait" && (!aliases.Contains(step.ActorAlias) || step.Slot <= 0 ||
                (step.Action != "cast_skill" && step.Action != "press" && step.Action != "release" &&
                 step.Action != "hold" && step.Action != "cancel"))))
                throw new NotSupportedException("预览时间线仅支持已布置角色的技能输入、移动和等待。");
        }

        /// <summary>
        /// 在正式角色引导完成后、第一帧推进前应用配方的属性与技能等级。
        /// </summary>
        public static void ApplySetup(TestScenario scenario, MobaActorRegistry registry,
            IReadOnlyDictionary<string, int> targets, MobaConfigDatabase configs)
        {
            foreach (var action in scenario.Setup)
            {
                if (action.Action == "set_skill_level")
                {
                    MobaBattleScenarioSkillSetup.Apply(configs, registry, targets[action.ActorAlias], action.ActorAlias, action.Slot, action.Level);
                    continue;
                }
                if (!registry.TryGet(targets[action.ActorAlias], out var actor) || actor == null || !actor.hasAttributeGroup ||
                    !TryResolvePreviewAttribute(action.Property, out var attribute))
                    throw new InvalidOperationException($"预览无法设置属性：{action.ActorAlias}.{action.Property}。");
                MobaGmActorOperations.SetInitialAttribute(actor, action.Property, (float)action.Value);
            }
        }

        /// <summary>
        /// 将配方步骤转换为指定帧的正式输入，不执行世界或改变恢复策略。
        /// </summary>
        public static PlayerInputCommand CreateInput(TestTimelineStep step, PlayerId scriptedPlayer,
            IReadOnlyDictionary<string, int> targets, int frame)
        {
            if (step.Action == "move_to")
            {
                var position = ToWorldVector(step.Position);
                return new PlayerInputCommand(new FrameIndex(frame), scriptedPlayer, MobaOpCodes.Input.DebugSetPosition,
                    MobaGmInputCodec.SerializePosition(position.X, position.Y, position.Z));
            }
            if (step.Action == "move_direction")
            {
                var direction = ToWorldVector(step.Direction);
                return new PlayerInputCommand(new FrameIndex(frame), scriptedPlayer,
                    MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(direction.X, direction.Z));
            }
            var phase = step.Action switch
            {
                "release" => SkillInputPhase.Release,
                "hold" => SkillInputPhase.Hold,
                "cancel" => SkillInputPhase.Cancel,
                _ => SkillInputPhase.Press,
            };
            var target = string.IsNullOrEmpty(step.TargetAlias) ? 0 : targets[step.TargetAlias];
            var aimPos = ToWorldVector(step.Position);
            var aimDir = ToWorldVector(step.Direction);
            if (phase == SkillInputPhase.Press && target == 0 && aimPos.Equals(Vec3.Zero))
                aimDir = default;
            var skill = new SkillInputEvent(slot: step.Slot, phase: phase, targetActorId: target,
                aimPos: in aimPos, aimDir: in aimDir, targetFrame: frame);
            return new PlayerInputCommand(new FrameIndex(frame), scriptedPlayer,
                MobaOpCodes.Input.SkillInput, SkillInputCodec.Serialize(in skill));
        }

        /// <summary>
        /// 将已绑定的普通或 GM 步骤转换为正式输入。
        /// </summary>
        public static PlayerInputCommand CreateInput(MobaScenarioInput step, PlayerId scriptedPlayer,
            IReadOnlyDictionary<string, int> targets, int frame) => step.CreateInput(scriptedPlayer, targets, frame);

        private static bool TryResolvePreviewAttribute(string property, out BattleAttributeType attribute)
        {
            return MobaGmActorOperations.TryResolveAttribute(property, out attribute);
        }

        /// <summary>
        /// 普通时间线保留原逐帧排序；GM 精确对齐固定 Tick，同帧冲突拒绝。
        /// move_to 转换为正式位置输入，不在播放器中直接写位姿。
        /// </summary>
        public static SortedDictionary<int, MobaScenarioInput> CompileTimeline(TestScenario scenario)
            => CompileTimeline(scenario, out _);

        /// <summary>
        /// 同时返回包含末尾等待的时间线结束帧。
        /// </summary>
        public static SortedDictionary<int, MobaScenarioInput> CompileTimeline(TestScenario scenario, out int endFrame)
        {
            Validate(scenario);
            var scheduled = new SortedDictionary<int, MobaScenarioInput>();
            var tickRate = scenario.ResolveExecution().TickRate;
            var cursor = 0;
            foreach (var step in scenario.Timeline.OrderBy(step => step.AtMs))
            {
                cursor = Math.Max(cursor, ToFrames(step.AtMs, tickRate));
                if (step.Action == "wait") cursor += ToFrames(step.DurationMs, tickRate);
                else scheduled.Add(++cursor, new MobaScenarioInput(step));
            }
            foreach (var command in FixedTickCommandPlan.Compile<MobaScenarioInput>(scenario, MobaScenarioInput.TryBind))
            {
                var frame = checked(command.Tick + 1);
                if (scheduled.ContainsKey(frame))
                    throw new NotSupportedException($"同一输入帧存在多个动作或 GM 命令：{frame}。");
                scheduled.Add(frame, command.Action);
                cursor = Math.Max(cursor, frame);
            }
            endFrame = cursor;
            return scheduled;
        }

        private static int ToFrames(int milliseconds, int tickRate) => (int)Math.Ceiling(milliseconds * tickRate / 1000d);
        private static Vec3 ToWorldVector(TestVector3? value) =>
            value is TestVector3 vector ? new Vec3(vector.X, vector.Y, vector.Z) : Vec3.Zero;
    }
}
