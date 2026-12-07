using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 从 Unity 工程和实际包位置查找仓库文件，支持 Assets / Packages 链接的 Windows 实例。
    /// </summary>
    internal static class MobaEditorRepository
    {
        private const string RuntimePackage = "Packages/com.abilitykit.demo.moba.view.runtime";

        internal static string FindContaining(string relativeFile)
        {
            return FindAncestor(Path.GetDirectoryName(Application.dataPath), relativeFile)
                ?? FindAncestor(FileUtil.GetPhysicalPath(RuntimePackage), relativeFile)
                ?? FindAncestor(ResolveWindowsLinkedPackage(), relativeFile);
        }

        private static string FindAncestor(string path, string relativeFile)
        {
            if (string.IsNullOrEmpty(path)) return null;
            for (var directory = new DirectoryInfo(Path.GetFullPath(path)); directory != null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, relativeFile))) return directory.FullName;
            return null;
        }

        private static string ResolveWindowsLinkedPackage()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor) return null;
            var manifest = Path.GetFullPath(Path.Combine(Application.dataPath, "..", RuntimePackage, "package.json"));
            if (!File.Exists(manifest)) return null;
            using var stream = File.Open(manifest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var path = new StringBuilder(32768);
            var length = GetFinalPathNameByHandle(stream.SafeFileHandle, path, path.Capacity, 0);
            if (length == 0 || length >= path.Capacity) return null;
            var resolved = path.ToString();
            if (resolved.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) resolved = @"\\" + resolved.Substring(8);
            else if (resolved.StartsWith(@"\\?\", StringComparison.Ordinal)) resolved = resolved.Substring(4);
            return Path.GetDirectoryName(resolved);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, int capacity, uint flags);
    }
}
