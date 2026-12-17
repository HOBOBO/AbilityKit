using System;
using System.Collections.Generic;
using AbilityKit.BehaviorTree.Authoring.Model;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.Deterministic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using ValueType = AbilityKit.BehaviorTree.Definition.ValueType;

namespace AbilityKit.BehaviorTree.Authoring
{
    /// <summary>
    /// 读写创作文档和项目清单的 JSON；运行时定义与快照由运行时 JSON 入口处理。
    /// </summary>
    public static class AuthoringJson
    {
        private static readonly JsonSerializerSettings Settings = CreateSettings();

        /// <summary>
        /// 将传入文档的格式标识与版本写成当前值，再序列化文档；会修改该文档的这两个字段，不校验树能否运行。
        /// </summary>
        /// <exception cref="ArgumentNullException">文档为空。</exception>
        public static string Save(AuthoringSourceDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            document.Schema = AuthoringSchema.Id;
            document.Version = AuthoringSchema.Version;
            return JsonConvert.SerializeObject(document, Settings);
        }

        /// <summary>
        /// 读取创作文档，仅接受当前格式标识及当前或兼容版本。
        /// 对缺少独立元数据的节点补录旧式内嵌名称和注释，加载成功后返回标记为当前版本的文档，不执行树构建校验。
        /// </summary>
        public static AuthoringSourceDocument Load(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("行为树编辑 JSON 不能为空。", nameof(json));

            var root = JObject.Parse(json);
            var document = JsonConvert.DeserializeObject<AuthoringSourceDocument>(json, Settings);
            if (document == null)
                throw new InvalidOperationException("行为树编辑 JSON 未能生成有效文档。");

            if (!string.Equals(document.Schema, AuthoringSchema.Id, StringComparison.Ordinal))
                throw new InvalidOperationException($"不支持行为树编辑 Schema '{document.Schema}'。");
            if (!string.Equals(document.Version, AuthoringSchema.Version, StringComparison.Ordinal)
                && !string.Equals(document.Version, AuthoringSchema.LegacyVersion, StringComparison.Ordinal))
                throw new InvalidOperationException($"不支持行为树编辑版本 '{document.Version}'。");

            document.Notes ??= new List<AuthoringNoteData>();

            if (root["tree"]?["nodes"] is JArray nodes)
            {
                foreach (var token in nodes)
                {
                    var nodeId = token?["id"]?.Value<string>() ?? "";
                    if (nodeId.Length == 0 || document.TryGetNodeMetadata(nodeId, out _)) continue;
                    var displayName = token?["name"]?.Value<string>() ?? "";
                    var comment = token?["comment"]?.Value<string>() ?? "";
                    if (displayName.Length == 0 && comment.Length == 0) continue;
                    document.NodeMetadata.Add(new AuthoringNodeMetadata
                    {
                        NodeId = nodeId,
                        DisplayName = displayName,
                        Comment = comment,
                    });
                }
            }

            document.Schema = AuthoringSchema.Id;
            document.Version = AuthoringSchema.Version;
            return document;
        }

        /// <summary>
        /// 序列化项目清单，不访问清单声明的目录或源文件。
        /// </summary>
        public static string SaveProjectManifest(ProjectManifest manifest)
            => JsonConvert.SerializeObject(manifest, Settings);

        /// <summary>
        /// 解析项目清单数据；不校验目录是否存在或树标识是否重复。
        /// </summary>
        /// <exception cref="InvalidOperationException">JSON 未生成清单对象。</exception>
        public static ProjectManifest LoadProjectManifest(string json)
        {
            var manifest = JsonConvert.DeserializeObject<ProjectManifest>(json, Settings);
            if (manifest == null)
                throw new InvalidOperationException("行为树项目清单 JSON 未能生成有效清单。");
            return manifest;
        }

        private static JsonSerializerSettings CreateSettings()
        {
            var resolver = new CamelCasePropertyNamesContractResolver
            {
                NamingStrategy = { ProcessDictionaryKeys = false },
            };
            return new JsonSerializerSettings
            {
                Formatting = Formatting.Indented,
                ContractResolver = resolver,
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Include,
                Converters = new List<JsonConverter>
                {
                    new StringEnumConverter(),
                    new PropertyValueConverter(),
                    new PropertyBagConverter(),
                },
            };
        }

