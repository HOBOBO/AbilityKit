using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using AbilityKit.Game.Editor;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;
using OfficeOpenXml;
using UnityEditor;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 通过 Luban 注册表定位单一工作簿，只编辑映射授权的已有行标量字段。
    /// </summary>
    internal sealed partial class MobaMappedWorkbook
    {
        internal const string MappingPath = "LubanConfig/Moba/Production/EditorWorkbookMappings.json";
        internal const string IntegerListType = "(list#sep=,),int";
        private const string DataPath = "LubanConfig/Moba/Production/Datas";

        internal sealed class Catalog
        {
            public Table[] Tables { get; set; }
        }

        internal sealed class Table
        {
            [JsonProperty("table")]
            public string Id { get; set; }
            public string Label { get; set; }
            public Field[] Fields { get; set; }
        }

        internal sealed class Field
        {
            public string Column { get; set; }
            public string Label { get; set; }
            public string Type { get; set; }
            /// <summary>
            /// 可选展示语义；不会改变工作簿列的类型或存储值。
            /// </summary>
            public string Presentation { get; set; }

            public bool Editable { get; set; }
        }

        internal sealed class Row
        {
            internal string Key;
            internal int Index;
            internal string[] Values;
            internal bool[] ProtectedCells;
            internal MobaTargetQueryWorkbook Query;
        }

        /// <summary>
        /// 冻结一次明确选行的批量开关预览，仅能应用到创建预览的工作簿快照。
        /// </summary>
        internal sealed class HudBatch
        {
            internal readonly MobaMappedWorkbook Book;
            internal readonly bool Enabled;
            internal readonly IReadOnlyList<(string Key, bool? Before, string Error)> Entries;

            internal HudBatch(MobaMappedWorkbook book, bool enabled, (string Key, bool? Before, string Error)[] entries)
            {
                Book = book;
                Enabled = enabled;
                Entries = Array.AsReadOnly(entries);
            }
        }

        internal readonly string FilePath;
        internal readonly string SheetName;
        internal readonly string KeyColumn;
        internal readonly Table Definition;
        internal readonly List<Row> Rows = new List<Row>();
        private readonly string _root;
        private readonly string _workbookDigest;
        private readonly string[] _binding;
        private readonly int[] _columns;

        internal string RepositoryRoot => _root;
        internal string RelativeWorkbookPath => Path.GetRelativePath(_root, FilePath).Replace('\\', '/');
        internal string WorkbookDigestHex => BitConverter.ToString(Convert.FromBase64String(_workbookDigest)).Replace("-", "");

        internal static string WorkbookRelativePath(string root, string tableId) => DataPath + "/" + ResolveTable(root, tableId)[1];

        internal static Catalog LoadCatalog(string root)
        {
            var catalog = JsonConvert.DeserializeObject<Catalog>(File.ReadAllText(Path.Combine(root, MappingPath)));
            if (catalog?.Tables == null || catalog.Tables.Length == 0 || catalog.Tables.Any(table =>
                    table == null || string.IsNullOrWhiteSpace(table.Id) || string.IsNullOrWhiteSpace(table.Label) ||
                    table.Fields == null || table.Fields.Length == 0 || table.Fields.Any(field => field == null ||
                        string.IsNullOrWhiteSpace(field.Column) || string.IsNullOrWhiteSpace(field.Label) ||
                        (field.Type != "string" && field.Type != "bool" && field.Type != "int" && field.Type != IntegerListType))))
                throw new InvalidDataException("工作簿界面映射为空或格式无效。");
            if (catalog.Tables.Select(table => table.Id).Distinct(StringComparer.Ordinal).Count() != catalog.Tables.Length ||
                catalog.Tables.Any(table => table.Fields.Select(field => field.Column).Distinct(StringComparer.Ordinal).Count() != table.Fields.Length))
                throw new InvalidDataException("工作簿界面映射中存在重复表或字段。");
            foreach (var table in catalog.Tables)
            foreach (var field in table.Fields)
            {
                if (field.Presentation == null) continue;
                if (field.Type != "string" || MobaWorkbookResourceField.GetAssetType(field.Presentation) == null)
                    throw new InvalidDataException($"{table.Id}.{field.Column} 的展示声明不受支持：{field.Presentation}。");
            }
            return catalog;
        }

        internal MobaMappedWorkbook(string root, Table table)
        {
            _root = root;
            Definition = table;
            _binding = ResolveTable(root, table.Id);
            SheetName = _binding[0];
            FilePath = Path.Combine(root, DataPath, _binding[1]);
            KeyColumn = _binding[2];
            var bytes = File.ReadAllBytes(FilePath);
            _workbookDigest = Digest(bytes);
            using var stream = new MemoryStream(bytes);
            using var workbook = new ExcelPackage(stream);
            var sheet = workbook.Workbook.Worksheets[SheetName];
            if (sheet?.Dimension == null || sheet.Cells[1, 1].Text != "##var" || sheet.Cells[2, 1].Text != "##type")
                throw new InvalidDataException($"工作表「{SheetName}」缺失或不是已知 Luban 表头布局。");

            var key = FindColumn(sheet, KeyColumn);
            var isTargetQuery = table.Id == MobaTargetQueryWorkbook.TableId;
            if (isTargetQuery) MobaTargetQueryWorkbook.VerifyLayout(sheet, KeyColumn, table);
            var isMotionGroup = table.Id == MobaMotionGroupPreview.TableId;
            if (isMotionGroup) MobaMotionGroupPreview.VerifyMapping(table, KeyColumn);
            var motionOmitted = isMotionGroup ? FindColumn(sheet, "OmittedFields") : 0;
            var motionNulls = isMotionGroup ? FindColumn(sheet, "NullFields") : 0;
            if (table.Fields.Any(field => field.Column == KeyColumn))
                throw new InvalidDataException("主键由 Luban 注册表维护，不能加入编辑字段。");
            _columns = table.Fields.Select(field =>
            {
                var column = FindColumn(sheet, field.Column);
                if (sheet.Cells[2, column].Text != field.Type)
                    throw new InvalidDataException($"{field.Column} 的工作簿类型与映射不一致。");
                return column;
            }).ToArray();

            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (var line = 4; line <= sheet.Dimension.End.Row; line++)
            {
                if (sheet.Cells[line, 1].Text.StartsWith("#", StringComparison.Ordinal)) continue;
                var cell = sheet.Cells[line, key];
                var rowKey = cell.Text.Trim();
                if (rowKey.Length == 0) continue;
                if (!string.IsNullOrEmpty(cell.Formula) || !keys.Add(rowKey))
                    throw new InvalidDataException($"第 {line} 行主键由公式生成或重复：{rowKey}。");
                if (isMotionGroup && (!int.TryParse(rowKey, NumberStyles.Integer, CultureInfo.InvariantCulture, out var groupId) || groupId <= 0))
                    throw new InvalidDataException($"第 {line} 行的运动组 ID 无效：{rowKey}。");
                if (isMotionGroup && (sheet.Cells[line, motionOmitted].Text.Length != 0 || sheet.Cells[line, motionNulls].Text.Length != 0))
                    throw new InvalidDataException($"运动组 #{rowKey} 使用迁移兼容字段，请在 Excel 中编辑。");
                Rows.Add(new Row
                {
                    Key = rowKey, Index = line, Values = _columns.Select(column => sheet.Cells[line, column].Text).ToArray(),
                    ProtectedCells = _columns.Select(column => IsProtected(sheet.Cells[line, column])).ToArray(),
                    Query = isTargetQuery ? new MobaTargetQueryWorkbook(sheet, line) : null
                });
            }
        }

        internal void Save(Row row, string[] draft, MobaTargetQueryWorkbook.Draft queryDraft = null)
        {
            if (!Rows.Contains(row) || draft == null || draft.Length != Definition.Fields.Length)
                throw new InvalidOperationException("只能保存此工作簿中已加载的行。");
            if (row.Query != null)
                row.Query.Build(row.Key, draft[0], draft[1], queryDraft);
            else if (queryDraft != null)
                throw new InvalidOperationException("当前表不是目标查询表。");
            if (Definition.Id == MobaMotionGroupPreview.TableId)
                MobaMotionGroupPreview.ReadGroups(this, row, draft);
            var hudError = HudError(row, draft);
            if (hudError != null) throw new InvalidDataException(hudError);

            Commit(sheet =>
            {
                ValidateTriggerChanges(row, draft);
                return WriteRow(sheet, row, draft, queryDraft);
            });
        }

        internal bool IsChangedField(Row row, string[] draft, int index) =>
            Definition.Fields[index].Editable && draft[index] != row.Values[index];

        private void ValidateTriggerChanges(Row row, string[] draft)
        {
            var plans = new Lazy<TriggerPlanJsonDatabase>(() => MobaExplainWorkbenchTools.ReadPublishedTriggerPlans());
            for (var index = 0; index < draft.Length; index++)
            {
                if (!IsChangedField(row, draft, index)) continue;
                var field = Definition.Fields[index];
                var binding = MobaTableTriggerReferences.EditableField(Definition.Id, field.Column);
                if (!binding.HasValue) continue;
                var location = $"{SheetName} #{row.Key} · {field.Column}";
                if (!MobaWorkbookTriggerPicker.TryReadReferenceIds(binding.Value, draft[index], out var ids, out var problem))
                    throw new InvalidDataException($"{location}：{problem}");
                var issue = MobaWorkbookTriggerPicker.DraftReferenceIssues(binding.Value, ids, () => plans.Value)
                    .FirstOrDefault(issue => issue.Severity == MessageType.Error);
                if (issue.Message != null) throw new InvalidDataException($"{location} · {issue.Message}");
            }
        }

        internal int HudBatchIndex => Array.FindIndex(Definition.Fields, field => field.Editable && field.Type == "bool" &&
            field.Column == MobaHudWorkbook.BatchColumn(Definition.Id));

        internal HudBatch PrepareHudBatch(IEnumerable<string> keys, bool enabled)
        {
            var index = HudBatchIndex;
            if (index < 0) throw new InvalidOperationException("当前表没有可批量编辑的开关。");
            var selected = new HashSet<string>(keys, StringComparer.Ordinal);
            var entries = Rows.Where(row => selected.Contains(row.Key)).Select(row =>
            {
                var draft = HudBatchDraft(row, index, enabled, out var before);
                return (row.Key, before, HudError(row, draft));
            }).ToArray();
            if (entries.Length != selected.Count) throw new InvalidOperationException("有选中的记录已不存在，请重新选择。");
            return new HudBatch(this, enabled, entries);
        }

        internal void SaveHudBatch(HudBatch plan)
        {
            if (plan?.Book != this) throw new InvalidOperationException("批量预览不属于当前工作簿快照，请重新预览。");
            var current = PrepareHudBatch(plan.Entries.Select(entry => entry.Key), plan.Enabled);
            foreach (var entry in current.Entries)
                if (entry.Error != null) throw new InvalidDataException($"#{entry.Key} · {entry.Error}");
            var changed = new HashSet<string>(current.Entries.Where(entry => entry.Before != plan.Enabled).Select(entry => entry.Key), StringComparer.Ordinal);
            if (changed.Count == 0) return;
            var index = HudBatchIndex;
            Commit(sheet =>
            {
                foreach (var row in Rows.Where(row => changed.Contains(row.Key)))
                    WriteRow(sheet, row, HudBatchDraft(row, index, plan.Enabled, out _), null);
                return true;
            });
        }

        private static string[] HudBatchDraft(Row row, int index, bool enabled, out bool? before)
        {
            before = MobaHudWorkbook.ReadSwitch(row.Values[index]);
            var draft = (string[])row.Values.Clone();
            if (before != enabled) draft[index] = enabled ? "1" : "0";
            return draft;
        }

        internal IEnumerable<(string Column, string Message, bool Blocking)> HudIssues(Row row, string[] draft,
            Func<string, bool> spriteExists = null)
        {
            if (MobaHudWorkbook.BatchColumn(Definition.Id) == null) yield break;
            for (var index = 0; index < draft.Length; index++)
                if (Definition.Fields[index].Editable && row.Values[index] != draft[index] && row.ProtectedCells[index])
                    yield return (Definition.Fields[index].Column, "此单元格有公式或合并，请在 Excel 中检查。", true);
            foreach (var issue in MobaHudWorkbook.Issues(Definition, row.Values, draft, spriteExists)) yield return issue;
        }

        private string HudError(Row row, string[] draft)
        {
            var issue = HudIssues(row, draft).FirstOrDefault(item => item.Blocking);
            return issue.Message == null ? null : $"{Definition.Fields[MobaHudWorkbook.FieldIndex(Definition, issue.Column)].Label}：{issue.Message}";
        }

        private void CheckMapping()
        {
            var currentTable = LoadCatalog(_root).Tables.SingleOrDefault(table => table.Id == Definition.Id);
            if (currentTable == null || JsonConvert.SerializeObject(currentTable) != JsonConvert.SerializeObject(Definition) ||
                !ResolveTable(_root, Definition.Id).SequenceEqual(_binding))
                throw new IOException("工作簿映射已更改；请重新读取后再编辑。");
        }

        private bool WriteRow(ExcelWorksheet sheet, Row row, string[] draft, MobaTargetQueryWorkbook.Draft queryDraft)
        {
            var changed = false;
            for (var index = 0; index < draft.Length; index++)
            {
                var field = Definition.Fields[index];
                if (!IsChangedField(row, draft, index)) continue;
                MobaWorkbookResourceField.ValidateChange(field, draft[index]);
                var cell = sheet.Cells[row.Index, _columns[index]];
                if (IsProtected(cell))
                    throw new InvalidDataException($"不写入公式或合并单元格：{field.Label}。");
                cell.Value = ParseValue(field, draft[index]);
                changed = true;
            }
            if (row.Query != null) changed |= row.Query.WriteChanges(sheet, queryDraft);
            return changed;
        }

        private static bool IsProtected(ExcelRange cell) => cell.Merge || !string.IsNullOrEmpty(cell.Formula);

        private void Commit(Func<ExcelWorksheet, bool> apply)
        {
            CheckMapping();
            var bytes = ReadUnchanged();
            using var stream = new MemoryStream();
            stream.Write(bytes, 0, bytes.Length);
            stream.Position = 0;
            using var workbook = new ExcelPackage(stream);
            if (!apply(workbook.Workbook.Worksheets[SheetName])) return;

            var temporaryPath = Path.Combine(Path.GetDirectoryName(FilePath), $".{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllBytes(temporaryPath, workbook.GetAsByteArray());
                CheckMapping();
                ReadUnchanged();
                File.Replace(temporaryPath, FilePath, null);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        private byte[] ReadUnchanged()
        {
            var bytes = File.ReadAllBytes(FilePath);
            if (Digest(bytes) != _workbookDigest)
                throw new IOException("工作簿已被其他工具修改；请重新读取，避免覆盖。");
            return bytes;
        }

        internal static bool ParseBool(string value)
        {
            if (value == "1") return true;
            if (value == "0" || string.IsNullOrEmpty(value)) return false;
            if (bool.TryParse(value, out var parsed)) return parsed;
            throw new InvalidDataException($"不是受支持的布尔值：{value}。");
        }

        private static object ParseValue(Field field, string value)
        {
            switch (field.Type)
            {
                case "string": return string.IsNullOrEmpty(value) ? null : value;
                case "bool": return ParseBool(value) ? 1 : 0;
                case "int": return int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
                case IntegerListType:
                    var entries = ParseIntegerList(value);
                    return entries.Length == 0 ? null : string.Join(",", entries.Select(entry => entry.ToString(CultureInfo.InvariantCulture)));
                default: throw new InvalidDataException($"不支持的字段类型：{field.Type}。");
            }
        }

        internal static int[] ParseIntegerList(string value) => string.IsNullOrWhiteSpace(value) ? Array.Empty<int>() :
            value.Split(',').Select(entry => int.Parse(entry, NumberStyles.Integer, CultureInfo.InvariantCulture)).ToArray();

        private static string[] ResolveTable(string root, string tableId)
        {
            using var registry = new ExcelPackage(new FileInfo(Path.Combine(root, DataPath, "__tables__.xlsx")));
            var sheet = registry.Workbook.Worksheets.First();
            var output = FindColumn(sheet, "output");
            var input = FindColumn(sheet, "input");
            var index = FindColumn(sheet, "index");
            var matches = Enumerable.Range(4, sheet.Dimension.End.Row - 3).Where(line =>
                !sheet.Cells[line, 1].Text.StartsWith("#", StringComparison.Ordinal) && sheet.Cells[line, output].Text == tableId).ToArray();
            if (matches.Length != 1) throw new InvalidDataException($"Luban 注册表找不到唯一的表：{tableId}。");
            var row = matches[0];
            var reference = sheet.Cells[row, input].Text.Split('@');
            var key = sheet.Cells[row, index].Text.Trim();
            if (reference.Length != 2 || string.IsNullOrWhiteSpace(reference[0]) ||
                string.IsNullOrWhiteSpace(key) || key.IndexOfAny(new[] { ',', '+' }) >= 0 ||
                reference[1].IndexOfAny(new[] { '/', '\\', ':', ',' }) >= 0 ||
                Path.GetExtension(reference[1]) != ".xlsx" || reference[1] == "__tables__.xlsx")
                throw new InvalidDataException($"{tableId} 不属于单工作簿、单工作表、单主键映射。");
            return new[] { reference[0], reference[1], key };
        }

        private static int FindColumn(ExcelWorksheet sheet, string name)
        {
            var matches = Enumerable.Range(1, sheet.Dimension.End.Column).Where(index => sheet.Cells[1, index].Text == name).ToArray();
            if (matches.Length != 1) throw new InvalidDataException($"工作表「{sheet.Name}」找不到唯一的列：{name}。");
            return matches[0];
        }

        private static string Digest(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(bytes));
        }
    }
}
