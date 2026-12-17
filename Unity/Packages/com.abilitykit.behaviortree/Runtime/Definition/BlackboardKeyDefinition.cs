namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 声明黑板键的名称、值类型及可选初始值。
    /// </summary>
    public sealed class BlackboardKeyDefinition
    {
        /// <summary>
        /// 在黑板中标识该条目的键名。
        /// </summary>
        public string Name { get; set; } = "";
        /// <summary>
        /// 该键允许存储的值类型。
        /// </summary>
        public ValueType Type { get; set; } = ValueType.Int64;
        /// <summary>
        /// 可选初始值；为空表示未显式设置初始值。
        /// </summary>
        public PropertyValue? Default { get; set; }




    }
}
