using System;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Battle.SearchTarget;
using AbilityKit.Demo.Moba.Share.Config;
using NUnit.Framework;
using OfficeOpenXml;
using UnityEngine;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaTargetQueryWorkbook;

namespace AbilityKit.Demo.Moba.ConfigSync.Tests
{
    /// <summary>
    /// 验证生产查询表的纵向规则归属、最小写入及运行时预览的决策。
    /// </summary>
    public sealed class MobaTargetQueryTests
    {
        /// <summary>
        /// 同一批样例在源表与草稿中可对比规则拒绝、名次及纯粹没有选中目标。
        /// </summary>
        [Test]
        public void ComparisonReportsDecisionChangesAndKeepsSourceWhenDraftIsInvalid()
        {
            var row = LoadBook().Rows.Single(item => item.Key == "2");
            var draft = row.Query.CreateDraft();
            var values = new[] { row.Values[0], "1" };
            var aim = Vector2.up * 3f;
            draft.Set(0, ShapeField.Radius, "10");
            var wide = MobaTargetQueryPanel.Preview(row, values, draft, aim, Vector2.up, 0);
            Assert.That(wide.Error, Is.Null);
            Assert.That(wide.Result.Selected, Is.Not.Empty);
            var winner = wide.Result.Selected[0];
            Assert.That(wide.Result.Outcome(winner).Rank, Is.EqualTo(1));

            draft.Set(0, ShapeField.Radius, "0.1");
            var narrow = MobaTargetQueryPanel.Preview(row, values, draft, aim, Vector2.up, 0);
            Assert.That(narrow.Error, Is.Null);
            Assert.That(narrow.Template, Is.Not.Null);
            Assert.That(narrow.Result.Selected, Is.Empty);
            Assert.That(narrow.Result.Outcome(winner), Is.EqualTo((0, (SearchCandidateDecision?)SearchCandidateDecision.RuleRejected, 1)));

            var source = MobaTargetQueryPanel.Preview(row, row.Values, null, aim, Vector2.up, 0);
            draft.Set(0, ShapeField.Radius, "NaN");
            var invalid = MobaTargetQueryPanel.Preview(row, values, draft, aim, Vector2.up, 0);
            Assert.That(invalid.Template, Is.Null);
            Assert.That(invalid.Error, Does.Contain("规则 1").And.Contain("半径"));
            Assert.That(source.Result, Is.Not.Null);
            Assert.That(MobaTargetQueryPanel.Preview(row, new[] { row.Values[0], "0" }, null, aim, Vector2.up, 0).Error,
                Does.Contain("最多选中"));
        }

        /// <summary>
        /// 同一份差异同时列出查询本身与已有形状规则的修改，保留规则编号和原值。
        /// </summary>
        [Test]
        public void ShowsScalarAndShapeChangesTogether()
        {
            var book = LoadBook();
            var row = book.Rows.Single(item => item.Key == "2");
            var draft = row.Query.CreateDraft();
            var original = draft.Get(0, ShapeField.Radius);
            var values = new[] { "预览范围修改", row.Values[1] };
            draft.Set(0, ShapeField.Radius, "12.75");

            Assert.That(MobaMappedWorkbookWindow.Changes(book.Definition, row, values, draft).ToArray(), Is.EqualTo(new[]
            {
                (book.Definition.Fields[0].Label, row.Values[0], values[0]),
                ($"规则 1 · {FieldLabel(ShapeField.Radius)}", original, "12.75")
            }));
            draft.Set(0, ShapeField.Radius, original);
            Assert.That(MobaMappedWorkbookWindow.Changes(book.Definition, row, row.Values, draft), Is.Empty);
        }

