namespace AbilityKit.Ability.Share.Effect
{
    /// <summary>
    /// 区域触发接入使用的事件名称及约定参数键；本类型不执行区域查询，也不负责发布事件。
    /// </summary>
    public static class AreaTriggering
    {
        /// <summary>
        /// 区域生命周期和重叠阶段的事件名称，具体绑定与发布时机由宿主接入决定。
        /// </summary>
        public static class Events
        {
            /// <summary>
            /// 区域生成阶段的事件名称。
            /// </summary>
            public const string Spawn = "area.spawn";
            /// <summary>
            /// 目标进入区域时使用的事件名称；是否计入由区域运行时与宿主规则决定。
            /// </summary>
            public const string Enter = "area.enter";
            /// <summary>
            /// 目标保持在区域内时使用的事件名称，不规定通知间隔。
            /// </summary>
            public const string Stay = "area.stay";
            /// <summary>
            /// 目标离开区域时使用的事件名称，不等同于区域实例结束。
            /// </summary>
            public const string Exit = "area.exit";
            /// <summary>
            /// 区域生命周期到期时使用的事件名称。
            /// </summary>
            public const string Expire = "area.expire";
        }

        /// <summary>
        /// 供按名称传递参数的接入方使用；声明这些键并不意味着每个事件都填充所有参数。
        /// </summary>
        public static class Args
        {
            /// <summary>
            /// 区域实例标识对应的参数键。
            /// </summary>
            public const string AreaId = "area.id";
            /// <summary>
            /// 区域所属方标识对应的参数键。
            /// </summary>
            public const string OwnerId = "area.ownerId";
            /// <summary>
            /// 区域事件帧号对应的参数键。
            /// </summary>
            public const string Frame = "area.frame";

            /// <summary>
            /// 区域中心位置对应的参数键，不单独描述形状和锚定规则。
            /// </summary>
            public const string Center = "area.center";
            /// <summary>
            /// 区域半径对应的参数键，不能单独表示非圆形区域轮廓。
            /// </summary>
            public const string Radius = "area.radius";

            /// <summary>
            /// 与重叠通知关联的碰撞体参数键，不代表角色标识。
            /// </summary>
            public const string Collider = "area.collider";
        }
    }
}
