using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Systems;

namespace AbilityKit.Game.Battle.Testing
{
    /// <summary>
    /// 有限执行域的内容组合。只在世界初始化前装配正式技能阶段及效果，
    /// 不直接创建 Runner、Buff、Motion，也不参与恢复判定。
    /// </summary>
    public sealed class MobaFiniteExecutionScenarioRecipe : IWorldModule, IWorldModuleInfo
    {
        /// <summary>
        /// 独立测试内容标识，仅供内容绑定，不进入共享玩法执行分支。
        /// </summary>
        public const int Mask = 1 << 24, FlowId = 982301, TriggerId = 982302, BuffId = 982303, IdleFlowId = 982305;
        private readonly bool _pipeline, _buff, _motion;
        private readonly int _pipelineMs, _buffMs, _motionMs, _recoveryVersion;

        /// <summary>
        /// 仅显式本地状态同步试点提供；描述在配方覆盖前复用，运行数据仍归各世界。
        /// </summary>
        internal LocalCandidateConfigDescriptionReuse ConfigDescriptions { get; set; }

        /// <summary>
        /// 显式状态同步候选的会话私有计划文档；默认两条同步链均不启用。
        /// </summary>
        internal AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages.LocalCandidateTriggerDocumentReuse TriggerDocuments { get; set; }

        /// <summary>
        /// 选择同一正式机制的组合及独立寿命，供两条同步链共用。
        /// </summary>
        public MobaFiniteExecutionScenarioRecipe(bool pipeline = true, bool buff = true, bool motion = false,
            int pipelineMs = 600, int buffMs = 1200, int motionMs = 350, int recoveryVersion = 3)
        {
            if (!pipeline && !buff || motion && (!pipeline || !buff) || pipelineMs <= 0 || buffMs <= 0 || motionMs <= 0)
                throw new ArgumentException("有限执行配方组合或寿命无效。");
            if (recoveryVersion != 3 && recoveryVersion != 4) throw new ArgumentOutOfRangeException(nameof(recoveryVersion));
            _recoveryVersion = recoveryVersion;
            _pipeline = pipeline; _buff = buff; _motion = motion;
            _pipelineMs = pipelineMs; _buffMs = buffMs; _motionMs = motionMs;
        }

        /// <summary>
        /// 显式测试模块身份。
        /// </summary>
        public string Id => "moba.test.finite-execution";
        /// <summary>
        /// 正式服务装配后配置。
        /// </summary>
        public int Order => 0;
        /// <summary>
        /// 复用正式服务和配置加载器。
        /// </summary>
        public Type[] DependsOn => new[] { typeof(MobaServicesAutoModule), typeof(MobaWorldBootstrapModule) };
        /// <summary>
        /// 不同时覆盖同一技能槽。
        /// </summary>
        public Type[] ConflictsWith => new[] { typeof(MobaStraightFlightScenarioRecipe), typeof(MobaFiniteMotionScenarioRecipe) };

        /// <summary>
        /// 由技能输入进入经济提交、效果及有界等待，恢复仍走同一领域合同。
        /// </summary>
        public void Configure(WorldContainerBuilder builder)
        {
            var actions = new List<string>();
            if (_buff) actions.Add("{\"actionId\":" + TriggeringConstants.GetActionId(TriggeringConstants.Actions.AddBuff).Value +
                ",\"arity\":0,\"args\":{\"buff_id\":{\"Kind\":\"Const\",\"ConstValue\":" + BuffId +
                "},\"target_self\":{\"Kind\":\"Const\",\"ConstValue\":1}}}");
            if (_motion) actions.Add("{\"actionId\":" + TriggeringConstants.GetActionId(TriggeringConstants.Actions.Dash).Value +
                ",\"arity\":0,\"args\":{\"speed\":{\"Kind\":\"Const\",\"ConstValue\":6}," +
                "\"duration_ms\":{\"Kind\":\"Const\",\"ConstValue\":" + _motionMs + "}}}");
            var json = "{\"format\":\"runtime\",\"formatVersion\":1,\"triggers\":[{\"triggerId\":" + TriggerId +
                ",\"actions\":[" + string.Join(",", actions) + "]}]}";
            new MobaSkillScenarioOverlay(Mask, _recoveryVersion, FlowId, IdleFlowId, TriggerId,
                new object[] { "moba-finite-execution-n3-v3", _pipeline, _buff, _motion, _pipelineMs, _buffMs, _motionMs, _recoveryVersion },
                json, ConfigureContent).Configure(builder, ConfigDescriptions, TriggerDocuments);
        }

        private Array ConfigureContent(Array rows, Type type)
        {
            if (type == typeof(BuffDTO))
            {
                var original = (BuffDTO[])rows;
                var hud = original.Single(buff => buff.Id == 30050090).PresentationTemplateId;
                return original.Where(buff => buff.Id != BuffId).Append(new BuffDTO { Id = BuffId,
                    Name = "Finite execution timer", DurationMs = _buffMs, MaxStacks = 1,
                    PresentationTemplateId = hud }).ToArray();
            }
            if (type == typeof(SkillFlowDTO))
            {
                var phases = new List<SkillPhaseDTO>
                {
                    new() { Type = (int)SkillPhaseType.Economy, PhaseId = "reserve", Economy = new SkillEconomyPhaseDTO {
                        ResourceType = (int)ResourceType.Mana, ResourceAmount = 10, UseResolvedResourceCost = false,
                        ChargeCost = 0, RequireExplicitCommit = true } },
                    new() { Type = (int)SkillPhaseType.CommitPoint, PhaseId = "commit",
                        CommitPoint = new SkillCommitPointPhaseDTO { CommitId = "finite-execution", RequireEconomyReservation = true } }
                };
                if (_buff || _motion) phases.Add(new SkillPhaseDTO { Type = (int)SkillPhaseType.RulePlan, PhaseId = "effects",
                    RulePlan = new SkillRulePlanPhaseDTO { TriggerIds = new[] { TriggerId }, AbortOnFailure = true } });
                if (_pipeline) phases.Add(new SkillPhaseDTO { Type = (int)SkillPhaseType.Delay, PhaseId = "wait",
                    Delay = new SkillDelayPhaseDTO { DelayMs = _pipelineMs } });
                foreach (var flow in (SkillFlowDTO[])rows) if (flow.Id == FlowId) flow.Phases = phases.ToArray();
            }
            return rows;
        }
    }
}
