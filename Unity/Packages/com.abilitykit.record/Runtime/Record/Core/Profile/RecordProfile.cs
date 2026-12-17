using System;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 描述默认轨道启用配置，以及供调用方采用的采样和索引参数。
    /// </summary>
    [Serializable]
    public sealed class RecordProfile
    {
        /// <summary>
        /// 是否创建默认玩家输入轨道，默认启用。
        /// </summary>
        public bool EnableInputs = true;
        /// <summary>
        /// 是否创建默认状态哈希轨道，默认启用。
        /// </summary>
        public bool EnableStateHash = true;
        /// <summary>
        /// 建议的状态哈希采样间隔，以帧为单位；容器构建器不执行采样。
        /// </summary>
        public int StateHashIntervalFrames = 10;

        /// <summary>
        /// 是否创建默认快照轨道，默认启用。
        /// </summary>
        public bool EnableSnapshots = true;

        /// <summary>
        /// 建议的索引分块大小，以帧为单位；设置本字段不会改变独立文件编解码器的分块策略。
        /// </summary>
        public int IndexChunkFrames = 300;
    }
}
