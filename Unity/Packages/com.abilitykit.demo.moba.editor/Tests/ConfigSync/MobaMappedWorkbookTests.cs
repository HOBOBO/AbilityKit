using System;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Game.Editor;
using NUnit.Framework;
using OfficeOpenXml;
using UnityEngine;
using MergeChoice = AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaMappedWorkbook.MergeChoice;

namespace AbilityKit.Demo.Moba.ConfigSync.Tests
{
    /// <summary>
    /// 在隔离工作簿上验证生产映射、最小写入及过期草稿保护。
    /// </summary>
    public sealed class MobaMappedWorkbookTests
    {
        /// <summary>
        /// 只展示与已保存工作簿一致的证据，过期和缺失不等价于没有引用。
        /// </summary>
        [Test]
        public void ImpactDistinguishesCurrentStaleAndMissingEvidence()
        {
            var root = CopyWorkbooks();
            var book = Load(root, MobaHudWorkbook.BuffTable);
            Assert.That(MobaWorkbookImpact.Read(root).IsCurrent, Is.False);
            var directory = Path.Combine(root, "local/Logs/moba-publication-preview/preview-first");
            Directory.CreateDirectory(directory);
            var page = Path.Combine(directory, "index.html");
            File.WriteAllText(page, "test report");
            File.WriteAllText(Path.Combine(directory, "workbook-impact.json"), "{\"schema\":1,\"inputs\":[" +
                $"{{\"path\":\"{book.RelativeWorkbookPath}\",\"sha256\":\"{book.WorkbookDigestHex.ToLowerInvariant()}\"}}]," +
                "\"uses\":[{\"table\":\"search_query_templates\",\"id\":5,\"ownerId\":9}],\"unresolvedMotion\":[]," +
                "\"versions\":{\"search_query_templates\":{\"publishedIds\":[5,6],\"changedIds\":[5]}}}");
            var current = MobaWorkbookImpact.Read(root);
            Assert.That(current.IsCurrent, Is.True);
            Assert.That(current.MatchesWorkbook(book.RelativeWorkbookPath, book.WorkbookDigestHex), Is.True);
            Assert.That(current.MatchesWorkbook(book.RelativeWorkbookPath, "bad digest"), Is.False);
            Assert.That(current.Uses("search_query_templates", 5).Single().OwnerId, Is.EqualTo(9));
            Assert.That(current.PublishedStatus("search_query_templates", 5), Does.Contain("有差异"));
            Assert.That(current.PublishedStatus("search_query_templates", 6), Does.Contain("一致"));
            Assert.That(current.PublishedStatus("search_query_templates", 7), Does.Contain("没有"));

            File.AppendAllText(book.FilePath, "external edit");
            Assert.That(MobaWorkbookImpact.Read(root).Status, Does.Contain("已过期"));
            Assert.That(MobaWorkbookImpact.Read(root).Uses("search_query_templates", 5), Is.Empty);
            var latest = Path.Combine(Path.GetDirectoryName(directory), "preview-failed");
            Directory.CreateDirectory(latest);
            var failedPage = Path.Combine(latest, "index.html");
            File.WriteAllText(failedPage, "blocked");
            File.SetLastWriteTimeUtc(failedPage, File.GetLastWriteTimeUtc(page).AddSeconds(2));
            Assert.That(MobaWorkbookImpact.Read(root).Page, Is.EqualTo(failedPage));
            Assert.That(MobaWorkbookImpact.Read(root).Status, Does.Contain("未生成"));
        }

        /// <summary>
        /// 所有搜索词均须命中，但可分别命中主键或不同字段，且不区分大小写。
        /// </summary>
        [Test]
        public void SearchMatchesTermsAcrossKeyAndFields()
        {
            var row = new MobaMappedWorkbook.Row { Key = "1042", Values = new[] { "移速加成", "ui/battle/buff_speed", null } };
            Assert.That(MobaMappedWorkbookWindow.Matches(row, new[] { "1042", "移速", "BUFF_SPEED" }), Is.True);
            Assert.That(MobaMappedWorkbookWindow.Matches(row, new[] { "1042", "眩晕" }), Is.False);
            Assert.That(MobaMappedWorkbookWindow.Matches(row, Array.Empty<string>()), Is.True);
        }

