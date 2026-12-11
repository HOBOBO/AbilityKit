using AbilityKit.Triggering.Eventing;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 以稳定名称生成黑板板和键使用的数值标识。
    /// </summary>
    public static class BlackboardIdMapper
    {
        /// <summary>
        /// 从板名称计算稳定板标识。
        /// </summary>
        public static int BoardId(string boardName)
        {
            return StableStringId.Get($"bb.board:{BlackboardNameUtil.Normalize(boardName)}");
        }

        /// <summary>
        /// 从键名称计算稳定键标识。
        /// </summary>
        public static int KeyId(string keyName)
        {
            return StableStringId.Get($"bb.key:{BlackboardNameUtil.Normalize(keyName)}");
        }
    }
}
