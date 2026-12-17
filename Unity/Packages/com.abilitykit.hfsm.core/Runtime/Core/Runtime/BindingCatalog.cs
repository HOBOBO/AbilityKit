#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 收集用于校验和选项展示的绑定元数据，不提供运行时工厂。
    /// </summary>
    public sealed class BindingCatalog
    {
        private readonly Dictionary<BindingIdentity, BindingDescriptor> _descriptors =
            new Dictionary<BindingIdentity, BindingDescriptor>();
        private readonly List<BindingCatalogIssue> _issues = new List<BindingCatalogIssue>();

        /// <summary>
        /// 返回描述项快照，依次按绑定种类、类别文字和键的序号顺序排列。
        /// </summary>
        public IReadOnlyList<BindingDescriptor> Descriptors => _descriptors.Values
            .OrderBy(item => item.Kind)
            .ThenBy(item => item.Category, StringComparer.Ordinal)
            .ThenBy(item => item.Key, StringComparer.Ordinal)
            .ToArray();

        /// <summary>
        /// 返回问题列表的只读视图，随后添加的问题也会显示在视图中。
        /// </summary>
        public IReadOnlyList<BindingCatalogIssue> Issues => _issues.AsReadOnly();

        /// <summary>
        /// 追加调用方提供的诊断问题；空引用不接受。
        /// </summary>
        public void AddIssue(BindingCatalogIssue issue)
        {
            if (issue == null) throw new ArgumentNullException(nameof(issue));
            _issues.Add(issue);
        }

        /// <summary>
        /// 按绑定种类与键登记描述；组合键重复时抛出异常并保留原条目。
        /// </summary>
        public void Register(BindingDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            var identity = new BindingIdentity(descriptor.Kind, descriptor.Key);
            if (!_descriptors.TryAdd(identity, descriptor))
                throw new InvalidOperationException(
                    $"HFSM {descriptor.Kind} binding '{descriptor.Key}' is already described.");
        }

        /// <summary>
        /// 判断是否存在指定种类和键的描述；空键直接返回假。
        /// </summary>
        public bool Contains(BindingKind kind, string key)
        {
            return !string.IsNullOrEmpty(key) && _descriptors.ContainsKey(new BindingIdentity(kind, key));
        }

        /// <summary>
        /// 按种类和键查询已登记的元数据，未命中时输出空引用并返回假。
        /// </summary>
        public bool TryGetDescriptor(BindingKind kind, string key, out BindingDescriptor descriptor)
        {
            return _descriptors.TryGetValue(new BindingIdentity(kind, key), out descriptor!);
        }

        /// <summary>
        /// 扫描程序集类型上的绑定特性并返回成功登记数；重复或无效描述记为问题，程序集类型加载失败向外传播。
        /// </summary>
        public int ScanAssembly(Assembly assembly)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            var count = 0;
            foreach (var type in assembly.GetTypes())
            {
                foreach (var attribute in type.GetCustomAttributes<BindingAttribute>(false))
                {
                    try
                    {
                        Register(new BindingDescriptor(
                            attribute.Kind,
                            attribute.Key,
                            attribute.DisplayName,
                            attribute.Category,
                            attribute.Description,
                            type));
                        count++;
                    }
                    catch (InvalidOperationException exception)
                    {
                        AddIssue(new BindingCatalogIssue(
                            "HFSMBIND001", attribute.Kind, attribute.Key, exception.Message));
                    }
                    catch (ArgumentException exception)
                    {
                        AddIssue(new BindingCatalogIssue(
                            "HFSMBIND004", attribute.Kind, attribute.Key, exception.Message));
                    }
                }
            }

            return count;
        }

        /// <summary>
        /// 以绑定种类和区分大小写的键区分目录条目。
        /// </summary>
        private readonly struct BindingIdentity : IEquatable<BindingIdentity>
        {
            public BindingIdentity(BindingKind kind, string key)
            {
                Kind = kind;
                Key = key ?? string.Empty;
            }

            private BindingKind Kind { get; }

            private string Key { get; }

            public bool Equals(BindingIdentity other) =>
                Kind == other.Kind && string.Equals(Key, other.Key, StringComparison.Ordinal);

            public override bool Equals(object? obj) => obj is BindingIdentity other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((int)Kind * 397) ^ StringComparer.Ordinal.GetHashCode(Key);
                }
            }
        }
    }
}