        /// <summary>
        /// 生产表差异只展示获准写入的字段，未修改字段及只读字段不计入。
        /// </summary>
        [Test]
        public void ShowsOnlyEditableScalarChanges()
        {
            var root = MobaEditorRepository.FindContaining(MobaMappedWorkbook.MappingPath);
            var table = MobaMappedWorkbook.LoadCatalog(root).Tables.Single(item => item.Id == "buff_hud_templates");
            var row = new MobaMappedWorkbook(root, table).Rows.First();
            var draft = (string[])row.Values.Clone();
            Assert.That(MobaMappedWorkbookWindow.Changes(table, row, draft, null), Is.Empty);

            var readOnly = Array.FindIndex(table.Fields, field => !field.Editable);
            draft[readOnly] = "不应写入";
            draft[0] = "新显示名";
            var change = MobaMappedWorkbookWindow.Changes(table, row, draft, null).Single();
            Assert.That(change, Is.EqualTo((table.Fields[0].Label, row.Values[0], draft[0])));
        }

        /// <summary>
        /// 注册表为两个稳定表标识解析中文文件名与既有工作表，保存只改变指定行的授权字段。
        /// </summary>
        [Test]
        public void ResolvesRegistryAndSavesOnlyEditableCells()
        {
            var root = CopyWorkbooks();
            var tables = MobaMappedWorkbook.LoadCatalog(root).Tables;
            var tags = new MobaMappedWorkbook(root, tables.Single(table => table.Id == "tag_hud_presentations"));
            Assert.That(Path.GetFileName(tags.FilePath), Is.EqualTo("J-标签状态表现表.xlsx"));
            Assert.That(tags.KeyColumn, Is.EqualTo("DefinitionId"));
            Assert.That(tags.Rows, Is.Not.Empty);

            var table = tables.Single(definition => definition.Id == "buff_hud_templates");
            var buffs = new MobaMappedWorkbook(root, table);
            Assert.That(Path.GetFileName(buffs.FilePath), Is.EqualTo("J-状态效果栏表.xlsx"));
            Assert.That(buffs.SheetName, Is.EqualTo("BuffHud"));

            var original = buffs.Rows.First();
            var draft = (string[])original.Values.Clone();
            draft[0] = "测试状态";
            draft[2] = MobaMappedWorkbook.ParseBool(draft[2]) ? "0" : "1";
            draft[3] = MobaMappedWorkbook.ParseBool(draft[3]) ? "0" : "1";
            buffs.Save(original, draft);

            var updated = new MobaMappedWorkbook(root, table);
            Assert.That(updated.Rows.Select(row => row.Key), Is.EqualTo(buffs.Rows.Select(row => row.Key)));
            Assert.That(updated.Rows[0].Values[0], Is.EqualTo("测试状态"));
            Assert.That(updated.Rows[0].Values[2], Is.EqualTo(draft[2]));
            Assert.That(updated.Rows[0].Values[3], Is.EqualTo(original.Values[3]));
            Assert.That(updated.Rows[0].Values[4], Is.EqualTo(original.Values[4]));
            Assert.That(updated.Rows.Skip(1).SelectMany(row => row.Values), Is.EqualTo(buffs.Rows.Skip(1).SelectMany(row => row.Values)));
        }

        /// <summary>
        /// 工作簿在读取后发生变化时拒绝保存，不回写过期草稿。
        /// </summary>
        [Test]
        public void SaveRejectsAChangedWorkbook()
        {
            var root = CopyWorkbooks();
            var table = MobaMappedWorkbook.LoadCatalog(root).Tables.First();
            var outdated = new MobaMappedWorkbook(root, table);
            var writer = new MobaMappedWorkbook(root, table);
            var row = writer.Rows.First();
            var draft = (string[])row.Values.Clone();
            draft[0] = "另一个编辑器已保存";
            writer.Save(row, draft);

            draft[0] = "过期草稿";
            Assert.Throws<IOException>(() => outdated.Save(outdated.Rows.First(), draft));
            var reloaded = new MobaMappedWorkbook(root, table);
            Assert.That(reloaded.Rows[0].Values[0], Is.EqualTo("另一个编辑器已保存"));
        }

