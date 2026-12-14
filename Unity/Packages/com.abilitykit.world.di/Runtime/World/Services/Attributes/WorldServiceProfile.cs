using System;

namespace AbilityKit.Ability.World.Services.Attributes
{
    /// <summary>
    /// 用位掩码区分特性扫描配置；声明与扫描掩码有交集即匹配。
    /// </summary>
    [Flags]
    public enum WorldServiceProfile
    {
        /// <summary>
        /// 通用默认配置位，可与其他位组合。
        /// </summary>
        Default = 1 << 0,
        /// <summary>
        /// 客户端装配配置位。
        /// </summary>
        Client = 1 << 1,
        /// <summary>
        /// 服务端装配配置位。
        /// </summary>
        Server = 1 << 2,
        /// <summary>
        /// 包含所有当前定义的配置位。
        /// </summary>
        All = Default | Client | Server
    }
}
