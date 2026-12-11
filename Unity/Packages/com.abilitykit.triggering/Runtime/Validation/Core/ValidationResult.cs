using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Validation
{
    /// <summary>
    /// 验证错误级别
    /// </summary>
    public enum ValidationSeverity
    {
        /// <summary>
        /// 阻止当前计划通过校验的问题。
        /// </summary>
        Error = 0,
        /// <summary>
        /// 不单独使结果失效、但需要调用方关注的问题。
        /// </summary>
        Warning = 1,
        /// <summary>
        /// 不影响有效性的辅助检查信息。
        /// </summary>
        Info = 2
    }

    /// <summary>
    /// 单个验证错误或警告
    /// </summary>
    public readonly struct ValidationIssue
    {
        /// <summary>
        /// 面向程序匹配的稳定诊断码。
        /// </summary>
        public string Code { get; }
        /// <summary>
        /// 诊断的格式文本；可通过附带参数形成完整消息。
        /// </summary>
        public string Message { get; }
        /// <summary>
        /// 指向计划问题的位置；未给定时为空文本。
        /// </summary>
        public string Path { get; }
        /// <summary>
        /// 决定将问题归入错误、警告或信息集合。
        /// </summary>
        public ValidationSeverity Severity { get; }
        /// <summary>
        /// 用于诊断文本格式化的参数数组。
        /// </summary>
        public object[] Args { get; }

        /// <summary>
        /// 保存诊断内容，拒绝空诊断码和空消息引用。
        /// </summary>
        public ValidationIssue(string code, string message, string path, ValidationSeverity severity, params object[] args)
        {
            Code = code ?? throw new ArgumentNullException(nameof(code));
            Message = message ?? throw new ArgumentNullException(nameof(message));
            Path = path ?? "";
            Severity = severity;
            Args = args;
        }

        /// <summary>
        /// 构造阻止校验通过的单条错误。
        /// </summary>
        public static ValidationIssue Error(string code, string message, string path, params object[] args)
            => new ValidationIssue(code, message, path, ValidationSeverity.Error, args);

        /// <summary>
        /// 构造不直接使结果失效的警告。
        /// </summary>
        public static ValidationIssue Warning(string code, string message, string path, params object[] args)
            => new ValidationIssue(code, message, path, ValidationSeverity.Warning, args);

        /// <summary>
        /// 构造用于补充上下文的诊断信息。
        /// </summary>
        public static ValidationIssue Info(string code, string message, string path, params object[] args)
            => new ValidationIssue(code, message, path, ValidationSeverity.Info, args);

        /// <summary>
        /// 格式化严重度、诊断码、位置和消息参数。
        /// </summary>
        public override string ToString()
        {
            var prefix = Severity switch
            {
                ValidationSeverity.Error => "[Error]",
                ValidationSeverity.Warning => "[Warning]",
                ValidationSeverity.Info => "[Info]",
                _ => "[Unknown]"
            };
            return $"{prefix} [{Code}] {Path}: {string.Format(Message, Args)}";
        }
    }

    /// <summary>
    /// 验证结果
    /// </summary>
    public struct ValidationResult
    {
        private List<ValidationIssue> _errors;
        private List<ValidationIssue> _warnings;
        private List<ValidationIssue> _infos;

        /// <summary>
        /// 仅检查没有错误；存在警告或信息时仍可有效。
        /// </summary>
        public bool IsValid => _errors == null || _errors.Count == 0;

        /// <summary>
        /// 当前错误列表的只读视图；空结果复用空列表。
        /// </summary>
        public IReadOnlyList<ValidationIssue> Errors => _errors ?? EmptyList;
        /// <summary>
        /// 当前警告列表的只读视图，不过滤或提升严重度。
        /// </summary>
        public IReadOnlyList<ValidationIssue> Warnings => _warnings ?? EmptyList;
        /// <summary>
        /// 当前信息列表的只读视图。
        /// </summary>
        public IReadOnlyList<ValidationIssue> Infos => _infos ?? EmptyList;

        private static readonly List<ValidationIssue> EmptyList = new List<ValidationIssue>();

        /// <summary>
        /// 不含任何诊断的默认结果；可在后续追加检查发现。
        /// </summary>
        public static ValidationResult Success => default;

        /// <summary>
        /// 向结果追加会使校验失效的诊断。
        /// </summary>
        public void AddError(string code, string message, string path, params object[] args)
        {
            _errors ??= new List<ValidationIssue>();
            _errors.Add(ValidationIssue.Error(code, message, path, args));
        }

        /// <summary>
        /// 增加一条警告，不自动提升为错误。
        /// </summary>
        public void AddWarning(string code, string message, string path, params object[] args)
        {
            _warnings ??= new List<ValidationIssue>();
            _warnings.Add(ValidationIssue.Warning(code, message, path, args));
        }

        /// <summary>
        /// 增加一条辅助说明，不改变有效性。
        /// </summary>
        public void AddInfo(string code, string message, string path, params object[] args)
        {
            _infos ??= new List<ValidationIssue>();
            _infos.Add(ValidationIssue.Info(code, message, path, args));
        }

        /// <summary>
        /// 按给定诊断的严重度加入相应列表。
        /// </summary>
        public void AddIssue(ValidationIssue issue)
        {
            switch (issue.Severity)
            {
                case ValidationSeverity.Error:
                    _errors ??= new List<ValidationIssue>();
                    _errors.Add(issue);
                    break;
                case ValidationSeverity.Warning:
                    _warnings ??= new List<ValidationIssue>();
                    _warnings.Add(issue);
                    break;
                case ValidationSeverity.Info:
                    _infos ??= new List<ValidationIssue>();
                    _infos.Add(issue);
                    break;
            }
        }

        /// <summary>
        /// 合并另一个验证结果
        /// </summary>
        public void Merge(in ValidationResult other)
        {
            if (other._errors != null)
            {
                _errors ??= new List<ValidationIssue>();
                _errors.AddRange(other._errors);
            }
            if (other._warnings != null)
            {
                _warnings ??= new List<ValidationIssue>();
                _warnings.AddRange(other._warnings);
            }
            if (other._infos != null)
            {
                _infos ??= new List<ValidationIssue>();
                _infos.AddRange(other._infos);
            }
        }

        /// <summary>
        /// 创建合并后的新结果
        /// </summary>
        public static ValidationResult Combine(in ValidationResult a, in ValidationResult b)
        {
            var result = a;
            result.Merge(in b);
            return result;
        }

        /// <summary>
        /// 输出当前校验状态与诊断文本，不用于持久化。
        /// </summary>
        public override string ToString()
        {
            if (IsValid && (Warnings == null || Warnings.Count == 0))
                return "ValidationResult: Valid";

            var lines = new List<string>();
            foreach (var e in Errors)
                lines.Add(e.ToString());
            foreach (var w in Warnings)
                lines.Add(w.ToString());

            return $"ValidationResult: {Errors.Count} errors, {Warnings.Count} warnings\n" + string.Join("\n", lines);
        }
    }

    /// <summary>
    /// 验证错误码常量
    /// </summary>
    public static class ValidationErrorCodes
    {
        /*
         * 引用类错误
         */
        /// <summary>
        /// 条件引用的函数未登记。
        /// </summary>
        public const string FUNCTION_NOT_FOUND = "FUNCTION_NOT_FOUND";
        /// <summary>
        /// 计划引用的动作未登记。
        /// </summary>
        public const string ACTION_NOT_FOUND = "ACTION_NOT_FOUND";
        /// <summary>
        /// 计划使用的事件键未登记。
        /// </summary>
        public const string EVENT_KEY_NOT_FOUND = "EVENT_KEY_NOT_FOUND";
        /// <summary>
        /// 变量引用的黑板域不可用。
        /// </summary>
        public const string BLACKBOARD_DOMAIN_NOT_FOUND = "BLACKBOARD_DOMAIN_NOT_FOUND";
        /// <summary>
        /// 对应载荷类型不支持引用字段。
        /// </summary>
        public const string PAYLOAD_FIELD_NOT_FOUND = "PAYLOAD_FIELD_NOT_FOUND";
        /// <summary>
        /// 数值变量引用无法解析。
        /// </summary>
        public const string NUMERIC_VAR_NOT_FOUND = "NUMERIC_VAR_NOT_FOUND";
        /// <summary>
        /// 数值表达式函数未登记。
        /// </summary>
        public const string NUMERIC_FUNCTION_NOT_FOUND = "NUMERIC_FUNCTION_NOT_FOUND";

        /*
         * 循环与依赖类错误
         */
        /// <summary>
        /// 事件触发依赖中存在循环。
        /// </summary>
        public const string CYCLE_DETECTED = "CYCLE_DETECTED";
        /// <summary>
        /// 计划可直接触发自身。
        /// </summary>
        public const string SELF_TRIGGER = "SELF_TRIGGER";
        /// <summary>
        /// 触发依赖环跨越作用域边界。
        /// </summary>
        public const string CROSS_SCOPE_CYCLE = "CROSS_SCOPE_CYCLE";

        /*
         * UGC 限制类错误
         */
        /// <summary>
        /// 嵌套深度超出校验限制。
        /// </summary>
        public const string EXCEEDS_NESTING_DEPTH = "EXCEEDS_NESTING_DEPTH";
        /// <summary>
        /// 节点计数超出校验限制。
        /// </summary>
        public const string EXCEEDS_NODE_COUNT = "EXCEEDS_NODE_COUNT";
        /// <summary>
        /// 计算出的计划复杂度超限。
        /// </summary>
        public const string EXCEEDS_COMPLEXITY = "EXCEEDS_COMPLEXITY";
        /// <summary>
        /// 计划的动作数超出限制。
        /// </summary>
        public const string EXCEEDS_ACTION_COUNT = "EXCEEDS_ACTION_COUNT";
        /// <summary>
        /// 递归检查超出允许深度。
        /// </summary>
        public const string EXCEEDS_RECURSION_DEPTH = "EXCEEDS_RECURSION_DEPTH";

        /*
         * 语义类错误
         */
        /// <summary>
        /// 可用委托的确定性声明不满足策略。
        /// </summary>
        public const string DETERMINISM_MISMATCH = "DETERMINISM_MISMATCH";
        /// <summary>
        /// 需要动作的计划没有动作项。
        /// </summary>
        public const string EMPTY_ACTION_LIST = "EMPTY_ACTION_LIST";
        /// <summary>
        /// 计划阶段顺序不符合约束。
        /// </summary>
        public const string INVALID_PHASE_ORDER = "INVALID_PHASE_ORDER";
        /// <summary>
        /// 表达式结构或求值指令不合法。
        /// </summary>
        public const string INVALID_EXPRESSION = "INVALID_EXPRESSION";
        /// <summary>
        /// 动作声明的参数个数不受支持。
        /// </summary>
        public const string UNSUPPORTED_ACTION_ARITY = "UNSUPPORTED_ACTION_ARITY";
        /// <summary>
        /// 声明元数与已给定参数个数不一致。
        /// </summary>
        public const string ACTION_ARG_COUNT_MISMATCH = "ACTION_ARG_COUNT_MISMATCH";
        /// <summary>
        /// 动作参数不满足类型或来源限制。
        /// </summary>
        public const string INVALID_ACTION_ARGUMENT = "INVALID_ACTION_ARGUMENT";
        /// <summary>
        /// 动作配置的调度参数不合法。
        /// </summary>
        public const string INVALID_ACTION_SCHEDULE = "INVALID_ACTION_SCHEDULE";
        /// <summary>
        /// 动作请求了当前边界不支持的调度方式。
        /// </summary>
        public const string UNSUPPORTED_ACTION_SCHEDULE = "UNSUPPORTED_ACTION_SCHEDULE";
        /// <summary>
        /// 动作请求了当前执行边界不支持的策略。
        /// </summary>
        public const string UNSUPPORTED_ACTION_EXECUTION_POLICY = "UNSUPPORTED_ACTION_EXECUTION_POLICY";
        /// <summary>
        /// 动作的重试参数不合法。
        /// </summary>
        public const string INVALID_ACTION_RETRY = "INVALID_ACTION_RETRY";
        /// <summary>
        /// 计划级调度设置不合法。
        /// </summary>
        public const string INVALID_RULE_SCHEDULE = "INVALID_RULE_SCHEDULE";
        /// <summary>
        /// 计划存在含义不唯一的调度设置。
        /// </summary>
        public const string AMBIGUOUS_RULE_SCHEDULE = "AMBIGUOUS_RULE_SCHEDULE";
        /// <summary>
        /// 执行树节点不符合准入约束。
        /// </summary>
        public const string INVALID_EXECUTION_NODE = "INVALID_EXECUTION_NODE";
        /// <summary>
        /// 执行节点缺少需要的内容或分支。
        /// </summary>
        public const string EMPTY_EXECUTION_NODE = "EMPTY_EXECUTION_NODE";
        /// <summary>
        /// 执行节点的配置存在不可唯一解释的分支。
        /// </summary>
        public const string AMBIGUOUS_EXECUTION_NODE = "AMBIGUOUS_EXECUTION_NODE";
        /// <summary>
        /// 根目录入口没有对应的清单记录。
        /// </summary>
        public const string RUNTIME_COMPATIBILITY_ENTRY_MISSING = "RUNTIME_COMPATIBILITY_ENTRY_MISSING";
        /// <summary>
        /// 清单记录已没有对应的实际入口。
        /// </summary>
        public const string RUNTIME_COMPATIBILITY_ENTRY_STALE = "RUNTIME_COMPATIBILITY_ENTRY_STALE";

        /*
         * 警告
         */
        /// <summary>
        /// 计划复杂度虽可被接受但已达到警告阈值。
        /// </summary>
        public const string HIGH_COMPLEXITY = "HIGH_COMPLEXITY";
        /// <summary>
        /// 给定调度模式不使用所设置的动作调度参数。
        /// </summary>
        public const string UNUSED_ACTION_SCHEDULE_PARAM = "UNUSED_ACTION_SCHEDULE_PARAM";
        /// <summary>
        /// 当前动作执行策略不使用所设置的重试参数。
        /// </summary>
        public const string UNUSED_ACTION_RETRY = "UNUSED_ACTION_RETRY";
        /// <summary>
        /// 给定模式不使用所设置的计划级调度参数。
        /// </summary>
        public const string UNUSED_RULE_SCHEDULE_PARAM = "UNUSED_RULE_SCHEDULE_PARAM";
        /// <summary>
        /// 已声明的变量没有被对应计划引用。
        /// </summary>
        public const string UNUSED_VARIABLE = "UNUSED_VARIABLE";
        /// <summary>
        /// 表达式达到需要关注的复杂度。
        /// </summary>
        public const string COMPLEX_EXPRESSION = "COMPLEX_EXPRESSION";
    }
}
