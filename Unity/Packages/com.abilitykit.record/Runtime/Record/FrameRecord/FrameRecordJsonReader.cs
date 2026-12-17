using System.IO;
using Newtonsoft.Json;

namespace AbilityKit.Core.Recording.FrameRecord
{
    /// <summary>
    /// 从文本文件读取 JSON 帧记录模型，不读取外部索引文件。
    /// </summary>
    public static class FrameRecordJsonReader
    {
        /// <summary>
        /// 解析路径并读取全文后反序列化；JSON 空值可得到空引用，文件和解析错误向外传播。
        /// </summary>
        public static FrameRecordFile Load(string path)
        {
            var resolved = RecordPathResolver.Resolve(path);
            var json = File.ReadAllText(resolved);
            return JsonConvert.DeserializeObject<FrameRecordFile>(json);
        }

    }
}
