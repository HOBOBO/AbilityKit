using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// Newtonsoft.Json 配置反序列化器
    /// </summary>
    public sealed class JsonNetConfigDeserializer : ConfigDeserializerBase
    {
        /// <summary>
        /// 可共享的 JSON 文本反序列化器实例。
        /// </summary>
        public static readonly JsonNetConfigDeserializer Instance = new JsonNetConfigDeserializer();

        private JsonNetConfigDeserializer() { }

        /// <summary>
        /// 不支持来自字节输入的反序列化，对有效目标类型抛出不支持异常。
        /// </summary>
        public override Array DeserializeBytes(byte[] bytes, Type targetType)
        {
            throw CreateNotSupportedException(targetType, nameof(JsonNetConfigDeserializer));
        }

        /// <summary>
        /// 将 JSON 数组中的元素转换成目标类型；转换失败或为空的单项会被跳过。
        /// </summary>
        /// <remarks>空文本或有效但非数组的 JSON 返回空数组；JSON 语法错误会向调用者抛出。</remarks>
        public override Array DeserializeText(string text, Type targetType)
        {
            if (string.IsNullOrEmpty(text)) return Array.CreateInstance(targetType, 0);
            if (targetType == null) throw new ArgumentNullException(nameof(targetType));

            var token = JToken.Parse(text);
            if (token is not JArray array) return Array.CreateInstance(targetType, 0);

            var list = new System.Collections.Generic.List<object>();
            foreach (var item in array)
            {
                try
                {
                    var obj = item.ToObject(targetType);
                    if (obj != null)
                    {
                        list.Add(obj);
                    }
                }
                catch
                {
                }
            }

            var result = Array.CreateInstance(targetType, list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                result.SetValue(list[i], i);
            }
            return result;
        }

        /// <summary>
        /// 非空目标类型返回真；不保证每种输入都可转换到该类型，也不表示支持字节载荷。
        /// </summary>
        public override bool CanHandle(Type targetType)
        {
            return targetType != null;
        }
    }
}
