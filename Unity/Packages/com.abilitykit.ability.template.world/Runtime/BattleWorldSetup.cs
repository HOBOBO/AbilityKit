#nullable enable
using System;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.Template.World
{
    /// <summary>
    /// 受管战斗的内容与可选开局装配。定义可共享，可变的每局状态应由本局服务持有。
    /// </summary>
    public sealed class BattleWorldSetup
    {
        /// <summary>
        /// 指定定义和开局回调；回调可以创建单位和读取本局服务，不负责推进或释放战斗。
        /// </summary>
        public BattleWorldSetup(BattleWorldDefinition definition, Action<BattleWorld, IWorldResolver>? initialize = null)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            Initialize = initialize;
        }

        /// <summary>
        /// 本局采用的战斗内容定义。
        /// </summary>
        public BattleWorldDefinition Definition { get; }

        /// <summary>
        /// 一次逻辑步对应的固定时间增量，单位为秒。
        /// </summary>
        public float FixedDeltaTime => 1f / Definition.TicksPerSecond;

        internal Action<BattleWorld, IWorldResolver>? Initialize { get; }

        /// <summary>
        /// 为已注册的世界类型生成独立的创建选项，可用其 ServiceBuilder 和 Modules 配置本局服务。
        /// </summary>
        public WorldCreateOptions CreateOptions(WorldId id, string worldType)
        {
            if (string.IsNullOrEmpty(id.Value)) throw new ArgumentException("WorldId is required.", nameof(id));
            if (string.IsNullOrEmpty(worldType)) throw new ArgumentException("World type is required.", nameof(worldType));
            var options = new WorldCreateOptions(id, worldType) { ServiceBuilder = new WorldContainerBuilder() };
            options.Extensions.Add(typeof(BattleWorldSetup), this);
            return options;
        }
    }
}
