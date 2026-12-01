using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Battle.SkillLibrary
{
    /// <summary>
    /// 展示如何使用只读分类数据建立并更新索引。
    /// </summary>
    public static class SkillLibraryExample
    {
        /// <summary>
        /// 示例技能主键。
        /// </summary>
        private enum ExampleSkillId
        {
            Fireball = 1,
            Heal = 2,
            Dash = 3
        }

        /// <summary>
        /// 示例技能的学派分类。
        /// </summary>
        private enum ExampleSkillSchool
        {
            None = 0,
            Fire = 1,
            Holy = 2,
            Movement = 3
        }

        /// <summary>
        /// 示例数据；登记后应按只读对象使用。
        /// </summary>
        private sealed class ExampleSkillData
        {
            public ExampleSkillSchool School;
            public int CooldownMs;
            public int[] Tags = Array.Empty<int>();
        }

        /// <summary>
        /// 在独立技能库中演示索引查询与数据替换，不依赖宿主装配。
        /// </summary>
        public static void Run()
        {
            var lib = new SkillLibrary<ExampleSkillId, ExampleSkillData>();

            var bySchool = lib.CreateDerivedKeyedIndex<ExampleSkillSchool>(d => d.School);
            var byTag = lib.CreateDerivedMultiKeyIndex<int>(d => d.Tags);

            lib.Add(ExampleSkillId.Fireball, new ExampleSkillData { School = ExampleSkillSchool.Fire, CooldownMs = 8000, Tags = new[] { 1, 10 } });
            lib.Add(ExampleSkillId.Heal, new ExampleSkillData { School = ExampleSkillSchool.Holy, CooldownMs = 12000, Tags = new[] { 2, 20 } });
            lib.Add(ExampleSkillId.Dash, new ExampleSkillData { School = ExampleSkillSchool.Movement, CooldownMs = 4000, Tags = new[] { 3, 30 } });

            IReadOnlyCollection<ExampleSkillId> fireSkills = bySchool.Get(ExampleSkillSchool.Fire);
            IReadOnlyCollection<ExampleSkillId> tag10Skills = byTag.Get(10);

            _ = fireSkills;
            _ = tag10Skills;

            lib.Update(ExampleSkillId.Dash,
                new ExampleSkillData { School = ExampleSkillSchool.Movement, CooldownMs = 3500, Tags = new[] { 3, 31 } },
                new SkillUpdate(1, null));
        }
    }
}
