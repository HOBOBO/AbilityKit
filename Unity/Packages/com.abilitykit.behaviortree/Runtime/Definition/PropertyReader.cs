using AbilityKit.Deterministic;

namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 为节点配置提供按类型读取与回退，不做跨类型转换。
    /// </summary>
    public readonly struct PropertyReader
    {
        private readonly PropertyBag _bag;

        /// <summary>
        /// 创建读取指定属性容器的视图，不复制其中的值。
        /// </summary>
        public PropertyReader(PropertyBag bag) => _bag = bag;
        /// <summary>
        /// 读取布尔属性；缺失或类型不匹配时返回回退值。
        /// </summary>
        public bool GetBool(string name, bool fallback) => _bag != null && _bag.TryGet(name, out var v) && v.TryGetBool(out var b) ? b : fallback;
        /// <summary>
        /// 读取六十四位整数属性；缺失或类型不匹配时返回回退值。
        /// </summary>
        public long GetInt64(string name, long fallback) => _bag != null && _bag.TryGet(name, out var v) && v.TryGetInt64(out var l) ? l : fallback;
        /// <summary>
        /// 按六十四位整数读取属性后显式转换为三十二位整数，不额外校验取值范围。
        /// 属性缺失或类型不匹配时返回回退值。
        /// </summary>
        public int GetInt32(string name, int fallback) => (int)GetInt64(name, fallback);
        /// <summary>
        /// 读取定点数属性；缺失或类型不匹配时返回回退值。
        /// </summary>
        public Fixed64 GetFixed64(string name, Fixed64 fallback) => _bag != null && _bag.TryGet(name, out var v) && v.TryGetFixed64(out var f) ? f : fallback;
        /// <summary>
        /// 读取字符串属性；缺失或类型不匹配时返回回退值。
        /// </summary>
        public string GetString(string name, string fallback) => _bag != null && _bag.TryGet(name, out var v) && v.TryGetString(out var s) ? s : fallback;
    }
}
