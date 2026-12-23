using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public enum MobaPlanActionArgKind
    {
        Int = 0,
        Float = 1,
        Bool = 2,
        BoolNonZero = 3,
        Enum = 4,
        BlackboardIntegerOutput = 5,
        BlackboardNumberOutput = 6,
        TargetRequest = 7,
        Magnitude = 8,
        String = 9,
        NumericReference = 10,
        Presence = 11,
        ResolvedNumberPresence = 12,
        ConstructorDefault = 13,
        PositiveIntList = 14,
        Custom = 15,
        ConstantBool = 16,
    }

    /// <summary>
    /// 常量来源契约；编辑器限制与加载期校验共用声明，不改变数值解析方式。
    /// </summary>
    public enum MobaPlanActionConstantPolicy
    {
        None = 0,
        DomainValidated = 1,
        ValidateExactAliases = 2,
    }

    /// <summary>
    /// 可选字段组的存在性规则，每组出现任意一个别名即视为存在。
    /// </summary>
    public enum MobaPlanActionPresenceRuleKind
    {
        MutualExclusion = 0,
        CoPresence = 1,
        Dependency = 2,
        Required = 3,
        RequiredAll = 4,
    }

    /// <summary>
    /// 存在性规则的键匹配方式，独立于 Reader 的字典比较器和实际值解析。
    /// </summary>
    public enum MobaPlanActionPresenceMatch
    {
        IndexedAliases = 0,
        ExactAliases = 1,
        OrdinalKeys = 2,
    }

    /// <summary>
    /// 按规范字段名声明加载期字段组关系，由生成器展开完整别名。
    /// 默认延续 HasAny 的大小写不敏感及数字下标匹配；完整键契约须显式声明 Match。
    /// Dependency 的第一组是依赖方，第二组是前置条件；双组关系允许两组均缺省。
    /// Required 要求组内任一字段存在；RequiredAll 要求每个字段至少命中一个别名。
    /// 两种必填声明默认使用缺失参数诊断格式，可显式声明完整诊断。
    /// </summary>
    [AttributeUsage(AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
    public sealed class MobaPlanActionPresenceRuleAttribute : Attribute
    {
        public MobaPlanActionPresenceRuleAttribute(MobaPlanActionPresenceRuleKind kind,
            string[] firstFields, string[] secondFields, string message) { }

        public MobaPlanActionPresenceRuleAttribute(MobaPlanActionPresenceRuleKind kind, string[] fields, string displayName) { }

        public MobaPlanActionPresenceMatch Match { get; set; }

        /// <summary>
        /// Required 或 RequiredAll 的第三个参数为完整失败诊断，而不是缺失参数显示名。
        /// </summary>
        public bool UseLiteralDiagnostic { get; set; }

        /// <summary>
        /// 单字段 Required 可明确限制参与必填检查的已声明别名，不改变 Reader 的别名集合。
        /// </summary>
        public string[] RequiredAliases { get; set; }
    }

    /// <summary>
    /// 声明可选数值字段的有限常量值域。默认仅允许常量；显式允许数值引用时，
    /// 引用的最终取值仍由实际 Reader 或领域消费者校验。
    /// </summary>
    [AttributeUsage(AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
    public sealed class MobaPlanActionConstantRangeAttribute : Attribute
    {
        public MobaPlanActionConstantRangeAttribute(string field, double min, double max, string diagnostic) { }

        public MobaPlanActionPresenceMatch Match { get; set; } = MobaPlanActionPresenceMatch.ExactAliases;

        public bool Integral { get; set; }

        /// <summary>
        /// 允许非 Const 数值引用，保留作者化动态来源；不允许其他实参类型。
        /// </summary>
        public bool AllowNumericReferences { get; set; }
    }

    /// <summary>
    /// 声明可选文本字段的非空字面值约束，与数值常量约束在同一加载阶段按输入顺序检查。
    /// </summary>
    [AttributeUsage(AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
    public sealed class MobaPlanActionNonEmptyStringAttribute : Attribute
    {
        public MobaPlanActionNonEmptyStringAttribute(string field, string diagnostic) { }

        public MobaPlanActionPresenceMatch Match { get; set; } = MobaPlanActionPresenceMatch.ExactAliases;
    }

    /// <summary>
    /// 声明动作的静态追踪候选。仅用于计划分析，不保证动作会执行或产生对应追踪。
    /// 规范字段及其类型由 Schema 生成器核对，别名和缺省值沿用参数声明。
    /// </summary>
    [AttributeUsage(AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
    public sealed class MobaPlanActionTraceCandidateAttribute : Attribute
    {
        /// <summary>
        /// 指定候选执行类型与配置 ID 的规范字段（整数或正整数列表）。
        /// </summary>
        public MobaPlanActionTraceCandidateAttribute(MobaExecutionKind kind, string idField) { }

        /// <summary>
        /// 可选关联 ID 的规范整数字段；无法静态确定正 ID 时不产生候选。
        /// </summary>
        public string RequiredIdField { get; set; }

        /// <summary>
        /// 可选 BoolNonZero 规范字段；无法静态确定其值时不产生候选。
        /// </summary>
        public string NonZeroField { get; set; }

        /// <summary>
        /// NonZeroField 非零时采用的执行类型，零时采用构造参数指定的类型。
        /// </summary>
        public MobaExecutionKind NonZeroKind { get; set; }
    }

    /// <summary>
    /// 参数值是另一个载荷字段的 ID，而非该字段的数值；读取种类描述实际消费者。
    /// </summary>
    public enum MobaPayloadFieldReadKind
    {
        None = 0,
        Int = 1,
        Double = 2,
    }

    /// <summary>
    /// 组合读取器的纯数据字段契约。匹配方式及上下文求值仍由读取器决定。
    /// </summary>
    internal sealed class MobaPlanActionCompositeField
    {
        internal MobaPlanActionCompositeField(MobaPlanActionArgKind kind, params string[] aliases)
            : this(kind, null, aliases, null) { }

        internal MobaPlanActionCompositeField(Type optionEnum, params string[] aliases)
            : this(MobaPlanActionArgKind.Enum, null, aliases, optionEnum) { }

        internal MobaPlanActionCompositeField(MobaPlanActionArgKind kind, string semanticId, string[] aliases, Type optionEnum = null)
        {
            Kind = kind;
            SemanticId = semanticId;
            Aliases = aliases;
            OptionEnum = optionEnum;
        }

        internal string Name => Aliases[0];
        internal MobaPlanActionArgKind Kind { get; }
        internal string SemanticId { get; }
        internal string[] Aliases { get; }
        internal Type OptionEnum { get; }
    }

    /// <summary>
    /// 由生成目录装配间接字段引用，运行时和作者化查询共享动作身份及别名。
    /// </summary>
    internal static class MobaPlanActionPayloadReferences
    {
        private static readonly ILookup<ActionId, (string ActionName, string[] Aliases, MobaPayloadFieldReadKind ReadKind, bool AllowsZero, Type ReadOn)> Contracts =
            MobaGeneratedPlanActionPayloadReferenceCatalog.Enumerate().ToLookup(reference => PlanActionRegisterUtil.GetActionId(reference.ActionName));

        internal static IEnumerable<(string ActionName, string[] Aliases, MobaPayloadFieldReadKind ReadKind, bool AllowsZero, Type ReadOn)> ForAction(ActionId id) => Contracts[id];

        internal static bool TryResolveFieldId(double value, out int fieldId)
        {
            var rounded = Math.Round(value);
            var valid = !double.IsNaN(rounded) && rounded >= int.MinValue && rounded <= int.MaxValue;
            fieldId = valid ? (int)rounded : 0;
            return valid;
        }

        /// <summary>
        /// 普通参数及组合参数共用同一引用查询，存在多个匹配契约时拒绝歧义。
        /// </summary>
        internal static bool TryGetReference(ActionId id, string name,
            out (string ActionName, string[] Aliases, MobaPayloadFieldReadKind ReadKind, bool AllowsZero, Type ReadOn) reference)
        {
            reference = Contracts[id].SingleOrDefault(candidate => MobaPlanActionSchemaBase<object>.IsAlias(name, candidate.Aliases));
            return reference.Aliases != null;
        }
    }

    /// <summary>
    /// 声明枚举成员在触发器作者化选项中的显示名，未声明的成员不进入选项列表。
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false)]
    public sealed class MobaPlanActionOptionAttribute : Attribute
    {
        public MobaPlanActionOptionAttribute(string displayName) { DisplayName = displayName; }
        public string DisplayName { get; }
    }

    /// <summary>
    /// 为依赖包中不可直接标注的枚举声明作者化选项，按成员名、显示名成对排列。
    /// 生成器从真实枚举读取数值，未列出的成员不进入编辑器选项。
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class MobaPlanActionExternalOptionsAttribute : Attribute
    {
        public MobaPlanActionExternalOptionsAttribute(Type enumType, params string[] memberLabels) { }
    }

    /// <summary>
    /// MOBA 作者化配置引用标识，由声明与编辑器引用提供者共用。
    /// </summary>
    public static class MobaTriggerAuthoringSemanticIds
    {
        public const string BuffSemanticId = "moba.buff-id";
        public const string SkillSemanticId = "moba.skill-id";
        public const string EffectSemanticId = "moba.effect-id";
        public const string ProjectileLauncherSemanticId = "moba.projectile-launcher-id";
        public const string ProjectileSemanticId = "moba.projectile-id";
        public const string AreaSemanticId = "moba.area-id";
        public const string SummonSemanticId = "moba.summon-id";
        public const string SearchQuerySemanticId = "moba.search-query-id";
        public const string ModifierParameterSemanticId = "moba.modifier-parameter-id";
        public const string TagRuleGroupSemanticId = "moba.tag-rule-group-id";
        public const string ActiveGameplayTagSemanticId = "moba.active-gameplay-tag-id";
    }

    [AttributeUsage(AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    public sealed class GenerateMobaPlanActionSchemaAttribute : Attribute
    {
        public string ActionName { get; }

        /// <summary>
        /// 在基础校验之后调用 Schema 中唯一的附加校验入口。跨字段使用 TryValidateAdditionalArgs；
        /// 需要按输入顺序与声明式检查交错时，使用 TryValidateAdditionalArgument。
        /// </summary>
        public bool AdditionalValidation { get; set; }

        /// <summary>
        /// 显式要求无配置参数的动作仅接受空参数列表。完整加载保留空错误文本，作者化拒绝多余的输出键。
        /// </summary>
        public bool RequireEmptyArguments { get; set; }

        /// <summary>
        /// 领域值校验先于存在性规则执行；基础字段校验始终在两者之前。
        /// </summary>
        public bool PresenceAfterAdditionalValidation { get; set; }

        /// <summary>
        /// 可选的 Schema 静态强类型构造工厂。其参数声明按读取顺序生成，保留 Args 对外构造契约。
        /// </summary>
        public string FactoryMethod { get; set; }

        /// <summary>
        /// 在已解析参数后向工厂传入执行上下文和只读计划解析上下文，不增加配置字段。
        /// </summary>
        public bool FactoryUsesParseContext { get; set; }

        /// <summary>
        /// 与 magnitude 组合互斥的备选字段正式名；未使用公式时至少提供其中一项。
        /// </summary>
        public string[] MagnitudeAlternativeFields { get; set; }

        /// <summary>
        /// 保留已有数值来源冲突诊断。
        /// </summary>
        public string MagnitudeConflictError { get; set; }

        /// <summary>
        /// 保留已有数值来源缺失诊断。
        /// </summary>
        public string MagnitudeMissingError { get; set; }

        /// <summary>
        /// 与分类一起声明时，将该标量动作加入项目的作者化目录。
        /// </summary>
        public string AuthoringDisplayName { get; set; }

        /// <summary>
        /// 作者化目录的分类路径；未配置展示信息时仅生成运行时 Schema。
        /// </summary>
        public string AuthoringCategory { get; set; }

        /// <summary>
        /// 作者化布局的可见字段锚点，仅调整编辑器展示顺序。
        /// </summary>
        public string AuthoringDisplayAfter { get; set; }

        /// <summary>
        /// 按声明顺序移到锚点后的正式字段名，不改变构造参数顺序。
        /// </summary>
        public string[] AuthoringDisplayFields { get; set; }

        public GenerateMobaPlanActionSchemaAttribute(string actionName)
        {
            ActionName = actionName;
        }
    }

    /// <summary>
    /// 为同一份参数契约生成独立动作身份，复用主 Schema 的解析和运行时校验。
    /// </summary>
    [AttributeUsage(AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
    public sealed class MobaPlanActionSchemaVariantAttribute : Attribute
    {
        public MobaPlanActionSchemaVariantAttribute(string actionName, Type schemaType, string authoringDisplayName)
        {
            ActionName = actionName;
            SchemaType = schemaType;
            AuthoringDisplayName = authoringDisplayName;
        }

        public string ActionName { get; }
        public Type SchemaType { get; }
        public string AuthoringDisplayName { get; }

        /// <summary>
        /// 将主目录的可选单字段提升为本动作的作者化必填项，不改变运行时校验。
        /// </summary>
        public string[] AuthoringRequiredFields { get; set; }

        /// <summary>
        /// 将主目录的必填单字段降为本动作的作者化可选项，不改变运行时校验。
        /// </summary>
        public string[] AuthoringOptionalFields { get; set; }

        /// <summary>
        /// 显式确认变体与主动作共用追踪候选语义；默认只共用参数解析，不继承追踪声明。
        /// </summary>
        public bool ShareTraceCandidates { get; set; }
    }

    [AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
    public sealed class MobaPlanActionArgAttribute : Attribute
    {
        public MobaPlanActionArgKind Kind { get; }
        public double DefaultValue { get; }
        public bool Required { get; }
        public string[] Aliases { get; }
        public string DisplayName { get; set; }
        public double Min { get; set; } = double.NaN;
        public double Max { get; set; } = double.NaN;
        public bool ValidateEnum { get; set; } = true;

        /// <summary>
        /// 读取方法，接收具名参数字典、可选执行上下文和显式依赖的已解析参数，返回当前参数类型。
        /// </summary>
        public string ReaderMethod { get; set; }

        /// <summary>
        /// 特殊读取器可指定共享声明类型，未指定时读取 Schema 内的方法。
        /// </summary>
        public Type ReaderType { get; set; }

        /// <summary>
        /// 局部读取方法依赖的前置构造参数名，按方法签名顺序声明。
        /// </summary>
        public string[] ReaderInputs { get; set; }

        /// <summary>
        /// 必填标量仅检查参数存在性，保留已有宽松解析契约。
        /// </summary>
        public bool RequirePresenceOnly { get; set; }

        /// <summary>
        /// 既有目标读取器是否消费本次触发载荷；迁移时保持原解析契约。
        /// </summary>
        public bool UseTargetParseContext { get; set; } = true;

        /// <summary>
        /// 声明整数参数所引用的载荷字段实际读取种类，供生成目录和加载校验复用。
        /// </summary>
        public MobaPayloadFieldReadKind PayloadFieldReadKind { get; set; }

        /// <summary>
        /// 零表示未指定字段；仅在执行者已支持该缺省语义时声明。
        /// </summary>
        public bool PayloadFieldAllowsZero { get; set; }

        /// <summary>
        /// 仅在具有该载荷类型的执行分支读取字段时声明；其他分支仍保留参数值的缺省约束。
        /// </summary>
        public Type PayloadFieldReadOn { get; set; }

        /// <summary>
        /// 数值来源组合使用的标量回退字段正式名，引用此前声明的浮点参数。
        /// </summary>
        public string MagnitudeFallback { get; set; }

        /// <summary>
        /// 独立数值来源组合使用固定零回退，不依赖其他构造参数。
        /// </summary>
        public bool MagnitudeUseZeroFallback { get; set; }

        /// <summary>
        /// 默认校验公式项；仅既有无需加载期公式校验的契约可显式关闭。
        /// </summary>
        public bool ValidateMagnitudeTerms { get; set; } = true;

        /// <summary>
        /// 非空诊断声明启用公式时必须使用 Snapshot 并配置捕获目标；在运行时解析后检查。
        /// </summary>
        public string MagnitudeSnapshotCaptureError { get; set; }

        /// <summary>
        /// 是否要求提供数值来源组合或其回退字段之一。
        /// </summary>
        public bool RequireMagnitudeOrFallback { get; set; }

        /// <summary>
        /// 作者化至少一项必填的分组标识，与运行时校验独立。
        /// </summary>
        public string AuthoringRequiredGroup { get; set; }

        /// <summary>
        /// 提供作者化选项的枚举类型；整数参数也可引用。枚举参数可引用独立选项枚举，
        /// 但各选项数值必须由运行时枚举定义。该声明不改变运行时解析或校验。
        /// </summary>
        public Type AuthoringOptionEnum { get; set; }

        /// <summary>
        /// 枚举参数在作者化中保留整数输入，不生成选项列表。
        /// </summary>
        public bool AuthoringNumericEnum { get; set; }

        /// <summary>
        /// 仅隐藏作者化目录中的可选参数，保留运行时参数契约。
        /// </summary>
        public bool AuthoringHidden { get; set; }

        /// <summary>
        /// 明确声明整数或整数列表参数的编辑器选择器语义，不根据字段名称推断。
        /// </summary>
        public string AuthoringSemanticId { get; set; }

        /// <summary>
        /// 引用常量是否由编辑器的对应语义提供者校验；不改变运行时校验。
        /// </summary>
        public bool AuthoringValidateConstant { get; set; } = true;

        /// <summary>
        /// DomainValidated 由已有领域校验保证；ValidateExactAliases 生成完整别名匹配的可选常量校验。
        /// </summary>
        public MobaPlanActionConstantPolicy ConstantPolicy { get; set; }

        /// <summary>
        /// 默认沿用运行时必填性；存在性校验的既有参数可显式保留独立的作者化必填性。
        /// </summary>
        public bool AuthoringRequired { get; set; }

        public MobaPlanActionArgAttribute(
            MobaPlanActionArgKind kind,
            double defaultValue,
            bool required,
            params string[] aliases)
        {
            Kind = kind;
            DefaultValue = defaultValue;
            Required = required;
            AuthoringRequired = required;
            Aliases = aliases ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// 在自定义读取方法上声明可见输入字段，所有绑定该方法的动作复用同一投影。
    /// 不产生额外的运行时读取。
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class MobaPlanActionAuthoringFieldAttribute : Attribute
    {
        public string Name { get; }
        public MobaPlanActionArgKind Kind { get; }
        public bool Required { get; }

        /// <summary>
        /// 自定义投影仅声明已有领域校验保证的常量来源，不生成独立标量读取或校验。
        /// </summary>
        public MobaPlanActionConstantPolicy ConstantPolicy { get; set; }

        public MobaPlanActionAuthoringFieldAttribute(string name, MobaPlanActionArgKind kind, bool required = false)
        {
            Name = name;
            Kind = kind;
            Required = required;
        }
    }

    /// <summary>
    /// Demo MOBA 强类型动作结构描述基类。
    /// 新结构描述只需要提供配置中的动作名称以及参数解析规则。
    /// </summary>
    public abstract class MobaPlanActionSchemaBase<TActionArgs> : ITriggerActionParseContextAwareSchema<TActionArgs, IWorldResolver>
    {
        /// <summary>
        /// 生成的字段组契约，仅依赖参数键；加载和作者化校验共享规则、匹配及诊断。
        /// </summary>
        protected readonly struct MobaPlanActionPresenceConstraint
        {
            private readonly MobaPlanActionPresenceRuleKind _kind;
            private readonly string[] _firstAliases;
            private readonly string[] _secondAliases;
            private readonly string _message;
            private readonly MobaPlanActionPresenceMatch _match;
            private readonly bool _useLiteralDiagnostic;

            public MobaPlanActionPresenceConstraint(MobaPlanActionPresenceRuleKind kind, string[] firstAliases,
                string[] secondAliases, string message, MobaPlanActionPresenceMatch match, bool useLiteralDiagnostic = false)
            {
                _kind = kind;
                _firstAliases = firstAliases;
                _secondAliases = secondAliases;
                _message = message;
                _match = match;
                _useLiteralDiagnostic = useLiteralDiagnostic;
            }

            public string Validate(string actionName, ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args)
            {
                var first = false;
                var second = false;
                foreach (var arg in args)
                    if (Accumulate(arg.Key, ref first, ref second)) break;
                return ValidatePresence(actionName, first, second);
            }

            public string Validate(string actionName, IReadOnlyCollection<string> keys)
            {
                var first = false;
                var second = false;
                foreach (var key in keys)
                    if (Accumulate(key, ref first, ref second)) break;
                return ValidatePresence(actionName, first, second);
            }

            private bool Accumulate(string key, ref bool first, ref bool second)
            {
                first = first || Matches(key, _firstAliases);
                second = second || Matches(key, _secondAliases);
                return first && (second || _kind == MobaPlanActionPresenceRuleKind.Required);
            }

            private bool Matches(string key, string[] aliases)
            {
                switch (_match)
                {
                    case MobaPlanActionPresenceMatch.IndexedAliases:
                        return IsAlias(key, aliases);
                    case MobaPlanActionPresenceMatch.ExactAliases:
                        return MatchesExactAlias(key, aliases);
                    case MobaPlanActionPresenceMatch.OrdinalKeys:
                        foreach (var alias in aliases)
                            if (string.Equals(key, alias, StringComparison.Ordinal)) return true;
                        return false;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(_match));
                }
            }

            private string ValidatePresence(string actionName, bool first, bool second)
            {
                switch (_kind)
                {
                    case MobaPlanActionPresenceRuleKind.Required:
                        if (first) return null;
                        return _useLiteralDiagnostic ? _message : $"{actionName} is missing required parameter '{_message}'";
                    case MobaPlanActionPresenceRuleKind.MutualExclusion:
                        return first && second ? _message : null;
                    case MobaPlanActionPresenceRuleKind.CoPresence:
                        return first != second ? _message : null;
                    case MobaPlanActionPresenceRuleKind.Dependency:
                        return first && !second ? _message : null;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(_kind));
                }
            }
        }

        private const string BlackboardWriteTargetName = "target";
        private const string NumericWriteValueName = "value";

        protected abstract string ActionName { get; }

        public string ConfigActionName => ActionName;

        public ActionId ActionId => PlanActionRegisterUtil.GetActionId(ActionName);

        public Type ArgsType => typeof(TActionArgs);

        public abstract TActionArgs ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx);

        public virtual TActionArgs ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, in TriggerActionParseContext parseContext)
        {
            return ParseArgs(namedArgs, ctx);
        }

        public abstract bool TryValidateArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error);

        protected static float ReadFloat(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, float defaultValue, params string[] aliases)
        {
            return TryReadNumber(namedArgs, ctx, out var value, aliases) ? (float)value : defaultValue;
        }

        protected static int ReadInt(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, int defaultValue, params string[] aliases)
        {
            return TryReadNumber(namedArgs, ctx, out var value, aliases) ? (int)Math.Round(value) : defaultValue;
        }

        protected static bool ReadBool(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, bool defaultValue, params string[] aliases)
        {
            return TryReadNumber(namedArgs, ctx, out var value, aliases) ? value >= 0.5 : defaultValue;
        }

        protected static bool ReadBoolNonZero(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, bool defaultValue, params string[] aliases)
        {
            return TryReadNumber(namedArgs, ctx, out var value, aliases) ? value != 0 : defaultValue;
        }

        protected static TEnum ReadEnum<TEnum>(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, TEnum defaultValue, params string[] aliases)
            where TEnum : struct, Enum
        {
            return TryReadNumber(namedArgs, ctx, out var value, aliases) ? (TEnum)Enum.ToObject(typeof(TEnum), (int)Math.Round(value)) : defaultValue;
        }

        protected static bool TryReadNumber(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, out double value, params string[] aliases)
        {
            value = default;
            if (namedArgs == null || namedArgs.Count == 0 || aliases == null || aliases.Length == 0)
                return false;

            foreach (var kv in namedArgs)
            {
                if (!IsAlias(kv.Key, aliases))
                    continue;

                if (!TryResolveNumber(kv.Value, ctx, out value))
                {
                    value = default;
                    return false;
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// 读取输出绑定；未绑定时返回默认目标，不改变原有解析规则。
        /// </summary>
        protected static BlackboardWriteTarget ReadBlackboardTarget(Dictionary<string, ActionArgValue> namedArgs, params string[] aliases)
        {
            TryReadBlackboardTarget(namedArgs, out var target, aliases);
            return target;
        }

        protected static bool TryReadBlackboardTarget(
            Dictionary<string, ActionArgValue> namedArgs,
            out BlackboardWriteTarget target,
            params string[] aliases)
        {
            target = default;
            if (namedArgs == null || aliases == null || aliases.Length == 0) return false;
            foreach (var pair in namedArgs)
            {
                if (!IsAlias(pair.Key, aliases)) continue;
                if (pair.Value.Kind != ActionArgKind.BlackboardTarget) return false;
                target = pair.Value.BlackboardTarget;
                return true;
            }
            return false;
        }

        protected bool RequireBlackboardTarget(
            ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args,
            string displayName,
            out string error,
            params string[] aliases)
        {
            foreach (var pair in args)
            {
                if (!IsAlias(pair.Key, aliases)) continue;
                if (pair.Value.Kind == ActionArgKind.BlackboardTarget)
                {
                    error = null;
                    return true;
                }
                error = $"{ActionName} parameter '{displayName}' must be a BlackboardTarget";
                return false;
            }
            error = $"{ActionName} is missing required parameter '{displayName}'";
            return false;
        }

        protected bool RequireNumericValue(
            ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args,
            string displayName,
            out string error,
            params string[] aliases)
        {
            foreach (var pair in args)
            {
                if (!IsAlias(pair.Key, aliases)) continue;
                if (pair.Value.Kind == ActionArgKind.NumericValue)
                {
                    error = null;
                    return true;
                }
                error = $"{ActionName} parameter '{displayName}' must be numeric";
                return false;
            }
            error = $"{ActionName} is missing required parameter '{displayName}'";
            return false;
        }

        /// <summary>
        /// 读取黑板写入动作必填的目标；缺失或类型不符时抛出带动作名的异常。
        /// </summary>
        private protected BlackboardWriteTarget ReadRequiredBlackboardWriteTarget(Dictionary<string, ActionArgValue> namedArgs)
        {
            if (!TryReadBlackboardTarget(namedArgs, out var target, BlackboardWriteTargetName))
                throw new InvalidOperationException($"{ActionName} requires a BlackboardTarget parameter named '{BlackboardWriteTargetName}'.");
            return target;
        }

        /// <summary>
        /// 检查黑板写入动作是否提供了目标参数及其参数种类，不求值或检查实际黑板槽位。
        /// </summary>
        private protected bool TryValidateBlackboardWriteTarget(
            ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            return RequireBlackboardTarget(args, BlackboardWriteTargetName, out error, BlackboardWriteTargetName);
        }

        /// <summary>
        /// 严格读取数值黑板写入参数；先检查目标，数值解析失败时抛出带动作名的异常，不转换精度。
        /// </summary>
        private protected (BlackboardWriteTarget Target, double Value) ReadNumericBlackboardWriteArgs(
            Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            var target = ReadRequiredBlackboardWriteTarget(namedArgs);
            if (!TryReadNumber(namedArgs, ctx, out var value, NumericWriteValueName))
                throw new InvalidOperationException($"{ActionName} requires a numeric parameter named '{NumericWriteValueName}'.");
            return (target, value);
        }

        /// <summary>
        /// 按目标、数值的顺序检查参数形状；在校验阶段不求值数值引用。
        /// </summary>
        private protected bool TryValidateNumericBlackboardWriteArgs(
            ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            return TryValidateBlackboardWriteTarget(args, out error) &&
                RequireNumericValue(args, NumericWriteValueName, out error, NumericWriteValueName);
        }

        private static bool TryResolveNumber(ActionArgValue arg, ExecCtx<IWorldResolver> ctx, out double value)
        {
            if (arg.Kind != ActionArgKind.NumericValue)
            {
                value = default;
                return false;
            }
            if (arg.Ref.Kind == ENumericValueRefKind.Const)
            {
                value = arg.Ref.ConstValue;
                return true;
            }

            return NumericValueRefResolver.TryResolve(arg.Ref, default(object), ctx, out value);
        }

        protected static int[] ReadPositiveInts(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, params string[] aliases)
        {
            if (namedArgs == null || namedArgs.Count == 0 || aliases == null || aliases.Length == 0)
                return null;

            List<int> values = null;
            foreach (var kv in namedArgs)
            {
                if (!IsAlias(kv.Key, aliases))
                    continue;

                var value = (int)Math.Round(ResolveNumber(kv.Value, ctx));
                if (value <= 0)
                    continue;

                if (values == null)
                    values = new List<int>();
                values.Add(value);
            }

            return values == null || values.Count == 0 ? null : values.ToArray();
        }

        /// <summary>
        /// 匹配不区分大小写的完整字段名，不将列表下标解释为独立标量字段。
        /// </summary>
        protected static bool MatchesExactAlias(string key, string[] aliases)
        {
            if (string.IsNullOrEmpty(key) || aliases == null) return false;
            foreach (var alias in aliases)
                if (string.Equals(key, alias, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// 保留具名可选字段的存在性，不将解析得到的零值视为缺省。
        /// </summary>
        protected static bool HasExactArgument(Dictionary<string, ActionArgValue> args, params string[] aliases)
        {
            if (args == null) return false;
            foreach (var key in args.Keys)
                if (MatchesExactAlias(key, aliases)) return true;
            return false;
        }

        /// <summary>
        /// 保留运行时数值引用本身，未声明时返回默认值，不提前读取引用值。
        /// </summary>
        protected NumericValueRef ReadNumericReference(Dictionary<string, ActionArgValue> args, string displayName, params string[] aliases)
        {
            if (args == null) return default;
            foreach (var pair in args)
            {
                if (!MatchesExactAlias(pair.Key, aliases)) continue;
                if (pair.Value.Kind != ActionArgKind.NumericValue)
                    throw new ArgumentException($"{ActionName} parameter '{displayName}' must be numeric");
                return pair.Value.Ref;
            }
            return default;
        }

        /// <summary>
        /// 只读取完整名称匹配的第一个数值常量；动态引用不作为常量返回。
        /// </summary>
        protected static bool TryReadConstantNumber(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out double value, params string[] aliases)
        {
            value = default;
            foreach (var pair in args)
            {
                if (!MatchesExactAlias(pair.Key, aliases)) continue;
                if (pair.Value.Kind != ActionArgKind.NumericValue || pair.Value.Ref.Kind != ENumericValueRefKind.Const) return false;
                value = pair.Value.Ref.ConstValue;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 可选文本字段存在时必须为非空字符串，逐一校验匹配的别名。
        /// </summary>
        protected static bool ValidateOptionalString(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, string displayName, out string error, params string[] aliases)
        {
            foreach (var pair in args)
            {
                if (!MatchesExactAlias(pair.Key, aliases)) continue;
                if (!IsNonEmptyString(in pair))
                {
                    error = $"{displayName} must be a non-empty string";
                    return false;
                }
            }
            error = null;
            return true;
        }

        /// <summary>
        /// 可选常量字段存在时拒绝动态数值来源，逐一校验匹配的别名。
        /// </summary>
        protected static bool ValidateOptionalConstantNumber(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, string displayName, out string error, params string[] aliases)
        {
            foreach (var pair in args)
            {
                if (!MatchesExactAlias(pair.Key, aliases)) continue;
                if (pair.Value.Kind != ActionArgKind.NumericValue || pair.Value.Ref.Kind != ENumericValueRefKind.Const)
                {
                    error = $"{displayName} must be a constant number";
                    return false;
                }
            }
            error = null;
            return true;
        }

        /// <summary>
        /// 合并多个字段的完整别名集合，供跨字段存在性校验使用。
        /// </summary>
        protected static string[] CombineAliases(params string[][] fields)
        {
            var aliases = new List<string>();
            foreach (var field in fields) aliases.AddRange(field);
            return aliases.ToArray();
        }

        /// <summary>
        /// 按字典原有比较器检测完整键，不扩展大小写规则或列表下标匹配。
        /// </summary>
        protected static bool HasAnyNamedKey(Dictionary<string, ActionArgValue> namedArgs, params string[] keys)
        {
            foreach (var key in keys)
                if (namedArgs.ContainsKey(key)) return true;
            return false;
        }

        protected static bool HasAny(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, params string[] aliases)
        {
            if (aliases == null || aliases.Length == 0)
                return false;

            foreach (var kv in args)
            {
                if (IsAlias(kv.Key, aliases))
                    return true;
            }

            return false;
        }

        protected bool RequireAny(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, string displayName, out string error, params string[] aliases)
        {
            if (HasAny(args, aliases))
            {
                error = null;
                return true;
            }

            error = $"{ActionName} is missing required parameter '{displayName}'";
            return false;
        }

        /// <summary>
        /// 判断实际常量是否落在有限闭区间，整数模式不对输入做舍入。
        /// </summary>
        protected static bool IsInFiniteRange(double value, double min, double max, bool integral = false)
            => !double.IsNaN(value) && !double.IsInfinity(value) && value >= min && value <= max &&
                (!integral || value == Math.Truncate(value));

        private static bool IsNonEmptyString(in KeyValuePair<string, ActionArgValue> pair)
            => pair.Value.Kind == ActionArgKind.StringValue && !string.IsNullOrWhiteSpace(pair.Value.StringValue);

        /// <summary>
        /// 仅在两个完整别名各自的首个值都是数值常量时判断上下界倒置，不读取引用或填充缺省。
        /// </summary>
        protected static bool HasInvertedConstantBounds(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args,
            string[] lowerAliases, string[] upperAliases)
            => TryReadConstantNumber(args, out var lower, lowerAliases) &&
                TryReadConstantNumber(args, out var upper, upperAliases) && upper < lower;

        /// <summary>
        /// 描述可选常量的输入键匹配与值约束；每个 Schema 的约束表由生成器构建一次。
        /// </summary>
        protected readonly struct MobaPlanActionConstantConstraint
        {
            private readonly string[] _aliases;
            private readonly MobaPlanActionPresenceMatch _match;
            private readonly double _min;
            private readonly double _max;
            private readonly bool _integral;
            private readonly bool _text;
            private readonly bool _allowNumericReferences;
            private readonly string _diagnostic;

            public MobaPlanActionConstantConstraint(MobaPlanActionPresenceMatch match, string diagnostic, string[] aliases)
                : this(match, diagnostic, aliases, 0d, 0d, false, true, false) { }

            public MobaPlanActionConstantConstraint(MobaPlanActionPresenceMatch match, string diagnostic, string[] aliases,
                double min, double max, bool integral, bool allowNumericReferences)
                : this(match, diagnostic, aliases, min, max, integral, false, allowNumericReferences) { }

            private MobaPlanActionConstantConstraint(MobaPlanActionPresenceMatch match, string diagnostic, string[] aliases,
                double min, double max, bool integral, bool text, bool allowNumericReferences)
            {
                _aliases = aliases;
                _match = match;
                _min = min;
                _max = max;
                _integral = integral;
                _text = text;
                _allowNumericReferences = allowNumericReferences;
                _diagnostic = diagnostic;
            }

            internal bool IsText => _text;

            internal string Validate(in KeyValuePair<string, ActionArgValue> pair)
            {
                var matches = _match == MobaPlanActionPresenceMatch.IndexedAliases ? IsAlias(pair.Key, _aliases) :
                    _match == MobaPlanActionPresenceMatch.ExactAliases ? MatchesExactAlias(pair.Key, _aliases) :
                    Array.IndexOf(_aliases, pair.Key) >= 0;
                if (!matches) return null;
                var valid = _text ? IsNonEmptyString(in pair) : pair.Value.Kind == ActionArgKind.NumericValue &&
                    (pair.Value.Ref.Kind == ENumericValueRefKind.Const
                        ? IsInFiniteRange(pair.Value.Ref.ConstValue, _min, _max, _integral)
                        : _allowNumericReferences);
                return valid ? null : _diagnostic;
            }
        }

        /// <summary>
        /// 完整加载检查全部规则；作者化只检查与输入投影对应的规则。
        /// </summary>
        protected enum MobaPlanActionConstantProjection { All, Numeric, Text }

        /// <summary>
        /// 按实际参数顺序检查常量，不补省略值。
        /// </summary>
        protected static bool ValidateConstantArguments(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args,
            MobaPlanActionConstantConstraint[] constraints, MobaPlanActionConstantProjection projection, out string error)
        {
            foreach (ref readonly var pair in args)
                if (!ValidateConstantArgument(in pair, constraints, projection, out error)) return false;
            error = null;
            return true;
        }

        /// <summary>
        /// 检查当前实参的声明式约束，供完整加载按原始输入顺序穿插领域校验。
        /// </summary>
        protected static bool ValidateConstantArgument(in KeyValuePair<string, ActionArgValue> pair,
            MobaPlanActionConstantConstraint[] constraints, MobaPlanActionConstantProjection projection, out string error)
        {
            foreach (var constraint in constraints)
            {
                if ((projection == MobaPlanActionConstantProjection.Numeric && constraint.IsText) ||
                    (projection == MobaPlanActionConstantProjection.Text && !constraint.IsText)) continue;
                error = constraint.Validate(in pair);
                if (error != null) return false;
            }
            error = null;
            return true;
        }

        protected bool ValidateNumericRange(
            ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args,
            string displayName,
            double min,
            double max,
            out string error,
            params string[] aliases)
        {
            foreach (var pair in args)
            {
                if (!IsAlias(pair.Key, aliases)) continue;
                if (pair.Value.Kind != ActionArgKind.NumericValue)
                {
                    error = $"{ActionName} parameter '{displayName}' must be numeric";
                    return false;
                }

                if (pair.Value.Ref.Kind != ENumericValueRefKind.Const) continue;
                var value = pair.Value.Ref.ConstValue;
                if ((!double.IsNaN(min) && value < min) || (!double.IsNaN(max) && value > max))
                {
                    error = $"{ActionName} parameter '{displayName}' is outside range [{min}, {max}]";
                    return false;
                }
            }

            error = null;
            return true;
        }

        protected bool ValidateEnumValue<TEnum>(
            ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args,
            string displayName,
            out string error,
            params string[] aliases)
            where TEnum : struct, Enum
        {
            foreach (var pair in args)
            {
                if (!IsAlias(pair.Key, aliases)) continue;
                if (pair.Value.Kind != ActionArgKind.NumericValue)
                {
                    error = $"{ActionName} parameter '{displayName}' must be numeric";
                    return false;
                }

                if (pair.Value.Ref.Kind != ENumericValueRefKind.Const) continue;
                var value = (int)Math.Round(pair.Value.Ref.ConstValue);
                if (!Enum.IsDefined(typeof(TEnum), value))
                {
                    error = $"{ActionName} parameter '{displayName}' has undefined {typeof(TEnum).Name} value {value}";
                    return false;
                }
            }

            error = null;
            return true;
        }

        private static double ResolveNumber(ActionArgValue arg, ExecCtx<IWorldResolver> ctx)
        {
            if (arg.Kind != ActionArgKind.NumericValue)
                throw new InvalidOperationException($"Action argument '{arg.Name}' is not numeric.");
            if (arg.Ref.Kind == ENumericValueRefKind.Const)
            {
                return arg.Ref.ConstValue;
            }

            return NumericValueRefResolver.Resolve(arg.Ref, default(object), ctx);
        }

        protected static bool TryReadCurrentPayloadNumber(ExecCtx<IWorldResolver> ctx, in TriggerActionParseContext parseContext, int fieldId, out double value)
        {
            return TryResolvePayloadField(fieldId, ctx, in parseContext, out value);
        }

        protected static int ReadCurrentPayloadInt(ExecCtx<IWorldResolver> ctx, in TriggerActionParseContext parseContext, int fieldId, int defaultValue = 0)
        {
            return TryResolvePayloadField(fieldId, ctx, in parseContext, out var value) ? (int)Math.Round(value) : defaultValue;
        }

        protected static int ReadCurrentPayloadInt(ExecCtx<IWorldResolver> ctx, in TriggerActionParseContext parseContext, string fieldName, Func<string, int> resolveFieldId, int defaultValue = 0)
        {
            if (string.IsNullOrWhiteSpace(fieldName) || resolveFieldId == null)
            {
                return defaultValue;
            }

            return ReadCurrentPayloadInt(ctx, in parseContext, resolveFieldId(fieldName), defaultValue);
        }

        [Obsolete("Use overloads with TriggerActionParseContext to avoid hidden trigger payload state.")]
        protected static bool TryReadCurrentPayloadNumber(ExecCtx<IWorldResolver> ctx, int fieldId, out double value)
        {
            value = default;
            return false;
        }

        [Obsolete("Use overloads with TriggerActionParseContext to avoid hidden trigger payload state.")]
        protected static int ReadCurrentPayloadInt(ExecCtx<IWorldResolver> ctx, int fieldId, int defaultValue = 0)
        {
            return defaultValue;
        }

        [Obsolete("Use overloads with TriggerActionParseContext to avoid hidden trigger payload state.")]
        protected static int ReadCurrentPayloadInt(ExecCtx<IWorldResolver> ctx, string fieldName, Func<string, int> resolveFieldId, int defaultValue = 0)
        {
            if (string.IsNullOrWhiteSpace(fieldName) || resolveFieldId == null)
            {
                return defaultValue;
            }

            return ReadCurrentPayloadInt(ctx, resolveFieldId(fieldName), defaultValue);
        }

        private static bool TryResolvePayloadField(int fieldId, ExecCtx<IWorldResolver> ctx, in TriggerActionParseContext parseContext, out double value)
        {
            var triggerArgs = parseContext.TriggerArgs;
            if (triggerArgs is MobaTriggerConditionContext conditionContext)
            {
                triggerArgs = conditionContext.Payload;
            }

            if (ctx.Payloads != null && triggerArgs != null)
            {
                if (ctx.Payloads.TryGetDouble(in triggerArgs, fieldId, out value))
                {
                    return true;
                }
            }

            value = default;
            return false;
        }

        internal static bool IsAlias(string key, string[] aliases)
        {
            if (string.IsNullOrEmpty(key))
                return false;

            for (int i = 0; i < aliases.Length; i++)
            {
                var alias = aliases[i];
                if (string.Equals(key, alias, StringComparison.OrdinalIgnoreCase))
                    return true;

                if (HasIndexedAliasSuffix(key, alias))
                    return true;
            }

            return false;
        }

        private static bool HasIndexedAliasSuffix(string key, string alias)
        {
            if (string.IsNullOrEmpty(alias) || key.Length <= alias.Length)
            {
                return false;
            }

            if (!key.StartsWith(alias, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var start = alias.Length;
            if (key[start] == '_')
            {
                start++;
            }

            if (start >= key.Length)
            {
                return false;
            }

            for (int i = start; i < key.Length; i++)
            {
                if (!char.IsDigit(key[i]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
