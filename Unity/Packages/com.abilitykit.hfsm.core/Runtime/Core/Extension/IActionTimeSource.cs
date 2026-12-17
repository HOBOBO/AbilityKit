namespace AbilityKit.HFSM.Extension
{
    /// <summary>
    /// 向复合动作状态提供常规与非缩放逻辑时间增量。
    /// </summary>
    public interface IActionTimeSource
    {
        /// <summary>
        /// 宿主的常规时间增量，单位为秒。
        /// </summary>
        float DeltaTime { get; }
        /// <summary>
        /// 不受宿主全局时间缩放影响的增量，单位为秒；节点仍可应用局部倍率。
        /// </summary>
        float UnscaledDeltaTime { get; }
    }
}
