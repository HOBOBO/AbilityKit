namespace AbilityKit.BehaviorTree.Nodes
{
    using AbilityKit.BehaviorTree.Definition;
    using AbilityKit.BehaviorTree.Execution;

    /// <summary>
    /// 组合型父节点基类，负责读取条件中止配置，具体子节点执行策略由子类提供。
    /// </summary>
    public abstract class CompositeNode : ParentNodeBase
    {
        /// <summary>
        /// 声明条件中止模式的六十四位整数属性名；缺失时采用无中止模式。
        /// </summary>
        public const string AbortTypeProperty = "abortType";

        /// <summary>
        /// 当前组合节点的条件中止模式，供运行时登记和处理条件重评估。
        /// </summary>
        public AbortType AbortType { get; protected set; }

        /// <summary>
        /// 验证并保存中止模式后，再调用组合节点初始化扩展点；超出枚举范围的整数会被拒绝。
        /// </summary>
        protected sealed override void OnInitParent(in NodeInitContext context)
        {
            var raw = context.Properties.GetInt64(AbortTypeProperty, (long)AbortType.None);
            if (raw is < 0 or > (long)AbortType.Both)
                throw new System.InvalidOperationException(
                    $"BT node '{context.Definition.Id}' has invalid abortType value {raw}.");
            AbortType = (AbortType)raw;
            OnCompositeInit(context);
        }

        /// <summary>
        /// 在中止模式可用后初始化组合节点自己的执行策略；基类默认不执行操作。
        /// </summary>
        protected virtual void OnCompositeInit(in NodeInitContext context) { }

    }
}
