using System;
using System.IO;
using System.Linq;

namespace AbilityKit.BattleScenario
{
    /// <summary>
    /// 在指定目录树中按文件名定位用例，不读取用例内容。
    /// </summary>
    public static class BattleScenarioFiles
    {
        /// <summary>
        /// 递归列出用例文件，以序号比较对路径排序；不含扩展名的文件名忽略大小写后必须唯一。
        /// </summary>
        public static string[] ListCases(string directory)
        {
            var files = Directory.EnumerateFiles(directory, "*.battlescenario", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal).ToArray();
            var duplicate = files.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicate != null)
                throw new InvalidDataException($"用例文件同名：{duplicate.Key}（{string.Join("、", duplicate.Select(path => Path.GetRelativePath(directory, path)))}）");
            return files;
        }

        /// <summary>
        /// 在目录树中按不含扩展名的文件名查找用例，忽略大小写；不存在时抛出文件未找到异常。
        /// </summary>
        public static string FindCase(string directory, string fileStem)
        {
            return ListCases(directory).FirstOrDefault(path =>
                       string.Equals(Path.GetFileNameWithoutExtension(path), fileStem, StringComparison.OrdinalIgnoreCase))
                   ?? throw new FileNotFoundException($"在 {directory} 找不到 {fileStem}.battlescenario");
        }
    }
}
