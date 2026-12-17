using System;
using System.Collections.Generic;
using AbilityKit.Attributes.Formula;
using AbilityKit.Attributes.Constraint;

namespace AbilityKit.Attributes.Core
{
    /// <summary>
    /// 属性注册表。
    /// 核心实现，支持 IAttributeRegistry 接口。
    /// 
    /// 重构说明：
    /// - 实现 IAttributeRegistry 接口
    /// - 提供静态 DefaultRegistry 属性用于向后兼容
    /// - 支持属性依赖关系管理
    /// </summary>
    public sealed class AttributeRegistry : IAttributeRegistry
    {
        /// <summary>
        /// 保存注册编号所对应的名称和当前属性定义。
        /// </summary>
        private sealed class Node
        {
            public string Name;
            public AttributeDef Def;
        }

        private readonly Dictionary<string, int> _byName = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<Node> _nodes = new List<Node>(128);

        private readonly Dictionary<int, List<AttributeId>> _dependents = new Dictionary<int, List<AttributeId>>(128);

        private bool _frozen;

        /// <summary>
        /// 默认注册表实例（向后兼容）
        /// </summary>
        public static AttributeRegistry DefaultRegistry { get; } = new AttributeRegistry();

        /// <summary>
        /// 创建与默认注册表隔离的空注册表，由调用方独立注册和冻结定义。
        /// </summary>
        public static AttributeRegistry CreateIsolated() => new AttributeRegistry();

        private AttributeRegistry()
        {
            _nodes.Add(new Node { Name = string.Empty, Def = null });
            _byName[string.Empty] = 0;
        }

        bool IAttributeRegistry.IsFrozen => _frozen;

        /// <summary>
        /// 构建依赖反向索引并校验自依赖及循环，成功后禁止注册或替换定义；已注册名称仍可请求。
        /// </summary>
        public void Freeze()
        {
            BuildDependencyGraphOrThrow();
            _frozen = true;
        }

        /// <summary>
        /// 返回冻结时建立的直接依赖方列表，用于在源属性变化后标记派生缓存；无匹配时返回空引用。
        /// </summary>
        public IReadOnlyList<AttributeId> GetDependents(AttributeId id)
        {
            if (!id.IsValid) return null;
            if (_dependents.TryGetValue(id.Id, out var list)) return list;
            return null;
        }

        /// <summary>
        /// 先枚举显式声明的直接依赖，再枚举公式提供的依赖；不在此去重或递归展开。
        /// </summary>
        public IEnumerable<AttributeId> GetDependencies(AttributeId id)
        {
            var def = GetDef(id);
            if (def?.DependsOn != null && def.DependsOn.Length > 0)
            {
                foreach (var dep in def.DependsOn)
                {
                    yield return dep;
                }
            }
            if (def?.Formula is IAttributeDependencyProvider p)
            {
                foreach (var dep in p.GetDependencies())
                {
                    yield return dep;
                }
            }
        }

        private void BuildDependencyGraphOrThrow()
        {
            _dependents.Clear();

            var depsById = new Dictionary<int, List<AttributeId>>(_nodes.Count);
            for (int i = 1; i < _nodes.Count; i++)
            {
                var def = _nodes[i].Def;
                if (def == null) continue;

                var deps = CollectDependencies(def);
                if (deps == null || deps.Count == 0) continue;

                for (int j = deps.Count - 1; j >= 0; j--)
                {
                    var d = deps[j];
                    if (!d.IsValid)
                    {
                        deps.RemoveAt(j);
                        continue;
                    }
                    if (d.Id == i)
                    {
                        throw new InvalidOperationException($"Attribute depends on itself: {def.Name}");
                    }
                }

                if (deps.Count > 0)
                {
                    depsById[i] = deps;
                }
            }

            var visiting = new bool[_nodes.Count];
            var visited = new bool[_nodes.Count];

            for (int i = 1; i < _nodes.Count; i++)
            {
                if (visited[i]) continue;
                if (depsById.ContainsKey(i))
                {
                    DfsDetectCycle(i, depsById, visiting, visited);
                }
                else
                {
                    visited[i] = true;
                }
            }

            foreach (var kv in depsById)
            {
                var to = new AttributeId(kv.Key, _nodes[kv.Key].Name);
                var fromList = kv.Value;
                for (int j = 0; j < fromList.Count; j++)
                {
                    var from = fromList[j];
                    if (!from.IsValid) continue;
                    if (!_dependents.TryGetValue(from.Id, out var list))
                    {
                        list = new List<AttributeId>(4);
                        _dependents[from.Id] = list;
                    }
                    list.Add(to);
                }
            }
        }

        private static void DfsDetectCycle(int id, Dictionary<int, List<AttributeId>> depsById, bool[] visiting, bool[] visited)
        {
            if (visited[id]) return;
            if (visiting[id])
            {
                throw new InvalidOperationException($"Attribute dependency cycle detected at id={id}");
            }

            visiting[id] = true;
            if (depsById.TryGetValue(id, out var deps))
            {
                for (int i = 0; i < deps.Count; i++)
                {
                    var d = deps[i];
                    if (!d.IsValid) continue;
                    DfsDetectCycle(d.Id, depsById, visiting, visited);
                }
            }
            visiting[id] = false;
            visited[id] = true;
        }

