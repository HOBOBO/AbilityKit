namespace AbilityKit.Ability.Share.Effect
{
    /// <summary>
    /// 投射物触发接入使用的事件名称和约定参数键；本类型不负责发射、碰撞判定或事件发布。
    /// </summary>
    public static class ProjectileTriggering
    {
        /// <summary>
        /// 投射物接入层用于绑定各阶段通知的事件名称；通知顺序由宿主派发链决定。
        /// </summary>
        public static class Events
        {
            /// <summary>
            /// 投射物分发已确认命中时使用的事件名称，不表示终止或格挡。
            /// </summary>
            public const string Hit = "projectile.hit";
            /// <summary>
            /// 投射物结束时使用的事件名称；具体原因由退出载荷提供。
            /// </summary>
            public const string Exit = "projectile.exit";
            /// <summary>
            /// 投射物周期通知的事件名称，不要求每个模拟帧都发布。
            /// </summary>
            public const string Tick = "projectile.tick";
            /// <summary>
            /// 投射物生成阶段的事件名称。
            /// </summary>
            public const string Spawn = "projectile.spawn";
        }

        /// <summary>
        /// 供按名称传递参数的接入方使用；实际提供的字段取决于阶段及宿主，不能视为强类型载荷定义。
        /// </summary>
        public static class Args
        {
            /// <summary>
            /// 投射物实例标识对应的参数键。
            /// </summary>
            public const string ProjectileId = "projectile.id";
            /// <summary>
            /// 投射物所属方标识对应的参数键。
            /// </summary>
            public const string OwnerId = "projectile.ownerId";
            /// <summary>
            /// 投射物模板标识对应的参数键，不是实例标识。
            /// </summary>
            public const string TemplateId = "projectile.templateId";
            /// <summary>
            /// 发射角色标识对应的参数键。
            /// </summary>
            public const string LauncherActorId = "projectile.launcherActorId";
            /// <summary>
            /// 发射链根角色标识对应的参数键，与直接发射角色区分。
            /// </summary>
            public const string RootActorId = "projectile.rootActorId";
            /// <summary>
            /// 投射物事件记录的帧号对应的参数键。
            /// </summary>
            public const string Frame = "projectile.frame";

            /// <summary>
            /// 本次命中的碰撞体参数键，不等同于角色标识。
            /// </summary>
            public const string HitCollider = "projectile.hit.collider";
            /// <summary>
            /// 本次命中距离对应的参数键，与弹体自出生以来的累计路程区分。
            /// </summary>
            public const string HitDistance = "projectile.hit.distance";
            /// <summary>
            /// 本次命中位置对应的参数键。
            /// </summary>
            public const string HitPoint = "projectile.hit.point";
            /// <summary>
            /// 本次命中法线对应的参数键。
            /// </summary>
            public const string HitNormal = "projectile.hit.normal";

            /// <summary>
            /// 命中计数对应的参数键，不是当前帧的命中事件数量。
            /// </summary>
            public const string HitCount = "projectile.hit.count";
            /// <summary>
            /// 按名称绑定时的命中衰减率参数键；此常量不计算或应用衰减。
            /// </summary>
            public const string HitDecayRate = "projectile.hit.decayRate";

            /// <summary>
            /// 投射物结束原因对应的参数键。
            /// </summary>
            public const string ExitReason = "projectile.exit.reason";
            /// <summary>
            /// 投射物退出位置对应的参数键。
            /// </summary>
            public const string ExitPosition = "projectile.exit.position";

            /// <summary>
            /// 周期通知时弹体位置对应的参数键。
            /// </summary>
            public const string TickPosition = "projectile.tick.position";
            /// <summary>
            /// 出生位置对应的参数键，不表示周期通知时的位置。
            /// </summary>
            public const string SpawnPosition = "projectile.spawn.position";
            /// <summary>
            /// 发射初始方向对应的参数键，不表示途中转向后的朝向。
            /// </summary>
            public const string SpawnDirection = "projectile.spawn.direction";
        }
    }
}
