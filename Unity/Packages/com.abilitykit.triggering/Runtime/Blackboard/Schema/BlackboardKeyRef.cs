using System;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 保存板内键标识和可选名称，供注册表核对引用。
    /// </summary>
    [Serializable]
    public struct BlackboardKeyRef
    {
        /// <summary>
        /// 用于后续解析的数值标识。
        /// </summary>
        public int Id;
        /// <summary>
        /// 用于配置引用或诊断的一致名称。
        /// </summary>
        public string Name;

        /// <summary>
        /// 用已解析的标识及可选可读名称构造引用。
        /// </summary>
        public BlackboardKeyRef(int id, string name)
        {
            Id = id;
            Name = name;
        }

        /// <summary>
        /// 依据名称生成键标识并保留名称供校验。
        /// </summary>
        public static BlackboardKeyRef FromName(string keyName)
        {
            var normalized = BlackboardNameUtil.Normalize(keyName);
            return new BlackboardKeyRef(BlackboardIdMapper.KeyId(normalized), normalized);
        }
    }
}
