namespace AbilityKit.BehaviorTree.Registry
{
    using AbilityKit.BehaviorTree.Definition;

    /// <summary>
    /// 声明节点描述中按固定键名访问的黑板依赖，供树校验核对声明及类型。
    /// </summary>
    public sealed class BlackboardKeyRef
    {
        /// <summary>
        /// 节点固定访问的黑板键名，不是用于保存键名的属性名。
        /// </summary>
        public string Key { get; }
        /// <summary>
        /// 树定义中该固定键必须匹配的声明类型。
        /// </summary>
        public ValueType Type { get; }

        /// <summary>
        /// 保存固定黑板键名和预期类型；不查询或修改黑板。
        /// </summary>
        public BlackboardKeyRef(string key, ValueType type)
        {
            Key = key;
            Type = type;
        }




    }
}
