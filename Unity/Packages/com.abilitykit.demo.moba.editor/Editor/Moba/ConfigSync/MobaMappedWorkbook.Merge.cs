using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaMappedWorkbook
    {
        internal enum MergeChoice { None, Draft, Disk }

        /// <summary>
        /// 对同一主键的修改，以打开时、编辑草稿和最新工作簿三个值判定冲突。
        /// </summary>
        internal sealed class MergeCell
        {
            internal readonly string Label, Original, Draft, Disk;
            internal readonly int Index, Rule;

            internal MergeCell(string label, string original, string draft, string disk, int index, int rule = -1) =>
                (Label, Original, Draft, Disk, Index, Rule) = (label, original, draft, disk, index, rule);

            internal bool Conflict => Draft != Original && Disk != Original && Draft != Disk;
        }

        /// <summary>
        /// 基于最新工作簿的只读比较结果；写入仍经过原有字段校验和文件指纹检查。
        /// </summary>
        internal sealed class RowMerge
        {
            private readonly MobaMappedWorkbook _latest;
            private readonly Row _row;
            internal string Key => _row.Key;
            internal IReadOnlyList<MergeCell> Cells { get; }

            internal RowMerge(MobaMappedWorkbook latest, Row row, List<MergeCell> cells) =>
                (_latest, _row, Cells) = (latest, row, cells.AsReadOnly());

            internal bool Save(IReadOnlyList<MergeChoice> choices)
            {
                if (choices == null || choices.Count != Cells.Count)
                    throw new ArgumentException("合并选择与当前比较结果不匹配。", nameof(choices));

                var values = (string[])_row.Values.Clone();
                var query = _row.Query?.CreateDraft();
                var changed = false;
                for (var index = 0; index < Cells.Count; index++)
                {
                    var cell = Cells[index];
                    var choice = choices[index];
                    if (cell.Conflict && choice != MergeChoice.Draft && choice != MergeChoice.Disk)
                        throw new InvalidOperationException($"请先选择「{cell.Label}」保留哪个版本。");
                    var takeDraft = cell.Conflict ? choice == MergeChoice.Draft : cell.Draft != cell.Original;
                    if (!takeDraft || cell.Draft == cell.Disk) continue;

                    if (cell.Rule >= 0)
                        query.Set(cell.Rule, (MobaTargetQueryWorkbook.ShapeField)cell.Index, cell.Draft);
                    else
                        values[cell.Index] = cell.Draft;
                    changed = true;
                }

                if (changed) _latest.Save(_row, values, query);
                else
                {
                    _latest.CheckMapping();
                    _latest.ReadUnchanged();
                }
                return changed;
            }
        }

        internal bool HasWorkbookChanged() => Digest(File.ReadAllBytes(FilePath)) != _workbookDigest;

        internal RowMerge PrepareRowMerge(Row row, string[] draft, MobaTargetQueryWorkbook.Draft queryDraft)
        {
            if (!Rows.Contains(row) || draft == null || draft.Length != Definition.Fields.Length ||
                queryDraft != null && (row.Query == null || row.Query != queryDraft.Source))
                throw new InvalidOperationException("草稿不属于当前工作簿记录。");

            CheckMapping();
            var latest = new MobaMappedWorkbook(_root, Definition);
            if (!_binding.SequenceEqual(latest._binding))
                throw new IOException("工作簿映射已更改，不能合并旧草稿。");
            var disk = latest.Rows.SingleOrDefault(item => item.Key == row.Key);
            if (disk == null) throw new InvalidDataException($"最新工作簿找不到主键 {row.Key}；不会自动重建记录。");

            var cells = new List<MergeCell>();
            for (var index = 0; index < Definition.Fields.Length; index++)
            {
                var field = Definition.Fields[index];
                if (field.Editable) Add(field.Label, row.Values[index], draft[index], disk.Values[index], index);
            }

            if (queryDraft?.IsDirty == true)
            {
                if (!row.Query.CanAlignRules(disk.Query))
                    throw new InvalidDataException("最新目标查询的规则结构已变化，无法可靠对齐形状草稿；请在 Excel 中检查规则。");
                var original = row.Query.CreateDraft();
                var diskRules = disk.Query.CreateDraft();
                for (var rule = 0; rule < original.RuleCount; rule++)
                    foreach (var field in MobaTargetQueryWorkbook.EditableFields(original.RuleKind(rule)))
                        Add($"规则 {rule + 1} · {MobaTargetQueryWorkbook.FieldLabel(field)}", original.Get(rule, field),
                            queryDraft.Get(rule, field), diskRules.Get(rule, field), (int)field, rule);
            }
            return new RowMerge(latest, disk, cells);

            void Add(string label, string original, string mine, string theirs, int index, int rule = -1)
            {
                if (mine != original || theirs != original)
                    cells.Add(new MergeCell(label, original, mine, theirs, index, rule));
            }
        }
    }
}
