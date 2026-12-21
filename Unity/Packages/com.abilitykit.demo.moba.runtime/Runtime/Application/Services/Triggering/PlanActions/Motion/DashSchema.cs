using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 声明冲刺参数的构造和碰撞选择校验；普通字段由生成器解析。
    /// </summary>
    public sealed partial class DashSchema
    {
        internal const string HitTriggerPlanIdName = "hit_trigger_plan_id";
        internal const string CollisionSelectionName = "collision_selection";
        internal const string StopOnCollisionName = "stop_on_collision";
        internal const string MotionGroupIdName = "motion_group_id";
        internal const string MoveToAimPositionName = "move_to_aim_position";
        internal const string PassThroughWallsName = "pass_through_walls";

        private static DashArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "speed")] float speed,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "duration_ms", "duration", "durationms")] float durationMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "direction_mode", "directionmode", "dir_mode")] int directionMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 10, false, "priority")] int priority,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "apply_to_caster", "applytocaster")] bool applyToCaster,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, HitTriggerPlanIdName, "hitTriggerPlanId", "hit_trigger_id", "hitTriggerId")] int hitTriggerPlanId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, MotionGroupIdName, "motiongroupid", "motion_group", "motiongroup", "group_id", "groupid")] int motionGroupId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 0, false, MoveToAimPositionName, "movetoaimposition", "to_aim_position", "toaimposition")] bool moveToAimPosition,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, "continuous", ReaderType = typeof(MobaMotionContinuousSchemaReader), ReaderMethod = nameof(MobaMotionContinuousSchemaReader.Read))]
            MobaMotionContinuousSettings continuous,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 0, false, PassThroughWallsName, "passthroughwalls", "pass_walls", "passwalls")] bool passThroughWalls,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, CollisionSelectionName)] int collisionSelection,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 0, false, StopOnCollisionName)] bool stopOnCollision)
            => new DashArgs(speed, durationMs, directionMode, priority, applyToCaster, hitTriggerPlanId, motionGroupId,
                moveToAimPosition, continuous, passThroughWalls, collisionSelection, stopOnCollision);

        private bool TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            foreach (var pair in args)
                if (pair.Key == CollisionSelectionName && (pair.Value.Kind != ActionArgKind.NumericValue || pair.Value.Ref.Kind != ENumericValueRefKind.Const ||
                    pair.Value.Ref.ConstValue != 0 && pair.Value.Ref.ConstValue != 1))
                { error = "collision_selection must be 0 (default) or 1 (living enemies)"; return false; }
            error = null;
            return true;
        }
    }
}
