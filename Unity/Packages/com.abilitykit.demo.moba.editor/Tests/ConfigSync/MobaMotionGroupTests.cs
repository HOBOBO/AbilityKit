using System;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Core.Mathematics;
using NUnit.Framework;
using OfficeOpenXml;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaMotionGroupPreview;

namespace AbilityKit.Demo.Moba.ConfigSync.Tests
{
    /// <summary>
    /// 验证运动组草稿通过生产路径解析，且界面采样服从实际运动管线。
    /// </summary>
    public sealed class MobaMotionGroupTests
    {
        /// <summary>
        /// 压制关系在两个方向可查询；改默认方式不会删除已配置的压制边。
        /// </summary>
        [Test]
        public void RelationsKeepIncomingOutgoingAndDisabledByDefaultDistinct()
        {
            var book = LoadBook();
            var row = book.Rows.Single(item => item.Key == MotionGroups.Ability.ToString());
            var original = ReadGroups(book, null, null);
            Assert.That(Relations(original, MotionGroups.Ability), Does.Contain((MotionGroups.Locomotion, false, true)));
            Assert.That(Relations(original, MotionGroups.Locomotion), Does.Contain((MotionGroups.Ability, true, true)));

            var values = (string[])row.Values.Clone();
            values[Stacking] = ((int)MotionStacking.Additive).ToString();
            var draft = ReadGroups(book, row, values);
            Assert.That(Relations(draft, MotionGroups.Ability), Does.Contain((MotionGroups.Locomotion, false, false)));
            Assert.That(Relations(draft, MotionGroups.Locomotion), Does.Contain((MotionGroups.Ability, true, false)));

            values[Suppressed] = "";
            Assert.That(Relations(ReadGroups(book, row, values), MotionGroups.Locomotion).Any(edge => edge.OtherId == MotionGroups.Ability && edge.Incoming), Is.False);
        }

        /// <summary>
        /// 覆盖组暂停常规移动，移除压制后并行贡献发生在同一帧。
        /// </summary>
        [Test]
        public void PreviewShowsSuppressionAndResumption()
        {
            var book = LoadBook();
            var row = book.Rows.Single(item => item.Key == MotionGroups.Ability.ToString());
            var values = (string[])row.Values.Clone();
            var configured = Run(ReadGroups(book, row, values), MotionGroups.Ability, MotionGroups.Locomotion, new Vec3(4, 0, 0), 1f, null);
            Assert.That(configured[15].Position.X, Is.EqualTo(2f).Within(0.001f));
            Assert.That(configured[15].Position.Z, Is.Zero);
            Assert.That(configured[15].Other, Is.EqualTo(SourceState.Paused));
            Assert.That(configured[45].Position.Z, Is.EqualTo(1f).Within(0.001f));
            Assert.That(configured[45].Other, Is.EqualTo(SourceState.Moving));

            values[Suppressed] = "";
            var edited = Run(ReadGroups(book, row, values), MotionGroups.Ability, MotionGroups.Locomotion, new Vec3(4, 0, 0), 1f, null);
            Assert.That(edited[15].Position.X, Is.EqualTo(2f).Within(0.001f));
            Assert.That(edited[15].Position.Z, Is.EqualTo(1f).Within(0.001f));
        }

        /// <summary>
        /// 同组择优使用源优先级；改成叠加模式后两个来源均推进。
        /// </summary>
        [Test]
        public void PreviewUsesSameGroupPriorityAndStacking()
        {
            var book = LoadBook();
            var row = book.Rows.Single(item => item.Key == MotionGroups.Ability.ToString());
            var values = (string[])row.Values.Clone();
            values[Priority] = "30";
            var configured = Run(ReadGroups(book, row, values), MotionGroups.Ability, MotionGroups.Ability, new Vec3(4, 0, 0), 1f, 20);
            Assert.That(configured[15].Selected, Is.EqualTo(SourceState.Moving));
            Assert.That(configured[15].Other, Is.EqualTo(SourceState.Paused));

            values[Stacking] = ((int)MotionStacking.Additive).ToString();
            var edited = Run(ReadGroups(book, row, values), MotionGroups.Ability, MotionGroups.Ability, new Vec3(4, 0, 0), 1f, 20);
            Assert.That(edited[15].Other, Is.EqualTo(SourceState.Moving));
            Assert.That(edited[15].Position.Z, Is.EqualTo(1f).Within(0.001f));
        }

        /// <summary>
        /// 只写入选中行的获准单元格，不改程序键或其他共享工作表。
        /// </summary>
        [Test]
        public void SavePreservesSharedWorkbookAndRejectsStaleDraft()
        {
            var book = LoadBook(copy: true);
            var row = book.Rows.Single(item => item.Key == MotionGroups.Ability.ToString());
            var values = (string[])row.Values.Clone();
            values[Priority] = "16";
            values[Key] = "must-not-write";
            values[Suppressed] = "1, 4";
            var before = Snapshot(book.FilePath);
            book.Save(row, values);
            var after = Snapshot(book.FilePath);
            Assert.That(after.Except(before), Is.EquivalentTo(new[] { $"运动组!C{row.Index}|16|", $"运动组!G{row.Index}|1,4|" }));
            Assert.That(before.Except(after).Count(), Is.EqualTo(2));
            Assert.Throws<IOException>(() => book.Save(row, values));
        }

        /// <summary>
        /// 自压制、重复组、未知组和未知叠加方式不会写回源表。
        /// </summary>
        [Test]
        public void InvalidMotionDraftDoesNotWrite()
        {
            var book = LoadBook(copy: true);
            var row = book.Rows.Single(item => item.Key == MotionGroups.Ability.ToString());
            var bytes = File.ReadAllBytes(book.FilePath);
            foreach (var invalid in new[] { "2", "1,1", "999999" })
            {
                var values = (string[])row.Values.Clone();
                values[Suppressed] = invalid;
                Assert.Throws<InvalidDataException>(() => book.Save(row, values));
            }
            var stacking = (string[])row.Values.Clone();
            stacking[Stacking] = "999";
            Assert.Throws<InvalidDataException>(() => book.Save(row, stacking));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(bytes));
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
            var table = MobaMappedWorkbook.LoadCatalog(root).Tables.Single(definition => definition.Id == TableId);
            var book = new MobaMappedWorkbook(root, table);
            if (!copy) return book;
            var fixture = Path.Combine(root, "local", "Logs", "moba-motion-group", "fixtures", Guid.NewGuid().ToString("N"));
            foreach (var relative in new[] { MobaMappedWorkbook.MappingPath, "LubanConfig/Moba/Production/Datas/__tables__.xlsx",
                         book.FilePath.Substring(root.Length + 1) })
            {
                var path = Path.Combine(fixture, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.Copy(Path.Combine(root, relative), path);
            }
            return new MobaMappedWorkbook(fixture, table);
        }
    }
}
