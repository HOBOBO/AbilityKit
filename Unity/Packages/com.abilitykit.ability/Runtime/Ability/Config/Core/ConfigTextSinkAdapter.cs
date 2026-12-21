using System;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// 将 IConfigTextSink 适配为 IConfigSource
    /// </summary>
    public sealed class ConfigTextSinkAdapter : IConfigSource
    {
        private readonly IConfigTextSink _sink;

        /// <summary>
        /// 将非空文本接收端包装为配置数据源，不复制其内容。
        /// </summary>
        public ConfigTextSinkAdapter(IConfigTextSink sink)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        }

        /// <summary>
        /// 将路径作为原始键转交给文本接收端，原样返回查询结果。
        /// </summary>
        public bool TryGetText(string path, out string text)
        {
            return _sink.TryGetText(path, out text);
        }

        /// <summary>
        /// 此适配器不提供二进制内容，始终返回假和空引用。
        /// </summary>
        public bool TryGetBytes(string path, out byte[] bytes)
        {
            bytes = null;
            return false;
        }
    }
}
