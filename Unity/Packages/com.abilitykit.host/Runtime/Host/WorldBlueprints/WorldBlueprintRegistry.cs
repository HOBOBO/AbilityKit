using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.WorldBlueprints
{
    /// <summary>
    /// 按区分大小写的序号字符串匹配蓝图；登记和查询须由调用方协调。
    /// </summary>
    public sealed class WorldBlueprintRegistry : IWorldBlueprintRegistry
    {
        private readonly Dictionary<string, IWorldBlueprint> _map = new Dictionary<string, IWorldBlueprint>(StringComparer.Ordinal);

        /// <summary>
        /// 登记非空且具备类型键的蓝图，同键覆盖旧值，并返回当前注册表。
        /// </summary>
        public WorldBlueprintRegistry Register(IWorldBlueprint blueprint)
        {
            if (blueprint == null) throw new ArgumentNullException(nameof(blueprint));
            if (string.IsNullOrEmpty(blueprint.WorldType)) throw new ArgumentException("Blueprint.WorldType is required", nameof(blueprint));
            _map[blueprint.WorldType] = blueprint;
            return this;
        }

        /// <summary>
        /// 按精确类型键查找；空键或未命中时返回假及空蓝图。
        /// </summary>
        public bool TryGet(string worldType, out IWorldBlueprint blueprint)
        {
            if (string.IsNullOrEmpty(worldType))
            {
                blueprint = null;
                return false;
            }

            return _map.TryGetValue(worldType, out blueprint);
        }

        /// <summary>
        /// 匹配到蓝图时直接修改给定选项，无蓝图时不操作；配置异常直接传播。
        /// </summary>
        public void Configure(WorldCreateOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            if (TryGet(options.WorldType, out var blueprint) && blueprint != null)
            {
                blueprint.Configure(options);
            }
        }
    }
}
