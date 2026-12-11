using UnityEngine;

namespace AbilityKit.Samples.Template.World
{
    /// <summary>
    /// 进入 Play Mode 时运行一次双对局接入示例。
    /// </summary>
    public sealed class ManagedBattleQuickstartBehaviour : MonoBehaviour
    {
        private void Start() => ManagedBattleQuickstart.Run(line => Debug.Log(line, this));
    }
}
