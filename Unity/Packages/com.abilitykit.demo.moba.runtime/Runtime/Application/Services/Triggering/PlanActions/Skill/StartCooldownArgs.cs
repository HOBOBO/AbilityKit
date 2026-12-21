namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema("start_cooldown", AuthoringDisplayName = "开始冷却", AuthoringCategory = "Action/Skill",
        FactoryMethod = "CreateArgs", FactoryUsesParseContext = true)]
    public readonly struct StartCooldownArgs
    {
        public readonly int SkillId;
        public readonly int SkillSlot;
        public readonly int CooldownMs;

        public StartCooldownArgs(int skillId, int skillSlot, int cooldownMs)
        {
            SkillId = skillId;
            SkillSlot = skillSlot;
            CooldownMs = cooldownMs;
        }

        public static StartCooldownArgs Default => new StartCooldownArgs(0, 0, 0);
    }
}
