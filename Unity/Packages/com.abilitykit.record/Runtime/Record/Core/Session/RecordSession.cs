using System;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 组装录制配置、容器、序列化器及轨道读写工厂，不直接持有文件流。
    /// </summary>
    public sealed class RecordSession : IRecordSession
    {
        private readonly IRecordContainerSerializer _serializer;
        private readonly IRecordTrackWriterFactory _writerFactory;
        private readonly IRecordTrackReaderFactory _readerFactory;

        /// <summary>
        /// 保存传入配置与容器，缺失时创建默认实例；序列化器和两个轨道工厂必须提供。
        /// </summary>
        public RecordSession(
            RecordProfile profile,
            RecordContainer container,
            IRecordContainerSerializer serializer,
            IRecordTrackWriterFactory writerFactory,
            IRecordTrackReaderFactory readerFactory)
        {
            Profile = profile ?? new RecordProfile();
            Container = container ?? new RecordContainerBuilder(Profile).Build();

            _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
            _writerFactory = writerFactory ?? throw new ArgumentNullException(nameof(writerFactory));
            _readerFactory = readerFactory ?? throw new ArgumentNullException(nameof(readerFactory));
        }

        /// <summary>
        /// 返回会话使用的可变配置引用，不返回副本。
        /// </summary>
        public RecordProfile Profile { get; }

        /// <summary>
        /// 返回会话持有的容器引用；加载成功时替换其内容，不替换容器实例。
        /// </summary>
        public RecordContainer Container { get; }

        /// <summary>
        /// 经写入工厂按当前容器和配置获取轨道写入器。
        /// </summary>
        public bool TryGetWriter(RecordTrackId trackId, out IEventTrackWriter writer)
        {
            return _writerFactory.TryCreateWriter(Container, trackId, Profile, out writer);
        }

        /// <summary>
        /// 经读取工厂按当前容器获取轨道读取器。
        /// </summary>
        public bool TryGetReader(RecordTrackId trackId, out IEventTrackReader reader)
        {
            return _readerFactory.TryCreateReader(Container, trackId, out reader);
        }

        /// <summary>
        /// 使用注入的序列化器编码当前容器，不进行文件写入。
        /// </summary>
        public byte[] Serialize()
        {
            return _serializer.Serialize(Container);
        }

        /// <summary>
        /// 反序列化为空时返回假并保留内容；成功时替换元数据和轨道字典，旧轨道句柄不会改指向新轨道。
        /// </summary>
        public bool TryLoad(byte[] data)
        {
            var c = _serializer.Deserialize(data);
            if (c == null) return false;

            /*
             * 保留容器实例，只换两张字典，避免持有容器引用的调用方失去关联。
             */
            Container.Meta = c.Meta;
            Container.Tracks = c.Tracks;
            return true;
        }

        /// <summary>
        /// 此实现不持有待释放资源，释放操作不会清空容器或关闭访问。
        /// </summary>
        public void Dispose()
        {
        }
    }
}
