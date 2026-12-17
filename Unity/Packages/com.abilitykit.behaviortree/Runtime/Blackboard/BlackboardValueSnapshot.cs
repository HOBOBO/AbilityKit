using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Blackboard
{
    using AbilityKit.BehaviorTree.Definition;

    /// <summary>
    /// 保存黑板的键声明布局及各类型值，不包含变化版本。
    /// 所有列表以同一槽位索引对齐，每个槽位由键类型决定哪个值列表中的条目有效。
    /// </summary>
    public sealed class BlackboardValueSnapshot
    {
        /// <summary>
        /// 按黑板键声明顺序保存的键名；恢复时须与目标黑板逐项匹配。
        /// </summary>
        public List<string> KeyNames { get; set; } = new();
        /// <summary>
        /// 每个槽位的声明类型；恢复时须与目标黑板逐项匹配。
        /// </summary>
        public List<ValueType> KeyTypes { get; set; } = new();
        /// <summary>
        /// 与槽位对齐的布尔值列表；只在布尔槽位中使用对应条目。
        /// </summary>
        public List<bool> BoolValues { get; set; } = new();
        /// <summary>
        /// 与槽位对齐的六十四位整数列表；只在整数槽位中使用对应条目。
        /// </summary>
        public List<long> Int64Values { get; set; } = new();
        /// <summary>
        /// 与槽位对齐的定点数原始编码列表；只在定点数槽位中使用对应条目。
        /// </summary>
        public List<long> Fixed64RawValues { get; set; } = new();
        /// <summary>
        /// 与槽位对齐的字符串列表；条目可能为空引用，读取黑板时视为空字符串。
        /// </summary>
        public List<string> StringValues { get; set; } = new();




    }
}
