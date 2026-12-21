using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Triggering.Runtime.Config.Plans;
using static AbilityKit.Demo.Moba.Config.Core.MobaConfigPaths;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 已核对的调用入口；未知不代表没有调用方，不推断其载荷。
    /// </summary>
    internal enum MobaTriggerEntryKind
    {
        Unknown,
        ProjectileHit,
        ProjectileLifecycle,
        ProjectileExit,
        AreaStage,
        PassiveSubscription,
        SkillRulePlan,
        SkillTimeline,
        SkillWindow,
        BuffStage
    }

    /// <summary>
    /// 平面配置引用的共同契约，供运行时引用校验和编辑器调用方索引消费。
    /// 不负责执行规则或推断未知入口，也不包含工作簿编辑策略。
    /// </summary>
    internal static class MobaTableTriggerReferenceCatalog
    {
        internal static readonly Table<PassiveSkillMO> PassiveSkills = Define(PassiveSkillsFile, (PassiveSkillMO row) => row.Id,
            List(nameof(PassiveSkillMO.TriggerIds), (PassiveSkillMO row) => row.TriggerIds, TriggerPlanScope.OwnerBound, MobaTriggerEntryKind.PassiveSubscription));

        internal static readonly Table<BuffMO> Buffs = Define(BuffsFile, (BuffMO row) => row.Id,
            List(nameof(BuffMO.OnAddEffects), (BuffMO row) => row.OnAddEffects, entry: MobaTriggerEntryKind.BuffStage),
            List(nameof(BuffMO.OnRemoveEffects), (BuffMO row) => row.OnRemoveEffects, entry: MobaTriggerEntryKind.BuffStage),
            List(nameof(BuffMO.OnIntervalEffects), (BuffMO row) => row.OnIntervalEffects, entry: MobaTriggerEntryKind.BuffStage),
            List(nameof(BuffMO.TriggerIds), (BuffMO row) => row.TriggerIds, TriggerPlanScope.OwnerBound));

        internal static readonly Table<ContinuousProcessMO> ContinuousProcesses = Define(ContinuousProcessesFile, (ContinuousProcessMO row) => row.Id,
            List(nameof(ContinuousProcessMO.IntervalTriggerIds), (ContinuousProcessMO row) => row.IntervalTriggerIds),
            List(nameof(ContinuousProcessMO.TriggerIds), (ContinuousProcessMO row) => row.TriggerIds, TriggerPlanScope.OwnerBound));

        internal static readonly Table<GameplayMO> Gameplays = Define(GameplaysFile, (GameplayMO row) => row.Id,
            List(nameof(GameplayMO.TriggerIds), (GameplayMO row) => row.TriggerIds));

        internal static readonly Table<ProjectileMO> Projectiles = Define(ProjectilesFile, (ProjectileMO row) => row.Id,
            Single(nameof(ProjectileMO.OnHitEffectId), (ProjectileMO row) => row.OnHitEffectId, MobaTriggerEntryKind.ProjectileHit),
            List(nameof(ProjectileMO.OnSpawnTriggerIds), (ProjectileMO row) => row.OnSpawnTriggerIds, entry: MobaTriggerEntryKind.ProjectileLifecycle),
            List(nameof(ProjectileMO.OnHitTriggerIds), (ProjectileMO row) => row.OnHitTriggerIds, entry: MobaTriggerEntryKind.ProjectileHit),
            List(nameof(ProjectileMO.OnTickTriggerIds), (ProjectileMO row) => row.OnTickTriggerIds, entry: MobaTriggerEntryKind.ProjectileLifecycle),
            List(nameof(ProjectileMO.OnArrivalTriggerIds), (ProjectileMO row) => row.OnArrivalTriggerIds, entry: MobaTriggerEntryKind.ProjectileLifecycle),
            List(nameof(ProjectileMO.OnExitTriggerIds), (ProjectileMO row) => row.OnExitTriggerIds, entry: MobaTriggerEntryKind.ProjectileExit));

        internal static readonly Table<AoeMO> Areas = Define(AoesFile, (AoeMO row) => row.Id,
            List(nameof(AoeMO.OnDelayTriggerIds), (AoeMO row) => row.OnDelayTriggerIds, entry: MobaTriggerEntryKind.AreaStage),
            List(nameof(AoeMO.OnEnterTriggerIds), (AoeMO row) => row.OnEnterTriggerIds, entry: MobaTriggerEntryKind.AreaStage),
            List(nameof(AoeMO.OnExitTriggerIds), (AoeMO row) => row.OnExitTriggerIds, entry: MobaTriggerEntryKind.AreaStage),
            List(nameof(AoeMO.OnCrossTriggerIds), (AoeMO row) => row.OnCrossTriggerIds, entry: MobaTriggerEntryKind.AreaStage),
            List(nameof(AoeMO.OnIntervalTriggerIds), (AoeMO row) => row.OnIntervalTriggerIds, entry: MobaTriggerEntryKind.AreaStage));

        internal static IReadOnlyList<Table> Tables { get; } = Array.AsReadOnly(new Table[]
        {
            PassiveSkills, Buffs, ContinuousProcesses, Gameplays, Projectiles, Areas,
        });

        internal static Field Find(string table, string column)
        {
            foreach (var descriptor in Tables)
            {
                if (!string.Equals(descriptor.Name, table, StringComparison.Ordinal)) continue;
                foreach (var field in descriptor.Fields)
                    if (string.Equals(field.Column, column, StringComparison.Ordinal)) return field;
                break;
            }
            return null;
        }

        internal static Type ResolveDirectPayloadType(MobaTriggerEntryKind entry) => entry switch
        {
            MobaTriggerEntryKind.ProjectileHit => typeof(ProjectileHitArgs),
            MobaTriggerEntryKind.ProjectileLifecycle or MobaTriggerEntryKind.ProjectileExit => typeof(ProjectileEventArgs),
            MobaTriggerEntryKind.AreaStage => typeof(AreaEventArgs),
            MobaTriggerEntryKind.BuffStage => typeof(BuffTriggerContext),
            MobaTriggerEntryKind.SkillRulePlan or MobaTriggerEntryKind.SkillTimeline or MobaTriggerEntryKind.SkillWindow => typeof(SkillPipelineContext),
            _ => null,
        };

        private static Table<TRow> Define<TRow>(string name, Func<TRow, int> rowId, params Field<TRow>[] fields) where TRow : class
            => new Table<TRow>(name, rowId, fields);

        private static Field<TRow> List<TRow>(string column, Func<TRow, IReadOnlyList<int>> read,
            TriggerPlanScope scope = TriggerPlanScope.Global, MobaTriggerEntryKind entry = MobaTriggerEntryKind.Unknown)
            => new Field<TRow>(column, scope, entry, false, read);

        private static Field<TRow> Single<TRow>(string column, Func<TRow, int> read, MobaTriggerEntryKind entry)
            => new Field<TRow>(column, TriggerPlanScope.Global, entry, true,
                row => read(row) is var id && id > 0 ? new[] { id } : Array.Empty<int>());

        /// <summary>
        /// 同一字段的配置列、校验路径、作用域与已确认入口，不含作者化展示信息。
        /// </summary>
        internal class Field
        {
            internal readonly string Column;
            internal readonly string PathSegment;
            internal readonly TriggerPlanScope Scope;
            internal readonly MobaTriggerEntryKind Entry;
            internal readonly bool IsSingle;

            protected Field(string column, TriggerPlanScope scope, MobaTriggerEntryKind entry, bool isSingle)
            {
                Column = column;
                PathSegment = char.ToLowerInvariant(column[0]) + column.Substring(1);
                Scope = scope;
                Entry = entry;
                IsSingle = isSingle;
            }
        }

        internal sealed class Field<TRow> : Field
        {
            internal readonly Func<TRow, IReadOnlyList<int>> Read;

            internal Field(string column, TriggerPlanScope scope, MobaTriggerEntryKind entry, bool isSingle, Func<TRow, IReadOnlyList<int>> read)
                : base(column, scope, entry, isSingle) => Read = read;
        }

        /// <summary>
        /// 供不关心具体行类型的配置遍历使用的表描述。
        /// </summary>
        internal abstract class Table
        {
            internal readonly string Name;
            internal readonly IReadOnlyList<Field> Fields;

            protected Table(string name, IReadOnlyList<Field> fields) => (Name, Fields) = (name, fields);

            internal abstract void VisitPublished(MobaConfigDatabase config, Action<int, Field, IReadOnlyList<int>> visit);
        }

        /// <summary>
        /// 运行时逐行校验和全表遍历复用同一个类型化读取入口。
        /// </summary>
        internal sealed class Table<TRow> : Table where TRow : class
        {
            private readonly Func<TRow, int> _rowId;
            private readonly Field<TRow>[] _fields;

            internal Table(string name, Func<TRow, int> rowId, Field<TRow>[] fields)
                : base(name, Array.AsReadOnly<Field>(fields)) => (_rowId, _fields) = (rowId, fields);

            internal void VisitRow(TRow row, Action<Field, IReadOnlyList<int>> visit)
            {
                if (row == null) return;
                foreach (var field in _fields)
                {
                    var ids = field.Read(row);
                    if (ids != null && ids.Count != 0) visit(field, ids);
                }
            }

            internal override void VisitPublished(MobaConfigDatabase config, Action<int, Field, IReadOnlyList<int>> visit)
            {
                foreach (var row in config.GetTable<TRow>()?.All() ?? Array.Empty<TRow>())
                {
                    if (row == null) continue;
                    var id = _rowId(row);
                    VisitRow(row, (field, ids) => visit(id, field, ids));
                }
            }
        }
    }
}
