using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace AbilityKit.BehaviorTree.Serialization
{
    using AbilityKit.BehaviorTree.Definition;
    using AbilityKit.BehaviorTree.Execution;

    /// <summary>
    /// 集中管理运行定义与快照的 JSON 格式；定义使用缩进输出，快照使用紧凑输出。
    /// 使用驼峰成员名，不改写字典键名或节点属性名，并用专用转换器保留属性类型和定点数原始编码。
    /// </summary>
    internal static class CanonicalTreeJson
    {
        private static readonly JsonSerializerSettings DefinitionSettings = CreateSettings(true);
        private static readonly JsonSerializerSettings SnapshotSettings = CreateSettings(false);

        /// <summary>
        /// 序列化非空运行定义，不在写出前执行定义校验。
        /// </summary>
        public static string Save(TreeDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            return JsonConvert.SerializeObject(definition, DefinitionSettings);
        }

        /// <summary>
        /// 拒绝带创作数据标记的根对象，反序列化后只检查运行定义的基本数据形状。
        /// </summary>
        public static TreeDefinition Load(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("行为树运行时 JSON 不能为空。", nameof(json));

            var root = JObject.Parse(json);
            if (root.Property("schema", StringComparison.OrdinalIgnoreCase) != null
                || root.Property("tree", StringComparison.OrdinalIgnoreCase) != null
                || root.Property("layout", StringComparison.OrdinalIgnoreCase) != null
                || root.Property("groups", StringComparison.OrdinalIgnoreCase) != null
                || root.Property("nodeMetadata", StringComparison.OrdinalIgnoreCase) != null)
            {
                throw new JsonSerializationException(
                    "行为树编辑 JSON 不能直接作为运行时定义加载，请先通过 TreeExporter 导出。");
            }

            var definition = JsonConvert.DeserializeObject<TreeDefinition>(json, DefinitionSettings);
            if (definition == null)
                throw new InvalidOperationException("行为树 JSON 未能生成有效定义。");
            ValidateRuntimeShape(definition);
            return definition;
        }

        /// <summary>
        /// 按快照设置序列化数据，不访问运行中的树或执行快照校验。
        /// </summary>
        public static string SaveSnapshot(TreeRuntimeSnapshot snapshot)
            => JsonConvert.SerializeObject(snapshot, SnapshotSettings);

        /// <summary>
        /// 反序列化快照；未生成对象时失败，不在解析阶段迁移版本。
        /// </summary>
        public static TreeRuntimeSnapshot LoadSnapshot(string json)
        {
            var snapshot = JsonConvert.DeserializeObject<TreeRuntimeSnapshot>(json, SnapshotSettings);
            if (snapshot == null)
                throw new InvalidOperationException("行为树快照 JSON 未能生成有效快照。");
            return snapshot;
        }

        private static void ValidateRuntimeShape(TreeDefinition definition)
        {
            if (definition.Nodes == null)
                throw new JsonSerializationException("行为树运行时定义缺少有效的 'nodes' 数组。");
            if (definition.Blackboard == null || definition.Blackboard.Keys == null)
                throw new JsonSerializationException("行为树运行时定义缺少有效的黑板 Schema。");

            foreach (var node in definition.Nodes)
            {
                if (node == null)
                    throw new JsonSerializationException("行为树运行时定义包含空节点。");
                if (node.Properties == null)
                    throw new JsonSerializationException($"行为树节点 '{node.Id}' 缺少有效的 'properties' 对象。");
                if (node.ChildIds == null)
                    throw new JsonSerializationException($"行为树节点 '{node.Id}' 缺少有效的 'childIds' 数组。");
            }

            foreach (var key in definition.Blackboard.Keys)
            {
                if (key == null)
                    throw new JsonSerializationException("行为树黑板 Schema 包含空的键定义。");
            }
        }

        private static JsonSerializerSettings CreateSettings(bool indented)
        {
            var resolver = new CamelCasePropertyNamesContractResolver
            {
                NamingStrategy = { ProcessDictionaryKeys = false },
            };
            return new JsonSerializerSettings
            {
                Formatting = indented ? Formatting.Indented : Formatting.None,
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
        /// 在带有类型标记的 JSON 对象与节点属性值之间转换，定点数使用原始整数编码。
        /// </summary>
        private sealed class PropertyValueConverter : JsonConverter<PropertyValue>
        {
            /// <summary>
            /// 写出类型名及对应的值载荷；空引用写作 JSON 空值。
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
            /// 从类型标记选择值读取方式；拒绝缺少类型标记或不受支持类型的对象。
            /// 缺少值字段时使用对应类型的默认值。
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
        /// 将属性容器映射为以原属性名为键的 JSON 对象，不对键名进行大小写转换。
        /// </summary>
        private sealed class PropertyBagConverter : JsonConverter<PropertyBag>
        {
            /// <summary>
            /// 按属性容器的枚举顺序写出原键名，并委托序列化器转换各属性值。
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
            /// 读取 JSON 对象中的属性值；复用已有容器时同名有效项覆盖，空值项不写入。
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
