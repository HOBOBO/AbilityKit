using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// 泛型配置组，简化配置组创建
    /// </summary>
    public sealed class ConfigGroup : IConfigGroup
    {
        /// <summary>
        /// 配置组名称，用于标识和诊断，不用于拼接表路径。
        /// </summary>
        public string Name { get; }
        /// <summary>
        /// 读取本组表输入的加载器；全量组加载也可能用它为更早的组提供缺失输入。
        /// </summary>
        public IConfigGroupLoader Loader { get; }
        /// <summary>
        /// 对本组声明的表反序列化的实现，即使原始输入来自后续组也仍使用此实现。
        /// </summary>
        public IConfigGroupDeserializer Deserializer { get; }
        /// <summary>
        /// 本组声明的表定义，按传入顺序枚举；保存传入数组的引用。
        /// </summary>
        public IReadOnlyList<ConfigTableDefinition> Tables { get; }

        /// <summary>
        /// 组装配置组，保存非空名称、加载器、反序列化器和表数组，不立即加载。
        /// </summary>
        public ConfigGroup(string name, IConfigGroupLoader loader, IConfigGroupDeserializer deserializer, params ConfigTableDefinition[] tables)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Loader = loader ?? throw new ArgumentNullException(nameof(loader));
            Deserializer = deserializer ?? throw new ArgumentNullException(nameof(deserializer));
            Tables = tables != null ? tables : throw new ArgumentNullException(nameof(tables));
        }

        /// <summary>
        /// 创建使用默认占位加载器的配置组；目录本身不会触发资源读取。
        /// </summary>
        public ConfigGroup(string name, string resourcesDir, IConfigGroupDeserializer deserializer, params ConfigTableDefinition[] tables)
            : this(name, CreateDefaultLoader(resourcesDir), deserializer, tables)
        {
        }

        private static IConfigGroupLoader CreateDefaultLoader(string resourcesDir)
        {
            return new DefaultConfigGroupLoader(resourcesDir);
        }
    }

    /// <summary>
    /// 默认配置组加载器，无 Unity 依赖
    /// </summary>
    public class DefaultConfigGroupLoader : IConfigGroupLoader
    {
        /// <summary>
        /// 创建时记录的资源目录；默认实现只保留该值，不访问资源。
        /// </summary>
        public string ResourcesDir { get; }

        /// <summary>
        /// 记录资源目录，空引用按空字符串处理。
        /// </summary>
        public DefaultConfigGroupLoader(string resourcesDir)
        {
            ResourcesDir = resourcesDir ?? string.Empty;
        }

        /// <summary>
        /// 默认实现报告未找到数据，并将两个输出置空；子类可覆盖以接入实际资源。
        /// </summary>
        public virtual bool TryLoad(string tableName, out byte[] bytes, out string text)
        {
            bytes = null;
            text = null;
            return false;
        }
    }
}
