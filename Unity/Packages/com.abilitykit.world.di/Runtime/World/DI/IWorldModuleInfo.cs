using System;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 声明参与世界模块规划时使用的排序、依赖及冲突信息。
    /// </summary>
    public interface IWorldModuleInfo
    {
        /// <summary>
        /// 模块的可选逻辑标识；规划器只对非空标识检查重复，模块类型另行检查。
        /// </summary>
        string Id { get; }
        /// <summary>
        /// 无依赖约束时的排序值，值小的模块先配置。
        /// </summary>
        int Order { get; }
        /// <summary>
        /// 本模块需要且必须先于本模块配置的模块类型。
        /// </summary>
        Type[] DependsOn { get; }
        /// <summary>
        /// 不可与本模块同时参与同一次装配的模块类型。
        /// </summary>
        Type[] ConflictsWith { get; }
    }
}
