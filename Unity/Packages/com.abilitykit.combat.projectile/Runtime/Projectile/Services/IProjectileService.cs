using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Services;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 可选的区域生成预检端口，供调用方在创建业务状态前检查绑定的碰撞世界。
    /// </summary>
    public interface IAreaSpawnPreflight
    {
        /// <summary>
        /// 检查指定形状和扫掠组合能否由服务生成，不创建区域、不分配标识或产生通知。
        /// 返回假时提供拒绝原因；返回真仅代表碰撞能力符合要求。
        /// </summary>
        bool TryValidateAreaSpawn(OverlapShapeKind shapeKind, bool boundarySweep, out string rejection);
    }

    /// <summary>
    /// 可选的扩展装配预检端口，不分配区域标识或产生通知。
    /// </summary>
    public interface IAreaSweepSpawnPreflight
    {
        /// <summary>
        /// 检查实际世界是否能解析配置及查询形状。
        /// </summary>
        bool TryValidateAreaSweep(AreaSweepDefinition definition, in OverlapShapeQuery shape, out string rejection);
    }

    /// <summary>
    /// 提供弹体在出程终点暂停时产生的到达通知；到达不等同于退出。
    /// </summary>
    public interface IProjectileArrivalEventSource
    {
        /// <summary>
        /// 将待处理的到达通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        void DrainArrivalEvents(List<ProjectileArrivalEvent> results);
    }

    /// <summary>
    /// 聚合投射物和区域的服务端口。新接入优先依赖调用方实际需要的端口。
    /// </summary>
    public interface IProjectileService : IProjectileGameplay, IProjectileNotifications, IProjectileFrameDriver, IProjectileRollbackState
    {
    }

    /// <summary>
    /// 提供弹体、发射调度和区域的玩法命令及实时查询，不负责推进或恢复世界。
    /// </summary>
    public interface IProjectileGameplay : IService
    {
        /// <summary>
        /// 当前仍由投射物世界持有的活动弹体数量，包含暂停中的弹体。
        /// </summary>
        int ActiveCount { get; }

        /// <summary>
        /// 立即创建弹体并排入出生通知。
        /// </summary>
        ProjectileId Spawn(in ProjectileSpawnParams p);

        /// <summary>
        /// 立即移除弹体，不排入退出通知。
        /// </summary>
        bool Despawn(ProjectileId id);

        /// <summary>
        /// 移除弹体并按指定帧和原因排入退出通知。
        /// </summary>
        bool Despawn(ProjectileId id, int frame, ProjectileExitReason reason);

        /// <summary>
        /// 查询仍存活的弹体状态，不消费通知或改变模拟状态。
        /// </summary>
        bool TryGetRuntimeState(ProjectileId id, out ProjectileRuntimeState state);

        /// <summary>
        /// 设置仍存活的弹体位置，不额外推进模拟。
        /// </summary>
        bool TrySetPosition(ProjectileId id, in AbilityKit.Core.Mathematics.Vec3 position);

        /// <summary>
        /// 解除弹体暂停，由下一个正常步进继续模拟；不存在或已记录出程到达帧时返回假。
        /// </summary>
        bool ResumeSimulation(ProjectileId id);

        /// <summary>
        /// 注册按固定模式发射的未来任务，由正常步进执行。
        /// </summary>
        ProjectileScheduleId ScheduleEmit(IProjectileSpawnPattern pattern, in ProjectileSpawnParams baseSpawn, in ProjectileScheduleParams schedule);

        /// <summary>
        /// 注册未来任务，由提供器在发射时确定模式。
        /// </summary>
        ProjectileScheduleId ScheduleEmit(IProjectileSpawnPatternProvider patternProvider, in ProjectileSpawnParams baseSpawn, in ProjectileScheduleParams schedule);

        /// <summary>
        /// 查询发射任务是否仍有尚未结束的调度。
        /// </summary>
        bool HasSchedule(ProjectileScheduleId id);

        /// <summary>
        /// 取消未来的发射，不移除任务已经发出的弹体。
        /// </summary>
        bool CancelSchedule(ProjectileScheduleId id);

        /// <summary>
        /// 创建区域并排入出生通知；空间检测由正常步进执行。
        /// </summary>
        /// <exception cref="System.InvalidOperationException">绑定的碰撞世界不支持所需的形状查询或跨帧扫掠。</exception>
        AreaId SpawnArea(in AreaSpawnParams p, int frame);

        /// <summary>
        /// 按玩法路径移除区域并排入到期通知，不用于静默清理。
        /// </summary>
        bool DespawnArea(AreaId id, int frame);

        /// <summary>
        /// 检查区域是否仍可接受进入；仅在配置为首次进入即消费时标记已消费，不检查目标身份。
        /// </summary>
        bool TryConsumeAreaEnter(AreaId id);

        /// <summary>
        /// 校验目标身份和区域进入资格；有分组时记录目标占用，按配置决定是否标记已消费。
        /// </summary>
        bool TryAcceptAreaEnter(AreaId id, int targetActorId);
    }

    /// <summary>
    /// 读取当前待处理的分类通知。每类通知由单个消费者取走后再分发，读取不驱动模拟。
    /// </summary>
    public interface IProjectileNotifications : IService
    {
        /// <summary>
        /// 追加弹体出生通知并清空队列；传入空引用时不消费。
        /// </summary>
        void DrainSpawnEvents(List<ProjectileSpawnEvent> results);

        /// <summary>
        /// 追加弹体命中通知并清空队列；传入空引用时不消费。
        /// </summary>
        void DrainHitEvents(List<ProjectileHitEvent> results);

        /// <summary>
        /// 追加弹体退出通知并清空队列；传入空引用时不消费。
        /// </summary>
        void DrainExitEvents(List<ProjectileExitEvent> results);

        /// <summary>
        /// 追加弹体步进通知并清空队列；传入空引用时不消费。
        /// </summary>
        void DrainTickEvents(List<ProjectileTickEvent> results);

        /// <summary>
        /// 追加弹体出生通知，不消费源队列。
        /// </summary>
        void PeekSpawnEvents(List<ProjectileSpawnEvent> results);

        /// <summary>
        /// 追加弹体命中通知，不消费源队列。
        /// </summary>
        void PeekHitEvents(List<ProjectileHitEvent> results);

        /// <summary>
        /// 追加弹体退出通知，不消费源队列。
        /// </summary>
        void PeekExitEvents(List<ProjectileExitEvent> results);

        /// <summary>
        /// 追加弹体步进通知，不消费源队列。
        /// </summary>
        void PeekTickEvents(List<ProjectileTickEvent> results);

        /// <summary>
        /// 追加区域出生通知并清空队列；传入空引用时不消费。
        /// </summary>
        void DrainAreaSpawnEvents(List<AreaSpawnEvent> results);

        /// <summary>
        /// 追加区域进入通知并清空队列；传入空引用时不消费。
        /// </summary>
        void DrainAreaEnterEvents(List<AreaEnterEvent> results);

        /// <summary>
        /// 追加区域停留通知并清空队列；传入空引用时不消费。
        /// </summary>
        void DrainAreaStayEvents(List<AreaStayEvent> results);

        /// <summary>
        /// 追加区域离开通知并清空队列；传入空引用时不消费。
        /// </summary>
        void DrainAreaExitEvents(List<AreaExitEvent> results);

        /// <summary>
        /// 追加区域到期通知并清空队列；传入空引用时不消费。
        /// </summary>
        void DrainAreaExpireEvents(List<AreaExpireEvent> results);
    }

    /// <summary>
    /// 宿主的投射物帧驱动端口，不选择时钟或同步模式。
    /// </summary>
    public interface IProjectileFrameDriver : IService
    {
        /// <summary>
        /// 按调度、区域、弹体的顺序执行一次步进；宿主只能为同一模拟步调用一次。
        /// </summary>
        void Tick(int frame, float fixedDeltaSeconds);
    }

    /// <summary>
    /// 帧回滚使用的完整服务状态端口，不用于状态同步的实体局部恢复。
    /// </summary>
    public interface IProjectileRollbackState : IService
    {
        /// <summary>
        /// 导出指定帧的弹体、区域和未来发射任务状态，不包含通知队列。
        /// </summary>
        byte[] ExportRollback(FrameIndex frame);

        /// <summary>
        /// 静默导入完整帧状态，不重播通知；默认实现的准备失败不会修改服务状态，不提供跨 Provider 事务。
        /// </summary>
        void ImportRollback(FrameIndex frame, byte[] payload);
    }

    /// <summary>
    /// 提供区域恢复所需的存活检查与失败生成的静默补偿，不代替玩法移除入口。
    /// </summary>
    public interface IAreaRollbackService : IService
    {
        /// <summary>
        /// 查询指定区域是否仍在活动列表中；已消费进入资格的区域仍可能存在。
        /// </summary>
        bool IsAreaActive(AreaId id);

        /// <summary>
        /// 静默撤销仍存在的区域及其尚未消费的出生通知；不产生到期通知，找不到时返回假。
        /// </summary>
        bool CancelArea(AreaId id);
    }
}
