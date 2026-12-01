#nullable enable

using System.Collections.Generic;

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 描述交给载体布置的障碍。
    /// </summary>
    public sealed class TestObstacle
    {
        /// <summary>
        /// 场景内的障碍标识，按忽略大小写校验唯一性。
        /// </summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>
        /// 由载体解释的形状标识。
        /// </summary>
        public string Shape { get; init; } = "box";

        /// <summary>
        /// 场景坐标中的位置。
        /// </summary>
        public TestVector3 Position { get; init; }

        /// <summary>
        /// 场景坐标中的尺寸；各轴不得为负。
        /// </summary>
        public TestVector3 Size { get; init; } = new(1, 1, 1);

        /// <summary>
        /// 由载体解析的碰撞配置标识。
        /// </summary>
        public string CollisionProfileId { get; init; } = "default";
        /// <summary>
        /// 交给载体解释的障碍参数。
        /// </summary>
        public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();
    }
}
