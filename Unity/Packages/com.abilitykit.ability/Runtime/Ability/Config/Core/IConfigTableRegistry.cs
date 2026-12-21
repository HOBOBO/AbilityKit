using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// 配置表定义，描述单个配置表的元数据
    /// </summary>
    public class ConfigTableDefinition
    {
        /// <summary>
        /// 配置文件路径（不含扩展名）
        /// </summary>
        public string FilePath { get; }

        /// <summary>
        /// 配置文件路径（不含扩展名）- FilePath 的别名
        /// </summary>
        public string FileWithoutExt => FilePath;

        /// <summary>
        /// DTO 类型（原始数据类型）
        /// </summary>
        public Type DtoType { get; }

        /// <summary>
        /// 入口类型（运行时使用的数据对象类型）
        /// </summary>
        public Type EntryType { get; }

        /// <summary>
        /// 所属配置组名称（可选，用于分组加载）
        /// </summary>
        public string GroupName { get; }

        /// <summary>
        /// 可选的强类型 DTO 表工厂；包外自定义表参与已有表的增量重载时，
        /// 应实现 IConfigTableContentReplacer，并保持每次构建的运行时表类型一致。
        /// </summary>
        public Func<Array, object> DtoTableFactory { get; }

        /// <summary>
        /// 可选的强类型运行时表工厂，转换在增量提交前完成。
        /// 自定义表的原位替换遵循 IConfigTableContentReplacer 的无副作用契约。
        /// </summary>
        public Func<Array, object> EntryTableFactory { get; }

        /// <summary>
        /// 可选的输入键收集器，用于增量结果；只读取本次输入，不比较新旧条目。
        /// </summary>
        public Action<Array, ISet<int>> ChangedIdCollector { get; }

        /// <summary>
        /// 创建使用默认表构建逻辑的定义，可指定所属组。
        /// </summary>
        public ConfigTableDefinition(string filePath, Type dtoType, Type entryType, string groupName = null)
            : this(filePath, dtoType, entryType, groupName, null, null)
        {
        }

        /// <summary>
        /// 创建使用自定义表工厂的定义；DTO 表与运行时表工厂必须同时提供或同时省略。
        /// </summary>
        public ConfigTableDefinition(
            string filePath,
            Type dtoType,
            Type entryType,
            string groupName,
            Func<Array, object> dtoTableFactory,
            Func<Array, object> entryTableFactory)
            : this(
                filePath,
                dtoType,
                entryType,
                groupName,
                dtoTableFactory,
                entryTableFactory,
                null)
        {
        }

        /// <summary>
        /// 创建表定义，可同时指定两个表工厂以及可选的整数键收集器。
        /// </summary>
        /// <param name="filePath">注册和加载时使用的不带扩展名的路径键。</param>
        /// <param name="dtoType">输入 DTO 数组的元素类型。</param>
        /// <param name="entryType">运行时表条目的类型。</param>
        /// <param name="groupName">可选的组名称。</param>
        /// <param name="dtoTableFactory">从 DTO 数组构建 DTO 表的可选工厂。</param>
        /// <param name="entryTableFactory">从 DTO 数组构建运行时表的可选工厂，须与 DTO 表工厂一并设置。</param>
        /// <param name="changedIdCollector">将本次输入的键加入增量结果集合的可选收集器。</param>
        public ConfigTableDefinition(
            string filePath,
            Type dtoType,
            Type entryType,
            string groupName,
            Func<Array, object> dtoTableFactory,
            Func<Array, object> entryTableFactory,
            Action<Array, ISet<int>> changedIdCollector)
        {
            if ((dtoTableFactory == null) != (entryTableFactory == null))
            {
                throw new ArgumentException(
                    "DTO and entry table factories must either both be provided or both be null.");
            }

            FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
            DtoType = dtoType ?? throw new ArgumentNullException(nameof(dtoType));
            EntryType = entryType ?? throw new ArgumentNullException(nameof(entryType));
            GroupName = groupName;
            DtoTableFactory = dtoTableFactory;
            EntryTableFactory = entryTableFactory;
            ChangedIdCollector = changedIdCollector;
        }
    }

    /// <summary>
    /// 配置表注册器接口，定义系统中所有可用的配置表
    /// </summary>
    public interface IConfigTableRegistry
    {
        /// <summary>
        /// 获取所有配置表定义
        /// </summary>
        IReadOnlyList<ConfigTableDefinition> Tables { get; }

        /// <summary>
        /// 根据文件路径获取配置表定义
        /// </summary>
        ConfigTableDefinition GetTable(string filePath);

        /// <summary>
        /// 尝试获取配置表定义
        /// </summary>
        bool TryGetTable(string filePath, out ConfigTableDefinition definition);
    }

    /// <summary>
    /// 配置表注册器基类，提供通用实现
    /// </summary>
    public abstract class ConfigTableRegistryBase : IConfigTableRegistry
    {
        private readonly Dictionary<string, ConfigTableDefinition> _byPath;
        private readonly List<ConfigTableDefinition> _tables;

        /// <summary>
        /// 从传入序列建立定义列表及区分大小写的路径索引；空序列引用视为空注册表。
        /// </summary>
        /// <remarks>重复路径在索引中以后者为准，列表仍保留传入的各项。</remarks>
        protected ConfigTableRegistryBase(IEnumerable<ConfigTableDefinition> tables)
        {
            _byPath = new Dictionary<string, ConfigTableDefinition>(StringComparer.Ordinal);
            _tables = new List<ConfigTableDefinition>();
            if (tables != null)
            {
                foreach (var table in tables)
                {
                    _byPath[table.FilePath] = table;
                    _tables.Add(table);
                }
            }
        }

        /// <summary>
        /// 按构造时的输入顺序返回收到的表定义。
        /// </summary>
        public IReadOnlyList<ConfigTableDefinition> Tables => _tables;

        /// <summary>
        /// 按原始路径键查找定义；不存在时返回空引用。
        /// </summary>
        public ConfigTableDefinition GetTable(string filePath)
        {
            return _byPath.TryGetValue(filePath, out var definition) ? definition : null;
        }

        /// <summary>
        /// 尝试按原始路径键查找定义；不尝试补充扩展名或基础目录。
        /// </summary>
        public bool TryGetTable(string filePath, out ConfigTableDefinition definition)
        {
            return _byPath.TryGetValue(filePath, out definition);
        }
    }
}
