using System;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 保存一条录制轨道的标识、格式描述和事件集合。
    /// </summary>
    [Serializable]
    public sealed class RecordTrack
    {
        /// <summary>
        /// 该轨道的数值标识。
        /// </summary>
        public RecordTrackId Id;

        /// <summary>
        /// 轨道版本，由创建者与消费者约定。
        /// </summary>
        public int Version;

        /// <summary>
        /// 轨道的格式标识，不由此类型进行校验。
        /// </summary>
        public string Schema;

        /// <summary>
        /// 轨道事件集合；没有创建事件集合时可以为空。
        /// </summary>
        public EventTrack Events;
    }
}
