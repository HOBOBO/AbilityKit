using System;
using System.Collections.Generic;
using System.Reflection;
using AbilityKit.Deterministic;

namespace AbilityKit.BehaviorTree.Serialization
{
    using AbilityKit.BehaviorTree.Definition;
    using AbilityKit.BehaviorTree.Execution;

    /// <summary>
    /// 行为树运行时定义与快照的 JSON 读写入口，不处理编辑器创作数据。
    /// </summary>
    public static class TreeJson
    {
        /// <summary>
        /// 将运行时定义写成缩进的 JSON；不检查树的拓扑或节点注册信息。
        /// </summary>
        /// <exception cref="ArgumentNullException">定义为空。</exception>
        public static string Save(TreeDefinition definition)
            => CanonicalTreeJson.Save(definition);

        /// <summary>
        /// 从运行时 JSON 读取定义并检查基本数据形状；创作 JSON 应先使用导出流程转换。
        /// 不代替树的结构、节点注册或黑板引用校验。
        /// </summary>
        public static TreeDefinition Load(string json)
            => CanonicalTreeJson.Load(json);

        /// <summary>
        /// 将运行时快照写成紧凑 JSON，不对快照执行迁移或兼容性校验。
        /// </summary>
        public static string SaveSnapshot(TreeRuntimeSnapshot snapshot)
            => CanonicalTreeJson.SaveSnapshot(snapshot);

        /// <summary>
        /// 从 JSON 解析运行时快照，只反序列化数据。
        /// 版本迁移、定义匹配和运行状态恢复由树运行时处理。
        /// </summary>
        /// <exception cref="InvalidOperationException">JSON 未生成快照对象。</exception>
        public static TreeRuntimeSnapshot LoadSnapshot(string json)
            => CanonicalTreeJson.LoadSnapshot(json);
    }
}
