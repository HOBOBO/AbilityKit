using UnityEngine;

namespace AbilityKit.Samples.Template
{
    /// <summary>
    /// 在进入 Play Mode 时运行一次纯逻辑样例，并将每步结果写入 Console。
    /// </summary>
    public sealed class AreaBuffQuickstartBehaviour : MonoBehaviour
    {
        private void Start() => AreaBuffQuickstart.Run(line => Debug.Log(line, this));
    }
}
