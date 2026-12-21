using System.Collections.Generic;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// 字典配置数据源，用于测试或程序化配置
    /// </summary>
    public sealed class DictionaryConfigSource : IConfigSource
    {
        private readonly Dictionary<string, string> _texts;
        private readonly Dictionary<string, byte[]> _bytes;

        /// <summary>
        /// 创建文本与字节索引均为空的配置源，路径键区分大小写。
        /// </summary>
        public DictionaryConfigSource()
        {
            _texts = new Dictionary<string, string>(System.StringComparer.Ordinal);
            _bytes = new Dictionary<string, byte[]>(System.StringComparer.Ordinal);
        }

        /// <summary>
        /// 复制传入的两个键值映射，统一按精确路径键索引；空引用视为空映射，字节数组不做深拷贝。
        /// </summary>
        public DictionaryConfigSource(IReadOnlyDictionary<string, string> texts, IReadOnlyDictionary<string, byte[]> bytes = null)
        {
            _texts = texts != null
                ? new Dictionary<string, string>(texts, System.StringComparer.Ordinal)
                : new Dictionary<string, string>(System.StringComparer.Ordinal);
            _bytes = bytes != null
                ? new Dictionary<string, byte[]>(bytes, System.StringComparer.Ordinal)
                : new Dictionary<string, byte[]>(System.StringComparer.Ordinal);
        }

        /// <summary>
        /// 按精确路径键查找文本；返回真表示找到键，是否为空由调用者判断。
        /// </summary>
        public bool TryGetText(string path, out string text)
        {
            return _texts.TryGetValue(path, out text);
        }

        /// <summary>
        /// 按精确路径键查找字节数组；输出原值引用，不复制内容。
        /// </summary>
        public bool TryGetBytes(string path, out byte[] bytes)
        {
            return _bytes.TryGetValue(path, out bytes);
        }

        /// <summary>
        /// 添加文本配置
        /// </summary>
        public void AddText(string path, string text)
        {
            _texts[path] = text;
        }

        /// <summary>
        /// 添加二进制配置
        /// </summary>
        public void AddBytes(string path, byte[] bytes)
        {
            _bytes[path] = bytes;
        }
    }
}
