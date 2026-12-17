using System;
using System.Collections.Generic;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Registry;

namespace AbilityKit.BehaviorTree.Authoring
{
    /// <summary>
    /// 在单棵树定义内按需查找和改写黑板键引用。
    /// 范围限于注册描述中标为黑板键引用的字符串属性，以及子树绑定的父侧键；不会遍历被引用的子树或改写未标记的字符串。
    /// </summary>
    public static class KeyReferenceIndex
    {
        /// <summary>
        /// 按序号比较查找指定键名的引用，不要求该键已有黑板声明，也不修改定义。
        /// </summary>
        /// <param name="definition">待扫描的树定义；为空时返回空列表。</param>
        /// <param name="registry">用来识别键引用属性的节点注册中心；为空时返回空列表，未注册的类型只检查其子树绑定。</param>
        /// <param name="keyName">待查键名；为空引用或空字符串时返回空列表。</param>
        /// <returns>按节点顺序收集的节点标识及属性名；每个匹配的父侧绑定以同一属性路径分别返回。</returns>
        public static List<(string NodeId, string PropertyName)> FindReferences(
            TreeDefinition definition,
            NodeRegistry registry,
            string keyName)
        {
            var result = new List<(string, string)>();
            if (definition == null || registry == null || string.IsNullOrEmpty(keyName)) return result;

            foreach (var node in definition.Nodes)
            {
                if (node.SubtreeBlackboard != null)
                {
                    foreach (var binding in node.SubtreeBlackboard.Bindings)
                    {
                        if (string.Equals(binding.ParentKey, keyName, StringComparison.Ordinal))
                            result.Add((node.Id, "subtreeBlackboard.bindings.parentKey"));
                    }
                }

                if (!registry.TryGetDescriptor(node.Type, out var descriptor)) continue;

                var keyRefFields = new HashSet<string>(StringComparer.Ordinal);
                foreach (var field in descriptor.PropertySchema)
                {
                    if (field.Kind == PropertyFieldKind.BlackboardKeyRef) keyRefFields.Add(field.Name);
                }

                foreach (var pair in node.Properties.Values)
                {
                    if (!keyRefFields.Contains(pair.Key)) continue;
                    if (pair.Value.TryGetString(out var value)
                        && string.Equals(value, keyName, StringComparison.Ordinal))
                    {
                        result.Add((node.Id, pair.Key));
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 原地重命名当前树的黑板键声明，并同步改写匹配的节点属性和子树绑定父侧键；子树侧键保持不变。
        /// 新旧键名按序号比较，相同时不改动，也不检查声明是否存在。
        /// </summary>
        /// <param name="definition">要原地修改的树定义。</param>
        /// <param name="registry">用来识别键引用属性的节点注册中心；未注册的类型只更新其子树绑定。</param>
        /// <param name="oldName">现有黑板键名。</param>
        /// <param name="newName">替换后的黑板键名。</param>
        /// <returns>被改写引用的节点标识及属性名，不包含黑板键声明本身。</returns>
        /// <exception cref="ArgumentNullException">树定义为空。</exception>
        /// <exception cref="ArgumentException">旧键名或新键名为空引用或空字符串。</exception>
        /// <exception cref="InvalidOperationException">旧键未声明，或新键名已被另一条声明占用。</exception>
        public static List<(string NodeId, string PropertyName)> RenameKey(
            TreeDefinition definition,
            NodeRegistry registry,
            string oldName,
            string newName)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (string.IsNullOrEmpty(oldName)) throw new ArgumentException("oldName 不能为空。", nameof(oldName));
            if (string.IsNullOrEmpty(newName)) throw new ArgumentException("newName 不能为空。", nameof(newName));
            if (string.Equals(oldName, newName, StringComparison.Ordinal)) return new List<(string, string)>();

            BlackboardKeyDefinition? target = null;
            foreach (var key in definition.Blackboard.Keys)
            {
                if (string.Equals(key.Name, oldName, StringComparison.Ordinal)) target = key;
                else if (string.Equals(key.Name, newName, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"黑板 key '{newName}' 已存在。");
                }
            }
            if (target == null) throw new InvalidOperationException($"黑板 key '{oldName}' 不存在。");

            var affected = new List<(string, string)>();
            foreach (var node in definition.Nodes)
            {
                if (node.SubtreeBlackboard != null)
                {
                    foreach (var binding in node.SubtreeBlackboard.Bindings)
                    {
                        if (!string.Equals(binding.ParentKey, oldName, StringComparison.Ordinal)) continue;
                        binding.ParentKey = newName;
                        affected.Add((node.Id, "subtreeBlackboard.bindings.parentKey"));
                    }
                }

                if (!registry.TryGetDescriptor(node.Type, out var descriptor)) continue;
                foreach (var field in descriptor.PropertySchema)
                {
                    if (field.Kind != PropertyFieldKind.BlackboardKeyRef) continue;
                    if (!node.Properties.TryGet(field.Name, out var value)) continue;
                    if (!value.TryGetString(out var refName)
                        || !string.Equals(refName, oldName, StringComparison.Ordinal)) continue;

                    node.Properties.Set(field.Name, PropertyValue.Of(newName));
                    affected.Add((node.Id, field.Name));
                }
            }

            target.Name = newName;
            return affected;
        }
    }

}
