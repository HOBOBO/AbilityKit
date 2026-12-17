using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 保存动作行为的树形快照；数值槽位含义由行为种类定义，不描述节点配置。
    /// </summary>
    public sealed class ActionBehaviourSnapshot
    {
        /// <summary>
        /// 保存种类标记、数值和子快照列表引用；空种类和空列表分别视为空字符串和空集合。
        /// </summary>
        public ActionBehaviourSnapshot(
            string kind,
            int integerValue = 0,
            float floatValue = 0f,
            bool booleanValue = false,
            IReadOnlyList<ActionBehaviourSnapshot> children = null)
        {
            Kind = kind ?? string.Empty;
            IntegerValue = integerValue;
            FloatValue = floatValue;
            BooleanValue = booleanValue;
            Children = children ?? System.Array.Empty<ActionBehaviourSnapshot>();
        }

        /// <summary>
        /// 供恢复端核对的行为或内部快照种类标记。
        /// </summary>
        public string Kind { get; }

        /// <summary>
        /// 行为解释的整数槽位，例如顺序节点的当前子项索引。
        /// </summary>
        public int IntegerValue { get; }

        /// <summary>
        /// 行为解释的单精度数值槽位，例如计时节点的已用秒数。
        /// </summary>
        public float FloatValue { get; }

        /// <summary>
        /// 行为解释的布尔槽位，例如单次动作是否已执行。
        /// </summary>
        public bool BooleanValue { get; }

        /// <summary>
        /// 子行为快照列表，复合节点通常按子项顺序解释；不复制传入集合。
        /// </summary>
        public IReadOnlyList<ActionBehaviourSnapshot> Children { get; }
    }
}
