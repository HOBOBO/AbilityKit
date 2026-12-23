#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Config.Authoring;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Editor.Utilities
{
    /// <summary>
    /// Implement in a business Editor assembly to contribute project-scoped trigger authoring types.
    /// The project must explicitly enable <see cref="Id"/> before the contribution is applied.
    /// </summary>
    public interface ITriggerAuthoringExtension
    {
        string Id { get; }
        void Register(TriggerAuthoringExtensionContext context);
    }

    /// <summary>
    /// 提供当前编辑目录中的配置字段及显式允许的间接字段 ID，不从显示目录推断可读性。
    /// </summary>
    internal interface ITriggerAuthoringPayloadOptionsProvider
    {
        /// <summary>
        /// 为实际规则入口提供替换载荷描述；返回空表示沿用目录描述。
        /// </summary>
        TriggerEventDefinitionData ResolveEventPayload(TriggerDefinitionData trigger, TriggerEventDefinitionData definition);
        IReadOnlyList<TriggerPayloadFieldData> GetConfiguredEventFields(TriggerDefinitionData trigger, TriggerEventDefinitionData definition);
        IReadOnlyList<TriggerAuthoringPayloadFieldId> GetEventFieldIds(TriggerDefinitionData trigger, TriggerEventDefinitionData definition);
    }

    /// <summary>
    /// 存储规范字段路径及其语义；不同入口只有两者相同才可共用。
    /// </summary>
    internal readonly struct TriggerAuthoringPayloadFieldId
    {
        internal TriggerAuthoringPayloadFieldId(string path, string meaning, bool supportsInt = true, Type payloadType = null)
        {
            Path = path;
            Meaning = meaning;
            SupportsInt = supportsInt;
            PayloadType = payloadType;
        }

        internal string Path { get; }
        internal string Meaning { get; }
        internal bool SupportsInt { get; }
        internal Type PayloadType { get; }
        internal int Id => TriggerPlanCompilerResolvers.ResolvePayloadFieldId(Path);

        internal static TriggerAuthoringPayloadFieldId[] Intersect(
            IReadOnlyList<IReadOnlyList<TriggerAuthoringPayloadFieldId>> contracts, TriggerParameterDescriptor parameter = null)
        {
            if (contracts == null || contracts.Count == 0 || contracts.Any(contract => contract == null))
                return Array.Empty<TriggerAuthoringPayloadFieldId>();

            bool Allows(TriggerAuthoringPayloadFieldId field) =>
                (parameter?.PayloadFieldReadType == TriggerValueType.Number || field.SupportsInt) &&
                (parameter?.PayloadFieldReadOn == null || (field.PayloadType != null && parameter.PayloadFieldReadOn.IsAssignableFrom(field.PayloadType)));
            return contracts[0].Where(field => Allows(field) && !string.IsNullOrWhiteSpace(field.Path) &&
                    !string.IsNullOrWhiteSpace(field.Meaning) && field.Id > 0 &&
                    contracts.All(contract => contract.Any(candidate => Allows(candidate) &&
                        string.Equals(candidate.Path, field.Path, StringComparison.Ordinal) &&
                        string.Equals(candidate.Meaning, field.Meaning, StringComparison.Ordinal)) &&
                        !contract.Any(candidate => string.Equals(candidate.Path, field.Path, StringComparison.Ordinal) &&
                            !string.Equals(candidate.Meaning, field.Meaning, StringComparison.Ordinal))))
                .GroupBy(field => field.Path, StringComparer.Ordinal).Select(group => group.First())
                .OrderBy(field => field.Path, StringComparer.Ordinal).ToArray();
        }
    }

    /// <summary>
    /// 为启用了相应扩展的项目提供只读调用方线索，不参与改号或删除。
    /// </summary>
    internal interface ITriggerAuthoringExternalReferenceProvider
    {
        /// <summary>
        /// 返回已索引的外部调用位置；传入有效规则视图时可以附加只读核对诊断。
        /// 读取失败应抛出异常，而不是返回空结果。
        /// </summary>
        IReadOnlyList<TriggerAuthoringExternalReference> FindExternalTriggerReferences(int triggerId,
            TriggerDefinitionData effectiveRule, ICollection<TriggerAuthoringDiagnostic> review);
    }

    /// <summary>
    /// 项目扩展提供的只读调用位置；导航由扩展实现，不参与模块重构。
    /// </summary>
    internal sealed class TriggerAuthoringExternalReference
    {
        internal TriggerAuthoringExternalReference(string label, string note, string navigationLabel = null, Action navigate = null)
        {
            Label = label;
            Note = note;
            NavigationLabel = navigationLabel;
            Navigate = navigate;
        }

        internal string Label { get; }
        internal string Note { get; }
        internal string NavigationLabel { get; }
        internal Action Navigate { get; }
    }

    public interface ITriggerAuthoringConditionCompiler
    {
        void Compile(TriggerAuthoringConditionCompilerContext context);
    }

    /// <summary>
    /// 已注册的条件编译器可同时实现参数校验；仅检查作者化输入，不执行谓词或生成计划节点。
    /// </summary>
    public interface ITriggerAuthoringConditionArgumentValidator
    {
        void ValidateArguments(TriggerAuthoringConditionArgumentContext context);
    }

    public sealed class TriggerAuthoringReferenceOption
    {
        public TriggerAuthoringReferenceOption(
            long value,
            string displayName,
            string group = null,
            string description = null)
        {
            Value = value;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? value.ToString() : displayName;
            Group = group ?? string.Empty;
            Description = description ?? string.Empty;
        }

        public long Value { get; }
        public string DisplayName { get; }
        public string Group { get; }
        public string Description { get; }
        public string Label => DisplayName + "  [" + Value + "]";
    }

    public sealed class TriggerAuthoringReferenceContext
    {
        internal TriggerAuthoringReferenceContext(TriggerAuthoringProjectAsset project)
        {
            Project = project;
        }

        public TriggerAuthoringProjectAsset Project { get; }
    }

    /// <summary>
    /// Supplies project-owned choices for an integer parameter semantic without changing its stored value shape.
    /// </summary>
    public interface ITriggerAuthoringReferenceProvider
    {
        string SemanticId { get; }
        TriggerValueType StorageType { get; }
        IReadOnlyList<TriggerAuthoringReferenceOption> GetOptions(TriggerAuthoringReferenceContext context);
        bool TryGet(
            long value,
            TriggerAuthoringReferenceContext context,
            out TriggerAuthoringReferenceOption option);
    }

    public interface ITriggerAuthoringReferenceLocator
    {
        bool TryGetTarget(
            long value,
            TriggerAuthoringReferenceContext context,
            out UnityEngine.Object target);
    }

    /// <summary>
    /// Describes a typed, read-only runtime value contributed by a business package.
    /// Use a "domain:key" path when the value is backed by a runtime numeric variable domain.
    /// </summary>
    public sealed class TriggerAuthoringValueSourceDescriptor
    {
        public TriggerAuthoringValueSourceDescriptor(
            string path,
            TriggerValueType type,
            string displayName,
            string description = null,
            string expressionName = null,
            bool canWrite = false,
            string blackboardName = null,
            string blackboardKey = null,
            string blackboardScope = null)
        {
            Path = path ?? string.Empty;
            Type = type;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? Path : displayName;
            Description = description ?? string.Empty;
            ExpressionName = expressionName ?? string.Empty;
            CanWrite = canWrite;
            BlackboardName = blackboardName ?? string.Empty;
            BlackboardKey = blackboardKey ?? string.Empty;
            BlackboardScope = blackboardScope ?? string.Empty;
            if (CanWrite && (string.IsNullOrWhiteSpace(BlackboardName) || string.IsNullOrWhiteSpace(BlackboardKey)))
                throw new ArgumentException("Writable runtime values require a Blackboard name and key.", nameof(blackboardName));
        }

        public string Path { get; }
        public TriggerValueType Type { get; }
        public string DisplayName { get; }
        public string Description { get; }
        public string ExpressionName { get; }
        public bool CanWrite { get; }
        public string BlackboardName { get; }
        public string BlackboardKey { get; }
        public string BlackboardScope { get; }
    }

    /// <summary>
    /// 条件参数校验与编译共用的读取和诊断入口；调用方不得修改作者化节点。
    /// </summary>
    public class TriggerAuthoringConditionArgumentContext
    {
        private readonly ICollection<TriggerAuthoringDiagnostic> _diagnostics;
        private readonly Action<string, string, string> _reportError;

        internal TriggerAuthoringConditionArgumentContext(
            TriggerNodeData node,
            string path,
            ICollection<TriggerAuthoringDiagnostic> diagnostics,
            Action<string, string, string> reportError)
        {
            Node = node;
            Path = path ?? string.Empty;
            _diagnostics = diagnostics;
            _reportError = reportError;
        }

        public TriggerNodeData Node { get; }
        public string Path { get; }

        public bool HasArgument(params string[] aliases)
        {
            return TriggerAuthoringArgumentPathResolver.FindValue(Node, aliases) != null;
        }

        /// <summary>
        /// 读取第一个匹配路径的数值常量，并按计划编译规则校验嵌套对象容器。
        /// </summary>
        public bool TryGetConstantNumber(out double value, params string[] aliases)
        {
            value = 0d;
            var source = TriggerAuthoringArgumentPathResolver.FindRuntimeValue(_diagnostics, Node, Path, aliases)?.Value;
            if (source == null || source.Source != TriggerValueSource.Constant) return false;
            if (source.Type == TriggerValueType.Integer)
            {
                value = source.IntegerValue;
                return true;
            }
            if (source.Type != TriggerValueType.Number) return false;
            value = source.NumberValue;
            return true;
        }

        public void ReportError(string code, string pathSuffix, string message)
        {
            _reportError(code, pathSuffix, message);
        }
    }

    public sealed class TriggerAuthoringConditionCompilerContext : TriggerAuthoringConditionArgumentContext
    {
        private readonly Func<bool, string[], TriggerAuthoringRuntimeValueRefDto> _compileArgument;
        private readonly Action<string, TriggerAuthoringRuntimeValueRefDto, TriggerAuthoringRuntimeValueRefDto> _emitFunction;
        private readonly Action<bool> _emitConstant;
        private readonly Action<string, string, double, string> _emitPayloadScaledComparison;

        internal TriggerAuthoringConditionCompilerContext(
            TriggerNodeData node,
            string path,
            ICollection<TriggerAuthoringDiagnostic> diagnostics,
            Func<bool, string[], TriggerAuthoringRuntimeValueRefDto> compileArgument,
            Action<string, TriggerAuthoringRuntimeValueRefDto, TriggerAuthoringRuntimeValueRefDto> emitFunction,
            Action<bool> emitConstant,
            Action<string, string, double, string> emitPayloadScaledComparison,
            Action<string, string, string> reportError)
            : base(node, path, diagnostics, reportError)
        {
            _compileArgument = compileArgument;
            _emitFunction = emitFunction;
            _emitConstant = emitConstant;
            _emitPayloadScaledComparison = emitPayloadScaledComparison;
        }

        public TriggerAuthoringRuntimeValueRefDto CompileArgument(bool required, params string[] aliases)
        {
            return _compileArgument(required, aliases ?? Array.Empty<string>());
        }

        public void EmitFunction(
            string functionKey,
            TriggerAuthoringRuntimeValueRefDto left = null,
            TriggerAuthoringRuntimeValueRefDto right = null)
        {
            _emitFunction(functionKey, left, right);
        }

        public void EmitConstant(bool value)
        {
            _emitConstant(value);
        }

        public void EmitPayloadScaledComparison(
            string leftPayloadField,
            string rightPayloadField,
            double rightScale,
            string compareOp)
        {
            _emitPayloadScaledComparison(leftPayloadField, rightPayloadField, rightScale, compareOp);
        }

    }

    public sealed class TriggerAuthoringExtensionContext
    {
        private readonly TriggerTypeDescriptorCatalog _types;
        private readonly List<TriggerEventDefinitionData> _events;
        private readonly TriggerAuthoringValueSourceCatalog _values;
        private readonly TriggerAuthoringReferenceCatalog _references;
        private readonly Dictionary<TriggerEventDefinitionData, (Type PayloadType, bool AuthoritativeFields)> _subscriptionPayloads;

        internal TriggerAuthoringExtensionContext(
            TriggerAuthoringProjectAsset project,
            TriggerTypeDescriptorCatalog types,
            List<TriggerEventDefinitionData> events,
            TriggerAuthoringValueSourceCatalog values,
            TriggerAuthoringReferenceCatalog references,
            Dictionary<TriggerEventDefinitionData, (Type PayloadType, bool AuthoritativeFields)> subscriptionPayloads = null)
        {
            Project = project;
            _types = types;
            _events = events;
            _values = values;
            _references = references;
            _subscriptionPayloads = subscriptionPayloads;
        }

        public TriggerAuthoringProjectAsset Project { get; }
        public bool AcceptsNodes => _types != null;
        public bool AcceptsEvents => _events != null;
        public bool AcceptsValueSources => _values != null;
        public bool AcceptsReferenceProviders => _references != null;

        public void RegisterCondition(TriggerTypeDescriptor descriptor)
        {
            RegisterNode(descriptor, TriggerNodeKind.Condition);
        }

        public void RegisterCondition(
            TriggerTypeDescriptor descriptor,
            ITriggerAuthoringConditionCompiler compiler)
        {
            RegisterNode(descriptor, TriggerNodeKind.Condition);
            if (_types != null && compiler != null)
                _types.RegisterConditionCompiler(descriptor.Type, compiler);
        }

        public void RegisterAction(TriggerTypeDescriptor descriptor)
        {
            RegisterNode(descriptor, TriggerNodeKind.Action);
        }

        public void RegisterValueSource(TriggerAuthoringValueSourceDescriptor descriptor)
        {
            if (_values == null) return;
            _values.Register(descriptor);
        }

        public void RegisterReferenceProvider(ITriggerAuthoringReferenceProvider provider)
        {
            if (_references == null) return;
            _references.Register(provider);
        }

        public void RegisterEvent(TriggerEventDefinitionData definition)
        {
            if (_events == null) return;
            if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
                throw new ArgumentException("事件扩展必须提供有效的事件定义。", nameof(definition));
            _events.Add(definition);
        }

        /// <summary>
        /// 注册由运行时订阅映射确定载荷类型的事件，项目目录不得用其他入口的类型覆盖其载荷。
        /// </summary>
        internal void RegisterSubscriptionEvent(TriggerEventDefinitionData definition, Type payloadType, bool authoritativeFields = false)
        {
            if (_events == null) return;
            if (payloadType == null || definition?.PayloadType != payloadType.FullName)
                throw new ArgumentException("订阅事件必须声明实际载荷类型的完整名称。", nameof(definition));
            RegisterEvent(definition);
            _subscriptionPayloads?.Add(definition, (payloadType, authoritativeFields));
        }

        private void RegisterNode(TriggerTypeDescriptor descriptor, TriggerNodeKind expectedKind)
        {
            if (_types == null) return;
            if (descriptor == null || descriptor.Kind != expectedKind)
                throw new ArgumentException($"节点扩展必须注册 {expectedKind} 描述符。", nameof(descriptor));
            _types.Register(descriptor);
        }
    }

    internal sealed class TriggerAuthoringValueSourceCatalog
    {
        private readonly List<TriggerAuthoringValueSourceDescriptor> _definitions =
            new List<TriggerAuthoringValueSourceDescriptor>();
        private readonly Dictionary<string, int> _indexes =
            new Dictionary<string, int>(StringComparer.Ordinal);

        public IReadOnlyList<TriggerAuthoringValueSourceDescriptor> Definitions => _definitions;

        public void Register(TriggerAuthoringValueSourceDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            if (string.IsNullOrWhiteSpace(descriptor.Path))
                throw new ArgumentException("Value source path is required.", nameof(descriptor));
            if (descriptor.Type == TriggerValueType.None ||
                descriptor.Type == TriggerValueType.Object ||
                descriptor.Type == TriggerValueType.Vector3 ||
                descriptor.Type == TriggerValueType.IntegerList)
                throw new ArgumentException("Value sources must use a scalar runtime type.", nameof(descriptor));

            if (_indexes.TryGetValue(descriptor.Path, out var index))
                _definitions[index] = descriptor;
            else
            {
                _indexes.Add(descriptor.Path, _definitions.Count);
                _definitions.Add(descriptor);
            }
        }

        public bool TryGet(string path, out TriggerAuthoringValueSourceDescriptor descriptor)
        {
            descriptor = null;
            return !string.IsNullOrWhiteSpace(path) &&
                   _indexes.TryGetValue(path, out var index) &&
                   (descriptor = _definitions[index]) != null;
        }

        public static TriggerAuthoringValueSourceCatalog CreateForProject(TriggerAuthoringProjectAsset project)
        {
            var catalog = new TriggerAuthoringValueSourceCatalog();
            RegisterBuiltIns(catalog);
            TriggerAuthoringExtensionRegistry.ApplyValues(project, catalog);
            return catalog;
        }

        private static void RegisterBuiltIns(TriggerAuthoringValueSourceCatalog catalog)
        {
            catalog.Register(new TriggerAuthoringValueSourceDescriptor("query.id", TriggerValueType.Integer, "查询 ID", expressionName: "context.query.id"));
            catalog.Register(new TriggerAuthoringValueSourceDescriptor("filter.param", TriggerValueType.Integer, "过滤参数", expressionName: "context.filter.param"));
            catalog.Register(new TriggerAuthoringValueSourceDescriptor("owner.actor_id", TriggerValueType.Integer, "所有者实体 ID", expressionName: "context.owner.actor_id"));
            catalog.Register(new TriggerAuthoringValueSourceDescriptor("caster.actor_id", TriggerValueType.Integer, "施法者实体 ID", expressionName: "context.caster.actor_id"));
            catalog.Register(new TriggerAuthoringValueSourceDescriptor("target.actor_id", TriggerValueType.Integer, "目标实体 ID", expressionName: "context.target.actor_id"));
            catalog.Register(new TriggerAuthoringValueSourceDescriptor("source.actor_id", TriggerValueType.Integer, "来源实体 ID", expressionName: "context.source.actor_id"));
            catalog.Register(new TriggerAuthoringValueSourceDescriptor("delta_time", TriggerValueType.Number, "帧间隔时间", expressionName: "context.delta_time"));
        }
    }

    internal sealed class TriggerAuthoringReferenceCatalog
    {
        private readonly Dictionary<string, ITriggerAuthoringReferenceProvider> _providers =
            new Dictionary<string, ITriggerAuthoringReferenceProvider>(StringComparer.Ordinal);
        private readonly HashSet<string> _loggedFailures = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _failedProviders = new HashSet<string>(StringComparer.Ordinal);
        private readonly TriggerAuthoringReferenceContext _context;

        private TriggerAuthoringReferenceCatalog(TriggerAuthoringProjectAsset project)
        {
            _context = new TriggerAuthoringReferenceContext(project);
        }

        public void Register(ITriggerAuthoringReferenceProvider provider)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            var semanticId = provider.SemanticId?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(semanticId))
                throw new ArgumentException("Reference provider semantic ID is required.", nameof(provider));
            if (provider.StorageType != TriggerValueType.Integer)
                throw new ArgumentException("Reference providers currently require Integer storage.", nameof(provider));
            if (_providers.ContainsKey(semanticId))
                throw new ArgumentException("Duplicate reference provider semantic ID: " + semanticId + ".", nameof(provider));
            _providers.Add(semanticId, provider);
        }

        public bool TryGetProvider(
            string semanticId,
            TriggerValueType storageType,
            out ITriggerAuthoringReferenceProvider provider)
        {
            provider = null;
            return !string.IsNullOrWhiteSpace(semanticId) &&
                   _providers.TryGetValue(semanticId, out provider) &&
                   (provider.StorageType == storageType ||
                    provider.StorageType == TriggerValueType.Integer &&
                    storageType == TriggerValueType.IntegerList);
        }

        public IReadOnlyList<TriggerAuthoringReferenceOption> GetOptions(
            string semanticId,
            TriggerValueType storageType)
        {
            if (!TryGetProvider(semanticId, storageType, out var provider))
                return Array.Empty<TriggerAuthoringReferenceOption>();
            try
            {
                return provider.GetOptions(_context) ?? Array.Empty<TriggerAuthoringReferenceOption>();
            }
            catch (Exception ex)
            {
                LogFailureOnce(semanticId, "options", ex);
                return Array.Empty<TriggerAuthoringReferenceOption>();
            }
        }

        public bool IsOperational(string semanticId)
        {
            return !string.IsNullOrWhiteSpace(semanticId) && !_failedProviders.Contains(semanticId);
        }

        public bool TryResolve(
            string semanticId,
            TriggerValueType storageType,
            long value,
            out TriggerAuthoringReferenceOption option)
        {
            option = null;
            if (!TryGetProvider(semanticId, storageType, out var provider)) return false;
            try
            {
                return provider.TryGet(value, _context, out option) && option != null;
            }
            catch (Exception ex)
            {
                LogFailureOnce(semanticId, "resolve", ex);
                return false;
            }
        }

        public bool TryGetTarget(
            string semanticId,
            TriggerValueType storageType,
            long value,
            out UnityEngine.Object target)
        {
            target = null;
            if (!TryGetProvider(semanticId, storageType, out var provider) ||
                !(provider is ITriggerAuthoringReferenceLocator locator))
                return false;
            try
            {
                return locator.TryGetTarget(value, _context, out target) && target != null;
            }
            catch (Exception ex)
            {
                LogFailureOnce(semanticId, "locate", ex);
                return false;
            }
        }

        public bool CanLocate(string semanticId, TriggerValueType storageType)
        {
            return TryGetProvider(semanticId, storageType, out var provider) &&
                   provider is ITriggerAuthoringReferenceLocator;
        }

        public static TriggerAuthoringReferenceCatalog CreateForProject(TriggerAuthoringProjectAsset project)
        {
            var catalog = new TriggerAuthoringReferenceCatalog(project);
            TriggerAuthoringExtensionRegistry.ApplyReferences(project, catalog);
            return catalog;
        }

        private void LogFailureOnce(string semanticId, string operation, Exception exception)
        {
            _failedProviders.Add(semanticId);
            var key = semanticId + ":" + operation;
            if (!_loggedFailures.Add(key)) return;
            Debug.LogError(
                "[TriggerAuthoring] Reference provider '" + semanticId + "' failed during " +
                operation + ": " + exception);
        }
    }

    internal static class TriggerAuthoringExtensionRegistry
    {
        internal static IReadOnlyList<ITriggerAuthoringPayloadOptionsProvider> GetPayloadOptionsProviders(TriggerAuthoringProjectAsset project) =>
            project == null || project.ExtensionIds.Count == 0 ? Array.Empty<ITriggerAuthoringPayloadOptionsProvider>() :
                CreateExtensions().Where(extension => project.ExtensionIds.Contains(extension.Id))
                    .OfType<ITriggerAuthoringPayloadOptionsProvider>().ToArray();

        internal static (bool Available, List<TriggerAuthoringExternalReference> Locations, List<string> Errors,
            List<TriggerAuthoringDiagnostic> Review) FindExternalTriggerReferences(
            TriggerAuthoringProjectAsset project,
            int triggerId, TriggerDefinitionData effectiveRule = null)
        {
            var locations = new List<TriggerAuthoringExternalReference>();
            var errors = new List<string>();
            var review = new List<TriggerAuthoringDiagnostic>();
            if (project == null || triggerId <= 0 || project.ExtensionIds.Count == 0)
                return (false, locations, errors, review);

            var enabled = new HashSet<string>(project.ExtensionIds, StringComparer.Ordinal);
            var queried = new HashSet<string>(StringComparer.Ordinal);
            var available = false;
            foreach (var extension in CreateExtensions())
            {
                var id = extension.Id?.Trim() ?? string.Empty;
                if (!enabled.Contains(id) || !queried.Add(id) ||
                    !(extension is ITriggerAuthoringExternalReferenceProvider provider)) continue;
                available = true;
                try
                {
                    locations.AddRange(provider.FindExternalTriggerReferences(triggerId, effectiveRule, review));
                }
                catch (Exception error)
                {
                    errors.Add($"{id}：{error.Message}");
                    Debug.LogException(error, project);
                }
            }

            return (available, locations, errors, review);
        }

        public static void ApplyTypes(
            TriggerAuthoringProjectAsset project,
            TriggerTypeDescriptorCatalog catalog)
        {
            if (project == null || catalog == null) return;
            Apply(project, catalog, null, null, null);
        }

        public static List<TriggerEventDefinitionData> GetEvents(TriggerAuthoringProjectAsset project,
            Dictionary<TriggerEventDefinitionData, (Type PayloadType, bool AuthoritativeFields)> subscriptionPayloads = null)
        {
            var result = new List<TriggerEventDefinitionData>();
            if (project != null) Apply(project, null, result, null, null, subscriptionPayloads);
            return result;
        }

        public static void ApplyValues(
            TriggerAuthoringProjectAsset project,
            TriggerAuthoringValueSourceCatalog catalog)
        {
            if (project == null || catalog == null) return;
            Apply(project, null, null, catalog, null);
        }

        public static void ApplyReferences(
            TriggerAuthoringProjectAsset project,
            TriggerAuthoringReferenceCatalog catalog)
        {
            if (project == null || catalog == null) return;
            Apply(project, null, null, null, catalog);
        }

        public static List<string> GetAvailableExtensionIds()
        {
            var result = new List<string>();
            var extensions = CreateExtensions();
            for (var i = 0; i < extensions.Count; i++)
            {
                var id = extensions[i].Id?.Trim();
                if (!string.IsNullOrEmpty(id) && !result.Contains(id)) result.Add(id);
            }
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        private static void Apply(
            TriggerAuthoringProjectAsset project,
            TriggerTypeDescriptorCatalog types,
            List<TriggerEventDefinitionData> events,
            TriggerAuthoringValueSourceCatalog values,
            TriggerAuthoringReferenceCatalog references,
            Dictionary<TriggerEventDefinitionData, (Type PayloadType, bool AuthoritativeFields)> subscriptionPayloads = null)
        {
            var enabled = new HashSet<string>(project.ExtensionIds, StringComparer.Ordinal);
            if (enabled.Count == 0) return;
            var extensions = CreateExtensions();
            var applied = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < extensions.Count; i++)
            {
                var extension = extensions[i];
                var id = extension.Id?.Trim() ?? string.Empty;
                if (!enabled.Contains(id)) continue;
                if (!applied.Add(id))
                {
                    types?.ReportExtensionError(id, "存在多个实现。");
                    Debug.LogError($"[TriggerAuthoring] 扩展 ID '{id}' 存在重复实现，已忽略后续实现。", project);
                    continue;
                }
                try
                {
                    extension.Register(new TriggerAuthoringExtensionContext(
                        project,
                        types,
                        events,
                        values,
                        references,
                        subscriptionPayloads));
                }
                catch (Exception ex)
                {
                    types?.ReportExtensionError(id, $"节点注册失败：{ex.Message}");
                    Debug.LogError(
                        $"[TriggerAuthoring] 扩展 '{id}' 注册失败：{ex}",
                        project);
                }
            }

            if (types != null)
                foreach (var id in project.ExtensionIds)
                    if (!applied.Contains(id))
                        types.ReportExtensionError(id, "未找到可加载的实现。");
        }

        private static List<ITriggerAuthoringExtension> CreateExtensions()
        {
            var types = TypeCache.GetTypesDerivedFrom<ITriggerAuthoringExtension>();
            var result = new List<ITriggerAuthoringExtension>();
            foreach (var type in types)
            {
                if (type == null || type.IsAbstract || type.IsInterface || type.ContainsGenericParameters) continue;
                try
                {
                    if (Activator.CreateInstance(type) is ITriggerAuthoringExtension extension)
                        result.Add(extension);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[TriggerAuthoring] 无法创建扩展 '{type.FullName}'：{ex}");
                }
            }
            result.Sort((left, right) => string.Compare(
                left.GetType().FullName,
                right.GetType().FullName,
                StringComparison.Ordinal));
            return result;
        }
    }
}
#endif
