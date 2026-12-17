namespace AbilityKit.BehaviorTree.Registry
{
    /// <summary>
    /// 允许节点在反射扫描注册时提供自定义描述，替代仅从类型特性推导的默认描述。
    /// </summary>
    public interface NodeDescriptorProvider
    {
        /// <summary>
        /// 使用标注在节点类上的类型特性构造注册描述，可补充属性、子节点约束和实例工厂。
        /// </summary>
        NodeDescriptor BuildDescriptor(NodeTypeAttribute attribute);
    }
}
