using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 描述可校验、展开并实例化的行为树配置，不包含节点的运行状态。
    /// </summary>
    public sealed class TreeDefinition
    {
        /// <summary>
        /// 当前树定义采用的格式版本，与运行时快照版本独立。
        /// </summary>
        public const int CurrentFormatVersion = 1;

        /// <summary>
        /// 树定义的标识，用于定义查找、展开和节点来源追踪。
        /// </summary>
        public string TreeId { get; set; } = "";
        /// <summary>
        /// 此定义的格式版本，默认使用当前格式。
        /// </summary>
        public int FormatVersion { get; set; } = CurrentFormatVersion;
        /// <summary>
        /// 作为遍历和执行入口的节点标识。
        /// </summary>
        public string RootNodeId { get; set; } = "";
        /// <summary>
        /// 本树声明的节点集合；子节点关系由各节点的子节点标识列表指定。
        /// </summary>
        public List<NodeDefinition> Nodes { get; set; } = new();
        /// <summary>
        /// 本树声明的黑板键及初始值。
        /// </summary>
        public BlackboardSchema Blackboard { get; set; } = new();

        /// <summary>
        /// 按定义中的节点、子节点、绑定和黑板键顺序折叠内容，并按属性字典的枚举顺序折叠属性。
        /// 结果用于运行时快照兼容性校验；定义重排可能改变哈希。
        /// </summary>
        public long ComputeDefinitionHash()
        {
            var hash = DeterministicHash.Combine(DeterministicHash.OffsetBasis, (long)FormatVersion);
            hash = DeterministicHash.Combine(hash, HashString(RootNodeId));

            var ordered = new List<NodeDefinition>(Nodes);
            ordered.Sort(static (a, b) => string.CompareOrdinal(a.Id, b.Id));
            foreach (var node in ordered)
            {
                hash = DeterministicHash.Combine(hash, HashString(node.Id));
                hash = DeterministicHash.Combine(hash, HashString(node.Type));
                foreach (var childId in node.ChildIds)
                {
                    hash = DeterministicHash.Combine(hash, HashString(childId));
                }

                if (node.SubtreeBlackboard != null)
                {
                    hash = DeterministicHash.Combine(hash, node.SubtreeBlackboard.IsolateUnmappedKeys ? 1L : 0L);
                    foreach (var binding in node.SubtreeBlackboard.Bindings)
                    {
                        hash = DeterministicHash.Combine(hash, HashString(binding.SubtreeKey));
                        hash = DeterministicHash.Combine(hash, HashString(binding.ParentKey));
                    }
                }

                hash = DeterministicHash.Combine(hash, (long)node.Properties.Values.Count);
                foreach (var pair in node.Properties.Values)
                {
                    hash = DeterministicHash.Combine(hash, HashString(pair.Key));
                    hash = DeterministicHash.Combine(hash, (long)pair.Value.Type);
                    hash = DeterministicHash.Combine(hash, HashPropertyValue(pair.Value));
                }
            }

            hash = DeterministicHash.Combine(hash, (long)Blackboard.Keys.Count);
            foreach (var key in Blackboard.Keys)
            {
                hash = DeterministicHash.Combine(hash, HashString(key.Name));
                hash = DeterministicHash.Combine(hash, (long)key.Type);
                if (key.Default != null)
                {
                    hash = DeterministicHash.Combine(hash, HashPropertyValue(key.Default));
                }
            }

            return hash;
        }

        /// <summary>
        /// 复制节点、属性、子节点列表、子树绑定及黑板键和初始值。
        /// 对副本中可变配置的修改不会回写源定义。
        /// </summary>
        public TreeDefinition DeepClone()
        {
            var clone = new TreeDefinition
            {
                TreeId = TreeId,
                FormatVersion = FormatVersion,
                RootNodeId = RootNodeId,
            };

            foreach (var node in Nodes)
            {
                var nodeClone = new NodeDefinition
                {
                    Id = node.Id,
                    Type = node.Type,
                    SubtreeBlackboard = CloneSubtreeBlackboard(node.SubtreeBlackboard),
                };
                foreach (var property in node.Properties.Values)
                {
                    nodeClone.Properties.Set(property.Key, CloneValue(property.Value));
                }

                nodeClone.ChildIds.AddRange(node.ChildIds);
                clone.Nodes.Add(nodeClone);
            }

            foreach (var key in Blackboard.Keys)
            {
                clone.Blackboard.Keys.Add(new BlackboardKeyDefinition
                {
                    Name = key.Name,
                    Type = key.Type,
                    Default = key.Default == null ? null : CloneValue(key.Default),
                });
            }

            return clone;
        }

        private static SubtreeBlackboardConfiguration? CloneSubtreeBlackboard(
            SubtreeBlackboardConfiguration? source)
        {
            if (source == null) return null;
            var clone = new SubtreeBlackboardConfiguration
            {
                IsolateUnmappedKeys = source.IsolateUnmappedKeys,
            };
            foreach (var binding in source.Bindings)
            {
                clone.Bindings.Add(new SubtreeBlackboardBinding
                {
                    SubtreeKey = binding.SubtreeKey,
                    ParentKey = binding.ParentKey,
                });
            }
            return clone;
        }

        private static long HashPropertyValue(PropertyValue value) => value.Type switch
        {
            ValueType.Bool => value.BoolValue ? 1 : 0,
            ValueType.Int64 => value.Int64Value,
            ValueType.Fixed64 => value.Fixed64Raw,
            ValueType.String => HashString(value.StringValue),
            _ => 0,
        };

        internal static PropertyValue CloneValue(PropertyValue value) => value.Type switch
        {
            ValueType.Bool => PropertyValue.Of(value.BoolValue),
            ValueType.Int64 => PropertyValue.Of(value.Int64Value),
            ValueType.Fixed64 => PropertyValue.Of(Fixed64.FromRaw(value.Fixed64Raw)),
            ValueType.String => PropertyValue.Of(value.StringValue),
            _ => throw new InvalidOperationException($"Unsupported behavior tree value type '{value.Type}'."),
        };

        internal static long HashString(string value)
        {
            var hash = DeterministicHash.OffsetBasis;
            foreach (var c in value)
            {
                hash = DeterministicHash.Combine(hash, (long)c);
            }
            return hash;
        }




    }
}
