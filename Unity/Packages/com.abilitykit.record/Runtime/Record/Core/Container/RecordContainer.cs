using System;
using System.Collections.Generic;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 持有录制元数据和按轨道标识索引的可变轨道集合。
    /// </summary>
    [Serializable]
    public sealed class RecordContainer
    {
        /// <summary>
        /// 创建空容器，不初始化元数据或轨道字典。
        /// </summary>
        public RecordContainer()
        {
        }

        /// <summary>
        /// 可由构建器或调用方填充的可变元数据；对象值的解释由使用方决定。
        /// </summary>
        public Dictionary<string, object> Meta;

        /// <summary>
        /// 按轨道标识索引的可变轨道字典，可被加载操作整体替换。
        /// </summary>
        public Dictionary<RecordTrackId, RecordTrack> Tracks;
    }
}