        [Test]
        public void RowMergeRetainsOtherEditorsChangesAndFindsMovedRowByKey()
        {
            var root = CopyWorkbooks();
            var table = MobaMappedWorkbook.LoadCatalog(root).Tables.First();
            var book = new MobaMappedWorkbook(root, table);
            var row = book.Rows.First();
            var draft = (string[])row.Values.Clone();
            draft[0] = "本地名称";
            var writer = new MobaMappedWorkbook(root, table);
            var other = (string[])writer.Rows.First().Values.Clone();
            other[1] = "磁盘短名";
            writer.Save(writer.Rows.First(), other);
            using (var workbook = new ExcelPackage(new FileInfo(book.FilePath)))
            {
                workbook.Workbook.Worksheets[book.SheetName].InsertRow(row.Index, 1);
                workbook.Save();
            }

            Assert.That(book.HasWorkbookChanged(), Is.True);
            var plan = book.PrepareRowMerge(row, draft, null);
            Assert.That(plan.Cells.Count, Is.EqualTo(2));
            Assert.That(plan.Cells.Any(cell => cell.Conflict), Is.False);
            Assert.That(plan.Save(new MergeChoice[plan.Cells.Count]), Is.True);
            var saved = new MobaMappedWorkbook(root, table).Rows.Single(item => item.Key == row.Key);
            Assert.That(saved.Index, Is.EqualTo(row.Index + 1));
            Assert.That(saved.Values.Take(2), Is.EqualTo(new[] { "本地名称", "磁盘短名" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RowMergeRequiresChoiceAndPreservesBytesWhenTakingDisk(bool takeDraft)
        {
            var root = CopyWorkbooks();
            var table = MobaMappedWorkbook.LoadCatalog(root).Tables.First();
            var book = new MobaMappedWorkbook(root, table);
            var draft = (string[])book.Rows.First().Values.Clone();
            draft[0] = "我的版本";
            var writer = new MobaMappedWorkbook(root, table);
            var other = (string[])writer.Rows.First().Values.Clone();
            other[0] = "磁盘版本";
            writer.Save(writer.Rows.First(), other);
            var plan = book.PrepareRowMerge(book.Rows.First(), draft, null);
            var before = File.ReadAllBytes(book.FilePath);

            Assert.That(plan.Cells.Single().Conflict, Is.True);
            Assert.Throws<InvalidOperationException>(() => plan.Save(new[] { MergeChoice.None }));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(before));
            Assert.That(plan.Save(new[] { takeDraft ? MergeChoice.Draft : MergeChoice.Disk }), Is.EqualTo(takeDraft));
            Assert.That(new MobaMappedWorkbook(root, table).Rows.First().Values[0], Is.EqualTo(takeDraft ? draft[0] : other[0]));
            if (!takeDraft) Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(before));
        }

        [Test]
        public void RowMergeRejectsSecondExternalChangeAndCanCompareAgainWithoutDroppingDraft()
        {
            var root = CopyWorkbooks();
            var table = MobaMappedWorkbook.LoadCatalog(root).Tables.First();
            var book = new MobaMappedWorkbook(root, table);
            var row = book.Rows.First();
            var draft = (string[])row.Values.Clone();
            draft[0] = "保留我的草稿";
            var stale = book.PrepareRowMerge(row, draft, null);
            var writer = new MobaMappedWorkbook(root, table);
            var other = (string[])writer.Rows.First().Values.Clone();
            other[1] = "确认期间再次修改";
            writer.Save(writer.Rows.First(), other);
            var before = File.ReadAllBytes(book.FilePath);

            Assert.Throws<IOException>(() => stale.Save(new MergeChoice[stale.Cells.Count]));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(before));
            var fresh = book.PrepareRowMerge(row, draft, null);
            Assert.That(fresh.Save(new MergeChoice[fresh.Cells.Count]), Is.True);
            Assert.That(new MobaMappedWorkbook(root, table).Rows.First().Values.Take(2),
                Is.EqualTo(new[] { draft[0], other[1] }));
        }

        [Test]
        public void RowMergeRefusesToRecreateARowDeletedOnDisk()
        {
            var root = CopyWorkbooks();
            var book = new MobaMappedWorkbook(root, MobaMappedWorkbook.LoadCatalog(root).Tables.First());
            var row = book.Rows.First();
            var draft = (string[])row.Values.Clone();
            draft[0] = "不应重建";
            using (var workbook = new ExcelPackage(new FileInfo(book.FilePath)))
            {
                workbook.Workbook.Worksheets[book.SheetName].DeleteRow(row.Index, 1);
                workbook.Save();
            }
            var before = File.ReadAllBytes(book.FilePath);
            Assert.Throws<InvalidDataException>(() => book.PrepareRowMerge(row, draft, null));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(before));
        }