        /// <summary>
        /// 同一查询的续行属于其规则列表；写入只改变已授权单元格，不触碰同工作簿其他表。
        /// </summary>
        [Test]
        public void SavesShapeDraftWithoutChangingOtherCells()
        {
            var book = LoadBook(copy: true);
            var row = book.Rows.Single(item => item.Key == "2");
            var draft = row.Query.CreateDraft();
            Assert.That(draft.RuleCount, Is.EqualTo(2));
            Assert.That(draft.RuleKind(1), Is.EqualTo(SearchTargetRuleKind.ExcludeCaster));
            var before = Snapshot(book.FilePath);
            draft.Set(0, ShapeField.Radius, "6.25");
            draft.Set(0, ShapeField.Forward, "ExplicitTarget");
            var values = new[] { row.Values[0], "1" };
            book.Save(row, values, draft);
            var after = Snapshot(book.FilePath);
            Assert.That(after.Except(before), Is.EquivalentTo(new[]
            {
                $"目标查询!D{row.Index}|1|", $"目标查询!I{row.Index}|ExplicitTarget|", $"目标查询!J{row.Index}|6.25|"
            }));
            Assert.That(before.Except(after).Count(), Is.EqualTo(3));
            Assert.Throws<IOException>(() => book.Save(row, values, draft));
        }

        /// <summary>
        /// 无效形状参数和其他行的草稿不会写入源工作簿。
        /// </summary>
        [Test]
        public void RejectsInvalidOrForeignDraftBeforeWriting()
        {
            var book = LoadBook(copy: true);
            var row = book.Rows.Single(item => item.Key == "2");
            var other = book.Rows.Single(item => item.Key == "1");
            var bytes = File.ReadAllBytes(book.FilePath);
            var draft = row.Query.CreateDraft();
            draft.Set(0, ShapeField.Radius, "NaN");
            Assert.Throws<InvalidDataException>(() => book.Save(row, row.Values, draft));
            Assert.Throws<InvalidOperationException>(() => book.Save(other, other.Values, draft));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(bytes));
        }

