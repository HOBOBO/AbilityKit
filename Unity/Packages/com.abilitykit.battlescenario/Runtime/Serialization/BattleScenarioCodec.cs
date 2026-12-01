using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace AbilityKit.BattleScenario
{
    /// <summary>
    /// 提供编辑器和执行载体共用的用例与战场 JSON 编解码。
    /// 保留多态积木类型，仅从可信来源读取，不替代文档校验。
    /// </summary>
    public static class BattleScenarioCodec
    {
        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            TypeNameHandling = TypeNameHandling.Auto,
        };

        /// <summary>
        /// 将用例写为驼峰属性名的缩进 JSON，并省略空值属性。
        /// </summary>
        public static string Serialize(BattleScenarioDocument doc) => JsonConvert.SerializeObject(doc, Settings);

        /// <summary>
        /// 从可信 JSON 读取用例文档；读取成功不代表文档有效。
        /// </summary>
        public static BattleScenarioDocument Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("BattleScenario JSON is empty.", nameof(json));
            return JsonConvert.DeserializeObject<BattleScenarioDocument>(json, Settings)
                   ?? throw new InvalidDataException("BattleScenario JSON did not contain an object.");
        }

        /// <summary>
        /// 将用例文档写入指定路径；已有文件会被覆盖。
        /// </summary>
        public static void Save(string path, BattleScenarioDocument doc) => File.WriteAllText(path, Serialize(doc));

        /// <summary>
        /// 从可信文件读取用例文档；文件访问或解码错误向调用方传播。
        /// </summary>
        public static BattleScenarioDocument Load(string path) => Parse(File.ReadAllText(path));

        /// <summary>
        /// 用文档编解码规则复制积木，保留具体类型及可序列化的数据。
        /// </summary>
        public static BattleBlock CloneBlock(BattleBlock block)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            var wrapper = new BattleScenarioDocument
            {
                CaseId = "clone",
                Blocks = new System.Collections.Generic.List<BattleBlock> { block },
            };
            return Parse(Serialize(wrapper)).Blocks[0];
        }

        /// <summary>
        /// 将可复用的战场文档写为驼峰属性名的缩进 JSON，并省略空值属性。
        /// </summary>
        public static string SerializeScene(BattleSceneDocument scene) =>
            JsonConvert.SerializeObject(scene, Settings);

        /// <summary>
        /// 从可信 JSON 读取战场文档；读取成功不代表文档有效。
        /// </summary>
        public static BattleSceneDocument ParseScene(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("Battle scene JSON is empty.", nameof(json));
            return JsonConvert.DeserializeObject<BattleSceneDocument>(json, Settings)
                   ?? throw new InvalidDataException("Battle scene JSON did not contain an object.");
        }

        /// <summary>
        /// 将战场文档写入指定路径；已有文件会被覆盖。
        /// </summary>
        public static void SaveScene(string path, BattleSceneDocument scene) =>
            File.WriteAllText(path, SerializeScene(scene));

        /// <summary>
        /// 从可信文件读取战场文档；文件访问或解码错误向调用方传播。
        /// </summary>
        public static BattleSceneDocument LoadScene(string path) => ParseScene(File.ReadAllText(path));

        /// <summary>
        /// 将战场引用转为完整路径；相对引用以用例所在目录为基准。
        /// 引用没有扩展名时补上 .battlescene，不检查目标文件是否存在。
        /// </summary>
        public static string ResolveScenePath(string casePath, string scenarioRef)
        {
            if (string.IsNullOrWhiteSpace(casePath)) throw new ArgumentException("Case path is required.", nameof(casePath));
            if (string.IsNullOrWhiteSpace(scenarioRef))
                throw new ArgumentException("Scenario reference is required.", nameof(scenarioRef));

            var reference = scenarioRef;
            if (string.IsNullOrEmpty(Path.GetExtension(reference))) reference += ".battlescene";
            if (Path.IsPathRooted(reference)) return Path.GetFullPath(reference);
            var ownerDirectory = Path.GetDirectoryName(Path.GetFullPath(casePath)) ?? Directory.GetCurrentDirectory();
            return Path.GetFullPath(Path.Combine(ownerDirectory, reference));
        }
    }
}
