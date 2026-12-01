namespace AbilityKit.Demo.Moba.Components
{
    public sealed class ActiveSkillRuntime
    {
        /// <summary>
        /// 真实输入槽号。旧装配未指定时由数组位置解析。
        /// </summary>
        public int Slot;

        /// <summary>
        /// 角色装配标记的普攻槽，不随附加技能数量变化。
        /// </summary>
        public bool IsBasicAttack;

        public int SkillId;
        public int Level;
        public int CooldownDurationMs;
        public long CooldownEndTimeMs;
        public int MaxCharges;
        public int CurrentCharges;
        public int ChargeRecoveryMs;
        public long NextChargeRecoveryTimeMs;
        public int CooldownGroupId;
        public bool ChargesConfigured;
        public bool IgnoreGlobalCooldown;
    }

    public static class SkillRuntimeSlots
    {
        /// <summary>
        /// 读取紧凑数组中的真实槽号；兼容只提供连续位置的旧装配。
        /// </summary>
        public static int ResolveSlot(this ActiveSkillRuntime skill, int index) => skill.Slot > 0 ? skill.Slot : index + 1;

        /// <summary>
        /// 按稳定槽号查找运行实例，不访问预留空槽。
        /// </summary>
        public static ActiveSkillRuntime Find(ActiveSkillRuntime[] skills, int slot)
        {
            if (skills == null || slot <= 0) return null;
            if (slot <= skills.Length && skills[slot - 1] is { } positional && positional.ResolveSlot(slot - 1) == slot)
                return positional;
            for (var index = 0; index < skills.Length; index++)
                if (skills[index] is { } skill && skill.ResolveSlot(index) == slot) return skill;
            return null;
        }

        /// <summary>
        /// 读取显式普攻槽；旧装配仍使用末尾的连续槽号。
        /// </summary>
        public static int ResolveBasicAttackSlot(ActiveSkillRuntime[] skills)
        {
            if (skills == null || skills.Length == 0) return 0;
            for (var index = 0; index < skills.Length; index++)
                if (skills[index] is { IsBasicAttack: true } skill) return skill.ResolveSlot(index);
            return skills.Length;
        }
    }

    public sealed class PassiveSkillRuntime
    {
        public int PassiveSkillId;
        public int Level;
        public int CooldownDurationMs;
        public long CooldownEndTimeMs;
    }
}
