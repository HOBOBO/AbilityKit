#nullable enable

using System;
using System.Collections.Generic;

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 描述场景中的角色及其装配参数；本包不创建运行时实体。
    /// </summary>
    public sealed class TestActor
    {
        /// <summary>
        /// 场景内的角色别名，按忽略大小写校验唯一性。
        /// </summary>
        public string Alias { get; init; } = string.Empty;

        /// <summary>
        /// 可选的玩家标识。
        /// </summary>
        public string? PlayerId { get; init; }

        /// <summary>
        /// 由载体解释的角色类别。
        /// </summary>
        public string Archetype { get; init; } = "unit";

        /// <summary>
        /// 可选的行为配置引用。
        /// </summary>
        public string? BehaviorProfileId { get; init; }

        /// <summary>
        /// 碰撞配置引用。
        /// </summary>
        public string CollisionProfileId { get; init; } = "default";
        /// <summary>
        /// 交给载体解释的角色装配参数。
        /// </summary>
        public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();

        /// <summary>
        /// 队伍编号，不得为负。
        /// </summary>
        public int TeamId { get; init; }

        /// <summary>
        /// 由项目解释的英雄配置编号。
        /// </summary>
        public int HeroId { get; init; }

        /// <summary>
        /// 由项目解释的属性模板编号。
        /// </summary>
        public int AttributeTemplateId { get; init; }

        /// <summary>
        /// 由项目解释的技能编号数组。
        /// </summary>
        public int[] SkillIds { get; init; } = Array.Empty<int>();

        /// <summary>
        /// 可选的初始位置。
        /// </summary>
        public TestVector3? Position { get; init; }

        /// <summary>
        /// 可选的初始朝向。
        /// </summary>
        public TestVector3? Facing { get; init; }
    }
}
