#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Scenario;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 保存一次模板展开结果，场景预览只投影这份已校验的配置，不执行其中的输入。
    /// </summary>
    internal sealed class AcceptanceTemplatePreview
    {
        internal readonly BattleScenarioDocument Document;
        internal readonly string ScenePath;
        internal readonly BattleSceneDocument? Scene;
        internal readonly TestScenario Scenario;
        internal readonly SpatialDraft Spatial;

        internal AcceptanceTemplatePreview(BattleScenarioDocument document, string scenePath, BattleSceneDocument? scene, TestScenario scenario)
        {
            (Document, ScenePath, Scene, Scenario) = (document, scenePath, scene, scenario);
            var setup = scenario.Actors.Select(actor => (BattleBlock)new SpawnActorBlock
                {
                    Alias = actor.Alias, HeroId = actor.HeroId, AttributeTemplateId = actor.AttributeTemplateId,
                    TeamId = actor.TeamId, Position = actor.Position,
                })
                .Concat(scenario.Obstacles.Select(obstacle => (BattleBlock)new PlaceObstacleBlock
                {
                    ObstacleId = obstacle.Id, Shape = obstacle.Shape, Position = obstacle.Position, Size = obstacle.Size,
                })).ToList();
            var timeline = scenario.Timeline.Select(step => (BattleBlock)new TimelineStepBlock
            {
                AtMs = step.AtMs, Action = step.Action, ActorAlias = step.ActorAlias, TargetAlias = step.TargetAlias,
                Slot = step.Slot, Position = step.Position, Direction = step.Direction,
            }).ToList();
            Spatial = new SpatialDraft(setup, timeline, new List<BattleBlock>(), Array.Empty<BattleBlock>(), Array.Empty<BattleBlock>(),
                sharedSetup: false, undo: RejectEdit, readOnly: true);
        }

        private static void RejectEdit() => throw new InvalidOperationException("模板预览不支持修改草稿。");
    }
}
#endif
