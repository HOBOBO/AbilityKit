using System;
using System.Text;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 为黑板标识映射提供稳定名称规范化。
    /// </summary>
    public static class BlackboardNameUtil
    {
        /// <summary>
        /// 去除两端空白，将斜杠和反斜杠转为句点并按不变区域转小写；空白输入返回空串。
        /// </summary>
        public static string Normalize(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;

            name = name.Trim();
            var sb = new StringBuilder(name.Length);

            for (int i = 0; i < name.Length; i++)
            {
                var c = name[i];
                if (c == '\\' || c == '/') c = '.';
                sb.Append(char.ToLowerInvariant(c));
            }

            return sb.ToString();
        }
    }
}
