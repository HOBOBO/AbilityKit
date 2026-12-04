using System;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Deterministic;
using AbilityKit.Protocol.Moba;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 示例与正式 GM 输入共用的角色操作。仅负责领域写入，不选择时钟、提交路线或恢复策略。
    /// 初始布置保持夹具赋值语义；运行中请求另有存活、上限与运动资格校验。
    /// </summary>
    public static class MobaGmActorOperations
    {
        /// <summary>
        /// 解析已有布置字段；资源当前值与基础属性分开处理。
        /// </summary>
        public static bool TryResolveAttribute(string property, out BattleAttributeType attribute)
        {
            attribute = BattleAttributeType.None;
            if (string.Equals(property, "hp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(property, "mana", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(property, "rage", StringComparison.OrdinalIgnoreCase)) return true;
            return !string.IsNullOrEmpty(property) &&
                Enum.TryParse(property.Replace('.', '_').Replace('-', '_'), true, out attribute) &&
                attribute != BattleAttributeType.None && Enum.IsDefined(typeof(BattleAttributeType), attribute);
        }

        /// <summary>
        /// 设置初始属性。仅供明确的布置阶段；不冒充运行中伤害、治疗或复活。
        /// </summary>
        public static void SetInitialAttribute(global::ActorEntity actor, string property, float value)
        {
            if (actor == null || !Finite(value) || !TryResolveAttribute(property, out var attribute))
                throw new InvalidOperationException("Invalid initial actor attribute: " + property);
            var attrs = new MobaAttrs(actor);
            switch (property.ToLowerInvariant())
            {
                case "hp": attrs.Hp = value; break;
                case "mana": attrs.Mana = value; break;
                case "rage": attrs.Rage = value; break;
                default: attrs.SetBase(attribute, value); break;
            }
        }

        /// <summary>
        /// 初始布置位置；调用方负责在首个检查点之前应用。
        /// </summary>
        public static void SetInitialPosition(global::ActorEntity actor, Vec3 position)
        {
            if (actor == null || !Finite(position.X) || !Finite(position.Y) || !Finite(position.Z))
                throw new InvalidOperationException("Invalid initial actor position.");
            var pose = actor.hasTransform ? actor.transform.Value : Transform3.Identity;
            actor.ReplaceTransform(new Transform3(position, pose.Rotation, pose.Scale));
        }

        /// <summary>
        /// 使用正式技能等级表设置初始等级，不发布升级事件。
        /// </summary>
        public static void SetInitialSkillLevel(MobaConfigDatabase configs, global::ActorEntity actor, int slot, int level)
        {
            var skill = actor != null && actor.hasSkillLoadout ? SkillRuntimeSlots.Find(actor.skillLoadout.ActiveSkills, slot) : null;
            if (skill == null || skill.SkillId <= 0 || level <= 0)
                throw new InvalidOperationException("Initial skill slot or level is invalid.");
            if (!ResolvedSkillCastConfiguration.TryResolve(configs, skill.SkillId, level, out var resolved, out var error))
                throw new InvalidOperationException("Initial skill level is invalid: " + error);
            if (level != 1 && !resolved.HasLevelConfiguration)
                throw new InvalidOperationException("A skill without level configuration only supports level one.");
            skill.Level = level;
        }

        /// <summary>
        /// 在正式输入阶段设置存活受控角色位置。保留普通移动，拒绝尚未支持的 Brain 或技能位移组合。
        /// 不取消运动、不补物理、不直接发送表现或快照事件。
        /// </summary>
        public static bool TrySetPosition(global::ActorEntity actor, Vec3 position, out string error)
        {
            error = "GM position requires a living actor with transform and supported motion.";
            if (!Alive(actor) || !actor.hasTransform || actor.hasActorBrain ||
                !Finite(position.X) || !Finite(position.Y) || !Finite(position.Z)) return false;
            if (actor.hasMotion && actor.motion.Pipeline != null)
                foreach (var source in actor.motion.Pipeline.CaptureSourceOrder())
                    if (!(source is LocomotionMotionSource)) return false;
            SetInitialPosition(actor, position);
            error = null;
            return true;
        }

        /// <summary>
        /// 设置已有当前资源，在写入前检查实时上限。生命只能在存活区间设置，不产生 HealthCommitted。
        /// </summary>
        public static bool TrySetResource(global::ActorEntity actor, MobaGmResource resource, long rawValue, out string error)
        {
            error = "GM resource requires a living actor, an existing resource, and a value within its current maximum.";
            if (!Alive(actor) || !TryResourceType(resource, out var type) || rawValue < 0 ||
                type == ResourceType.Hp && rawValue == 0 || !actor.hasAttributeGroup || actor.attributeGroup.Group == null ||
                !actor.resourceContainer.Value.Map.TryGetValue(type, out var state) || state == null) return false;
            var max = state.LastMax;
            if (state.MaxAttribute.IsValid)
            {
                var evaluated = actor.attributeGroup.Group.GetValue(state.MaxAttribute);
                if (!Finite(evaluated) || evaluated < 0 || evaluated >= int.MaxValue) return false;
                max = MobaResourceFixedConvert.ToFixed(evaluated);
            }
            var value = Fixed64.FromRaw(rawValue);
            if (max < Fixed64.Zero || value > max) return false;
            var before = state.Current;
            state.Current = value;
            try { MobaResourceAttributeContextProjector.Refresh(actor); }
            catch { state.Current = before; throw; }
            error = null;
            return true;
        }

        private static bool Alive(global::ActorEntity actor) => actor != null && actor.isEnabled && !actor.hasActorDespawnRequest &&
            actor.hasResourceContainer && actor.resourceContainer.Value?.Map != null &&
            actor.resourceContainer.Value.Map.TryGetValue(ResourceType.Hp, out var hp) && hp != null && hp.Current > Fixed64.Zero;

        private static bool TryResourceType(MobaGmResource resource, out ResourceType type)
        {
            type = resource == MobaGmResource.Hp ? ResourceType.Hp : resource == MobaGmResource.Mana ? ResourceType.Mana :
                resource == MobaGmResource.Rage ? ResourceType.Rage : ResourceType.None;
            return type != ResourceType.None;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
