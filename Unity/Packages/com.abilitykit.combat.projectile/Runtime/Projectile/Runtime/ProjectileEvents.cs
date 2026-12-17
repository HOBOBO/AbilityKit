using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 出程距离耗尽且响应为到点暂停时记录的到达事件；切换返程不产生此事件。
    /// </summary>
    public readonly struct ProjectileArrivalEvent
    {
        /// <summary>
        /// 到达目的地的投射物标识。
        /// </summary>
        public readonly ProjectileId Projectile;
        /// <summary>
        /// 依次保存所属方、模板、直接发射者、根发射者和到达帧。
        /// </summary>
        public readonly int OwnerId, TemplateId, LauncherActorId, RootActorId, Frame;
        /// <summary>
        /// 到达帧完成移动后的世界位置与运动方向。
        /// </summary>
        public readonly Vec3 Position, Direction;
        /// <summary>
        /// 构造到达事件，记录弹体暂停时的位置、方向与来源。
        /// </summary>
        public ProjectileArrivalEvent(ProjectileId projectile, int ownerId, int templateId, int launcherActorId,
            int rootActorId, int frame, in Vec3 position, in Vec3 direction)
        {
            Projectile = projectile; OwnerId = ownerId; TemplateId = templateId;
            LauncherActorId = launcherActorId; RootActorId = rootActorId; Frame = frame;
            Position = position; Direction = direction;
        }
    }

    /// <summary>
    /// 投射物服务记录的生成通知，提供出生参数中的位置、方向与来源信息。
    /// </summary>
    public readonly struct ProjectileSpawnEvent
    {
        /// <summary>
        /// 新生成的投射物标识。
        /// </summary>
        public readonly ProjectileId Projectile;
        /// <summary>
        /// 此次发射所属方的标识。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 此次发射使用的投射物模板标识。
        /// </summary>
        public readonly int TemplateId;
        /// <summary>
        /// 直接发射该投射物的角色标识。
        /// </summary>
        public readonly int LauncherActorId;
        /// <summary>
        /// 发射链根角色的标识。
        /// </summary>
        public readonly int RootActorId;
        /// <summary>
        /// 服务记录生成通知的帧；直接发射路径写入零。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 发射参数中的出生位置。
        /// </summary>
        public readonly Vec3 Position;
        /// <summary>
        /// 发射参数中的初始方向。
        /// </summary>
        public readonly Vec3 Direction;

        /// <summary>
        /// 构造生成通知，保留调用方传入的帧与初始姿态。
        /// </summary>
        public ProjectileSpawnEvent(ProjectileId projectile, int ownerId, int templateId, int launcherActorId, int rootActorId, int frame, in Vec3 position, in Vec3 direction)
        {
            Projectile = projectile;
            OwnerId = ownerId;
            TemplateId = templateId;
            LauncherActorId = launcherActorId;
            RootActorId = rootActorId;
            Frame = frame;
            Position = position;
            Direction = direction;
        }
    }

    /// <summary>
    /// 按帧间隔记录的位置通知；弹体暂停时仍可按期记录。
    /// </summary>
    public readonly struct ProjectileTickEvent
    {
        /// <summary>
        /// 产生周期通知的投射物标识。
        /// </summary>
        public readonly ProjectileId Projectile;
        /// <summary>
        /// 投射物所属方的标识。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 投射物使用的模板标识。
        /// </summary>
        public readonly int TemplateId;
        /// <summary>
        /// 直接发射该投射物的角色标识。
        /// </summary>
        public readonly int LauncherActorId;
        /// <summary>
        /// 发射链根角色的标识。
        /// </summary>
        public readonly int RootActorId;
        /// <summary>
        /// 本次周期通知实际记录的帧。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 通知时的世界位置，正常移动时取本帧扫掠后的落点。
        /// </summary>
        public readonly Vec3 Position;

        /// <summary>
        /// 构造指定帧的周期位置通知。
        /// </summary>
        public ProjectileTickEvent(ProjectileId projectile, int ownerId, int templateId, int launcherActorId, int rootActorId, int frame, in Vec3 position)
        {
            Projectile = projectile;
            OwnerId = ownerId;
            TemplateId = templateId;
            LauncherActorId = launcherActorId;
            RootActorId = rootActorId;
            Frame = frame;
            Position = position;
        }
    }

    /// <summary>
    /// 通过碰撞响应、过滤与去重后记录的命中通知，包含接触信息和飞行进度。
    /// </summary>
    public readonly struct ProjectileHitEvent
    {
        /// <summary>
        /// 产生此次命中的投射物标识。
        /// </summary>
        public readonly ProjectileId Projectile;
        /// <summary>
        /// 投射物所属方的标识。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 投射物使用的模板标识。
        /// </summary>
        public readonly int TemplateId;
        /// <summary>
        /// 直接发射该投射物的角色标识。
        /// </summary>
        public readonly int LauncherActorId;
        /// <summary>
        /// 发射链根角色的标识。
        /// </summary>
        public readonly int RootActorId;
        /// <summary>
        /// 此次接触的碰撞体标识，不等同于角色标识。
        /// </summary>
        public readonly ColliderId HitCollider;
        /// <summary>
        /// 碰撞查询返回的扫掠距离，不是从出生点累计的路程。
        /// </summary>
        public readonly float Distance;
        /// <summary>
        /// 投射物的出生位置，不随途中改向或移动而变更。
        /// </summary>
        public readonly Vec3 SpawnPosition;
        /// <summary>
        /// 接触点处估算的累计路程，包含此前累计值和本帧到该接触点的推进量。
        /// </summary>
        public readonly float DistanceTravelled;
        /// <summary>
        /// 命中帧减去出生帧，最小为零；不是有效移动帧计数。
        /// </summary>
        public readonly int ElapsedFrames;
        /// <summary>
        /// 投射物生成参数记录的出生帧。
        /// </summary>
        public readonly int SpawnFrame;
        /// <summary>
        /// 截至接触点估算的模拟秒数，含本帧内的估算时间。
        /// </summary>
        public readonly float ElapsedSeconds;
        /// <summary>
        /// 碰撞查询返回的世界接触点。
        /// </summary>
        public readonly Vec3 Point;
        /// <summary>
        /// 碰撞查询返回的接触法线。
        /// </summary>
        public readonly Vec3 Normal;
        /// <summary>
        /// 确认此次命中的模拟帧。
        /// </summary>
        public readonly int Frame;

        /// <summary>
        /// 本次命中计入后的累计确认命中数。
        /// </summary>
        public readonly int HitCount;

        /// <summary>
        /// 构造带接触信息的命中载荷，飞行进度由调用方提供。
        /// </summary>
        public ProjectileHitEvent(ProjectileId projectile, int ownerId, int templateId, int launcherActorId, int rootActorId, ColliderId hitCollider, float distance, in Vec3 point, in Vec3 normal, int frame, int hitCount, in Vec3 spawnPosition = default, float distanceTravelled = 0f, int elapsedFrames = 0, int spawnFrame = 0, float elapsedSeconds = 0f)
        {
            Projectile = projectile;
            OwnerId = ownerId;
            TemplateId = templateId;
            LauncherActorId = launcherActorId;
            RootActorId = rootActorId;
            HitCollider = hitCollider;
            Distance = distance;
            SpawnPosition = spawnPosition;
            DistanceTravelled = distanceTravelled;
            ElapsedFrames = elapsedFrames;
            SpawnFrame = spawnFrame;
            ElapsedSeconds = elapsedSeconds;
            Point = point;
            Normal = normal;
            Frame = frame;
            HitCount = hitCount;
        }
    }

    /// <summary>
    /// 投射物退出时的值快照，保留退出原因与退出位置。
    /// </summary>
    public readonly struct ProjectileExitEvent
    {
        /// <summary>
        /// 退出的投射物标识。
        /// </summary>
        public readonly ProjectileId Projectile;
        /// <summary>
        /// 投射物所属方的标识。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 投射物使用的模板标识。
        /// </summary>
        public readonly int TemplateId;
        /// <summary>
        /// 直接发射该投射物的角色标识。
        /// </summary>
        public readonly int LauncherActorId;
        /// <summary>
        /// 发射链根角色的标识。
        /// </summary>
        public readonly int RootActorId;
        /// <summary>
        /// 本次移除的原因。
        /// </summary>
        public readonly ProjectileExitReason Reason;
        /// <summary>
        /// 记录此次退出的帧。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 退出位置；因命中或拦截退出时可取碰撞接触点。
        /// </summary>
        public readonly Vec3 Position;

        /// <summary>
        /// 导致格挡退出的碰撞体；其他退出不携带格挡对象。
        /// </summary>
        public readonly ColliderId BlockerCollider;

        /// <summary>
        /// 构造退出通知，不执行移除操作。
        /// </summary>
        public ProjectileExitEvent(ProjectileId projectile, int ownerId, int templateId, int launcherActorId, int rootActorId, ProjectileExitReason reason, int frame, in Vec3 position)
            : this(projectile, ownerId, templateId, launcherActorId, rootActorId, reason, frame, position, default)
        {
        }

        /// <summary>
        /// 构造退出通知；仅格挡退出保留所提供的碰撞体。
        /// </summary>
        public ProjectileExitEvent(ProjectileId projectile, int ownerId, int templateId, int launcherActorId, int rootActorId,
            ProjectileExitReason reason, int frame, in Vec3 position, ColliderId blockerCollider)
        {
            Projectile = projectile;
            OwnerId = ownerId;
            TemplateId = templateId;
            LauncherActorId = launcherActorId;
            RootActorId = rootActorId;
            Reason = reason;
            Frame = frame;
            Position = position;
            BlockerCollider = reason == ProjectileExitReason.Blocked ? blockerCollider : default;
        }
    }
}
