using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Attributes.Core;
using AbilityKit.Battle.SearchTarget;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Search;
using AbilityKit.Demo.Moba.Share.Config;
using UnityEngine;
using SearchPosition = AbilityKit.Battle.SearchTarget.Vec2;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 在隔离样例上调用生产查询构建器和引擎，不读取场景或修改战斗状态。
    /// </summary>
    internal static class MobaTargetQueryPreview
    {
        internal const int CasterId = 1;

        internal readonly struct Sample
        {
            internal readonly int Id;
            internal readonly string Label;
            internal readonly Vector2 Position;
            internal readonly Team Team;
            internal readonly UnitSubType SubType;
            internal readonly bool HasHealth;

            internal Sample(int id, string label, Vector2 position, Team team, UnitSubType subType, bool hasHealth = true)
            {
                Id = id;
                Label = label;
                Position = position;
                Team = team;
                SubType = subType;
                HasHealth = hasHealth;
            }
        }

        internal sealed class Result
        {
            internal readonly List<(SearchTargetRuleConfig Rule, Vector2 Center, Vector2 Forward)> Shapes =
                new List<(SearchTargetRuleConfig, Vector2, Vector2)>();
            internal readonly Dictionary<int, (SearchCandidateDecision Decision, int RuleIndex)> Decisions =
                new Dictionary<int, (SearchCandidateDecision, int)>();
            internal int[] Selected;

            internal (int Rank, SearchCandidateDecision? Decision, int RuleIndex) Outcome(int id)
            {
                var rank = Array.IndexOf(Selected, id) + 1;
                if (rank > 0) return (rank, null, 0);
                return Decisions.TryGetValue(id, out var decision)
                    ? (0, decision.Decision, decision.RuleIndex) : (0, null, 0);
            }
        }

        internal static Result Run(SearchQueryTemplateMO template, Sample[] samples, Vector2 aim, Vector2 direction, int explicitId)
        {
            if ((SearchTargetProviderKind)template.Provider.Kind == SearchTargetProviderKind.OwnedLivingSummons)
                throw new NotSupportedException("当前样例未模拟召唤物归属，不能预览此查询来源。");

            var actors = new MobaActorRegistry();
            var actorContext = new ActorContext();
            var positions = new Samples(samples);
            var context = TargetingPool.RentContext();
            var result = new Result();
            try
            {
                foreach (var sample in samples)
                {
                    var actor = actorContext.CreateEntity();
                    actor.AddActorId(sample.Id);
                    actor.AddTeam(sample.Team);
                    actor.AddUnitSubType(sample.SubType);
                    actor.AddTransform(new Transform3(World(sample.Position), Quat.Identity, Vec3.One));
                    actor.AddEntityMainType(sample.HasHealth ? EntityMainType.Unit : EntityMainType.SceneObject);
                    if (sample.HasHealth)
                    {
                        var attributes = new AttributeContext();
                        actor.AddAttributeGroup(attributes.GetOrCreateGroup("query-preview"), attributes);
                        actor.AddResourceContainer(new ResourceContainer
                        {
                            Map = new Dictionary<ResourceType, ResourceState> { [ResourceType.Hp] = new ResourceState() }
                        }, true);
                    }
                    actors.Register(sample.Id, actor);
                }

                context.PositionProvider = positions;
                var aimPosition = World(aim);
                var aimDirection = World(direction);
                var builder = new MobaSearchQueryBuilder(actors, positions);
                builder.TryBuild(template, context, CasterId, in aimPosition, in aimDirection, explicitId, 0, out var query);
                context.SearchStats = new Decisions(result);
                using (var hits = new TargetSearchEngine().SearchIds(in query, context))
                    result.Selected = Enumerable.Range(0, hits.Count).Select(index => (int)hits[index].Value).ToArray();

                var frame = new MobaTargetQueryBuildContext(actors, positions, context, CasterId, aimPosition, aimDirection,
                    explicitId, null, null, null);
                foreach (var rule in template.Rules.Where(rule => MobaTargetQueryWorkbook.EditableFields((SearchTargetRuleKind)rule.Kind).Any()))
                {
                    frame.ResolveShapeFrame(rule, out var center, out var forward);
                    result.Shapes.Add((rule, new Vector2(center.X, center.Y), new Vector2(forward.X, forward.Y)));
                }
                return result;
            }
            finally
            {
                TargetingPool.Release(context);
                actorContext.Reset();
            }
        }

        private static Vec3 World(Vector2 position) => new Vec3(position.x, 0f, position.y);

        private sealed class Samples : ICandidateProvider, IPositionProvider
        {
            private readonly Sample[] _samples;

            internal Samples(Sample[] samples) => _samples = samples;

            /// <summary>
            /// 将隔离样例的实体提交给查询引擎。
            /// </summary>
            public void ForEachCandidate<TConsumer>(in SearchQuery query, SearchContext context, ref TConsumer consumer)
                where TConsumer : struct, ICandidateConsumer
            {
                foreach (var sample in _samples) consumer.Consume(new EntityId(sample.Id));
            }

            /// <summary>
            /// 返回同一批样例在战斗 XZ 平面的坐标。
            /// </summary>
            public bool TryGetPosition(EntityId entity, out SearchPosition position)
            {
                foreach (var sample in _samples)
                {
                    if ((ulong)sample.Id != entity.Value) continue;
                    position = new SearchPosition(sample.Position.x, sample.Position.y);
                    return true;
                }
                position = default;
                return false;
            }
        }

        private sealed class Decisions : ISearchDetailedStats
        {
            private readonly Result _result;

            internal Decisions(Result result) => _result = result;

            /// <summary>
            /// 清空上次的逐候选决策。
            /// </summary>
            public void Reset() => _result.Decisions.Clear();

            /// <summary>
            /// 预览不单独统计遍历次数。
            /// </summary>
            public void OnCandidate() { }

            /// <summary>
            /// 合格状态由逐候选回调记录。
            /// </summary>
            public void OnHit() { }

            /// <summary>
            /// 最终顺序直接读取引擎返回结果。
            /// </summary>
            public void OnResult(int count) { }

            /// <summary>
            /// 记录引擎给出的首次拒绝规则或合格状态。
            /// </summary>
            public void OnDecision(EntityId id, SearchCandidateDecision decision, int ruleIndex, string ruleName, float? primaryScore) =>
                _result.Decisions[(int)id.Value] = (decision, ruleIndex);
        }
    }
}
