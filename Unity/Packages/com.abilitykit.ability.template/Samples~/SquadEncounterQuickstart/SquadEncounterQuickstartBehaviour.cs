using UnityEngine;

namespace AbilityKit.Samples.Template
{
    /// <summary>
    /// 在 Play Mode 运行一次小队战斗并输出逻辑步结果，无需场景资源或表现系统。
    /// </summary>
    public sealed class SquadEncounterQuickstartBehaviour : MonoBehaviour
    {
        private void Start() => SquadEncounterQuickstart.Run(line => Debug.Log(line, this));
    }
}
