using UnityEngine;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 远程帧同步可选的传输配置资产，不参与同步规则或大厅连接。
    /// </summary>
    public abstract class BattleWireTransportProfileSO : ScriptableObject
    {
        /// <summary>
        /// 读取配置并创建不可变会话选择；传输工厂应捕获配置值，而不是在重连时再读取资产。
        /// </summary>
        public abstract BattleWireTransport CreateSelection();
    }
}
