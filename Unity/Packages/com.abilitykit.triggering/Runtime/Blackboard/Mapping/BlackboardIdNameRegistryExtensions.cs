using System;
using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 将黑板名称及其派生标识登记到诊断名称表。
    /// </summary>
    public static class BlackboardIdNameRegistryExtensions
    {
        /// <summary>
        /// 登记板 ID 对应的可读名称，以便诊断反查。
        /// </summary>
        public static int RegisterBoard(this IIdNameRegistry registry, string boardName)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var normalized = BlackboardNameUtil.Normalize(boardName);
            var id = BlackboardIdMapper.BoardId(normalized);
            registry.RegisterBoard(id, normalized);
            return id;
        }

        /// <summary>
        /// 登记键 ID 对应的可读名称，以便诊断反查。
        /// </summary>
        public static int RegisterKey(this IIdNameRegistry registry, string keyName)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var normalized = BlackboardNameUtil.Normalize(keyName);
            var id = BlackboardIdMapper.KeyId(normalized);
            registry.RegisterKey(id, normalized);
            return id;
        }

        /// <summary>
        /// 登记板 ID 对应的可读名称，以便诊断反查。
        /// </summary>
        public static void RegisterBoard(this IIdNameRegistry registry, int boardId, string boardName)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var normalized = BlackboardNameUtil.Normalize(boardName);
            registry.RegisterBoard(boardId, normalized);
        }

        /// <summary>
        /// 登记键 ID 对应的可读名称，以便诊断反查。
        /// </summary>
        public static void RegisterKey(this IIdNameRegistry registry, int keyId, string keyName)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var normalized = BlackboardNameUtil.Normalize(keyName);
            registry.RegisterKey(keyId, normalized);
        }
    }
}
