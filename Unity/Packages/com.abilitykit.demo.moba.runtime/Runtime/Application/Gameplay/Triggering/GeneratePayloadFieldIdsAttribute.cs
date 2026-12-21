using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.Core;

namespace AbilityKit.Demo.Moba
{
    public enum PayloadAccessorValueKind
    {
        Int = 0,
        Double = 1,
        Enum = 2,
        Bool = 3,
        Fixed64 = 4,
        ClampMinOneInt = 5,
        DoubleOnly = 6,
        /// <summary>
        /// 按既有整数读取契约截断 Int64，双精度读取也使用截断后的值。
        /// </summary>
        NarrowInt64 = 7,
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class GeneratePayloadAccessorAttribute : Attribute
    {
        public Type PayloadType { get; }
        public Type FieldCatalogType { get; }
        public string FieldName { get; }
        /// <summary>
        /// 从载荷出发的实例字段或可读属性路径，以点号分隔；中间引用为空时读取失败。
        /// </summary>
        public string SourceMember { get; }
        public PayloadAccessorValueKind ValueKind { get; }
        public bool IncludeLegacyId { get; }

        /// <summary>
        /// 显式允许在间接载荷字段 ID 选择器中使用该字段，并指定其显示名称；读取类型另行核对。
        /// </summary>
        public string FieldIdLabel { get; set; }

        /// <summary>
        /// 可选的实例布尔成员路径；条件为假或路径中的引用为空时拒绝读取，不影响静态字段支持判定。
        /// </summary>
        public string AvailableWhen { get; set; }

        /// <summary>
        /// 仅用于直接调用的作者化读取契约，不作为事件订阅的字段选项；不改变数值访问器的类型支持判定。
        /// </summary>
        public bool AuthoringDirectOnly { get; set; }

        /// <summary>
        /// SourceMember 指向访问器的实例读取方法，签名为 bool(in TPayload, out int/double)，由生成器负责转换和派发。
        /// </summary>
        public bool SourceIsReader { get; set; }

        public GeneratePayloadAccessorAttribute(
            Type payloadType,
            Type fieldCatalogType,
            string fieldName,
            string sourceMember,
            PayloadAccessorValueKind valueKind,
            bool includeLegacyId = false)
        {
            PayloadType = payloadType;
            FieldCatalogType = fieldCatalogType;
            FieldName = fieldName;
            SourceMember = sourceMember;
            ValueKind = valueKind;
            IncludeLegacyId = includeLegacyId;
        }
    }

    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class GeneratePayloadAccessorOptionsAttribute : Attribute
    {
        public bool ObjectOnly { get; set; }
        /// <summary>
        /// 动态 double 值由载荷自身读取，配置支持谓词由生成目录按登记实例构建。
        /// </summary>
        public bool DynamicDoubleFields { get; set; }

        /// <summary>
        /// 由调用方提供实例，动态字段支持与 double 读取由实例实现，int 读取复用 double 舍入；不创建全局实例。
        /// </summary>
        public bool InstanceDynamicNumericFields { get; set; }

        /// <summary>
        /// 配置驱动的动态字段路径前缀，与名称提供者共同声明；不改变运行时读取策略。
        /// </summary>
        public string DynamicFieldPrefix { get; set; }

        /// <summary>
        /// 提供静态 EnumerateNames(MobaConfigDatabase) 方法的类型，枚举当前配置中的字段后缀。
        /// </summary>
        public Type DynamicFieldNamesProvider { get; set; }
    }

    /// <summary>
    /// 生成的配置字段查询契约。仅使用传入配置枚举，不读取或写入世界及全局登记状态。
    /// </summary>
    internal sealed class MobaDynamicPayloadFieldCatalog
    {
        private readonly Func<MobaConfigDatabase, IEnumerable<string>> _names;
        private readonly Func<string, int> _fieldId;
        private readonly PayloadAccessorValueKind _valueKind;
        internal readonly string Prefix;

        internal MobaDynamicPayloadFieldCatalog(string prefix, Func<MobaConfigDatabase, IEnumerable<string>> names, Func<string, int> fieldId,
            PayloadAccessorValueKind valueKind)
        {
            Prefix = prefix;
            _names = names;
            _fieldId = fieldId;
            _valueKind = valueKind;
        }

        internal IEnumerable<MobaPayloadFieldDescriptor> EnumerateFields(MobaConfigDatabase configs)
        {
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var name in _names(configs))
                if (!string.IsNullOrWhiteSpace(name)) paths.Add(Prefix + name);
            foreach (var path in paths)
                yield return new MobaPayloadFieldDescriptor(path, _fieldId(path), _valueKind, null, false);
        }

        internal HashSet<int> CollectFieldIds(MobaConfigDatabase configs)
        {
            var result = new HashSet<int>();
            foreach (var field in EnumerateFields(configs)) result.Add(field.Id);
            return result;
        }

        internal Func<int, bool> CreateSupport(Func<MobaConfigDatabase> resolveConfigs, Func<int, bool> supportsDeclared)
        {
            var index = new MobaConfiguredPayloadFieldIndex(Prefix, _names, _fieldId);
            return fieldId => supportsDeclared(fieldId) || index.Supports(resolveConfigs(), fieldId);
        }
    }

    /// <summary>
    /// 按配置实例和版本索引名称，不在世界之间累计动态字段。
    /// </summary>
    internal sealed class MobaConfiguredPayloadFieldIndex
    {
        private readonly string _prefix;
        private readonly Func<MobaConfigDatabase, IEnumerable<string>> _enumerate;
        private readonly Func<string, int> _fieldId;
        private readonly Dictionary<int, string> _names = new Dictionary<int, string>();
        private MobaConfigDatabase _configs;
        private long _version;

        internal MobaConfiguredPayloadFieldIndex(string prefix, Func<MobaConfigDatabase, IEnumerable<string>> enumerate, Func<string, int> fieldId)
        {
            _prefix = prefix;
            _enumerate = enumerate;
            _fieldId = fieldId;
        }

        internal bool Supports(MobaConfigDatabase configs, int fieldId) => TryGetName(configs, fieldId, out _);

        internal bool TryGetName(MobaConfigDatabase configs, int fieldId, out string name)
        {
            var version = configs?.Version ?? 0;
            if (!ReferenceEquals(_configs, configs) || _version != version)
            {
                _names.Clear();
                _configs = configs;
                _version = version;
                if (configs != null)
                    foreach (var candidate in _enumerate(configs))
                    {
                        if (string.IsNullOrWhiteSpace(candidate)) continue;
                        var id = _fieldId(_prefix + candidate);
                        if (!_names.ContainsKey(id)) _names.Add(id, candidate);
                    }
            }
            return _names.TryGetValue(fieldId, out name);
        }
    }

    /// <summary>
    /// 从完整访问器声明生成的数值字段契约，不包含未声明的 CLR 成员。
    /// </summary>
    internal readonly struct MobaPayloadFieldDescriptor
    {
        public MobaPayloadFieldDescriptor(string path, int id, PayloadAccessorValueKind valueKind, string fieldIdLabel, bool authoringDirectOnly)
        {
            Path = path;
            Id = id;
            ValueKind = valueKind;
            FieldIdLabel = fieldIdLabel;
            AuthoringDirectOnly = authoringDirectOnly;
        }

        public string Path { get; }
        public int Id { get; }
        public PayloadAccessorValueKind ValueKind { get; }
        public bool SupportsInt => ValueKind != PayloadAccessorValueKind.DoubleOnly;
        public string FieldIdLabel { get; }
        public bool AuthoringDirectOnly { get; }
    }
}
