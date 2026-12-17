#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;


namespace AbilityKit.HFSM.Definition
{

    /// <summary>
    /// 表示定义 JSON 的语法或字段结构无效。
    /// </summary>
    public sealed class DefinitionJsonException : FormatException
    {
        /// <summary>
        /// 用路径和原因构造格式异常，并保留可选的底层异常。
        /// </summary>
        public DefinitionJsonException(string path, string message, Exception? innerException = null)
            : base($"Invalid HFSM definition JSON at {path}: {message}", innerException)
        {
            Path = path ?? string.Empty;
        }

        /// <summary>
        /// 返回发生格式错误的 JSON 路径；未提供路径时为空字符串。
        /// </summary>
        public string Path { get; }
    }
}