        /// <summary>
        /// 资源选择可往返现有 Sprite，写回的 Excel 值只有资源键；显式清除后为空。
        /// </summary>
        [Test]
        public void SpriteFieldRoundTripsRuntimeKeyAndClearsExplicitly()
        {
            const string key = "ui/battle/buff_speed";
            var asset = Resources.Load<Sprite>(key);
            Assert.That(asset, Is.Not.Null);
            var assetType = MobaWorkbookResourceField.GetAssetType("resourcesSprite");
            Assert.That(assetType, Is.EqualTo(typeof(Sprite)));
            Assert.That(MobaWorkbookResourceField.TryGetKey(asset, assetType, out var selectedKey, out var error), Is.True, error);
            Assert.That(selectedKey, Is.EqualTo(key));
            Assert.That(MobaWorkbookResourceField.Resolve(selectedKey, assetType), Is.EqualTo(asset));

            var root = CopyWorkbooks();
            var table = MobaMappedWorkbook.LoadCatalog(root).Tables.Single(item => item.Id == "buff_hud_templates");
            var book = new MobaMappedWorkbook(root, table);
            var icon = Array.FindIndex(table.Fields, field => field.Column == "IconResource");
            var row = book.Rows.First(item => item.Values[icon] == string.Empty);
            var rowKey = row.Key;
            var draft = (string[])row.Values.Clone();
            draft[icon] = selectedKey;
            book.Save(row, draft);

            book = new MobaMappedWorkbook(root, table);
            row = book.Rows.Single(item => item.Key == rowKey);
            Assert.That(row.Values[icon], Is.EqualTo(key));
            draft[icon] = string.Empty;
            book.Save(row, draft);
            Assert.That(new MobaMappedWorkbook(root, table).Rows.Single(item => item.Key == rowKey).Values[icon], Is.Empty);
        }

        /// <summary>
        /// 缺失资源的旧键可原样保留；新选中的无效键不会覆盖工作簿。
        /// </summary>
        [Test]
        public void MissingResourceIsPreservedAndInvalidReplacementRejected()
        {
            const string missing = "ui/battle/__missing_mapped_sprite__";
            var root = CopyWorkbooks();
            var table = MobaMappedWorkbook.LoadCatalog(root).Tables.Single(item => item.Id == "buff_hud_templates");
            var book = new MobaMappedWorkbook(root, table);
            var row = book.Rows.First();
            var icon = Array.FindIndex(table.Fields, field => field.Column == "IconResource");
            using (var workbook = new ExcelPackage(new FileInfo(book.FilePath)))
            {
                var sheet = workbook.Workbook.Worksheets[book.SheetName];
                var column = Enumerable.Range(1, sheet.Dimension.End.Column).Single(index => sheet.Cells[1, index].Text == "IconResource");
                sheet.Cells[row.Index, column].Value = missing;
                workbook.Save();
            }

            book = new MobaMappedWorkbook(root, table);
            row = book.Rows.First();
            Assert.That(MobaWorkbookResourceField.Resolve(row.Values[icon], typeof(Sprite)), Is.Null);
            var draft = (string[])row.Values.Clone();
            draft[0] = "只改名称";
            book.Save(row, draft);
            book = new MobaMappedWorkbook(root, table);
            row = book.Rows.First();
            Assert.That(row.Values[0], Is.EqualTo(draft[0]));
            Assert.That(row.Values[icon], Is.EqualTo(missing));

            var before = File.ReadAllBytes(book.FilePath);
            draft[icon] = missing + "_new";
            Assert.Throws<InvalidDataException>(() => book.Save(row, draft));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(before));
        }

