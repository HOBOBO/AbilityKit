using System;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// 空实现的 TextAsset 加载器，用于 .NET 测试环境。
    /// 在 Unity 运行时，View 层应提供真正的 Resources 加载实现。
    /// </summary>
    public sealed class NullTextAssetLoader : ITextAssetLoader
    {
        /// <summary>
        /// 可共享的空文本资源加载器实例。
        /// </summary>
        public static readonly NullTextAssetLoader Instance = new NullTextAssetLoader();

        private NullTextAssetLoader() { }

        /// <summary>
        /// 始终报告文本资源不存在，输出空引用。
        /// </summary>
        public bool TryLoadText(string path, out string text)
        {
            text = null;
            return false;
        }

        /// <summary>
        /// 始终报告二进制资源不存在，输出空引用。
        /// </summary>
        public bool TryLoadBytes(string path, out byte[] bytes)
        {
            bytes = null;
            return false;
        }
    }
}
