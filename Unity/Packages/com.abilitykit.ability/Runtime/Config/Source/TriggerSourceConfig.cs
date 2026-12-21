using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Config.Source
{
    /// <summary>
    /// 触发器源配置根对象
    /// 这是可直接编辑的 JSON 格式，使用人类可读的名称而非哈希 ID
    /// </summary>
    [Serializable]
    public sealed class TriggerSourceConfig
    {
        /// <summary>
        /// JSON Schema 版本，用于格式验证
        /// </summary>
        public string Schema = "abilitykit-trigger-source-v1";

        /// <summary>
        /// 配置版本号
        /// </summary>
        public string Version = "1.0";

        /// <summary>
        /// 元数据
        /// </summary>
        public SourceMetadata Metadata;

        /// <summary>
        /// 预定义变量声明
        /// </summary>
        public List<SourceVariable> Variables;

        /// <summary>
        /// 动作类型定义（可选，用于 IDE 提示和验证）
        /// </summary>
        public Dictionary<string, ActionTypeDefinition> Actions;

        /// <summary>
        /// 条件类型定义（可选，用于 IDE 提示和验证）
        /// </summary>
        public Dictionary<string, ConditionTypeDefinition> Conditions;

        /// <summary>
        /// 可复用条件组。触发器可通过 ConditionRefs / condition_refs 引用，导出时会展开为运行时 Predicate。
        /// </summary>
        public Dictionary<string, SourceConditionGroupConfig> ConditionGroups;

        /// <summary>
        /// 可复用动作组。触发器可通过 ActionRefs / action_refs 引用，导出时会展开为运行时 Actions。
        /// </summary>
        public Dictionary<string, SourceActionGroupConfig> ActionGroups;

        /// <summary>
        /// 触发器列表
        /// </summary>
        public List<SourceTriggerConfig> Triggers;
    }

    /// <summary>
    /// 元数据
    /// </summary>
    [Serializable]
    public sealed class SourceMetadata
    {
        /// <summary>
        /// 作者/团队
        /// </summary>
        public string Author = "team";

        /// <summary>
        /// 创建时间（ISO 8601）
        /// </summary>
        public string CreatedAt;

        /// <summary>
        /// 描述
        /// </summary>
        public string Description = "触发器源配置（可直接编辑）";

        /// <summary>
        /// 最后修改时间
        /// </summary>
        public string LastModified;

        /// <summary>
        /// 用当前 UTC 时间初始化创建时间及最后修改时间。
        /// </summary>
        public SourceMetadata()
        {
            CreatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            LastModified = CreatedAt;
        }
    }

    /// <summary>
    /// 预定义变量
    /// </summary>
    [Serializable]
    public sealed class SourceVariable
    {
        /// <summary>
        /// 变量名（带 $ 前缀）
        /// </summary>
        public string Name;

        /// <summary>
        /// 描述
        /// </summary>
        public string Description;

        /// <summary>
        /// 默认值（可选）
        /// </summary>
        public object DefaultValue;

        /// <summary>
        /// 创建待填充的预定义变量，不设置名称或默认值。
        /// </summary>
        public SourceVariable() { }

        /// <summary>
        /// 保存变量名与可选说明；不补齐名称前缀或设置默认值。
        /// </summary>
        public SourceVariable(string name, string description = null)
        {
            Name = name;
            Description = description;
        }
    }

    /// <summary>
    /// 单个触发器配置
    /// </summary>
    [Serializable]
    public sealed class SourceTriggerConfig
    {
        /// <summary>
        /// 触发器唯一 ID（正整数）
        /// </summary>
        public int Id;

        /// <summary>
        /// 触发器名称（人类可读）
        /// </summary>
        public string Name;

        /// <summary>
        /// 绑定的事件名称
        /// </summary>
        public string Event;

        /// <summary>
        /// 优先级（数字越大优先级越高）
        /// </summary>
        public int Priority = 0;

        /// <summary>
        /// 执行阶段
        /// </summary>
        public string Phase = "immediate";

        /// <summary>
        /// 是否启用
        /// </summary>
        public bool Enabled = true;

        /// <summary>
        /// 是否允许外部触发
        /// </summary>
        public bool AllowExternal = false;

        /// <summary>
        /// 模板实例绑定。条件和行为参数可通过 @paramName 引用这里的绑定值。
        /// </summary>
        public SourceTriggerTemplateConfig Template;

        /// <summary>
        /// 引用的可复用条件组 ID 列表，会在内联 Conditions 前展开。
        /// </summary>
        public List<string> ConditionRefs;

        /// <summary>
        /// 条件列表（为空表示无条件）
        /// </summary>
        public List<SourceConditionConfig> Conditions;

        /// <summary>
        /// 引用的可复用动作组 ID 列表，会在内联 Actions 前展开。
        /// </summary>
        public List<string> ActionRefs;

        /// <summary>
        /// 动作列表
        /// </summary>
        public List<SourceActionConfig> Actions;

        /// <summary>
        /// 备注
        /// </summary>
        public string Comment;
    }

    /// <summary>
    /// 触发器模板实例绑定配置。
    /// </summary>
    [Serializable]
    public sealed class SourceTriggerTemplateConfig
    {
        /// <summary>
        /// 模板标识，用于追踪当前触发器来自哪个模板。
        /// </summary>
        public string Id;

        /// <summary>
        /// 模板参数绑定表。value 支持常量、@param、$context、bb:domain.key、=expr 等源值写法。
        /// </summary>
        public Dictionary<string, object> Bindings;
    }

    /// <summary>
    /// 可复用动作组配置
    /// </summary>
    [Serializable]
    public sealed class SourceActionGroupConfig
    {
        /// <summary>
        /// 可选显式 ID；为空时使用字典 key。
        /// </summary>
        public string Id;

        /// <summary>
        /// 动作列表。
        /// </summary>
        public List<SourceActionConfig> Actions;
    }

    /// <summary>
    /// 可复用条件组配置
    /// </summary>
    [Serializable]
    public sealed class SourceConditionGroupConfig
    {
        /// <summary>
        /// 可选显式 ID；为空时使用字典 key。
        /// </summary>
        public string Id;

        /// <summary>
        /// 条件列表。
        /// </summary>
        public List<SourceConditionConfig> Conditions;
    }

    /// <summary>
    /// 动作配置
    /// </summary>
    [Serializable]
    public class SourceActionConfig
    {
        /// <summary>
        /// 可复用动作组引用；存在时 Type 可为空。
        /// </summary>
        public string Ref;

        /// <summary>
        /// 动作类型
        /// </summary>
        public string Type;

        /// <summary>
        /// 复合动作节点引用的可复用动作组 ID 列表，会在内联 Items 前展开。
        /// </summary>
        public List<string> ActionRefs;

        /// <summary>
        /// 子动作列表（用于 seq 等复合动作）
        /// </summary>
        public List<SourceActionConfig> Items;

        /// <summary>
        /// 具名参数字典
        /// 注意：运行时参数名可能与这里的 key 不同，这里是源格式
        /// </summary>
        [Newtonsoft.Json.JsonExtensionData]
        public Dictionary<string, object> Args;
    }

    /// <summary>
    /// 条件配置
    /// </summary>
    [Serializable]
    public class SourceConditionConfig
    {
        /// <summary>
        /// 可复用条件组引用；存在时 Type 可为空。
        /// </summary>
        public string Ref;

        /// <summary>
        /// 条件类型
        /// </summary>
        public string Type;

        /// <summary>
        /// 复合条件节点引用的可复用条件组 ID 列表，会在内联 Items 前展开。
        /// </summary>
        public List<string> ConditionRefs;

        /// <summary>
        /// 子条件列表（用于 all, any 等复合条件）
        /// </summary>
        public List<SourceConditionConfig> Items;

        /// <summary>
        /// 单一子条件（用于 not 等）
        /// </summary>
        public SourceConditionConfig Item;

        /// <summary>
        /// 具名参数字典
        /// </summary>
        [Newtonsoft.Json.JsonExtensionData]
        public Dictionary<string, object> Args;
    }

    /// <summary>
    /// 动作类型定义（用于元数据）
    /// </summary>
    [Serializable]
    public sealed class ActionTypeDefinition
    {
        /// <summary>
        /// 类型名
        /// </summary>
        public string Type;

        /// <summary>
        /// 显示名称
        /// </summary>
        public string DisplayName;

        /// <summary>
        /// 描述
        /// </summary>
        public string Description;

        /// <summary>
        /// 分类
        /// </summary>
        public string Category;

        /// <summary>
        /// 参数定义
        /// </summary>
        public List<ParameterDefinition> Params;

        /// <summary>
        /// 是否是复合动作（会包含 Items）
        /// </summary>
        public bool IsComposite = false;
    }

    /// <summary>
    /// 条件类型定义（用于元数据）
    /// </summary>
    [Serializable]
    public sealed class ConditionTypeDefinition
    {
        /// <summary>
        /// 类型名
        /// </summary>
        public string Type;

        /// <summary>
        /// 显示名称
        /// </summary>
        public string DisplayName;

        /// <summary>
        /// 描述
        /// </summary>
        public string Description;

        /// <summary>
        /// 分类
        /// </summary>
        public string Category;

        /// <summary>
        /// 参数定义
        /// </summary>
        public List<ParameterDefinition> Params;

        /// <summary>
        /// 是否是复合条件（会包含 Items 或 Item）
        /// </summary>
        public bool IsComposite = false;
    }

    /// <summary>
    /// 参数定义
    /// </summary>
    [Serializable]
    public sealed class ParameterDefinition
    {
        /// <summary>
        /// 参数名
        /// </summary>
        public string Name;

        /// <summary>
        /// 参数类型
        /// </summary>
        public string Type;

        /// <summary>
        /// 是否必填
        /// </summary>
        public bool Required = true;

        /// <summary>
        /// 默认值
        /// </summary>
        public object DefaultValue;

        /// <summary>
        /// 描述
        /// </summary>
        public string Description;

        /// <summary>
        /// 允许的值列表（枚举）
        /// </summary>
        public List<string> AllowedValues;

        /// <summary>
        /// 创建待填充的参数元数据，保留必填标记的默认值。
        /// </summary>
        public ParameterDefinition() { }

        /// <summary>
        /// 设置参数名、声明类型与是否必填；不验证类型或推导默认值。
        /// </summary>
        public ParameterDefinition(string name, string type, bool required = true)
        {
            Name = name;
            Type = type;
            Required = required;
        }
    }
}
