using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Context;

namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// 旧式顺序组合节点，遇到失败或中断提前退出。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.Sequence, "Sequence", isComposite: true)]
    public sealed class SequenceExecutable : ISimpleExecutable, ISequenceExecutable, ICompositeExecutable
    {
        private readonly List<ISimpleExecutable> _children = new();

        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Sequence";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.Sequence, "Sequence", isComposite: true);
        /// <summary>
        /// 保存执行次序的可修改子列表；遍历期间不应修改。
        /// </summary>
        public List<ISimpleExecutable> Children => _children;
        /// <summary>
        /// 当前向组合遍历暴露的子节点数。
        /// </summary>
        public int ChildCount => _children.Count;

        /// <summary>
        /// 将子节点追加到现有执行序列并返回当前组合节点。
        /// </summary>
        public SequenceExecutable Add(ISimpleExecutable child)
        {
            _children.Add(child);
            return this;
        }

        /// <summary>
        /// 按给定次序追加非空子节点；空输入不改变当前列表。
        /// </summary>
        public SequenceExecutable AddRange(params ISimpleExecutable[] children)
        {
            if (children == null) return this;
            for (int i = 0; i < children.Length; i++) Add(children[i]);
            return this;
        }

        /// <summary>
        /// 按从零开始的索引访问子节点；无对应子节点时返回空引用。
        /// </summary>
        public ISimpleExecutable GetChild(int index) => index >= 0 && index < _children.Count ? _children[index] : null;

        /// <summary>
        /// 按顺序合并子结果；失败、中断或子异常会阻止继续遍历。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            var result = ExecutionResult.None;
            for (int i = 0; i < _children.Count; i++)
            {
                var child = _children[i];
                if (child == null) continue;

                try
                {
                    var childResult = child.Execute(ctx);
                    result = result.Merge(childResult);
                    if (childResult.IsFailed || childResult.IsInterrupted) return childResult;
                }
                catch (Exception ex)
                {
                    return ExecutionResult.Failed($"Sequence[{i}]: {ex.Message}");
                }
            }

            return result;
        }
    }

    /// <summary>
    /// 旧式候选选择节点，优先采用第一个成功分支，遇中断立即退出。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.Selector, "Selector", isComposite: true)]
    public sealed class SelectorExecutable : ISimpleExecutable, ISelectorExecutable, ICompositeExecutable
    {
        private readonly List<ISimpleExecutable> _children = new();

        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Selector";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.Selector, "Selector", isComposite: true);
        /// <summary>
        /// 保存执行次序的可修改子列表；遍历期间不应修改。
        /// </summary>
        public List<ISimpleExecutable> Children => _children;
        /// <summary>
        /// 当前向组合遍历暴露的子节点数。
        /// </summary>
        public int ChildCount => _children.Count;

        /// <summary>
        /// 将子节点追加到现有执行序列并返回当前组合节点。
        /// </summary>
        public SelectorExecutable Add(ISimpleExecutable child)
        {
            _children.Add(child);
            return this;
        }

        /// <summary>
        /// 按从零开始的索引访问子节点；无对应子节点时返回空引用。
        /// </summary>
        public ISimpleExecutable GetChild(int index) => index >= 0 && index < _children.Count ? _children[index] : null;

        /// <summary>
        /// 依次尝试分支直至成功或中断，否则返回最后记录的结果。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            ExecutionResult lastResult = ExecutionResult.Skipped("No children");
            for (int i = 0; i < _children.Count; i++)
            {
                var child = _children[i];
                if (child == null) continue;

                try
                {
                    var result = child.Execute(ctx);
                    if (result.IsSuccess) return result;
                    if (result.IsInterrupted) return result;
                    lastResult = result;
                }
                catch (Exception ex)
                {
                    lastResult = ExecutionResult.Failed($"Selector[{i}]: {ex.Message}");
                }
            }

            return lastResult;
        }
    }

    /// <summary>
    /// 按兼容模式顺序遍历多个子节点，不创建线程或并发任务。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.Parallel, "Parallel", isComposite: true)]
    public sealed class ParallelExecutable : ISimpleExecutable, IParallelExecutable, ICompositeExecutable
    {
        private readonly List<ISimpleExecutable> _children = new();

        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Parallel";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.Parallel, "Parallel", isComposite: true);
        /// <summary>
        /// 保存执行次序的可修改子列表；遍历期间不应修改。
        /// </summary>
        public List<ISimpleExecutable> Children => _children;
        /// <summary>
        /// 指定遇到成功或失败时是否应提前结束遍历。
        /// </summary>
        public ECompositeMode ParallelMode { get; set; } = ECompositeMode.Parallel;
        /// <summary>
        /// 保留的超时描述，当前同步遍历不据此等待或计时。
        /// </summary>
        public float TimeoutMs { get; set; }
        /// <summary>
        /// 当前向组合遍历暴露的子节点数。
        /// </summary>
        public int ChildCount => _children.Count;

        /// <summary>
        /// 将子节点追加到现有执行序列并返回当前组合节点。
        /// </summary>
        public ParallelExecutable Add(ISimpleExecutable child)
        {
            _children.Add(child);
            return this;
        }

        /// <summary>
        /// 按从零开始的索引访问子节点；无对应子节点时返回空引用。
        /// </summary>
        public ISimpleExecutable GetChild(int index) => index >= 0 && index < _children.Count ? _children[index] : null;

        /// <summary>
        /// 同步执行并汇总各子结果；中断或所选模式的终止条件满足时提前返回。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            var merged = ExecutionResult.None;
            var anySuccess = false;
            var anyFailure = false;
            ExecutionResult firstFailure = ExecutionResult.None;

            for (int i = 0; i < _children.Count; i++)
            {
                var child = _children[i];
                if (child == null) continue;

                ExecutionResult result;
                try
                {
                    result = child.Execute(ctx);
                }
                catch (Exception ex)
                {
                    result = ExecutionResult.Failed($"Parallel[{i}]: {ex.Message}");
                }

                if (result.IsInterrupted) return result;
                if (result.IsSuccess) anySuccess = true;
                if (result.IsFailed)
                {
                    anyFailure = true;
                    if (!firstFailure.IsFailed) firstFailure = result;
                    if (ParallelMode == ECompositeMode.ParallelSequence) return result;
                }

                if (ParallelMode == ECompositeMode.ParallelSelector && result.IsSuccess) return result;
                merged = merged.Merge(result);
            }

            if (ParallelMode == ECompositeMode.ParallelSelector)
                return anySuccess ? merged : (anyFailure ? firstFailure : ExecutionResult.Skipped("No successful parallel child"));

            if (anyFailure && ParallelMode != ECompositeMode.Parallel)
                return firstFailure;

            return merged;
        }
    }

    /// <summary>
    /// 通过条件后执行单个可选主体的兼容分支节点。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.If, "If", isComposite: true)]
    public sealed class IfExecutable : ISimpleExecutable, IConditionalExecutable, ICompositeExecutable
    {
        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "If";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.If, "If", isComposite: true);
        /// <summary>
        /// 决定主体是否执行的条件；为空时不会进入主体。
        /// </summary>
        public ICondition Condition { get; set; }
        /// <summary>
        /// 进入此节点后执行的主体，可以为空。
        /// </summary>
        public ISimpleExecutable Body { get; set; }
        /// <summary>
        /// 当前向组合遍历暴露的子节点数。
        /// </summary>
        public int ChildCount => Body != null ? 1 : 0;

        /// <summary>
        /// 配置条件及其主体，返回当前节点以便继续构建。
        /// </summary>
        public IfExecutable If(ICondition condition, ISimpleExecutable body)
        {
            Condition = condition;
            Body = body;
            return this;
        }

        /// <summary>
        /// 按从零开始的索引访问子节点；无对应子节点时返回空引用。
        /// </summary>
        public ISimpleExecutable GetChild(int index) => index == 0 ? Body : null;
        /// <summary>
        /// 条件通过时返回主体索引零，否则返回负一。
        /// </summary>
        public int EvaluateConditionIndex(ActionContext ctx) => Condition?.Evaluate(ctx).Passed == true ? 0 : -1;

        /// <summary>
        /// 条件不通过时跳过；通过且主体为空时返回零计数成功。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            if (EvaluateConditionIndex(ctx) < 0) return ExecutionResult.Skipped("Condition not passed");
            if (Body == null) return ExecutionResult.Success(0);
            try { return Body.Execute(ctx); }
            catch (Exception ex) { return ExecutionResult.Failed($"If.Body: {ex.Message}"); }
        }
    }

    /// <summary>
    /// 按声明顺序选择第一个满足条件的分支，均不满足时尝试默认分支。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.IfElse, "IfElse", isComposite: true)]
    public sealed class IfElseExecutable : ISimpleExecutable, IConditionalExecutable, ICompositeExecutable
    {
        private readonly List<Branch> _branches = new();
        private ISimpleExecutable _elseBody;

        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "IfElse";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.IfElse, "IfElse", isComposite: true);
        /// <summary>
        /// 当前向组合遍历暴露的子节点数。
        /// </summary>
        public int ChildCount => _branches.Count + (_elseBody != null ? 1 : 0);

        /// <summary>
        /// 向条件分支列表追加条件及对应的主体。
        /// </summary>
        public IfElseExecutable If(ICondition condition, ISimpleExecutable body)
        {
            _branches.Add(new Branch(condition, body));
            return this;
        }

        /// <summary>
        /// 追加后续条件分支；不改变已有最先匹配规则。
        /// </summary>
        public IfElseExecutable ElseIf(ICondition condition, ISimpleExecutable body) => If(condition, body);

        /// <summary>
        /// 设置所有条件不通过时使用的默认主体。
        /// </summary>
        public IfElseExecutable Else(ISimpleExecutable body)
        {
            _elseBody = body;
            return this;
        }

        /// <summary>
        /// 按从零开始的索引访问子节点；无对应子节点时返回空引用。
        /// </summary>
        public ISimpleExecutable GetChild(int index)
        {
            if (index >= 0 && index < _branches.Count) return _branches[index].Body;
            return index == _branches.Count ? _elseBody : null;
        }

        /// <summary>
        /// 返回第一个通过条件的分支索引，或默认分支所对应的位置。
        /// </summary>
        public int EvaluateConditionIndex(ActionContext ctx)
        {
            for (int i = 0; i < _branches.Count; i++)
            {
                if (_branches[i].Condition?.Evaluate(ctx).Passed == true) return i;
            }

            return _elseBody != null ? _branches.Count : -1;
        }

        /// <summary>
        /// 执行选中的分支，捕获主体异常并报告失败。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            var index = EvaluateConditionIndex(ctx);
            if (index < 0) return ExecutionResult.Skipped("No matching branch");
            var child = GetChild(index);
            if (child == null) return ExecutionResult.Success(0);

            try { return child.Execute(ctx); }
            catch (Exception ex) { return ExecutionResult.Failed($"IfElse[{index}]: {ex.Message}"); }
        }

        /// <summary>
        /// 保存一对条件与匹配时执行的主体。
        /// </summary>
        private readonly struct Branch
        {
            public readonly ICondition Condition;
            public readonly ISimpleExecutable Body;

            public Branch(ICondition condition, ISimpleExecutable body)
            {
                Condition = condition;
                Body = body;
            }
        }
    }

    /// <summary>
    /// 使用选择器返回的分支索引定位候选项；无可用项时使用默认主体。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.Switch, "Switch", isComposite: true)]
    public sealed class SwitchExecutable : ISimpleExecutable, ISwitchExecutable, ICompositeExecutable
    {
        private readonly List<ISimpleExecutable> _children = new();

        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Switch";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.Switch, "Switch", isComposite: true);
        /// <summary>
        /// 用于计算分支索引的回调；结果不是黑板值的自动匹配键。
        /// </summary>
        public Func<object, int> ValueSelector { get; set; }
        /// <summary>
        /// 没有找到对应子节点时尝试的默认主体。
        /// </summary>
        public ISimpleExecutable DefaultBody { get; set; }
        /// <summary>
        /// 当前向组合遍历暴露的子节点数。
        /// </summary>
        public int ChildCount => _children.Count;

        /// <summary>
        /// 将子节点追加到现有执行序列并返回当前组合节点。
        /// </summary>
        public SwitchExecutable Add(ISimpleExecutable child)
        {
            _children.Add(child);
            return this;
        }

        /// <summary>
        /// 登记候选分支并返回当前节点以便链式配置。
        /// </summary>
        public SwitchExecutable Case(int value, ISimpleExecutable body)
        {
            while (_children.Count <= value) _children.Add(null);
            _children[value] = body;
            return this;
        }

        /// <summary>
        /// 设置默认主体并返回当前节点。
        /// </summary>
        public SwitchExecutable Default(ISimpleExecutable body)
        {
            DefaultBody = body;
            return this;
        }

        /// <summary>
        /// 按从零开始的索引访问子节点；无对应子节点时返回空引用。
        /// </summary>
        public ISimpleExecutable GetChild(int index) => index >= 0 && index < _children.Count ? _children[index] : null;

        /// <summary>
        /// 选择一个候选或默认节点执行；均为空时返回跳过。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            var index = ValueSelector != null ? ValueSelector(ctx) : -1;
            var child = index >= 0 && index < _children.Count ? _children[index] : DefaultBody;
            if (child == null) return ExecutionResult.Skipped("No matching case");

            try { return child.Execute(ctx); }
            catch (Exception ex) { return ExecutionResult.Failed($"Switch[{index}]: {ex.Message}"); }
        }
    }

    /// <summary>
    /// 兼容随机选择节点，使用内部共享随机源，不能用于要求宿主可重演随机流的路径。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.RandomSelector, "RandomSelector", isComposite: true)]
    public sealed class RandomSelectorExecutable : ISimpleExecutable, ICompositeExecutable
    {
        private static readonly System.Random Random = new();
        private readonly List<ISimpleExecutable> _children = new();
        private readonly List<float> _weights = new();

        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "RandomSelector";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.RandomSelector, "RandomSelector", isComposite: true);
        /// <summary>
        /// 保存执行次序的可修改子列表；遍历期间不应修改。
        /// </summary>
        public List<ISimpleExecutable> Children => _children;
        /// <summary>
        /// 读取时复制权重数组，设置时替换内部权重列表；索引应与子节点对应。
        /// </summary>
        public float[] Weights { get => _weights.ToArray(); set { _weights.Clear(); if (value != null) _weights.AddRange(value); } }
        /// <summary>
        /// 当前向组合遍历暴露的子节点数。
        /// </summary>
        public int ChildCount => _children.Count;

        /// <summary>
        /// 同步追加子节点及其权重，非正权重归一为零。
        /// </summary>
        public RandomSelectorExecutable Add(ISimpleExecutable child, float weight = 1f)
        {
            _children.Add(child);
            _weights.Add(weight <= 0f ? 0f : weight);
            return this;
        }

        /// <summary>
        /// 按从零开始的索引访问子节点；无对应子节点时返回空引用。
        /// </summary>
        public ISimpleExecutable GetChild(int index) => index >= 0 && index < _children.Count ? _children[index] : null;

        /// <summary>
        /// 抽取并执行一个分支；总权重非正时在子节点中均匀选择。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            if (_children.Count == 0) return ExecutionResult.Skipped("No children");
            var index = SelectIndex();
            var child = GetChild(index);
            if (child == null) return ExecutionResult.Skipped($"Child[{index}] is null");

            try { return child.Execute(ctx); }
            catch (Exception ex) { return ExecutionResult.Failed($"RandomSelector[{index}]: {ex.Message}"); }
        }

        private int SelectIndex()
        {
            var total = 0f;
            for (int i = 0; i < _weights.Count; i++) total += _weights[i];
            if (total <= 0f) return Random.Next(_children.Count);

            var cursor = (float)(Random.NextDouble() * total);
            for (int i = 0; i < _weights.Count; i++)
            {
                cursor -= _weights[i];
                if (cursor <= 0f) return i;
            }

            return _children.Count - 1;
        }
    }

    /// <summary>
    /// 同步重复执行单个节点并累计成功次数；不安排跨帧调度。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.Repeat, "Repeat", isComposite: true)]
    public sealed class RepeatExecutable : ISimpleExecutable, ICompositeExecutable
    {
        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Repeat";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.Repeat, "Repeat", isComposite: true);
        /// <summary>
        /// 进入此节点后执行的主体，可以为空。
        /// </summary>
        public ISimpleExecutable Body { get; set; }
        /// <summary>
        /// 对主体的兼容别名；读写的是同一引用。
        /// </summary>
        public ISimpleExecutable Child { get => Body; set => Body = value; }
        /// <summary>
        /// 最大循环轮数；非正时不进入循环。
        /// </summary>
        public int Count { get; set; } = 1;
        /// <summary>
        /// 决定子节点普通失败是否提前退出；中断始终退出。
        /// </summary>
        public bool StopOnFailure { get; set; } = true;
        /// <summary>
        /// 当前向组合遍历暴露的子节点数。
        /// </summary>
        public int ChildCount => Body != null ? 1 : 0;

        /// <summary>
        /// 按从零开始的索引访问子节点；无对应子节点时返回空引用。
        /// </summary>
        public ISimpleExecutable GetChild(int index) => index == 0 ? Body : null;

        /// <summary>
        /// 按轮次执行主体，累加成功计数并按配置处理失败。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            if (Body == null) return ExecutionResult.Skipped("No child to repeat");

            var executed = 0;
            var iterations = Math.Max(0, Count);
            for (int i = 0; i < iterations; i++)
            {
                ExecutionResult result;
                try { result = Body.Execute(ctx); }
                catch (Exception ex) { return ExecutionResult.Failed($"Repeat[{i}]: {ex.Message}"); }

                if (result.IsInterrupted) return result;
                if (result.IsSuccess) executed += result.ExecutedCount;
                if (result.IsFailed && StopOnFailure) return result;
            }

            return ExecutionResult.Success(executed);
        }
    }

    /// <summary>
    /// 按子节点结果循环，达到结果目标、上限或中断时结束。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.Until, "Until", isComposite: true)]
    public sealed class UntilExecutable : ISimpleExecutable, ICompositeExecutable
    {
        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Until";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.Until, "Until", isComposite: true);
        /// <summary>
        /// 进入此节点后执行的主体，可以为空。
        /// </summary>
        public ISimpleExecutable Body { get; set; }
        /// <summary>
        /// 对主体的兼容别名；读写的是同一引用。
        /// </summary>
        public ISimpleExecutable Child { get => Body; set => Body = value; }
        /// <summary>
        /// 限制本次调用的循环轮数；非正数不进入循环。
        /// </summary>
        public int MaxIterations { get; set; } = 10;
        /// <summary>
        /// 选择将子节点成功或失败作为终止目标。
        /// </summary>
        public bool UntilSuccess { get; set; } = true;
        /// <summary>
        /// 当前向组合遍历暴露的子节点数。
        /// </summary>
        public int ChildCount => Body != null ? 1 : 0;

        /// <summary>
        /// 按从零开始的索引访问子节点；无对应子节点时返回空引用。
        /// </summary>
        public ISimpleExecutable GetChild(int index) => index == 0 ? Body : null;

        /// <summary>
        /// 执行主体直至取得所需结果或达到上限，子异常转换为失败。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            if (Body == null) return ExecutionResult.Skipped("No child");

            var iterations = Math.Max(0, MaxIterations);
            for (int i = 0; i < iterations; i++)
            {
                ExecutionResult result;
                try { result = Body.Execute(ctx); }
                catch (Exception ex) { return ExecutionResult.Failed($"Until[{i}]: {ex.Message}"); }

                if (result.IsInterrupted) return result;
                if (UntilSuccess && result.IsSuccess) return ExecutionResult.Success(i + 1);
                if (!UntilSuccess && result.IsFailed) return ExecutionResult.Success(i + 1);
            }

            return ExecutionResult.Skipped($"Until reached max iterations {MaxIterations}");
        }
    }
}
