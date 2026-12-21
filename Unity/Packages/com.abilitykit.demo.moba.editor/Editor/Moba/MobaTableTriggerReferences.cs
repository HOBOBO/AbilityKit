using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Triggering.Runtime.Config.Plans;
using static AbilityKit.Demo.Moba.Config.Core.MobaConfigPaths;
using Location = AbilityKit.Game.Editor.BattleTriggerAnalysisIndex.Location;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 平面配置引用的作者化投影；字段读取、作用域和入口使用运行时共同目录。
    /// </summary>
    internal static class MobaTableTriggerReferences
    {
        /// <summary>
        /// 仅用于定位 Buff 阶段的编辑入口，不推断诊断载荷。
        /// </summary>
        internal enum BuffStage { None, Add, Remove, Interval }

        /// <summary>
        /// 工作簿的候选范围、写入方式及直调载荷说明。
        /// </summary>
        internal readonly struct WorkbookBinding
        {
            internal readonly string StagePayload;
            internal readonly bool Replace;
            internal readonly TriggerPlanScope Scope;
            internal readonly BuffStage Stage;

            internal WorkbookBinding(MobaTableTriggerReferenceCatalog.Field field, string stagePayload, BuffStage stage)
                => (StagePayload, Replace, Scope, Stage) = (stagePayload, field.IsSingle, field.Scope, stage);
        }

        private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
        {
            [PassiveSkillsFile] = "被动",
            [BuffsFile] = "Buff",
            [ContinuousProcessesFile] = "Continuous",
            [GameplaysFile] = "玩法",
            [ProjectilesFile] = "投射物",
            [AoesFile] = "区域",
        };

        private static readonly Dictionary<(string Table, string Column), (string StagePayload, BuffStage Stage)> Edits = new()
        {
            [(PassiveSkillsFile, nameof(PassiveSkillMO.TriggerIds))] = (null, BuffStage.None),
            [(BuffsFile, nameof(BuffMO.TriggerIds))] = (null, BuffStage.None),
            [(BuffsFile, nameof(BuffMO.OnAddEffects))] = ("施加或成功刷新／叠层 · BuffTriggerContext", BuffStage.Add),
            [(BuffsFile, nameof(BuffMO.OnRemoveEffects))] = ("移除 · BuffTriggerContext", BuffStage.Remove),
            [(BuffsFile, nameof(BuffMO.OnIntervalEffects))] = ("周期 · BuffTriggerContext（需要正数 IntervalMs）", BuffStage.Interval),
            [(ProjectilesFile, nameof(ProjectileMO.OnSpawnTriggerIds))] = ("生成 · ProjectileEventArgs：包含生成位置和方向，无单目标 Actor。", BuffStage.None),
            [(ProjectilesFile, nameof(ProjectileMO.OnHitEffectId))] = ("命中 · ProjectileHitArgs：包含命中目标、命中点、法线和来源上下文。", BuffStage.None),
            [(ProjectilesFile, nameof(ProjectileMO.OnArrivalTriggerIds))] = ("到达 · ProjectileEventArgs：包含到达位置和方向，无单目标 Actor；不是命中，生产配置要求 SuspendAtDestination。", BuffStage.None),
            [(ProjectilesFile, nameof(ProjectileMO.OnExitTriggerIds))] = ("退场 · ProjectileEventArgs：包含退场位置和原因，无单目标 Actor。", BuffStage.None),
            [(AoesFile, nameof(AoeMO.OnDelayTriggerIds))] = ("延时结束 · AreaEventArgs：包含区域中心、方向和半径，无单目标 Actor；不是区域到期事件。", BuffStage.None),
            [(AoesFile, nameof(AoeMO.OnEnterTriggerIds))] = ("进入 · AreaEventArgs：目标为进入的非 Owner Actor，穿越方向为 0。", BuffStage.None),
            [(AoesFile, nameof(AoeMO.OnExitTriggerIds))] = ("离开 · AreaEventArgs：目标为离开的非 Owner Actor；不是区域到期事件。", BuffStage.None),
            [(AoesFile, nameof(AoeMO.OnCrossTriggerIds))] = ("穿越 · AreaEventArgs：目标为穿越的非 Owner Actor，包含非零穿越方向；不同时派发进入。", BuffStage.None),
            [(AoesFile, nameof(AoeMO.OnIntervalTriggerIds))] = ("周期 · AreaEventArgs：按仍在区域内的非 Owner Actor 分别派发。", BuffStage.None),
        };

        internal static WorkbookBinding? EditableField(string table, string column)
        {
            var field = MobaTableTriggerReferenceCatalog.Find(table, column);
            return field != null && Edits.TryGetValue((table, column), out var edit)
                ? new WorkbookBinding(field, edit.StagePayload, edit.Stage) : (WorkbookBinding?)null;
        }

        internal static MobaTriggerEntryKind Entry(string table, string column) =>
            MobaTableTriggerReferenceCatalog.Find(table, column)?.Entry ?? MobaTriggerEntryKind.Unknown;

        internal static void VisitPublished(MobaConfigDatabase config, Action<int, Location> visit)
        {
            foreach (var table in MobaTableTriggerReferenceCatalog.Tables)
            {
                var label = Labels.TryGetValue(table.Name, out var display) ? display : table.Name;
                table.VisitPublished(config, (id, field, ids) =>
                {
                    var location = new Location(table.Name, id, $"{label} #{id}", field.Column, entry: field.Entry);
                    foreach (var triggerId in ids) visit(triggerId, location);
                });
            }
        }
    }
}
