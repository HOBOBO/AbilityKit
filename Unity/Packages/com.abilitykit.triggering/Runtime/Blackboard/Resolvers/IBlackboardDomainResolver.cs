using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 将黑板域名转换为板标识，不解析板内键。
    /// </summary>
    public interface IBlackboardDomainResolver
    {
        /// <summary>
        /// 将已登记的域标识转为板标识；未知域返回 false。
        /// </summary>
        bool TryResolveBoardId<TCtx>(in ExecCtx<TCtx> ctx, string domainId, out int boardId);
    }
}