        [Test]
        public void MergeShapeDraftPreservesOtherParametersAndRejectsChangedRuleStructure()
        {
            var book = LoadBook(copy: true);
            var row = book.Rows.Single(item => item.Key == "2");
            var draft = row.Query.CreateDraft();
            draft.Set(0, ShapeField.Radius, "6.25");
            using (var workbook = new ExcelPackage(new FileInfo(book.FilePath)))
            {
                workbook.Workbook.Worksheets[book.SheetName].Cells[row.Index, 9].Value = "ExplicitTarget";
                workbook.Save();
            }

            var plan = book.PrepareRowMerge(row, row.Values, draft);
            Assert.That(plan.Cells.Any(cell => cell.Conflict), Is.False);
            Assert.That(plan.Save(new MobaMappedWorkbook.MergeChoice[plan.Cells.Count]), Is.True);
            Assert.That(Snapshot(book.FilePath), Does.Contain($"目标查询!I{row.Index}|ExplicitTarget|"));
            Assert.That(Snapshot(book.FilePath), Does.Contain($"目标查询!J{row.Index}|6.25|"));

            using (var workbook = new ExcelPackage(new FileInfo(book.FilePath)))
            {
                workbook.Workbook.Worksheets[book.SheetName].Cells[row.Index + 1, 7].Value = null;
                workbook.Save();
            }
            var before = File.ReadAllBytes(book.FilePath);
            Assert.Throws<InvalidDataException>(() => book.PrepareRowMerge(row, row.Values, draft));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(before));
        }

        /// <summary>
        /// 样例预览区分来源排除、形状排除、排序截断，并复用查询引擎的选中顺序。
        /// </summary>
        [Test]
        public void PreviewUsesRuntimeRangeProviderRankingAndLimit()
        {
            var row = LoadBook().Rows.Single(item => item.Key == "50030201");
            var template = row.Query.Build(row.Key, row.Values[0], "1", row.Query.CreateDraft());
            var samples = new[]
            {
                new MobaTargetQueryPreview.Sample(1, "Caster", Vector2.zero, Team.Team1, UnitSubType.Hero),
                new MobaTargetQueryPreview.Sample(2, "Closest", new Vector2(0, 2), Team.Team2, UnitSubType.Hero),
                new MobaTargetQueryPreview.Sample(3, "Farther", new Vector2(0, 4), Team.Team2, UnitSubType.Hero),
                new MobaTargetQueryPreview.Sample(4, "Outside", new Vector2(4, 0), Team.Team2, UnitSubType.Hero),
                new MobaTargetQueryPreview.Sample(5, "Friendly", new Vector2(0, 1), Team.Team1, UnitSubType.Hero)
            };
            var result = MobaTargetQueryPreview.Run(template, samples, Vector2.up, Vector2.up, 0);
            Assert.That(result.Selected, Is.EqualTo(new[] { 2 }));
            Assert.That(result.Decisions[3].Decision, Is.EqualTo(SearchCandidateDecision.Eligible));
            Assert.That(result.Decisions[4], Is.EqualTo((SearchCandidateDecision.RuleRejected, 1)));
            Assert.That(result.Decisions.ContainsKey(5), Is.False);

            var turned = MobaTargetQueryPreview.Run(template, samples, Vector2.up, Vector2.right, 0);
            Assert.That(turned.Shapes.Single().Forward, Is.EqualTo(Vector2.right));
            Assert.That(turned.Selected, Is.EqualTo(new[] { 4 }));
        }

        /// <summary>
        /// 生产表各查询可按当前结构读取，并在隔离样例上执行，不依赖场景或发布副本。
        /// </summary>
        [Test]
        public void ProductionRowsExecuteOnIsolatedSamples()
        {
            var samples = new[]
            {
                new MobaTargetQueryPreview.Sample(1, "Caster", Vector2.zero, Team.Team1, UnitSubType.Hero),
                new MobaTargetQueryPreview.Sample(2, "Enemy", Vector2.up, Team.Team2, UnitSubType.Hero),
                new MobaTargetQueryPreview.Sample(3, "Object", Vector2.right, Team.Team2, UnitSubType.None, false)
            };
            foreach (var row in LoadBook().Rows)
                Assert.DoesNotThrow(() => MobaTargetQueryPreview.Run(
                    row.Query.Build(row.Key, row.Values[0], row.Values[1], row.Query.CreateDraft()),
                    samples, Vector2.up, Vector2.up, 2), $"查询 ID {row.Key}");
        }

        private static string[] Snapshot(string path)
        {
            using var workbook = new ExcelPackage(new FileInfo(path));
            return workbook.Workbook.Worksheets.Where(sheet => sheet.Dimension != null)
                .SelectMany(sheet => sheet.Cells[sheet.Dimension.Address].Where(cell => cell.Value != null || !string.IsNullOrEmpty(cell.Formula))
                    .Select(cell => FormattableString.Invariant($"{sheet.Name}!{cell.Address}|{cell.Value}|{cell.Formula}"))).ToArray();
        }

        private static MobaMappedWorkbook LoadBook(bool copy = false)
        {
            var root = MobaEditorRepository.FindContaining(MobaMappedWorkbook.MappingPath);
            Assert.That(root, Is.Not.Null.And.Not.Empty);
            var definition = MobaMappedWorkbook.LoadCatalog(root).Tables.Single(table => table.Id == TableId);
            var book = new MobaMappedWorkbook(root, definition);
            if (!copy) return book;
            var fixture = Path.Combine(root, "local", "Logs", "moba-target-query", "fixtures", Guid.NewGuid().ToString("N"));
            var bookPath = book.FilePath.Substring(root.Length + 1);
            foreach (var relative in new[] { MobaMappedWorkbook.MappingPath, "LubanConfig/Moba/Production/Datas/__tables__.xlsx", bookPath })
            {
                var path = Path.Combine(fixture, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.Copy(Path.Combine(root, relative), path);
            }
            return new MobaMappedWorkbook(fixture, definition);
        }
    }
}
