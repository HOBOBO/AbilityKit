using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 宿主提供的可选输入能力准入策略，适用于调试、训练等受开关控制的命令。
    /// 业务输入合同声明所需能力；缺少策略时应拒绝受限命令。
    /// 只校验新请求，不重新裁决已经验证的权威结算记录或历史重演。
    /// </summary>
    public interface IWorldInputCommandPolicy
    {
        /// <summary>
        /// 判断当前请求是否具备指定能力。不得修改模拟状态或执行命令。
        /// </summary>
        bool TryAuthorize(string capability, in PlayerInputCommand command, out string error);
    }

    /// <summary>
    /// 按宿主开关及显式能力名单准入。实例由会话持有，不参与模拟快照。
    /// 关闭仅影响后续请求；宿主须在其输入线程上调整开关。
    /// </summary>
    public sealed class WorldInputCommandSwitch : IWorldInputCommandPolicy
    {
        private readonly HashSet<string> _capabilities;

        /// <summary>
        /// 建立独立能力名单；未知能力始终拒绝。
        /// </summary>
        public WorldInputCommandSwitch(bool enabled, params string[] capabilities)
        {
            Enabled = enabled;
            _capabilities = new HashSet<string>(capabilities ?? Array.Empty<string>(), StringComparer.Ordinal);
        }

        /// <summary>
        /// 是否接受后续受限请求，不改变已经结算的命令。
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// 仅当开关开启且能力在允许名单中时放行；不读取命令内容或修改模拟状态。
        /// </summary>
        public bool TryAuthorize(string capability, in PlayerInputCommand command, out string error)
        {
            error = !Enabled ? "Optional input commands are disabled." :
                !_capabilities.Contains(capability) ? "Input capability is not enabled: " + capability : null;
            return error == null;
        }
    }
}
