using System;

namespace AbilityKit.Dataflow
{
    /// <summary>
    /// 同步记录本阶段的输入与输出，不改变传递值。
    /// </summary>
    /// <typeparam name="TInput">输入类型</typeparam>
    public class LoggingProcessor<TInput> : DataflowProcessor<TInput, TInput>
    {
        /// <summary>
        /// 获取或设置日志标识；未指定时使用处理器名称。
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// 获取或设置是否记录输入，默认为真。
        /// </summary>
        public bool LogInput { get; set; } = true;

        /// <summary>
        /// 获取或设置是否记录透传后的输出，默认为真。
        /// </summary>
        public bool LogOutput { get; set; } = true;

        /// <summary>
        /// 使用可选日志标识创建透传阶段。
        /// </summary>
        public LoggingProcessor(string message = null)
        {
            Message = message;
        }

        /// <summary>
        /// 按配置先记录输入再记录输出，并原样返回输入；不隔离日志异常。
        /// </summary>
        protected override TInput OnProcess(TInput input, IDataflowContext context)
        {
            if (LogInput)
            {
                Log($"[Dataflow] {Message ?? Name} - Input: {input}");
            }

            if (LogOutput)
            {
                Log($"[Dataflow] {Message ?? Name} - Output: {input}");
            }

            return input;
        }

        /// <summary>
        /// 同步写入一条日志；默认写入控制台，派生类可替换输出位置。
        /// </summary>
        protected virtual void Log(string message)
        {
            Console.WriteLine(message);
        }
    }
}
