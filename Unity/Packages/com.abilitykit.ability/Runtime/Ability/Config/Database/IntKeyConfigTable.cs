using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// int 主键的配置表实现
    /// </summary>
    /// <typeparam name="TEntry">配置条目类型</typeparam>
    public sealed class IntKeyConfigTable<TEntry> : IConfigTable<TEntry>, IConfigTableContentReplacer
        where TEntry : class
    {
        private readonly Dictionary<int, TEntry> _byId = new Dictionary<int, TEntry>();

        /// <summary>
        /// 当前表中不同整数键的数量。
        /// </summary>
        public int Count => _byId.Count;

        /// <summary>
        /// 添加配置条目
        /// </summary>
        public void Add(int id, TEntry entry)
        {
            if (entry == null) return;
            _byId[id] = entry;
        }

        /// <summary>
        /// 从 DTO 创建并添加配置条目
        /// </summary>
        /// <param name="dto">DTO 对象</param>
        /// <param name="entryFactory">DTO 到 Entry 的转换工厂</param>
        public void AddFromDto(object dto, Func<object, TEntry> entryFactory)
        {
            if (dto == null) return;
            var id = ReadId(dto);
            var entry = entryFactory(dto);
            _byId[id] = entry;
        }

        /// <summary>
        /// 添加多个 DTO
        /// </summary>
        public void AddRangeFromDtos(IEnumerable<object> dtos, Func<object, TEntry> entryFactory)
        {
            if (dtos == null) return;
            foreach (var dto in dtos)
            {
                AddFromDto(dto, entryFactory);
            }
        }

        /// <summary>
        /// 清空所有配置
        /// </summary>
        public void Clear()
        {
            _byId.Clear();
        }

        internal void ReplaceWith(IntKeyConfigTable<TEntry> source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            _byId.Clear();
            foreach (var pair in source._byId)
            {
                _byId[pair.Key] = pair.Value;
            }
        }

        void IConfigTableContentReplacer.ReplaceContentsFrom(object source)
        {
            if (!(source is IntKeyConfigTable<TEntry> typedSource))
                throw new InvalidOperationException($"Unexpected replacement table type for {typeof(TEntry).FullName}.");
            ReplaceWith(typedSource);
        }

        /// <summary>
        /// 按整数键取得运行时条目；键不存在时抛出键未找到异常。
        /// </summary>
        public TEntry Get(int id)
        {
            return _byId.TryGetValue(id, out var entry) 
                ? entry 
                : throw new KeyNotFoundException($"Config not found: type={typeof(TEntry).Name} id={id}");
        }

        /// <summary>
        /// 尝试按整数键取得运行时条目；不存在时返回假，输出空引用。
        /// </summary>
        public bool TryGet(int id, out TEntry entry)
        {
            return _byId.TryGetValue(id, out entry);
        }

        /// <summary>
        /// 返回当前字典值的实时枚举，不保证排序；不是独立快照。
        /// </summary>
        public IEnumerable<TEntry> All()
        {
            return _byId.Values;
        }

        private static int ReadId(object dto)
        {
            var type = dto.GetType();
            var field = type.GetField("Id");
            if (field != null && field.FieldType == typeof(int)) return (int)field.GetValue(dto);
            var property = type.GetProperty("Id");
            if (property != null && property.PropertyType == typeof(int)) return (int)property.GetValue(dto);

            /*
             * 找不到整数标识时，兼容以整数编码为键的数据类型。
             */
            field = type.GetField("Code");
            if (field != null && field.FieldType == typeof(int)) return (int)field.GetValue(dto);
            property = type.GetProperty("Code");
            if (property != null && property.PropertyType == typeof(int)) return (int)property.GetValue(dto);

            throw new InvalidOperationException($"DTO must have int Id or Code field/property. type={type.FullName}");
        }
    }

    /// <summary>
    /// 为生成的配置表清单提供无反射的建表及键收集入口。
    /// </summary>
    public static class ConfigTableFactory
    {
        /// <summary>
        /// 使用给定的强类型键选择器构建 DTO 表，不反射读取主键。
        /// </summary>
        public static object CreateDtoTable<TDto>(Array dtos, Func<TDto, int> keySelector)
            where TDto : class
        {
            if (keySelector == null) throw new ArgumentNullException(nameof(keySelector));
            var table = new ConfigDatabase.DtoTable<TDto>(keySelector);
            if (dtos == null) return table;

            for (var i = 0; i < dtos.Length; i++)
            {
                if (dtos.GetValue(i) is TDto dto) table.Add(dto);
            }

            return table;
        }

        /// <summary>
        /// 用给定的键选择器和转换函数构建运行时表，不反射读取主键或构造条目。
        /// </summary>
        public static object CreateEntryTable<TDto, TEntry>(
            Array dtos,
            Func<TDto, int> keySelector,
            Func<TDto, TEntry> entryFactory)
            where TDto : class
            where TEntry : class
        {
            if (keySelector == null) throw new ArgumentNullException(nameof(keySelector));
            if (entryFactory == null) throw new ArgumentNullException(nameof(entryFactory));
            var table = new IntKeyConfigTable<TEntry>();
            if (dtos == null) return table;

            for (var i = 0; i < dtos.Length; i++)
            {
                if (!(dtos.GetValue(i) is TDto dto)) continue;
                var entry = entryFactory(dto);
                if (entry != null) table.Add(keySelector(dto), entry);
            }

            return table;
        }

        /// <summary>
        /// 用给定的键选择器收集输入 DTO 的整数键，不比较旧表内容。
        /// </summary>
        public static void CollectChangedIds<TDto>(
            Array dtos,
            ISet<int> changedIds,
            Func<TDto, int> keySelector)
            where TDto : class
        {
            if (changedIds == null || dtos == null) return;
            if (keySelector == null) throw new ArgumentNullException(nameof(keySelector));

            for (var i = 0; i < dtos.Length; i++)
            {
                if (dtos.GetValue(i) is TDto dto) changedIds.Add(keySelector(dto));
            }
        }
    }
}
