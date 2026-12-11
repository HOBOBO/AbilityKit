using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Share.Config;
using OfficeOpenXml;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 按目标查询表的现有纵向列表结构读取规则与排序，只写入已有形状规则的参数。
    /// </summary>
    internal sealed class MobaTargetQueryWorkbook
    {
        internal const string TableId = "search_query_templates";
        private const int Policy = 3, Provider = 6, RuleStart = 7, ScorerStart = 17, Selector = 20;
        internal enum ShapeField { Center = 1, Forward, Radius, HalfAngleDeg, LocalOffsetForward = 6, LocalOffsetRight, Width, Length }

        private static readonly string[] Headers =
        {
            "##var|Id|ExplicitTargetPolicy|MaxCount|Name|Provider|*Rules||||||||||*Scorers|||Selector|OmittedFields|NullFields",
            "##type|int|SearchQueryExplicitTargetPolicy|int|string|SearchTargetProvider|list,SearchTargetRule||||||||||list,SearchTargetScorer|||SearchTargetSelector|string|string",
            "##var|||||Kind|Kind|Center|Forward|Radius|HalfAngleDeg|UnitSubType|LocalOffsetForward|LocalOffsetRight|Width|Length|Kind|Source|RandomSeed|Kind||"
        };

        internal sealed class Draft
        {
            internal readonly MobaTargetQueryWorkbook Source;
            internal readonly string[][] Values;

            internal Draft(MobaTargetQueryWorkbook source)
            {
                Source = source;
                Values = source._rules.Select(rule => (string[])rule.Cells.Clone()).ToArray();
            }

            internal bool IsDirty => Values.Where((values, index) => !values.SequenceEqual(Source._rules[index].Cells)).Any();
            internal int RuleCount => Values.Length;
            internal SearchTargetRuleKind RuleKind(int index) => ReadEnum<SearchTargetRuleKind>(Source._rules[index].Cells[0]);
            internal string Get(int index, ShapeField field) => Values[index][(int)field];
            internal void Set(int index, ShapeField field, string value) => Values[index][(int)field] = value;

            internal IEnumerable<(string Label, string Before, string After)> ShapeChanges()
            {
                for (var index = 0; index < Values.Length; index++)
                {
                    var original = Source._rules[index].Cells;
                    if (Values[index].SequenceEqual(original)) continue;
                    foreach (var field in EditableFields(RuleKind(index)))
                    {
                        var before = original[(int)field];
                        var after = Get(index, field);
                        if (before != after) yield return ($"规则 {index + 1} · {FieldLabel(field)}", before, after);
                    }
                }
            }
        }

        private readonly string _policy;
        private readonly string _provider;
        private readonly string _selector;
        private readonly bool _hasMigrationOverride;
        private readonly List<(int Line, string[] Cells)> _rules = new List<(int, string[])>();
        private readonly List<string[]> _scorers = new List<string[]>();

        internal string PolicyLabel => _policy;
        internal string ProviderLabel => _provider;
        internal string SelectorLabel => _selector;
        internal IEnumerable<string> ScorerLabels => _scorers.Select(cells => string.Join(" · ", cells.Where(cell => cell.Length != 0)));

        internal static void VerifyLayout(ExcelWorksheet sheet, string key, MobaMappedWorkbook.Table table)
        {
            if (key != "Id" || !table.Fields.Select(field => field.Column).SequenceEqual(new[] { "Name", "MaxCount" }) ||
                sheet.Dimension.End.Column < 22 || Headers.Where((header, row) =>
                    !header.Split('|').SequenceEqual(ReadCells(sheet, row + 1, 1, 22))).Any())
                throw new InvalidDataException("目标查询表的 Luban 结构已变化；请使用 Excel，等待编辑器映射更新。");
        }

        internal MobaTargetQueryWorkbook(ExcelWorksheet sheet, int firstLine)
        {
            _policy = sheet.Cells[firstLine, Policy].Text;
            _provider = sheet.Cells[firstLine, Provider].Text;
            _selector = sheet.Cells[firstLine, Selector].Text;
            _hasMigrationOverride = sheet.Cells[firstLine, 21].Text.Length != 0 || sheet.Cells[firstLine, 22].Text.Length != 0;
            for (var line = firstLine; line <= sheet.Dimension.End.Row; line++)
            {
                if (sheet.Cells[line, 1].Text.StartsWith("#", StringComparison.Ordinal)) continue;
                if (line != firstLine && sheet.Cells[line, 2].Text.Length != 0) break;
                var rule = ReadCells(sheet, line, RuleStart, 10);
                if (rule.Any(value => value.Length != 0)) _rules.Add((line, rule));
                var scorer = ReadCells(sheet, line, ScorerStart, 3);
                if (scorer.Any(value => value.Length != 0)) _scorers.Add(scorer);
            }
        }

        internal Draft CreateDraft() => new Draft(this);

        internal bool CanAlignRules(MobaTargetQueryWorkbook latest)
        {
            if (latest == null || _rules.Count != latest._rules.Count) return false;
            var identities = _rules.Select(rule => ReadEnum<SearchTargetRuleKind>(rule.Cells[0])).ToArray();
            if (!identities.SequenceEqual(latest._rules.Select(rule => ReadEnum<SearchTargetRuleKind>(rule.Cells[0])))) return false;
            var ambiguous = identities.GroupBy(kind => kind).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
            return !_rules.Where((rule, index) => ambiguous.Contains(identities[index]) &&
                !rule.Cells.SequenceEqual(latest._rules[index].Cells)).Any();
        }

        internal SearchQueryTemplateMO Build(string key, string name, string maxCount, Draft draft)
        {
            if (draft != null && draft.Source != this) throw new InvalidOperationException("草稿不属于所选查询。");
            if (_hasMigrationOverride) throw new InvalidDataException("该行使用迁移兼容字段，请在 Excel 中检查和编辑。");
            var limit = ReadLimit(maxCount);
            var dto = new SearchQueryTemplateDTO
            {
                Id = ReadInt(key), Name = name, MaxCount = limit,
                ExplicitTargetPolicy = (int)ReadEnum<SearchQueryExplicitTargetPolicy>(_policy),
                Provider = new SearchTargetProviderDTO { Kind = (int)ReadEnum<SearchTargetProviderKind>(_provider) },
                Rules = _rules.Select((rule, index) =>
                {
                    try { return ReadRule(draft?.Values[index] ?? rule.Cells); }
                    catch (InvalidDataException error)
                    {
                        throw new InvalidDataException($"规则 {index + 1}：{error.Message}", error);
                    }
                }).ToArray(),
                Scorers = _scorers.Select(cells => new SearchTargetScorerDTO
                {
                    Kind = (int)ReadEnum<SearchTargetScorerKind>(cells[0]),
                    Source = (int)ReadEnum<SearchTargetPointKind>(cells[1], optional: true),
                    RandomSeed = ReadInt(cells[2], optional: true)
                }).ToArray(),
                Selector = new SearchTargetSelectorDTO { Kind = (int)ReadEnum<SearchTargetSelectorKind>(_selector) }
            };
            return new SearchQueryTemplateMO(dto);
        }

        internal bool WriteChanges(ExcelWorksheet sheet, Draft draft)
        {
            if (draft == null) return false;
            if (draft.Source != this) throw new InvalidOperationException("草稿不属于所选查询。");
            var changed = false;
            for (var index = 0; index < _rules.Count; index++)
            {
                var original = _rules[index];
                var kind = ReadEnum<SearchTargetRuleKind>(original.Cells[0]);
                for (var column = 0; column < original.Cells.Length; column++)
                {
                    var value = draft.Values[index][column];
                    if (value == original.Cells[column]) continue;
                    var field = (ShapeField)column;
                    if (!EditableFields(kind).Contains(field)) throw new InvalidDataException("不允许改变规则结构或只读字段。");
                    var cell = sheet.Cells[original.Line, RuleStart + column];
                    if (cell.Merge || !string.IsNullOrEmpty(cell.Formula))
                        throw new InvalidDataException($"不写入公式或合并单元格：{cell.Address}。");
                    if (string.IsNullOrWhiteSpace(value)) cell.Value = null;
                    else if (field == ShapeField.Center || field == ShapeField.Forward)
                        cell.Value = ReadEnum<SearchTargetPointKind>(value).ToString();
                    else cell.Value = ReadNumber(value);
                    changed = true;
                }
            }
            return changed;
        }

        internal static IEnumerable<ShapeField> EditableFields(SearchTargetRuleKind kind)
        {
            switch (kind)
            {
                case SearchTargetRuleKind.CircleShape:
                case SearchTargetRuleKind.SectorShape:
                case SearchTargetRuleKind.CapsuleShape:
                case SearchTargetRuleKind.RectangleShape:
                    yield return ShapeField.Center;
                    yield return ShapeField.Forward;
                    if (kind == SearchTargetRuleKind.CircleShape || kind == SearchTargetRuleKind.SectorShape)
                        yield return ShapeField.Radius;
                    if (kind == SearchTargetRuleKind.SectorShape) yield return ShapeField.HalfAngleDeg;
                    if (kind == SearchTargetRuleKind.RectangleShape || kind == SearchTargetRuleKind.CapsuleShape)
                        yield return ShapeField.Width;
                    if (kind == SearchTargetRuleKind.RectangleShape || kind == SearchTargetRuleKind.CapsuleShape)
                        yield return ShapeField.Length;
                    yield return ShapeField.LocalOffsetForward;
                    yield return ShapeField.LocalOffsetRight;
                    break;
            }
        }

        private static SearchTargetRuleDTO ReadRule(string[] cells)
        {
            var kind = ReadEnum<SearchTargetRuleKind>(cells[0]);
            foreach (var field in EditableFields(kind))
                ValidateShapeField(field, cells[(int)field]);
            return new SearchTargetRuleDTO
            {
                Kind = (int)kind, Center = (int)ReadEnum<SearchTargetPointKind>(cells[1], true),
                Forward = (int)ReadEnum<SearchTargetPointKind>(cells[2], true), Radius = (float)ReadNumber(cells[3]),
                HalfAngleDeg = (float)ReadNumber(cells[4]), UnitSubType = ReadInt(cells[5], true),
                LocalOffsetForward = (float)ReadNumber(cells[6]), LocalOffsetRight = (float)ReadNumber(cells[7]),
                Width = (float)ReadNumber(cells[8]), Length = (float)ReadNumber(cells[9])
            };
        }

        internal static void ValidateShapeField(ShapeField field, string value)
        {
            try
            {
                if (field == ShapeField.Center || field == ShapeField.Forward)
                {
                    ReadEnum<SearchTargetPointKind>(value, optional: true);
                    return;
                }
                var number = ReadNumber(value);
                if (field != ShapeField.LocalOffsetForward && field != ShapeField.LocalOffsetRight && (float)number <= 0f)
                    throw new InvalidDataException("必须大于 0。");
                if (field == ShapeField.HalfAngleDeg && number > 180)
                    throw new InvalidDataException("不能超过 180 度。");
            }
            catch (InvalidDataException error)
            {
                throw new InvalidDataException($"{FieldLabel(field)}：{error.Message}", error);
            }
        }

        internal static string FieldLabel(ShapeField field) => field switch
        {
            ShapeField.Center => "中心来源", ShapeField.Forward => "朝向来源", ShapeField.Radius => "半径（单位）",
            ShapeField.HalfAngleDeg => "半角（度）", ShapeField.Width => "宽度（单位）", ShapeField.Length => "长度（单位）",
            ShapeField.LocalOffsetForward => "向前偏移（单位）", ShapeField.LocalOffsetRight => "向右偏移（单位）", _ => field.ToString()
        };

        internal static int ReadLimit(string value)
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var limit) || limit <= 0)
                throw new InvalidDataException("最多选中必须是大于 0 的整数。");
            return limit;
        }

        private static string[] ReadCells(ExcelWorksheet sheet, int row, int column, int count) =>
            Enumerable.Range(column, count).Select(index =>
            {
                var cell = sheet.Cells[row, index];
                return cell.Value is IFormattable formattable ? formattable.ToString(null, CultureInfo.InvariantCulture) : cell.Text;
            }).ToArray();

        internal static T ReadEnum<T>(string value, bool optional = false) where T : struct, Enum
        {
            if (optional && string.IsNullOrWhiteSpace(value)) return default;
            if (Enum.TryParse<T>(value, false, out var parsed) && Enum.IsDefined(typeof(T), parsed)) return parsed;
            throw new InvalidDataException($"无法识别 {typeof(T).Name}：{value}。");
        }

        private static double ReadNumber(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return 0;
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
                !double.IsNaN(parsed) && Math.Abs(parsed) <= float.MaxValue) return parsed;
            throw new InvalidDataException($"请输入有效数值（小数点用 .）：{value}。");
        }

        private static int ReadInt(string value, bool optional = false)
        {
            if (optional && string.IsNullOrWhiteSpace(value)) return 0;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
            throw new InvalidDataException($"请输入有效整数：{value}。");
        }
    }
}
