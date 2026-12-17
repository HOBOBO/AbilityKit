using System;
using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 保存树定义中声明的黑板键及其类型。
    /// </summary>
    public sealed class BlackboardSchema
    {
        /// <summary>
        /// 黑板键声明列表；查找按列表顺序进行。
        /// </summary>
        public List<BlackboardKeyDefinition> Keys { get; set; } = new();

        /// <summary>
        /// 按序号比较键名，返回首个同名声明的类型；未找到时返回 <see langword="false"/>。
        /// </summary>
        public bool TryGetType(string name, out ValueType type)
        {
            foreach (var key in Keys)
            {
                if (string.Equals(key.Name, name, StringComparison.Ordinal))
                {
                    type = key.Type;
                    return true;
                }
            }
            type = default;
            return false;
        }




    }
}
