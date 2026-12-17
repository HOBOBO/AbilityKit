using System;
using System.Collections.Generic;
using System.Reflection;
using AbilityKit.Deterministic;

namespace AbilityKit.BehaviorTree.Registry
{
    using AbilityKit.BehaviorTree.Definition;
    using AbilityKit.BehaviorTree.Nodes;

    /// <summary>
    /// 按区分大小写的类型标识保存节点描述，并通过注册工厂创建节点实例。
    /// </summary>
    public sealed class NodeRegistry
    {
        private readonly Dictionary<string, NodeDescriptor> _descriptors =
            new(StringComparer.Ordinal);

        /// <summary>
        /// 创建空注册中心；节点类型需要由接入方显式注册或扫描发现。
        /// </summary>
        public NodeRegistry() { }

        /// <summary>
        /// 提供当前描述的枚举视图，不生成快照也不承诺排序；枚举期间不要修改注册表。
        /// </summary>
        public IEnumerable<NodeDescriptor> Descriptors => _descriptors.Values;

        /// <summary>
        /// 按类型标识尝试查找描述；未注册时返回失败。
        /// </summary>
        public bool TryGetDescriptor(string typeId, out NodeDescriptor descriptor)
            => _descriptors.TryGetValue(typeId, out descriptor!);

        /// <summary>
        /// 判断指定类型标识是否已注册，不调用工厂。
        /// </summary>
        public bool Contains(string typeId) => _descriptors.ContainsKey(typeId);

        /// <summary>
        /// 校验并注册描述；拒绝重复类型标识，不覆盖现有条目。
        /// </summary>
        /// <exception cref="ArgumentException">类型标识为空或工厂为空。</exception>
        /// <exception cref="InvalidOperationException">类型标识已注册。</exception>
        public void Register(NodeDescriptor descriptor)
        {
            ValidateDescriptor(descriptor);
            if (_descriptors.ContainsKey(descriptor.TypeId))
                throw new InvalidOperationException($"BT node type '{descriptor.TypeId}' is already registered.");

            _descriptors.Add(descriptor.TypeId, descriptor);
        }

        /// <summary>
        /// 校验后写入描述；类型标识已存在时替换条目，仅影响后续查询和实例创建。
        /// </summary>
        public void RegisterOrReplace(NodeDescriptor descriptor)
        {
            ValidateDescriptor(descriptor);
            _descriptors[descriptor.TypeId] = descriptor;
        }

        /// <summary>
        /// 调用指定类型的工厂创建节点；工厂抛出的异常原样传播。
        /// </summary>
        /// <exception cref="InvalidOperationException">类型未注册，或工厂没有返回节点。</exception>
        public NodeBase CreateNode(string typeId)
        {
            if (!_descriptors.TryGetValue(typeId, out var descriptor))
                throw new InvalidOperationException($"Unknown BT node type '{typeId}'.");

            var node = descriptor.Factory();
            if (node == null)
                throw new InvalidOperationException($"BT node factory for '{typeId}' returned null.");

            return node;
        }

        /// <summary>
        /// 扫描程序集，注册带有节点类型特性的非抽象节点类，同标识以后遇到的描述覆盖。
        /// 扫描时通过无参构造创建实例，以判断是否提供自定义描述；返回处理的类型数量，而非新增键数量。
        /// 类型加载、实例构造或注册失败会中断扫描，先前写入的条目不回滚。
        /// </summary>
        public int ScanAssembly(Assembly assembly)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            var count = 0;

            foreach (var type in assembly.GetTypes())
            {
                var attribute = type.GetCustomAttribute<NodeTypeAttribute>();
                if (attribute == null || type.IsAbstract) continue;
                if (!typeof(NodeBase).IsAssignableFrom(type))
                    throw new InvalidOperationException(
                        $"Behavior tree node type '{type.FullName}' carries NodeType but does not derive from NodeBase.");

                NodeDescriptor descriptor;
                if (Activator.CreateInstance(type) is NodeDescriptorProvider provider)
                {
                    descriptor = provider.BuildDescriptor(attribute);
                }
                else
                {
                    var (minChildren, maxChildren) = DefaultChildCounts(attribute.Kind);
                    descriptor = new NodeDescriptor(
                        attribute.NodeTypeId, attribute.DisplayName, attribute.Category, attribute.Kind,
                        minChildren, maxChildren,
                        () => (NodeBase)Activator.CreateInstance(type)!);
                }
                RegisterOrReplace(descriptor);
                count++;
            }
            return count;
        }



        private static void ValidateDescriptor(NodeDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            if (string.IsNullOrEmpty(descriptor.TypeId))
                throw new ArgumentException("Descriptor TypeId must not be empty.", nameof(descriptor));
            if (descriptor.Factory == null)
                throw new ArgumentException("Descriptor Factory must not be null.", nameof(descriptor));
        }

        private static (int min, int max) DefaultChildCounts(NodeKind kind) => kind switch
        {
            NodeKind.Composite => (1, -1),
            NodeKind.Decorator => (1, 1),
            _ => (0, 0),
        };
    }
}
