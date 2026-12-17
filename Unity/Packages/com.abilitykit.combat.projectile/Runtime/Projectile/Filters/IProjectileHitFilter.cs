using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 描述投射物对候选接触的处理方式，区分跳过、拦截及通过过滤后的命中路径。
    /// </summary>
    public enum ProjectileCollisionResponse
    {
        /// <summary>
        /// 跳过候选碰撞体，在剩余运动段继续扫掠，不记录命中。
        /// </summary>
        Ignore = 0,

        /// <summary>
        /// 通过过滤；满足冷却和去重条件后记录命中，由命中策略决定是否退出。
        /// </summary>
        Hit = 1,

        /// <summary>
        /// 在接触点直接拦截并记录命中原因的退出，不记录命中通知或调用命中策略。
        /// </summary>
        Block = 2,

        /// <summary>
        /// 表示用于辅助效果的接触；物理层沿普通命中路径处理，但该响应不授予伤害资格。
        /// </summary>
        SupportContact = 3,

        /// <summary>
        /// 接受可用于伤害判定的接触；跳过命中策略，不扣其预算，仍执行后续运动处理。
        /// </summary>
        HitAndContinue = 4,

        /// <summary>
        /// 接受可用于伤害判定的接触；冷却和去重通过后，在接触点退出，不调用命中策略。
        /// </summary>
        HitAndStop = 5,
    }

    /// <summary>
    /// 提供候选碰撞的二值过滤；若实例还实现碰撞响应解析接口，投射物世界优先使用详细响应。
    /// </summary>
    public interface IProjectileHitFilter
    {
        /// <summary>
        /// 根据所属方、碰撞体标识和当前帧判断是否通过过滤；通过不代表最终一定记录命中。
        /// </summary>
        bool ShouldHit(int ownerId, ColliderId collider, int frame);
    }

    /// <summary>
    /// 通过注册键提供当前世界可用的过滤器；快照不直接序列化过滤器对象及其持有的服务引用。
    /// </summary>
    public interface IProjectileHitFilterResolver
    {
        /// <summary>
        /// 从正注册键解析过滤器；仍需解析但得不到实例时，调用方会拒绝此次生成或恢复。
        /// </summary>
        IProjectileHitFilter Resolve(int key);
    }

    /// <summary>
    /// 可选的过滤器值状态导出接口，不得序列化服务、世界或其他运行时对象引用。
    /// </summary>
    public interface IProjectileHitFilterSnapshotSource
    {
        /// <summary>
        /// 捕获恢复过滤器所需的值数据；返回空引用或空数组时不携带专用快照。
        /// </summary>
        byte[] CaptureSnapshot();
    }

    /// <summary>
    /// 扩展按键解析能力，支持从非空的过滤器值载荷恢复实例。
    /// </summary>
    public interface IProjectileHitFilterSnapshotResolver : IProjectileHitFilterResolver
    {
        /// <summary>
        /// 从专用快照恢复当前世界可用的过滤器；返回空引用会使恢复失败。
        /// </summary>
        IProjectileHitFilter ResolveSnapshot(byte[] snapshot);
    }

    /// <summary>
    /// 可由命中过滤器额外实现，细分忽略、拦截及需要记录命中的接触行为。
    /// </summary>
    public interface IProjectileCollisionResponseResolver
    {
        /// <summary>
        /// 返回所属方在指定帧对候选碰撞体的响应；该结果替代二值过滤，不替代后续冷却和去重规则。
        /// </summary>
        ProjectileCollisionResponse ResolveCollision(int ownerId, ColliderId collider, int frame);
    }
}
