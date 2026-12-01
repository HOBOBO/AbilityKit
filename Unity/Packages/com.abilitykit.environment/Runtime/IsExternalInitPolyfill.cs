/*
 * 仅为不自带该类型的目标提供初始化访问器占位；较新的 .NET 目标跳过此定义。
 */
#if !NET5_0_OR_GREATER
using System;

namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// C# 9.0 init 访问器在 .NET Standard 2.1 下的 polyfill（internal，仅程序集内可见）。
    /// </summary>
    internal static class IsExternalInit { }
}
#endif
