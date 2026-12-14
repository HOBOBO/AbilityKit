using System;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.WorldBlueprints
{
    /// <summary>
    /// 按世界类型提供创建选项的装配过程；本身不负责创建或登记世界。
    /// </summary>
    public interface IWorldBlueprint
    {
        /// <summary>
        /// 用于查找此蓝图的世界类型键。
        /// </summary>
        string WorldType { get; }

        /// <summary>
        /// 就地配置传入的创建选项；异常及部分修改由创建方处理。
        /// </summary>
        void Configure(WorldCreateOptions options);
    }

    /// <summary>
    /// 把同步配置委托绑定到指定世界类型，作为可登记的世界蓝图。
    /// </summary>
    public sealed class DelegateWorldBlueprint : IWorldBlueprint
    {
        private readonly string _worldType;
        private readonly Action<WorldCreateOptions> _configure;

        /// <summary>
        /// 绑定非空类型键和非空配置委托，不执行该委托。
        /// </summary>
        public DelegateWorldBlueprint(string worldType, Action<WorldCreateOptions> configure)
        {
            if (string.IsNullOrEmpty(worldType)) throw new ArgumentException(nameof(worldType));
            _configure = configure ?? throw new ArgumentNullException(nameof(configure));
            _worldType = worldType;
        }

        /// <summary>
        /// 返回构造时绑定的类型键。
        /// </summary>
        public string WorldType => _worldType;

        /// <summary>
        /// 同步对非空选项执行原委托；异常直接传播，不撤销已经做出的修改。
        /// </summary>
        public void Configure(WorldCreateOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            _configure(options);
        }
    }
}
