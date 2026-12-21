using System;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// 配置反序列化器接口，将原始数据反序列化为对象数组
    /// </summary>
    public interface IConfigDeserializer
    {
        /// <summary>
        /// 反序列化二进制数据
        /// </summary>
        Array DeserializeBytes(byte[] bytes, Type targetType);

        /// <summary>
        /// 反序列化文本数据
        /// </summary>
        Array DeserializeText(string text, Type targetType);

        /// <summary>
        /// 是否支持该类型
        /// </summary>
        bool CanHandle(Type targetType);
    }

    /// <summary>
    /// 配置反序列化器基类，提供通用实现
    /// </summary>
    public abstract class ConfigDeserializerBase : IConfigDeserializer
    {
        /// <summary>
        /// 从二进制输入构建指定条目类型的数组；支持的格式由派生实现决定。
        /// </summary>
        public abstract Array DeserializeBytes(byte[] bytes, Type targetType);
        /// <summary>
        /// 从文本输入构建指定条目类型的数组；空输入和格式错误的处理由派生实现决定。
        /// </summary>
        public abstract Array DeserializeText(string text, Type targetType);
        /// <summary>
        /// 判断实现是否声明可处理指定类型，不代表所有输入格式都支持。
        /// </summary>
        public abstract bool CanHandle(Type targetType);

        /// <summary>
        /// 为不支持的目标类型构造异常，由调用方决定是否抛出。
        /// </summary>
        protected static NotSupportedException CreateNotSupportedException(Type targetType, string deserializerName)
        {
            return new NotSupportedException(
                $"[{deserializerName}] Deserialization not supported for type: {targetType.FullName}. " +
                $"Please extend {deserializerName} or use a compatible deserializer.");
        }
    }
}