        private static List<AttributeId> CollectDependencies(AttributeDef def)
        {
            if (def == null) return null;

            List<AttributeId> deps = null;

            if (def.DependsOn != null && def.DependsOn.Length > 0)
            {
                deps = new List<AttributeId>(def.DependsOn.Length);
                for (int i = 0; i < def.DependsOn.Length; i++)
                {
                    deps.Add(def.DependsOn[i]);
                }
            }

            if (def.Formula is IAttributeDependencyProvider p)
            {
                var fromFormula = p.GetDependencies();
                if (fromFormula != null)
                {
                    deps ??= new List<AttributeId>(4);
                    foreach (var d in fromFormula)
                    {
                        deps.Add(d);
                    }
                }
            }

            return deps;
        }

        /// <summary>
        /// 按序号比较名称；未冻结时同名注册复用编号并替换定义，新名称分配新编号。冻结后拒绝两种注册。
        /// </summary>
        public AttributeId Register(AttributeDef def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            if (string.IsNullOrEmpty(def.Name)) throw new ArgumentException("AttributeDef.Name is required", nameof(def));

            if (_frozen)
            {
                throw new InvalidOperationException($"AttributeRegistry is frozen. Register is not allowed at runtime. name={def.Name}");
            }

            if (_byName.TryGetValue(def.Name, out var existing) && existing != 0)
            {
                def.Id = new AttributeId(existing, def.Name);
                _nodes[existing].Def = def;
                return def.Id;
            }

            var id = _nodes.Count;
            def.Id = new AttributeId(id, def.Name);
            _nodes.Add(new Node { Name = def.Name, Def = def });
            _byName[def.Name] = id;
            return def.Id;
        }

        /// <summary>
        /// 按名称请求标识；名称未注册且注册表未冻结时创建默认定义。
        /// </summary>
        public AttributeId Request(string name)
        {
            return Request(name, out _);
        }

        /// <summary>
        /// 按名称返回已有编号，或在未冻结时创建默认定义并标记为新建；冻结后请求未知名称会抛出异常。
        /// </summary>
        public AttributeId Request(string name, out bool created)
        {
            created = false;
            if (string.IsNullOrEmpty(name)) throw new ArgumentNullException(nameof(name));

            if (_byName.TryGetValue(name, out var id) && id != 0)
            {
                return new AttributeId(id, name);
            }

            if (_frozen)
            {
                throw new InvalidOperationException($"AttributeRegistry is frozen. Attribute is not registered: {name}");
            }

            created = true;
            var def = new AttributeDef(name);
            return Register(def);
        }

        /// <summary>
        /// 仅查询已注册名称，无效或未知名称返回假，不分配新编号。
        /// </summary>
        public bool TryGet(string name, out AttributeId id)
        {
            id = default;
            if (string.IsNullOrEmpty(name)) return false;
            if (_byName.TryGetValue(name, out var v) && v != 0)
            {
                id = new AttributeId(v, name);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 按编号查找当前注册表登记的名称；未命中返回空字符串，不使用标识携带的名称。
        /// </summary>
        public string GetName(AttributeId id)
        {
            if (!id.IsValid) return string.Empty;
            if (id.Id <= 0 || id.Id >= _nodes.Count) return string.Empty;
            return _nodes[id.Id].Name ?? string.Empty;
        }

        /// <summary>
        /// 返回编号对应的已注册定义；无效或未知编号返回空引用。
        /// </summary>
        public AttributeDef GetDef(AttributeId id)
        {
            if (!id.IsValid) return null;
            if (id.Id <= 0 || id.Id >= _nodes.Count) return null;
            return _nodes[id.Id].Def;
        }

        /// <summary>
        /// 返回登记的公式；未配置或编号未命中时使用默认属性公式。
        /// </summary>
        public IAttributeFormula GetFormula(AttributeId id)
        {
            var def = GetDef(id);
            return def?.Formula ?? DefaultAttributeFormula.Instance;
        }

        /// <summary>
        /// 返回登记的值约束，未配置或编号未命中时返回空引用。
        /// </summary>
        public IAttributeConstraint GetConstraint(AttributeId id)
        {
            var def = GetDef(id);
            return def?.Constraint;
        }

        /// <summary>
        /// 返回登记的默认基础值；没有对应定义时返回零。
        /// </summary>
        public float GetDefaultBaseValue(AttributeId id)
        {
            var def = GetDef(id);
            return def != null ? def.DefaultBaseValue : 0f;
        }

        /// <summary>
        /// 返回登记的组名；未指定组或未找到定义时返回空引用。
        /// </summary>
        public string GetGroup(AttributeId id)
        {
            var def = GetDef(id);
            return def?.Group;
        }
    }
}
