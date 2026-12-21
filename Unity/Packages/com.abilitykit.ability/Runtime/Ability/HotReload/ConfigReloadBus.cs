using System;

namespace AbilityKit.Ability.HotReload
{
    /// <summary>
    /// 宿主热更新结果总线，与配置数据库使用的同名总线独立。
    /// </summary>
    public static class ConfigReloadBus
    {
        /// <summary>
        /// 宿主在当前发布线程通知订阅方的热更新结果事件。
        /// </summary>
        public static event Action<ConfigReloadResult> Reloaded;

        /// <summary>
        /// 将结果同步交给当前订阅方；不会执行重载，也不隔离订阅方异常。
        /// </summary>
        public static void Publish(ConfigReloadResult result)
        {
            var handler = Reloaded;
            handler?.Invoke(result);
        }
    }
}
