using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Config.Authoring
{
    /// <summary>
    /// 定义触发器作者化文档的格式标识和默认版本，与运行时计划格式分开。
    /// </summary>
    public static class TriggerAuthoringSchema
    {
        /// <summary>
        /// 模块及模板源文档共享的格式标识。
        /// </summary>
        public const string Id = "abilitykit-trigger-authoring";
        /// <summary>
        /// 新建作者化文档使用的格式版本，不是模板自身版本。
        /// </summary>
        public const string Version = "2.2";
    }

    /// <summary>
    /// 模块的内容分类；分类本身不注册运行时入口。
    /// </summary>
    public enum TriggerModuleKind
    {
        /// <summary>
        /// 技能触发模块。
        /// </summary>
        Ability = 0,
        /// <summary>
        /// 状态效果触发模块。
        /// </summary>
        Buff = 1,
        /// <summary>
        /// 被动触发模块。
        /// </summary>
        Passive = 2,
        /// <summary>
        /// 投射物触发模块。
        /// </summary>
        Projectile = 3,
        /// <summary>
        /// 召唤物触发模块。
        /// </summary>
        Summon = 4,
        /// <summary>
        /// 不属于内置分类的自定义模块。
        /// </summary>
        Custom = 100
    }

    /// <summary>
    /// 标记节点属于条件树还是动作树，决定所引用的分组和可用节点类型。
    /// </summary>
    public enum TriggerNodeKind
    {
        /// <summary>
        /// 条件判定节点。
        /// </summary>
        Condition = 0,
        /// <summary>
        /// 动作或动作流程节点。
        /// </summary>
        Action = 1
    }

    /// <summary>
    /// 指定触发器通过事件绑定还是通过显式调用进入。
    /// </summary>
    public enum TriggerEntryMode
    {
        /// <summary>
        /// 将触发器绑定到配置的事件。
        /// </summary>
        Event = 0,
        /// <summary>
        /// 作为可调用入口，不用事件名建立订阅。
        /// </summary>
        Callable = 1
    }

    /// <summary>
    /// 可调用参数在调用方和被调用触发器之间的传值方向。
    /// </summary>
    public enum TriggerCallableParameterDirection
    {
        /// <summary>
        /// 调用方传入数据，供被调用触发器读取。
        /// </summary>
        Input = 0,
        /// <summary>
        /// 被调用触发器提供数据，由调用方接收。
        /// </summary>
        Output = 1
    }

    /// <summary>
    /// 作者化值的声明类型，用于编辑和导出校验；不保证每种类型都能导出为运行时常量。
    /// </summary>
    public enum TriggerValueType
    {
        /// <summary>
        /// 没有声明具体类型。
        /// </summary>
        None = 0,
        /// <summary>
        /// 整数值。
        /// </summary>
        Integer = 1,
        /// <summary>
        /// 数值，源数据可包含小数。
        /// </summary>
        Number = 2,
        /// <summary>
        /// 布尔值。
        /// </summary>
        Boolean = 3,
        /// <summary>
        /// 字符串值。
        /// </summary>
        String = 4,
        /// <summary>
        /// 实体标识值，不是实体对象引用。
        /// </summary>
        Entity = 5,
        /// <summary>
        /// 对象标识值，与实体标识分别声明。
        /// </summary>
        ObjectId = 6,
        /// <summary>
        /// 有序整数列表。
        /// </summary>
        IntegerList = 7,
        /// <summary>
        /// 三分量向量值，不预设坐标空间。
        /// </summary>
        Vector3 = 8,
        /// <summary>
        /// 由具名字段组成的对象值。
        /// </summary>
        Object = 9
    }

    /// <summary>
    /// 指示从哪里读取参数；不同来源使用不同的值字段。
    /// </summary>
    public enum TriggerValueSource
    {
        /// <summary>
        /// 读取模型内按声明类型保存的字面值。
        /// </summary>
        Constant = 0,
        /// <summary>
        /// 从当前事件载荷读取指定路径的字段。
        /// </summary>
        Payload = 1,
        /// <summary>
        /// 读取触发执行上下文中注册的值。
        /// </summary>
        Context = 2,
        /// <summary>
        /// 按路径读取局部黑板变量。
        /// </summary>
        LocalBlackboard = 3,
        /// <summary>
        /// 按路径读取全局黑板键。
        /// </summary>
        GlobalBlackboard = 4,
        /// <summary>
        /// 引用模板声明的参数。
        /// </summary>
        TemplateParameter = 5,
        /// <summary>
        /// 根据表达式文本求值。
        /// </summary>
        Expression = 6
    }

    /// <summary>
    /// 模板参数允许使用的候选值来源，按位组合以供绑定校验。
    /// </summary>
    [Flags]
    public enum TriggerTemplateValueSourceMask
    {
        /// <summary>
        /// 不允许任何值来源。
        /// </summary>
        None = 0,
        /// <summary>
        /// 允许使用常量。
        /// </summary>
        Constant = 1 << (int)TriggerValueSource.Constant,
        /// <summary>
        /// 允许引用事件载荷。
        /// </summary>
        Payload = 1 << (int)TriggerValueSource.Payload,
        /// <summary>
        /// 允许引用执行上下文值。
        /// </summary>
        Context = 1 << (int)TriggerValueSource.Context,
        /// <summary>
        /// 允许引用局部黑板变量。
        /// </summary>
        LocalBlackboard = 1 << (int)TriggerValueSource.LocalBlackboard,
        /// <summary>
        /// 允许引用全局黑板键。
        /// </summary>
        GlobalBlackboard = 1 << (int)TriggerValueSource.GlobalBlackboard,
        /// <summary>
        /// 允许引用模板参数。
        /// </summary>
        TemplateParameter = 1 << (int)TriggerValueSource.TemplateParameter,
        /// <summary>
        /// 允许使用表达式。
        /// </summary>
        Expression = 1 << (int)TriggerValueSource.Expression,
        /// <summary>
        /// 用于实例绑定的来源集合，不包含模板参数引用。
        /// </summary>
        InstanceBinding = Constant | Payload | Context | LocalBlackboard | GlobalBlackboard | Expression,
        /// <summary>
        /// 包含所有已声明来源，包括模板参数引用。
        /// </summary>
        All = InstanceBinding | TemplateParameter
    }

    /// <summary>
    /// 事件定义条目匹配事件名称的方式；不直接控制派发器是否接受前缀订阅。
    /// </summary>
    public enum TriggerEventMatchMode
    {
        /// <summary>
        /// 按完整事件名匹配。
        /// </summary>
        Exact = 0,
        /// <summary>
        /// 按事件名前缀匹配定义条目。
        /// </summary>
        Prefix = 1
    }

    /// <summary>
    /// 单个触发器模块的作者化源文档，包含格式头及模块内容，不是可执行计划。
    /// </summary>
    [Serializable]
    public sealed class TriggerAuthoringSourceDocument
    {
        /// <summary>
        /// 作者化格式标识。
        /// </summary>
        public string Schema = TriggerAuthoringSchema.Id;
        /// <summary>
        /// 作者化文档格式版本。
        /// </summary>
        public string Version = TriggerAuthoringSchema.Version;
        /// <summary>
        /// 附带的作者和描述信息。
        /// </summary>
        public TriggerAuthoringSourceMetadata Metadata = new TriggerAuthoringSourceMetadata();
        /// <summary>
        /// 此文档承载的触发器模块。
        /// </summary>
        public TriggerAuthoringModuleData Module = new TriggerAuthoringModuleData();
    }

    /// <summary>
    /// 独立可复用模板的作者化源文档，模板版本另由模板定义记录。
    /// </summary>
    [Serializable]
    public sealed class TriggerAuthoringTemplateSourceDocument
    {
        /// <summary>
        /// 模板源文档使用的作者化格式标识。
        /// </summary>
        public string Schema = TriggerAuthoringSchema.Id;
        /// <summary>
        /// 作者化文档格式版本，不用于选择模板版本。
        /// </summary>
        public string Version = TriggerAuthoringSchema.Version;
        /// <summary>
        /// 附带的作者和描述信息。
        /// </summary>
        public TriggerAuthoringSourceMetadata Metadata = new TriggerAuthoringSourceMetadata();
        /// <summary>
        /// 此文档承载的模板定义。
        /// </summary>
        public TriggerAuthoringTemplateData Template = new TriggerAuthoringTemplateData();
    }

    /// <summary>
    /// 源文档的说明信息，不参与触发器执行。
    /// </summary>
    [Serializable]
    public sealed class TriggerAuthoringSourceMetadata
    {
        /// <summary>
        /// 源文档作者或维护团队名称。
        /// </summary>
        public string Author = "team";
        /// <summary>
        /// 源文档用途和内容说明。
        /// </summary>
        public string Description;
    }

    /// <summary>
    /// 汇总触发器定义、可复用节点组及模块级黑板变量。
    /// </summary>
    [Serializable]
    public sealed class TriggerAuthoringModuleData
    {
        /// <summary>
        /// 源模块标识；旧文档补齐节点标识时用作种子的一部分。
        /// </summary>
        public string ModuleId;
        /// <summary>
        /// 编辑和浏览时显示的模块名称。
        /// </summary>
        public string DisplayName;
        /// <summary>
        /// 模块的内容分类。
        /// </summary>
        public TriggerModuleKind Kind;
        /// <summary>
        /// 模块级局部黑板变量声明。
        /// </summary>
        public List<TriggerBlackboardVariableData> Blackboard = new List<TriggerBlackboardVariableData>();
        /// <summary>
        /// 模块内可引用和展开的条件组列表。
        /// </summary>
        public List<TriggerNodeGroupData> ConditionGroups = new List<TriggerNodeGroupData>();
        /// <summary>
        /// 模块内可引用和展开的动作组列表。
        /// </summary>
        public List<TriggerNodeGroupData> ActionGroups = new List<TriggerNodeGroupData>();
        /// <summary>
        /// 本模块声明的触发器列表。
        /// </summary>
        public List<TriggerDefinitionData> Triggers = new List<TriggerDefinitionData>();
    }

    /// <summary>
    /// 模块内可按标识引用并展开的一棵节点树。
    /// </summary>
    [Serializable]
    public sealed class TriggerNodeGroupData
    {
        /// <summary>
        /// 节点组在对应条件组或动作组列表中的引用键。
        /// </summary>
        public string Id;
        /// <summary>
        /// 编辑界面显示的组名。
        /// </summary>
        public string DisplayName;
        /// <summary>
        /// 节点组的用途说明。
        /// </summary>
        public string Description;
        /// <summary>
        /// 展开分组引用时使用的根节点。
        /// </summary>
        public TriggerNodeData Root;
    }

    /// <summary>
    /// 描述单个触发器的入口、节点和参数；导出时按目标运行时格式验证。
    /// </summary>
    [Serializable]
    public sealed class TriggerDefinitionData
    {
        /// <summary>
        /// 触发器定义标识，不是节点标识或某次执行的实例标识。
        /// </summary>
        public int Id;
        /// <summary>
        /// 触发器的编辑显示名称。
        /// </summary>
        public string Name;
        /// <summary>
        /// 用于编辑区分组的路径，不决定运行时作用域。
        /// </summary>
        public string GroupPath;
        /// <summary>
        /// 用于归类和检索的编辑标签。
        /// </summary>
        public List<string> Tags = new List<string>();
        /// <summary>
        /// 是否启用该触发器定义。
        /// </summary>
        public bool Enabled = true;
        /// <summary>
        /// 入口类型，决定是绑定事件还是作为可调用定义。
        /// </summary>
        public TriggerEntryMode EntryMode;
        /// <summary>
        /// 事件入口绑定的事件名称；可调用入口导出时不生成事件绑定。
        /// </summary>
        public string Event;
        /// <summary>
        /// 执行阶段的作者化名称，默认即时阶段，导出时转换为运行时阶段。
        /// </summary>
        public string Phase = "immediate";
        /// <summary>
        /// 用于派发排序的触发器优先级。
        /// </summary>
        public int Priority;
        /// <summary>
        /// 中断优先级的源字段；当前运行时计划导出拒绝非零值。
        /// </summary>
        public int InterruptPriority;
        /// <summary>
        /// 执行作用域的作者化名称，默认归属者作用域。
        /// </summary>
        public string Scope = "owner";
        /// <summary>
        /// 声明是否允许外部触发；导出传递此字段，并不代替事件定义与宿主的校验。
        /// </summary>
        public bool AllowExternal;
        /// <summary>
        /// 触发器级调度的源字段；当前运行时计划只接受无附加调度的默认形态。
        /// </summary>
        public TriggerScheduleData Schedule = new TriggerScheduleData();
        /// <summary>
        /// 触发器关联的表现提示配置。
        /// </summary>
        public TriggerCueData Cue = new TriggerCueData();
        /// <summary>
        /// 触发次数、冷却及其他执行控制的源配置；可导出范围由目标格式决定。
        /// </summary>
        public TriggerExecutionControlData ExecutionControl = new TriggerExecutionControlData();
        /// <summary>
        /// 可选模板引用及参数绑定，用于构建有效触发器定义。
        /// </summary>
        public TriggerTemplateReferenceData Template;
        /// <summary>
        /// 触发前判定条件的根节点。
        /// </summary>
        public TriggerNodeData Condition;
        /// <summary>
        /// 触发通过后要执行的动作树根节点。
        /// </summary>
        public TriggerNodeData Actions;
        /// <summary>
        /// 此触发器自己的局部黑板变量声明，与模块级声明分开。
        /// </summary>
        public List<TriggerBlackboardVariableData> Blackboard = new List<TriggerBlackboardVariableData>();
        /// <summary>
        /// 可调用入口的输入和输出参数；未声明合约时保留空引用，避免改写既有源文档。
        /// </summary>
        public List<TriggerCallableParameterData> CallableParameters;
        /// <summary>
        /// 供作者记录用途或约束的备注。
        /// </summary>
        public string Note;
    }

    /// <summary>
    /// 条件或动作树中的作者化节点，可直接声明节点类型或引用模块分组。
    /// </summary>
    [Serializable]
    public sealed class TriggerNodeData
    {
        /// <summary>
        /// 源节点标识，用于编辑和诊断定位，不是运行时执行标识。
        /// </summary>
        public string NodeId;
        /// <summary>
        /// 是否在编译节点树时启用此节点。
        /// </summary>
        public bool Enabled = true;
        /// <summary>
        /// 节点类别；展开分组时应与被引用分组的类别相符。
        /// </summary>
        public TriggerNodeKind Kind;
        /// <summary>
        /// 模块内节点组引用键；非空时由展开器按节点类别查找。
        /// </summary>
        public string GroupReference;
        /// <summary>
        /// 直接定义节点时使用的条件、动作或流程类型键。
        /// </summary>
        public string Type;
        /// <summary>
        /// 源节点备注，用于作者说明。
        /// </summary>
        public string Note;
        /// <summary>
        /// 按名称绑定给节点类型的参数列表。
        /// </summary>
        public List<TriggerArgumentData> Arguments = new List<TriggerArgumentData>();
        /// <summary>
        /// 动作流程节点的显式判定条件，与待执行的子动作分开存放。
        /// </summary>
        public TriggerNodeData Condition;
        /// <summary>
        /// 有序子节点列表；具体解释取决于节点类型。
        /// </summary>
        public List<TriggerNodeData> Children = new List<TriggerNodeData>();
        /// <summary>
        /// 分支流程的备选子节点列表；不是判定表达式。
        /// </summary>
        public List<TriggerNodeData> ElseChildren = new List<TriggerNodeData>();
    }

    /// <summary>
    /// 维护作者化节点标识，区分新建、补齐旧文档与复制后重建身份。
    /// </summary>
    public static class TriggerAuthoringNodeIdentity
    {
        private const string Prefix = "node_";

        /// <summary>
        /// 生成带节点前缀的随机标识，用于创建新节点。
        /// </summary>
        public static string Create()
        {
            return Prefix + Guid.NewGuid().ToString("N");
        }

        /// <summary>
        /// 检查标识文本格式，接受新建格式和旧文档补齐格式；不检查唯一性。
        /// </summary>
        public static bool IsValid(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId) || !nodeId.StartsWith(Prefix, StringComparison.Ordinal))
                return false;

            var suffix = nodeId.Substring(Prefix.Length);
            var offset = suffix.Length == 17 && suffix[0] == 'l' ? 1 : 0;
            if (suffix.Length != 32 && offset == 0) return false;
            for (var i = offset; i < suffix.Length; i++)
            {
                var value = suffix[i];
                if (value < '0' || value > '9' && (value < 'a' || value > 'f')) return false;
            }
            return true;
        }

        /// <summary>
        /// 遍历模块的节点组及各触发器条件和动作树，只补齐空白标识。
        /// </summary>
        /// <returns>实际补齐的节点数；模块为空时返回零。</returns>
        public static int EnsureModule(TriggerAuthoringModuleData module)
        {
            if (module == null) return 0;
            var occupied = CollectIds(module);
            var visited = new HashSet<TriggerNodeData>();
            var assigned = 0;
            assigned += EnsureGroups(
                module.ConditionGroups,
                "module:" + (module.ModuleId ?? string.Empty) + ":condition-groups",
                occupied,
                visited);
            assigned += EnsureGroups(
                module.ActionGroups,
                "module:" + (module.ModuleId ?? string.Empty) + ":action-groups",
                occupied,
                visited);

            var triggers = module.Triggers;
            if (triggers == null) return assigned;
            for (var i = 0; i < triggers.Count; i++)
            {
                var trigger = triggers[i];
                if (trigger == null) continue;
                var seed = "module:" + (module.ModuleId ?? string.Empty) + ":trigger:" + trigger.Id + ":" + i;
                assigned += EnsureTreeInternal(trigger.Condition, seed + ":condition", occupied, visited);
                assigned += EnsureTreeInternal(trigger.Actions, seed + ":actions", occupied, visited);
            }
            return assigned;
        }

        /// <summary>
        /// 补齐模板定义的条件与动作节点标识，按模板标识和版本构造种子。
        /// </summary>
        /// <returns>实际补齐的节点数；空模板返回零。</returns>
        public static int EnsureTemplate(TriggerAuthoringTemplateData template)
        {
            if (template == null) return 0;
            var occupied = new HashSet<string>(StringComparer.Ordinal);
            var definition = template.Definition;
            CollectIds(definition?.Condition, occupied, new HashSet<TriggerNodeData>());
            CollectIds(definition?.Actions, occupied, new HashSet<TriggerNodeData>());
            var visited = new HashSet<TriggerNodeData>();
            var seed = "template:" + (template.TemplateId ?? string.Empty) + ":" +
                       (template.TemplateVersion ?? string.Empty);
            return EnsureTreeInternal(definition?.Condition, seed + ":condition", occupied, visited) +
                   EnsureTreeInternal(definition?.Actions, seed + ":actions", occupied, visited);
        }

        /// <summary>
        /// 在一棵树内依据种子和节点路径补齐空白标识，避开树内已有值；空种子使用默认值。
        /// </summary>
        /// <remarks>不会纠正非空的无效或重复标识。共享节点按对象只访问一次。</remarks>
        public static int EnsureTree(TriggerNodeData root, string seed)
        {
            var occupied = new HashSet<string>(StringComparer.Ordinal);
            CollectIds(root, occupied, new HashSet<TriggerNodeData>());
            return EnsureTreeInternal(
                root,
                string.IsNullOrEmpty(seed) ? "tree" : seed,
                occupied,
                new HashSet<TriggerNodeData>());
        }

        /// <summary>
        /// 为树内所有可达节点重新生成标识，适用于复制后切断旧节点身份；不改写节点内容。
        /// </summary>
        public static void RegenerateTree(TriggerNodeData root)
        {
            RegenerateTree(root, new HashSet<string>(StringComparer.Ordinal), new HashSet<TriggerNodeData>());
        }

        private static int EnsureGroups(
            IReadOnlyList<TriggerNodeGroupData> groups,
            string seed,
            ISet<string> occupied,
            ISet<TriggerNodeData> visited)
        {
            if (groups == null) return 0;
            var assigned = 0;
            for (var i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                if (group == null) continue;
                assigned += EnsureTreeInternal(
                    group.Root,
                    seed + ":" + (group.Id ?? string.Empty) + ":" + i,
                    occupied,
                    visited);
            }
            return assigned;
        }

        private static int EnsureTreeInternal(
            TriggerNodeData node,
            string path,
            ISet<string> occupied,
            ISet<TriggerNodeData> visited)
        {
            if (node == null || !visited.Add(node)) return 0;
            var assigned = 0;
            if (string.IsNullOrWhiteSpace(node.NodeId))
            {
                node.NodeId = CreateLegacyId(path, occupied);
                occupied.Add(node.NodeId);
                assigned++;
            }

            assigned += EnsureTreeInternal(node.Condition, path + ":condition", occupied, visited);
            assigned += EnsureChildren(node.Children, path + ":children", occupied, visited);
            assigned += EnsureChildren(node.ElseChildren, path + ":else-children", occupied, visited);
            return assigned;
        }

        private static int EnsureChildren(
            IReadOnlyList<TriggerNodeData> nodes,
            string path,
            ISet<string> occupied,
            ISet<TriggerNodeData> visited)
        {
            if (nodes == null) return 0;
            var assigned = 0;
            for (var i = 0; i < nodes.Count; i++)
                assigned += EnsureTreeInternal(nodes[i], path + ":" + i, occupied, visited);
            return assigned;
        }

        private static HashSet<string> CollectIds(TriggerAuthoringModuleData module)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<TriggerNodeData>();
            CollectGroupIds(module.ConditionGroups, ids, visited);
            CollectGroupIds(module.ActionGroups, ids, visited);
            var triggers = module.Triggers;
            if (triggers != null)
                for (var i = 0; i < triggers.Count; i++)
                {
                    CollectIds(triggers[i]?.Condition, ids, visited);
                    CollectIds(triggers[i]?.Actions, ids, visited);
                }
            return ids;
        }

        private static void CollectGroupIds(
            IReadOnlyList<TriggerNodeGroupData> groups,
            ISet<string> ids,
            ISet<TriggerNodeData> visited)
        {
            if (groups == null) return;
            for (var i = 0; i < groups.Count; i++) CollectIds(groups[i]?.Root, ids, visited);
        }

        private static void CollectIds(
            TriggerNodeData node,
            ISet<string> ids,
            ISet<TriggerNodeData> visited)
        {
            if (node == null || !visited.Add(node)) return;
            if (!string.IsNullOrWhiteSpace(node.NodeId)) ids.Add(node.NodeId);
            CollectIds(node.Condition, ids, visited);
            CollectChildIds(node.Children, ids, visited);
            CollectChildIds(node.ElseChildren, ids, visited);
        }

        private static void CollectChildIds(
            IReadOnlyList<TriggerNodeData> nodes,
            ISet<string> ids,
            ISet<TriggerNodeData> visited)
        {
            if (nodes == null) return;
            for (var i = 0; i < nodes.Count; i++) CollectIds(nodes[i], ids, visited);
        }

        private static void RegenerateTree(
            TriggerNodeData node,
            ISet<string> occupied,
            ISet<TriggerNodeData> visited)
        {
            if (node == null || !visited.Add(node)) return;
            do node.NodeId = Create(); while (!occupied.Add(node.NodeId));
            RegenerateTree(node.Condition, occupied, visited);
            RegenerateChildren(node.Children, occupied, visited);
            RegenerateChildren(node.ElseChildren, occupied, visited);
        }

        private static void RegenerateChildren(
            IReadOnlyList<TriggerNodeData> nodes,
            ISet<string> occupied,
            ISet<TriggerNodeData> visited)
        {
            if (nodes == null) return;
            for (var i = 0; i < nodes.Count; i++) RegenerateTree(nodes[i], occupied, visited);
        }

        private static string CreateLegacyId(string seed, ISet<string> occupied)
        {
            var attempt = 0;
            while (true)
            {
                var value = attempt == 0 ? seed : seed + ":collision:" + attempt;
                var candidate = Prefix + "l" + ComputeFnv1A64(value).ToString("x16");
                if (!occupied.Contains(candidate)) return candidate;
                attempt++;
            }
        }

        private static ulong ComputeFnv1A64(string value)
        {
            const ulong offset = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            var hash = offset;
            unchecked
            {
                for (var i = 0; i < value.Length; i++)
                {
                    hash ^= (byte)value[i];
                    hash *= prime;
                    hash ^= (byte)(value[i] >> 8);
                    hash *= prime;
                }
            }
            return hash;
        }
    }

    /// <summary>
    /// 一项由名称和值引用组成的节点参数或模板绑定。
    /// </summary>
    [Serializable]
    public sealed class TriggerArgumentData
    {
        /// <summary>
        /// 参数名或模板参数绑定名，由对应声明解释。
        /// </summary>
        public string Name;
        /// <summary>
        /// 要绑定的值及其来源。
        /// </summary>
        public TriggerValueRefData Value = new TriggerValueRefData();
    }

    /// <summary>
    /// 一项作者化值引用；来源决定使用常量字段、路径或表达式，声明类型用于校验。
    /// </summary>
    [Serializable]
    public sealed class TriggerValueRefData
    {
        /// <summary>
        /// 选择读取常量、引用或表达式的方式。
        /// </summary>
        public TriggerValueSource Source;
        /// <summary>
        /// 期望的值类型；常量来源使用它选择对应的字面值字段。
        /// </summary>
        public TriggerValueType Type;
        /// <summary>
        /// 整数常量或实体、对象标识的数值载荷。
        /// </summary>
        public long IntegerValue;
        /// <summary>
        /// 数值常量，使用双精度保存作者化输入。
        /// </summary>
        public double NumberValue;
        /// <summary>
        /// 布尔常量。
        /// </summary>
        public bool BooleanValue;
        /// <summary>
        /// 字符串常量。
        /// </summary>
        public string StringValue;
        /// <summary>
        /// 按输入顺序保存的整数列表常量。
        /// </summary>
        public List<long> IntegerListValue = new List<long>();
        /// <summary>
        /// 向量常量的三个分量。
        /// </summary>
        public TriggerVector3Data Vector3Value = new TriggerVector3Data();
        /// <summary>
        /// 对象常量的具名字段；字段值同样可用作者化值模型描述。
        /// </summary>
        public List<TriggerArgumentData> Fields = new List<TriggerArgumentData>();
        /// <summary>
        /// 载荷字段、执行上下文值、黑板变量或模板参数的引用路径，按来源解释。
        /// </summary>
        public string Path;
        /// <summary>
        /// 表达式来源使用的原始文本，导出时由表达式验证和编译逻辑处理。
        /// </summary>
        public string Expression;
    }

    /// <summary>
    /// 保存三维向量的作者化数值，不附加单位或坐标系。
    /// </summary>
    [Serializable]
    public sealed class TriggerVector3Data
    {
        /// <summary>
        /// 向量的 X 分量。
        /// </summary>
        public double X;
        /// <summary>
        /// 向量的 Y 分量。
        /// </summary>
        public double Y;
        /// <summary>
        /// 向量的 Z 分量。
        /// </summary>
        public double Z;
    }

    /// <summary>
    /// 模块或触发器局部黑板上的变量声明，不保存某次执行的实时值。
    /// </summary>
    [Serializable]
    public sealed class TriggerBlackboardVariableData
    {
        /// <summary>
        /// 变量在其所属黑板范围内的查找键。
        /// </summary>
        public string Key;
        /// <summary>
        /// 声明的变量类型，用于参数和默认值校验。
        /// </summary>
        public TriggerValueType Type;
        /// <summary>
        /// 声明此变量是否禁止作为写入目标。
        /// </summary>
        public bool ReadOnly;
        /// <summary>
        /// 编辑界面显示的变量用途说明。
        /// </summary>
        public string Description;
        /// <summary>
        /// 初始化所用的作者化默认值，支持范围由导出链校验。
        /// </summary>
        public TriggerValueRefData DefaultValue = new TriggerValueRefData();
    }

    /// <summary>
    /// 可调用触发器对调用方公开的一项输入或输出参数。
    /// </summary>
    [Serializable]
    public sealed class TriggerCallableParameterData
    {
        /// <summary>
        /// 调用方用于绑定的参数名，不必与内部变量键相同。
        /// </summary>
        public string Name;
        /// <summary>
        /// 参数绑定的触发器局部黑板变量键。
        /// </summary>
        public string LocalVariableKey;
        /// <summary>
        /// 用于验证调用绑定的参数类型。
        /// </summary>
        public TriggerValueType Type;
        /// <summary>
        /// 参数传值方向，区分调用输入与返回输出。
        /// </summary>
        public TriggerCallableParameterDirection Direction;
        /// <summary>
        /// 参数是否要求调用方绑定，由调用合约校验解释。
        /// </summary>
        public bool Required = true;
        /// <summary>
        /// 是否声明默认值；不能用默认值对象非空与否替代此标记。
        /// </summary>
        public bool HasDefault;
        /// <summary>
        /// 参数声明的默认值，在默认值标记开启时使用。
        /// </summary>
        public TriggerValueRefData DefaultValue = new TriggerValueRefData();
        /// <summary>
        /// 参数的用途与传值语义说明。
        /// </summary>
        public string Description;
    }

    /// <summary>
    /// 事件载荷中可供读取和校验的一项字段声明，不带事件实例值。
    /// </summary>
    [Serializable]
    public sealed class TriggerPayloadFieldData
    {
        /// <summary>
        /// 在载荷值引用中使用的字段路径。
        /// </summary>
        public string Path;
        /// <summary>
        /// 参数选择器显示的字段名称。
        /// </summary>
        public string DisplayName;
        /// <summary>
        /// 字段声明的值类型。
        /// </summary>
        public TriggerValueType Type;
        /// <summary>
        /// 字段含义和读取约束的说明。
        /// </summary>
        public string Description;
    }

    /// <summary>
    /// 描述可供触发器绑定的事件及载荷结构，供作者化目录和验证器使用。
    /// </summary>
    [Serializable]
    public sealed class TriggerEventDefinitionData
    {
        /// <summary>
        /// 用于匹配的完整事件名或前缀，由匹配方式决定。
        /// </summary>
        public string Id;
        /// <summary>
        /// 指定此定义条目按完整事件名还是前缀匹配。
        /// </summary>
        public TriggerEventMatchMode MatchMode;
        /// <summary>
        /// 编辑界面显示的事件名称。
        /// </summary>
        public string DisplayName;
        /// <summary>
        /// 编辑目录用于组织事件的分类。
        /// </summary>
        public string Category;
        /// <summary>
        /// 载荷类型的名称描述，不是运行时类型实例或实际载荷。
        /// </summary>
        public string PayloadType;
        /// <summary>
        /// 声明可供作者化引用的载荷字段列表。
        /// </summary>
        public List<TriggerPayloadFieldData> PayloadFields = new List<TriggerPayloadFieldData>();
        /// <summary>
        /// 事件定义是否允许外部触发的声明，用于校验触发器的外部入口选项。
        /// </summary>
        public bool AllowExternal;
        /// <summary>
        /// 声明事件是否为确定性事件，不会自动让事件源或回调具有确定性。
        /// </summary>
        public bool Deterministic = true;
        /// <summary>
        /// 事件含义、来源或使用约束的说明。
        /// </summary>
        public string Description;
    }

    /// <summary>
    /// 全局黑板键的作者化声明，指定所属域、类型和读写许可。
    /// </summary>
    [Serializable]
    public sealed class TriggerGlobalBlackboardKeyData
    {
        /// <summary>
        /// 键在所属黑板域内的查找名称。
        /// </summary>
        public string Key;
        /// <summary>
        /// 编辑界面显示的键名。
        /// </summary>
        public string DisplayName;
        /// <summary>
        /// 键声明的值类型，用于读写与初始值校验。
        /// </summary>
        public TriggerValueType Type;
        /// <summary>
        /// 全局键的初始化值声明，不代表当前运行值。
        /// </summary>
        public TriggerValueRefData DefaultValue = new TriggerValueRefData();
        /// <summary>
        /// 是否允许在作者化引用中读取此键。
        /// </summary>
        public bool CanRead = true;
        /// <summary>
        /// 是否允许将此键用作写入目标。
        /// </summary>
        public bool CanWrite = true;
        /// <summary>
        /// 所属黑板域，默认使用全局域；同名键由域区分。
        /// </summary>
        public string Domain = "global";
        /// <summary>
        /// 编辑和校验时显示的键用途说明。
        /// </summary>
        public string Description;
    }

    /// <summary>
    /// 引用一个模板版本并记录使用方提供的参数绑定。
    /// </summary>
    [Serializable]
    public sealed class TriggerTemplateReferenceData
    {
        /// <summary>
        /// 目标模板的定义标识。
        /// </summary>
        public string TemplateId;
        /// <summary>
        /// 目标模板版本，不是作者化文件格式版本。
        /// </summary>
        public string Version;
        /// <summary>
        /// 以参数名关联值来源的实例绑定列表。
        /// </summary>
        public List<TriggerArgumentData> Bindings = new List<TriggerArgumentData>();
    }

    /// <summary>
    /// 一份可独立保存和复用的触发器模板，包含定义和允许绑定的参数。
    /// </summary>
    [Serializable]
    public sealed class TriggerAuthoringTemplateData
    {
        /// <summary>
        /// 用于查找模板定义的标识。
        /// </summary>
        public string TemplateId;
        /// <summary>
        /// 本模板的版本，用于匹配引用和构造旧节点的补齐种子。
        /// </summary>
        public string TemplateVersion = "1.0.0";
        /// <summary>
        /// 模板在编辑界面中的显示名称。
        /// </summary>
        public string DisplayName;
        /// <summary>
        /// 模板用途和约束说明。
        /// </summary>
        public string Description;
        /// <summary>
        /// 模板接收的参数列表；每项定义类型和允许的绑定来源。
        /// </summary>
        public List<TriggerAuthoringTemplateParameterData> Parameters =
            new List<TriggerAuthoringTemplateParameterData>();

        /// <summary>
        /// 与普通触发器共用的定义结构；默认创建可调用入口，不订阅事件。
        /// </summary>
        public TriggerDefinitionData Definition = CreateDefaultDefinition();

        /// <summary>
        /// 创建以空顺序动作根开始的可调用模板定义，不设置事件订阅。
        /// </summary>
        public static TriggerDefinitionData CreateDefaultDefinition()
        {
            return new TriggerDefinitionData
            {
                EntryMode = TriggerEntryMode.Callable,
                Event = string.Empty,
                Actions = new TriggerNodeData
                {
                    Kind = TriggerNodeKind.Action,
                    Type = "seq"
                }
            };
        }
    }

    /// <summary>
    /// 模板向实例公开的参数声明，可限制来源、类型及默认绑定。
    /// </summary>
    [Serializable]
    public sealed class TriggerAuthoringTemplateParameterData
    {
        /// <summary>
        /// 模板实例绑定时使用的参数名。
        /// </summary>
        public string Name;
        /// <summary>
        /// 模板内部与此参数对应的局部黑板变量键。
        /// </summary>
        public string LocalVariableKey;
        /// <summary>
        /// 参数声明的值类型。
        /// </summary>
        public TriggerValueType Type;
        /// <summary>
        /// 声明此参数是否必须满足绑定要求。
        /// </summary>
        public bool Required = true;
        /// <summary>
        /// 参数允许的值来源掩码；默认接受实例绑定来源，不接受模板参数引用。
        /// </summary>
        public TriggerTemplateValueSourceMask AllowedSources = TriggerTemplateValueSourceMask.InstanceBinding;
        /// <summary>
        /// 是否启用下方声明的默认值。
        /// </summary>
        public bool HasDefault;
        /// <summary>
        /// 未提供显式绑定时可采用的默认值，受默认值标记和校验约束。
        /// </summary>
        public TriggerValueRefData DefaultValue = new TriggerValueRefData();
        /// <summary>
        /// 参数用途和允许绑定方式的说明。
        /// </summary>
        public string Description;
    }

    /// <summary>
    /// 触发器级调度的作者化字段；当前运行时计划不导出非默认调度配置。
    /// </summary>
    [Serializable]
    public sealed class TriggerScheduleData
    {
        /// <summary>
        /// 调度模式名称，默认表示无附加调度。
        /// </summary>
        public string Mode = "transient";
        /// <summary>
        /// 声明的启动延迟，单位为毫秒；当前运行时计划要求零。
        /// </summary>
        public int DelayMilliseconds;
        /// <summary>
        /// 声明的重复执行间隔，单位为毫秒；当前运行时计划要求零。
        /// </summary>
        public int IntervalMilliseconds;
        /// <summary>
        /// 声明的重复次数；当前运行时计划要求零。
        /// </summary>
        public int RepeatCount;
    }

    /// <summary>
    /// 触发器关联的表现提示引用，不包含表现资源实例。
    /// </summary>
    [Serializable]
    public sealed class TriggerCueData
    {
        /// <summary>
        /// 供宿主识别表现提示的键；空白值不导出提示引用。
        /// </summary>
        public string CueId;
    }

    /// <summary>
    /// 触发器执行限制的源模型；目标运行时格式只接受其中已接通的能力。
    /// </summary>
    [Serializable]
    public sealed class TriggerExecutionControlData
    {
        /// <summary>
        /// 执行模式键；当前运行时计划接受 <c>always</c>、<c>once</c>、<c>repeat</c>、<c>cooldown</c> 或空值。
        /// </summary>
        public string Mode;
        /// <summary>
        /// 声明的执行次数上限；导出要求非负，生效方式由执行模式决定。
        /// </summary>
        public int MaxExecutions;
        /// <summary>
        /// 声明的冷却时长，单位为毫秒；导出要求非负。
        /// </summary>
        public double CooldownMilliseconds;
        /// <summary>
        /// 中断策略的源字段；当前运行时计划只接受空值或无中断策略。
        /// </summary>
        public string InterruptPolicy = "none";
        /// <summary>
        /// 是否声明成功后停止传播；当前运行时计划拒绝启用。
        /// </summary>
        public bool StopPropagationOnSuccess;
        /// <summary>
        /// 是否声明失败后停止传播；当前运行时计划拒绝启用。
        /// </summary>
        public bool StopPropagationOnFailure;
    }
}
