using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Systems;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// dash Action 的强类型参数。
    /// </summary>
    [GenerateMobaPlanActionSchema(TriggeringConstants.Actions.Dash, FactoryMethod = "CreateArgs", AdditionalValidation = true,
        AuthoringDisplayName = "冲刺", AuthoringCategory = "Action/Motion", AuthoringDisplayAfter = DashSchema.HitTriggerPlanIdName,
        AuthoringDisplayFields = new[] { DashSchema.CollisionSelectionName, DashSchema.StopOnCollisionName,
            DashSchema.MotionGroupIdName, DashSchema.MoveToAimPositionName, DashSchema.PassThroughWallsName })]
    public readonly struct DashArgs
    {
        /// <summary>
        /// 冲刺速度，单位为距离/秒。
        /// </summary>
        public readonly float Speed;

        /// <summary>
        /// 冲刺持续时间，单位毫秒。
        /// </summary>
        public readonly float DurationMs;

        /// <summary>
        /// 冲刺方向模式：0=朝技能瞄准方向，1=朝目标方向，2=保持当前朝向。
        /// </summary>
        public readonly int DirectionMode;

        /// <summary>
        /// 是否按技能选点计算水平位移，移动到 AimPosition 的平面投影。
        /// </summary>
        public readonly bool MoveToAimPosition;

        /// <summary>
        /// 优先级；高优先级会打断低优先级运动。
        /// </summary>
        public readonly int Priority;

        /// <summary>
        /// 是否应用到释放者，默认 caster。
        /// </summary>
        public readonly bool ApplyToCaster;

        /// <summary>
        /// 冲刺碰撞到角色后执行的触发计划 ID。
        /// </summary>
        public readonly int HitTriggerPlanId;

        /// <summary>
        /// 位移组 ID；0 表示使用行为默认组。
        /// </summary>
        public readonly int MotionGroupId;

        public readonly MobaMotionContinuousSettings Continuous;

        /// <summary>是否可穿墙：true 时行进忽略墙体，但终点落障碍物内会沿方向投影到边界。</summary>
        public readonly bool PassThroughWalls;
        public readonly int CollisionSelection;
        public readonly bool StopOnCollision;

        public DashArgs(float speed, float durationMs, int directionMode = 0, int priority = 10, bool applyToCaster = true, int hitTriggerPlanId = 0, int motionGroupId = 0, bool moveToAimPosition = false, MobaMotionContinuousSettings continuous = default, bool passThroughWalls = false, int collisionSelection = 0, bool stopOnCollision = false)
        {
            Speed = speed;
            DurationMs = durationMs;
            DirectionMode = directionMode;
            MoveToAimPosition = moveToAimPosition;
            Priority = priority;
            ApplyToCaster = applyToCaster;
            HitTriggerPlanId = hitTriggerPlanId;
            MotionGroupId = motionGroupId;
            Continuous = continuous;
            PassThroughWalls = passThroughWalls;
            if (collisionSelection < 0 || collisionSelection > 1) throw new System.ArgumentOutOfRangeException(nameof(collisionSelection));
            CollisionSelection = collisionSelection;
            StopOnCollision = stopOnCollision;
        }

        public static DashArgs Default => new DashArgs(0f, 0f, 0, 10, true, 0, 0, false, MobaMotionContinuousSettings.Empty, false);
    }
}