        /// <summary>
        /// 临时 Sprite 或类型不匹配的对象不能转换为工作簿资源键。
        /// </summary>
        [Test]
        public void ResourceFieldRejectsNonPersistentAndWrongTypeObjects()
        {
            var texture = new Texture2D(2, 2);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero);
            try
            {
                Assert.That(MobaWorkbookResourceField.TryGetKey(sprite, typeof(Sprite), out _, out _), Is.False);
                var persistent = Resources.Load<Sprite>("ui/battle/buff_speed");
                Assert.That(persistent, Is.Not.Null);
                Assert.That(MobaWorkbookResourceField.TryGetKey(persistent, typeof(GameObject), out _, out _), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sprite);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        /// 校验 Buff 短标签和标签文字的回退，与空名称、未启用通道及旧无效图标的诊断区分一致。
        /// </summary>
        [Test]
        public void HudProjectionExplainsFallbacksAndFieldIssues()
        {
            var root = CopyWorkbooks();
            var buffs = Load(root, MobaHudWorkbook.BuffTable);
            var original = (string[])buffs.Rows[0].Values.Clone();
            Set(buffs, original, "Name", "移速提升");
            Set(buffs, original, "ShortName", "");
            Set(buffs, original, "IconResource", "missing");
            var draft = (string[])original.Clone();
            Assert.That(MobaHudWorkbook.BuffLabel(buffs.Definition, draft), Is.EqualTo(("移速提升", "名称")));
            Assert.That(MobaHudWorkbook.Issues(buffs.Definition, original, draft, _ => false),
                Has.Some.Matches<(string Column, string Message, bool Blocking)>(issue => issue.Column == "IconResource" && !issue.Blocking));
            Set(buffs, draft, "Name", " ");
            Set(buffs, draft, "IconResource", "new_missing");
            Assert.That(MobaHudWorkbook.Issues(buffs.Definition, original, draft, _ => false).Where(issue => issue.Blocking)
                .Select(issue => issue.Column), Is.EquivalentTo(new[] { "Name", "IconResource" }));

            var tags = Load(root, MobaHudWorkbook.TagTable);
            var tag = (string[])tags.Rows[0].Values.Clone();
            Set(tags, tag, "DisplayName", "");
            Set(tags, tag, "LocalizationKey", "tag.test");
            Set(tags, tag, "ChannelMask", "5");
            Set(tags, tag, "HeadText", "定身");
            Assert.That(MobaHudWorkbook.TagLabel(tags.Definition, tag, false), Is.EqualTo(("tag.test", "本地化键原文")));
            Assert.That(MobaHudWorkbook.TagLabel(tags.Definition, tag, true), Is.EqualTo(("定身", "头顶文字")));
            Assert.That(MobaHudWorkbook.Channels(tags.Definition, tag), Is.EqualTo(MobaHudWorkbook.Channel.Hud | MobaHudWorkbook.Channel.Vfx));
            Assert.That(MobaHudWorkbook.Issues(tags.Definition, tag, tag),
                Has.Some.Matches<(string Column, string Message, bool Blocking)>(issue => issue.Column == "HeadText" && !issue.Blocking));
            Set(tags, tag, "LocalizationKey", "");
            Assert.That(MobaHudWorkbook.Issues(tags.Definition, tag, tag).Where(issue => issue.Blocking).Select(issue => issue.Column),
                Is.EqualTo(new[] { "DisplayName" }));
        }

        /// <summary>
        /// 两张表现表均只改勾选行的授权开关，符合目标的行不写，重复预览不会重写文件。
        /// </summary>
        [TestCase(MobaHudWorkbook.BuffTable, "ShowCountdown")]
        [TestCase(MobaHudWorkbook.TagTable, "Visible")]
        public void HudBatchChangesOnlySelectedSwitchCells(string tableId, string column)
        {
            var root = CopyWorkbooks();
            var book = Load(root, tableId);
            Edit(book, (sheet, find) =>
            {
                for (var index = 0; index < 4; index++)
                    sheet.Cells[book.Rows[index].Index, find(column)].Value = index == 2 ? 1 : 0;
            });
            book = Load(root, tableId);
            var keys = book.Rows.Take(3).Select(row => row.Key).ToArray();
            var before = Snapshot(book.FilePath);
            var plan = book.PrepareHudBatch(keys, true);
            Assert.That(plan.Entries.Select(entry => entry.Before), Is.EqualTo(new bool?[] { false, false, true }));
            Assert.That(plan.Entries.All(entry => entry.Error == null), Is.True, string.Join("; ", plan.Entries.Select(entry => entry.Error)));
            book.SaveHudBatch(plan);

            var after = Snapshot(book.FilePath);
            Assert.That(after.Except(before).Count(), Is.EqualTo(2));
            Assert.That(before.Except(after).Count(), Is.EqualTo(2));
            var changed = Load(root, tableId);
            Assert.That(changed.Rows.Take(4).Select(row => row.Values[changed.HudBatchIndex]), Is.EqualTo(new[] { "1", "1", "1", "0" }));
            Assert.Throws<InvalidOperationException>(() => changed.SaveHudBatch(plan));
            var bytes = File.ReadAllBytes(changed.FilePath);
            changed.SaveHudBatch(changed.PrepareHudBatch(keys, true));
            Assert.That(File.ReadAllBytes(changed.FilePath), Is.EqualTo(bytes));
        }

        /// <summary>
        /// 单条公式或源文件并发修改均阻断整批，其他已勾选的合法行不会先写入。
        /// </summary>
        [Test]
        public void HudBatchRejectsProtectedCellAndStaleSnapshotWithoutPartialWrite()
        {
            var root = CopyWorkbooks();
            var book = Load(root, MobaHudWorkbook.BuffTable);
            var keys = book.Rows.Take(2).Select(row => row.Key).ToArray();
            Edit(book, (sheet, find) =>
            {
                sheet.Cells[book.Rows[0].Index, find("ShowCountdown")].Value = 0;
                sheet.Cells[book.Rows[1].Index, find("ShowCountdown")].Formula = "0";
            });
            book = Load(root, MobaHudWorkbook.BuffTable);
            var plan = book.PrepareHudBatch(keys, true);
            Assert.That(plan.Entries[0].Error, Is.Null);
            Assert.That(plan.Entries[1].Error, Does.Contain("公式"));
            var before = File.ReadAllBytes(book.FilePath);
            Assert.Throws<InvalidDataException>(() => book.SaveHudBatch(plan));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(before));

            plan = book.PrepareHudBatch(keys.Take(1), true);
            Edit(book, (sheet, find) => sheet.Cells[book.Rows[0].Index, find("Name")].Value = "外部更改");
            before = File.ReadAllBytes(book.FilePath);
            Assert.Throws<IOException>(() => book.SaveHudBatch(plan));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(before));
        }

        private static MobaMappedWorkbook Load(string root, string tableId) => new MobaMappedWorkbook(root,
            MobaMappedWorkbook.LoadCatalog(root).Tables.Single(table => table.Id == tableId));

        /// <summary>
        /// 已声明的字段共用入口和写入约束，手填失败不改动工作簿。
        /// </summary>
        [TestCase("passive_skills", "10020000", "TriggerIds", "10020311", "OwnerBound")]
        [TestCase("projectiles", "32040101", "OnHitEffectId", "10020312", "Global")]
        [TestCase("projectiles", "32040101", "OnHitEffectId", "30040211,10020311", "填 0")]
        [TestCase("projectiles", "32040101", "OnHitEffectId", "-1", "正整数")]
        [TestCase("projectiles", "32040101", "OnSpawnTriggerIds", "10020312", "Global")]
        [TestCase("aoes", "42050201", "OnDelayTriggerIds", "10020312", "Global")]
        [TestCase("aoes", "42050201", "OnDelayTriggerIds", "0", "正整数")]
        public void TriggerReferenceSave_RejectsInvalidDraftWithoutWritingExcel(string table, string key, string column,
            string value, string reason)
        {
            var book = Load(CopyWorkbooks(), table);
            var row = book.Rows.Single(candidate => candidate.Key == key);
            var draft = (string[])row.Values.Clone();
            Set(book, draft, column, value);
            var original = File.ReadAllBytes(book.FilePath);

            var error = Assert.Throws<InvalidDataException>(() => book.Save(row, draft));

            Assert.That(error.Message, Does.Contain(key).And.Contain(column).And.Contain(reason));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(original));
        }

        /// <summary>
        /// 正确的订阅和直调可以保存，单值和列表保留各自的清空方式。
        /// </summary>
        [TestCase("passive_skills", "10020000", "TriggerIds", "10020312")]
        [TestCase("projectiles", "32040101", "OnHitEffectId", "0")]
        [TestCase("projectiles", "32040101", "OnHitEffectId", "900001")]
        [TestCase("aoes", "42050201", "OnDelayTriggerIds", "10020311")]
        [TestCase("aoes", "42050201", "OnDelayTriggerIds", "")]
        public void TriggerReferenceSave_AllowsMatchingBindingsAndClearing(string table, string key, string column, string value)
        {
            var root = CopyWorkbooks();
            var book = Load(root, table);
            var row = book.Rows.Single(candidate => candidate.Key == key);
            var draft = (string[])row.Values.Clone();
            Set(book, draft, column, value);
            Assert.That(draft, Is.Not.EqualTo(row.Values));

            book.Save(row, draft);

            Assert.That(Load(root, table).Rows.Single(candidate => candidate.Key == key).Values, Is.EqualTo(draft));
        }

        /// <summary>
        /// 手填不能绕过入口约束；拒绝的字段不得写入源表。
        /// </summary>
        [TestCase("TriggerIds", "10020311", "OwnerBound")]
        [TestCase("OnAddEffects", "10020312", "Global")]
        [TestCase("OnRemoveEffects", "10020312", "Global")]
        [TestCase("OnIntervalEffects", "10020312", "Global")]
        [TestCase("TriggerIds", "0", "正整数")]
        [TestCase("TriggerIds", "10020312,10020312", "重复引用")]
        public void BuffTriggerSave_RejectsInvalidDraftWithoutWritingExcel(string column, string value, string reason)
        {
            var book = Load(CopyWorkbooks(), "buffs");
            var row = book.Rows.Single(candidate => candidate.Key == "10020301");
            var draft = (string[])row.Values.Clone();
            Set(book, draft, column, value);
            var original = File.ReadAllBytes(book.FilePath);

            var error = Assert.Throws<InvalidDataException>(() => book.Save(row, draft));
            Assert.That(error.Message, Does.Contain(column).And.Contain(value.Split(',')[0]).And.Contain(reason));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(original));
        }

        /// <summary>
        /// 已发布的同类规则可写入；带事件的 Global 及未发布的 ID 不阻塞源表编辑。
        /// </summary>
        [Test]
        public void BuffTriggerSave_AllowsMatchingBindingsAndUnpublishedId()
        {
            var root = CopyWorkbooks();
            var book = Load(root, "buffs");
            var row = book.Rows.Single(candidate => candidate.Key == "10020301");
            var draft = (string[])row.Values.Clone();
            Set(book, draft, "TriggerIds", "30040001");
            Set(book, draft, "OnAddEffects", "30040021");
            Set(book, draft, "OnRemoveEffects", "900001");
            Set(book, draft, "OnIntervalEffects", "2147483647");

            book.Save(row, draft);

            Assert.That(Load(root, "buffs").Rows.Single(candidate => candidate.Key == row.Key).Values, Is.EqualTo(draft));
        }

        /// <summary>
        /// 合并只校验真正写入的值，不将保留磁盘旧值视为重新录入。
        /// </summary>
        [Test]
        public void BuffTriggerMerge_RejectsSwappedDraftButCanKeepDiskAndWriteOtherChanges()
        {
            var root = CopyWorkbooks();
            var book = Load(root, "buffs");
            var row = book.Rows.Single(candidate => candidate.Key == "10020301");
            var draft = (string[])row.Values.Clone();
            Set(book, draft, "OnIntervalEffects", "10020312");
            Set(book, draft, "OnAddEffects", "30040021");
            Edit(book, (sheet, column) => sheet.Cells[row.Index, column("OnIntervalEffects")].Value = "30040001");
            var disk = File.ReadAllBytes(book.FilePath);
            var plan = book.PrepareRowMerge(row, draft, null);
            Assert.That(plan.Cells.Count(cell => cell.Conflict), Is.EqualTo(1));
            var choices = plan.Cells.Select(cell => cell.Conflict ? MergeChoice.Draft : MergeChoice.None).ToArray();

            var error = Assert.Throws<InvalidDataException>(() => plan.Save(choices));
            Assert.That(error.Message, Does.Contain("OnIntervalEffects").And.Contain("10020312"));
            Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(disk));

            choices = plan.Cells.Select(cell => cell.Conflict ? MergeChoice.Disk : MergeChoice.None).ToArray();
            Assert.That(plan.Save(choices), Is.True);
            Set(book, draft, "OnIntervalEffects", "30040001");
            Assert.That(Load(root, "buffs").Rows.Single(candidate => candidate.Key == row.Key).Values, Is.EqualTo(draft));
        }

        [TestCase("passive_skills", "被动技能", new[] { "TriggerIds" })]
        [TestCase("buffs", "Buff", new[] { "TriggerIds", "OnAddEffects", "OnRemoveEffects", "OnIntervalEffects" })]
        [TestCase("projectiles", "投射物", new[] { "OnSpawnTriggerIds", "OnHitEffectId", "OnArrivalTriggerIds", "OnExitTriggerIds" })]
        [TestCase("aoes", "区域", new[] { "OnDelayTriggerIds", "OnEnterTriggerIds", "OnCrossTriggerIds", "OnExitTriggerIds", "OnIntervalTriggerIds" })]
        public void TriggerReferenceFields_MatchProductionWorkbook(string tableId, string sheet, string[] columns)
        {
            var root = MobaEditorRepository.FindContaining(MobaMappedWorkbook.MappingPath);
            Assert.That(root, Is.Not.Null);
            var book = Load(root, tableId);
            Assert.That(book.SheetName, Is.EqualTo(sheet));
            Assert.That(book.Rows, Is.Not.Empty);
            var editable = book.Definition.Fields.Where(field => field.Editable).ToArray();
            Assert.That(editable.Select(field => field.Column), Is.EqualTo(columns));
            foreach (var field in editable)
            {
                var binding = MobaTableTriggerReferences.EditableField(tableId, field.Column);
                Assert.That(binding.HasValue, Is.True, field.Column);
                Assert.That(binding.Value.Replace, Is.EqualTo(field.Column == "OnHitEffectId"), field.Column);
                Assert.That(field.Type, Is.EqualTo(binding.Value.Replace ? "int" : MobaMappedWorkbook.IntegerListType), field.Column);
            }
        }

        [TestCase("projectiles", "32040101", "OnHitEffectId", "30040211", 30050212, "30050212")]
        [TestCase("aoes", "42050201", "OnDelayTriggerIds", "30050212", 30040211, "30050212,30040211")]
        public void StageReferenceChoice_ChangesOnlyTheProductionRowDraft(string tableId, string key, string column,
            string original, int selectedId, string expected)
        {
            var root = MobaEditorRepository.FindContaining(MobaMappedWorkbook.MappingPath);
            Assert.That(root, Is.Not.Null);
            var book = Load(root, tableId);
            var row = book.Rows.Single(candidate => candidate.Key == key);
            var draft = (string[])row.Values.Clone();
            var index = MobaHudWorkbook.FieldIndex(book.Definition, column);
            Assert.That(row.ProtectedCells[index], Is.False);
            Assert.That(draft[index], Is.EqualTo(original));

            var binding = MobaTableTriggerReferences.EditableField(tableId, column).Value;
            Assert.That(MobaWorkbookTriggerPicker.TryApply(binding, draft[index], selectedId, out draft[index]), Is.True);
            Assert.That(draft[index], Is.EqualTo(expected));
            Assert.That(MobaWorkbookTriggerPicker.TryApply(binding, draft[index], selectedId, out var duplicate), Is.False);
            Assert.That(duplicate, Is.EqualTo(expected));
            Assert.That(row.Values[index], Is.EqualTo(original));
            Assert.That(Load(root, tableId).Rows.Single(candidate => candidate.Key == key).Values[index], Is.EqualTo(original));
        }

        private static void Set(MobaMappedWorkbook book, string[] values, string column, string value) =>
            values[MobaHudWorkbook.FieldIndex(book.Definition, column)] = value;

        private static void Edit(MobaMappedWorkbook book, Action<ExcelWorksheet, Func<string, int>> change)
        {
            using var workbook = new ExcelPackage(new FileInfo(book.FilePath));
            var sheet = workbook.Workbook.Worksheets[book.SheetName];
            change(sheet, column => Enumerable.Range(1, sheet.Dimension.End.Column).Single(index => sheet.Cells[1, index].Text == column));
            workbook.Save();
        }

        private static string[] Snapshot(string path)
        {
            using var workbook = new ExcelPackage(new FileInfo(path));
            return workbook.Workbook.Worksheets.Where(sheet => sheet.Dimension != null)
                .SelectMany(sheet => sheet.Cells[sheet.Dimension.Address].Where(cell => cell.Value != null || !string.IsNullOrEmpty(cell.Formula))
                    .Select(cell => FormattableString.Invariant($"{sheet.Name}!{cell.Address}|{cell.Value}|{cell.Formula}"))).ToArray();
        }

        private static string CopyWorkbooks()
        {
            var source = MobaEditorRepository.FindContaining(MobaMappedWorkbook.MappingPath);
            Assert.That(source, Is.Not.Null.And.Not.Empty);
            var copy = Path.Combine(source, "local", "Logs", "moba-workbook-mapping", "fixtures", Guid.NewGuid().ToString("N"));
            foreach (var relative in new[]
            {
                MobaMappedWorkbook.MappingPath,
                "LubanConfig/Moba/Production/Datas/__tables__.xlsx",
                "LubanConfig/Moba/Production/Datas/J-效果表.xlsx",
                "LubanConfig/Moba/Production/Datas/J-技能表.xlsx",
                "LubanConfig/Moba/Production/Datas/J-投射物表.xlsx",
                "LubanConfig/Moba/Production/Datas/J-状态效果栏表.xlsx",
                "LubanConfig/Moba/Production/Datas/J-标签状态表现表.xlsx"
            })
            {
                var destination = Path.Combine(copy, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(Path.Combine(source, relative), destination);
            }
            return copy;
        }
    }
}
