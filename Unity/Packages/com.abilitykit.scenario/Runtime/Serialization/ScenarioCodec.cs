using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 为编辑器和无头执行载体提供同一套场景 JSON 编解码。
    /// </summary>
    /// <remarks>
    /// 写入时省略空值属性，读取时保留显式空值。保留多态类型元数据，
    /// 因此仅用于可信来源的场景文件，不负责结构校验。
    /// </remarks>
    public static class ScenarioCodec
    {
        private static readonly JsonSerializerSettings WriteSettings = CreateSettings(NullValueHandling.Ignore);
        private static readonly JsonSerializerSettings ReadSettings = CreateSettings(NullValueHandling.Include);

        /// <summary>
        /// 序列化为使用驼峰属性名的缩进 JSON；空值属性省略。
        /// </summary>
        public static string Serialize(TestScenario scenario) => JsonConvert.SerializeObject(scenario, WriteSettings);

        /// <summary>
        /// 从可信 JSON 读取场景对象。省略的字段沿用模型默认值，显式空值不使用默认值替代；
        /// 读取成功不代表通过结构校验。
        /// </summary>
        public static TestScenario Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("Scenario JSON is empty.", nameof(json));
            return JsonConvert.DeserializeObject<TestScenario>(json, ReadSettings)
                   ?? throw new InvalidDataException("Scenario JSON did not contain an object.");
        }

        /// <summary>
        /// 从可信文件读取场景；文件访问或解码错误向调用方传播。
        /// </summary>
        public static TestScenario Load(string path) => Parse(File.ReadAllText(path));

        /// <summary>
        /// 将场景 JSON 写入指定文件；已有文件会被覆盖。
        /// </summary>
        public static void Save(string path, TestScenario scenario) => File.WriteAllText(path, Serialize(scenario));

        private static JsonSerializerSettings CreateSettings(NullValueHandling nullValueHandling) => new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = nullValueHandling,
            TypeNameHandling = TypeNameHandling.Auto,
        };
    }
}