        /// <summary>
        /// 以带类型标记的 JSON 对象保存属性值；定点数使用原始整数编码。
        /// </summary>
        private sealed class PropertyValueConverter : JsonConverter<PropertyValue>
        {
            /// <summary>
            /// 写出属性类型和与类型匹配的值载荷；空引用写成 JSON 空值。
            /// </summary>
            public override void WriteJson(JsonWriter writer, PropertyValue? value, JsonSerializer serializer)
            {
                if (value == null)
                {
                    writer.WriteNull();
                    return;
                }

                var token = new JObject
                {
                    ["type"] = value.Type.ToString(),
                    ["value"] = value.Type switch
                    {
                        ValueType.Bool => JToken.FromObject(value.BoolValue),
                        ValueType.Int64 => JToken.FromObject(value.Int64Value),
                        ValueType.Fixed64 => JToken.FromObject(value.Fixed64Raw),
                        ValueType.String => JToken.FromObject(value.StringValue),
                        _ => JValue.CreateNull(),
                    },
                };
                token.WriteTo(writer);
            }

            /// <summary>
            /// 按类型标记读取属性值；拒绝不支持的类型，缺少值字段时使用对应类型的默认值。
            /// </summary>
            public override PropertyValue? ReadJson(
                JsonReader reader,
                Type objectType,
                PropertyValue? existingValue,
                bool hasExistingValue,
                JsonSerializer serializer)
            {
                if (reader.TokenType == JsonToken.Null) return null;

                var token = JToken.Load(reader);
                if (token is not JObject obj)
                    throw new JsonSerializationException("行为树属性值必须是 JSON 对象。");

                var typeName = obj["type"]?.Value<string>()
                    ?? throw new JsonSerializationException("行为树属性值缺少 'type' 字段。");
                if (!Enum.TryParse<ValueType>(typeName, out var type))
                    throw new JsonSerializationException($"未知的行为树属性值类型 '{typeName}'。");

                var valueToken = obj["value"];
                return type switch
                {
                    ValueType.Bool => PropertyValue.Of(valueToken?.Value<bool>() ?? false),
                    ValueType.Int64 => PropertyValue.Of(valueToken?.Value<long>() ?? 0),
                    ValueType.Fixed64 => PropertyValue.Of(Fixed64.FromRaw(valueToken?.Value<long>() ?? 0)),
                    ValueType.String => PropertyValue.Of(valueToken?.Value<string>() ?? ""),
                    _ => throw new JsonSerializationException($"未知的行为树属性值类型 '{typeName}'。"),
                };
            }
        }

        /// <summary>
        /// 将属性集合读写为按原始属性键命名的 JSON 对象。
        /// </summary>
        private sealed class PropertyBagConverter : JsonConverter<PropertyBag>
        {
            /// <summary>
            /// 按属性集合的枚举顺序写入键名，并交由序列化器处理每个属性值。
            /// </summary>
            public override void WriteJson(JsonWriter writer, PropertyBag? value, JsonSerializer serializer)
            {
                if (value == null)
                {
                    writer.WriteNull();
                    return;
                }

                writer.WriteStartObject();
                foreach (var pair in value.Values)
                {
                    writer.WritePropertyName(pair.Key);
                    serializer.Serialize(writer, pair.Value);
                }
                writer.WriteEndObject();
            }

            /// <summary>
            /// 按原键名读入非空属性值；复用已有容器时，同名有效项覆盖而空值项不写入。
            /// </summary>
            public override PropertyBag? ReadJson(
                JsonReader reader,
                Type objectType,
                PropertyBag? existingValue,
                bool hasExistingValue,
                JsonSerializer serializer)
            {
                if (reader.TokenType == JsonToken.Null) return null;

                var bag = existingValue ?? new PropertyBag();
                var token = JToken.Load(reader);
                if (token is not JObject obj)
                    throw new JsonSerializationException("行为树属性集合必须是 JSON 对象。");

                foreach (var property in obj.Properties())
                {
                    var propertyValue = property.Value?.ToObject<PropertyValue>(serializer);
                    if (propertyValue != null)
                    {
                        bag.Set(property.Name, propertyValue);
                    }
                }
                return bag;
            }
        }
    }
}
