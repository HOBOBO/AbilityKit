using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Context;
using AbilityKit.Triggering.Runtime.Plan;
using Xunit;

namespace AbilityKit.Triggering.Tests;

public sealed class TriggerPlanExecutionPathTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Predicate_expression_returns_the_same_result_on_both_paths(bool expected)
    {
        var expression = new PredicateExprPlan(new[] { BoolExprNode.Const(expected) });
        var trigger = new PlannedTrigger<object, ObservingContext>(new TriggerPlan<object>(0, 0, 1, predicateExpr: expression));
        var ctx = CreateContext(new ActionRegistry());

        Assert.Equal(expected, trigger.Evaluate(new object(), in ctx));
        Assert.Equal(expected, new PredicateExprTriggerPlanCondition(expression).Evaluate(new object(), in ctx));
        Assert.True(new PredicateExprTriggerPlanCondition(default).Evaluate(new object(), in ctx));
    }

    [Fact]
    public void Predicate_expression_enforces_determinism_on_both_paths()
    {
        var functionId = new FunctionId(17);
        var functions = new FunctionRegistry();
        functions.Register<Predicate0<object, ObservingContext>>(functionId, (_, _) => true, isDeterministic: false);
        var expression = new PredicateExprPlan(new[] { BoolExprNode.Function(functionId, 0) });
        var trigger = new PlannedTrigger<object, ObservingContext>(new TriggerPlan<object>(0, 0, 1, predicateExpr: expression));
        var condition = new PredicateExprTriggerPlanCondition(expression);
        var ctx = CreateContext(new ActionRegistry(), functions, requireDeterministic: true);

        var flatError = Assert.Throws<InvalidOperationException>(() => trigger.Evaluate(new object(), in ctx));
        var treeError = Assert.Throws<InvalidOperationException>(() => condition.Evaluate(new object(), in ctx));
        Assert.Contains("Non-deterministic", flatError.Message);
        Assert.Equal(flatError.Message, treeError.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Deterministic_policy_checks_action_registration_when_binding_both_paths(bool isDeterministic)
    {
        var actionId = new ActionId(18);
        var call = new ActionCallPlan(actionId);
        var flat = CreateTrigger(call);
        var leaf = new ActionCallTriggerPlanExecutable(call);
        var actions = new ActionRegistry();
        var calls = 0;
        actions.Register<NamedAction0<object, object, ObservingContext>>(
            actionId, (_, _, _) => calls++, isDeterministic);
        var context = CreateContext(actions, requireDeterministic: true);
        var args = new object();

        if (isDeterministic)
        {
            flat.Execute(args, in context);
            Assert.True(leaf.Execute(args, in context).IsSuccess);
            Assert.Equal(2, calls);
        }
        else
        {
            var flatError = Assert.Throws<InvalidOperationException>(() => flat.Execute(args, in context));
            var treeError = Assert.Throws<InvalidOperationException>(() => { leaf.Execute(args, in context); });
            Assert.Contains("Non-deterministic", flatError.Message);
            Assert.Equal(flatError.Message, treeError.Message);
            Assert.Equal(0, calls);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Action_arguments_are_shared_but_binding_lifetimes_remain_distinct(bool named)
    {
        var actionId = new ActionId(21);
        var args = new object();
        var argumentName = named ? "amount" : "0";
        var call = named
            ? ActionCallPlan.WithArgs(actionId, new Dictionary<string, ActionArgValue> { [argumentName] = ActionArgValue.OfConst(12, argumentName) })
            : new ActionCallPlan(actionId, 12d);
        var flat = CreateTrigger(call);
        var leaf = new ActionCallTriggerPlanExecutable(call, originalActionIndex: 7);
        var actions = new ActionRegistry();
        var ctx = CreateContext(actions);
        var calls = new List<string>();

        void Register(string version) => actions.Register<NamedAction1<object, object, ObservingContext>>(
            actionId, (payload, actionArgs, current) =>
            {
                Assert.Same(args, payload);
                Assert.Same(ctx.Context, current.Context);
                var values = Assert.IsType<NamedArgsDict>(actionArgs);
                Assert.True(values.TryGetValue(argumentName, out var value));
                Assert.Equal(12d, value.Ref.ConstValue);
                calls.Add(version);
            }, isDeterministic: true);

        Register("original");
        flat.Execute(in args, in ctx);
        Assert.Equal(1, leaf.Execute(args, in ctx).ExecutedCount);
        Register("replacement");
        flat.Execute(in args, in ctx);
        Assert.Equal(1, leaf.Execute(args, in ctx).ExecutedCount);

        Assert.Equal(new[] { "original", "original", "original", "replacement" }, calls);
        Assert.Equal(new[] { (0, actionId.Value, true), (7, actionId.Value, true), (0, actionId.Value, true), (7, actionId.Value, true) }, ctx.Context.Exited);
    }

    [Fact]
    public void Borrowed_arguments_isolate_nested_calls_and_clear_on_exception_and_rebind()
    {
        var id = new ActionId(25);
        var source = new Dictionary<string, ActionArgValue> { ["amount"] = ActionArgValue.OfConst(12, "amount") };
        var call = ActionCallPlan.WithArgs(id, source);
        var flat = CreateTrigger(call);
        var leaf = new ActionCallTriggerPlanExecutable(call);
        var actions = new ActionRegistry();
        var ctx = CreateContext(actions);
        NamedArgsDict? outer = null;
        NamedArgsDict? inner = null;
        var error = new InvalidOperationException("nested");
        actions.Register<NamedAction1<object, object, ObservingContext>>(id, (payload, raw, current) =>
        {
            var values = Assert.IsType<NamedArgsDict>(raw);
            if (payload is string)
            {
                inner = values;
                Assert.NotSame(outer, inner);
                Assert.Equal(24, values.InnerDict["amount"].Ref.ConstValue);
                throw error;
            }

            if (outer != null)
            {
                Assert.Same(outer, values);
                Assert.Equal(24, values.InnerDict["amount"].Ref.ConstValue);
                return;
            }

            outer = values;
            source["amount"] = ActionArgValue.OfConst(24, "amount");
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => { leaf.Execute("nested", in current); }));
            Assert.Empty(inner!.InnerDict);
            Assert.Equal(12, values.InnerDict["amount"].Ref.ConstValue);
        }, isDeterministic: true, borrowNamedArgs: true);

        flat.Execute(new object(), in ctx);
        Assert.Empty(outer!.InnerDict);
        var snapshots = new List<NamedArgsDict>();
        actions.Register<NamedAction1<object, object, ObservingContext>>(id,
            (_, raw, _) => snapshots.Add(Assert.IsType<NamedArgsDict>(raw)), isDeterministic: true);
        flat.Execute(new object(), in ctx);
        Assert.Empty(outer.InnerDict);
        leaf.Execute(new object(), in ctx);
        source["amount"] = ActionArgValue.OfConst(36, "amount");
        leaf.Execute(new object(), in ctx);
        Assert.NotSame(snapshots[0], snapshots[1]);
        Assert.Equal(24, snapshots[0].InnerDict["amount"].Ref.ConstValue);
        Assert.Equal(36, snapshots[1].InnerDict["amount"].Ref.ConstValue);
    }

    [Fact]
    public void Borrowed_tree_binding_and_named_arguments_allocate_nothing_after_warmup()
    {
        var id = new ActionId(26);
        var call = ActionCallPlan.WithArgs(id, new Dictionary<string, ActionArgValue> { ["value"] = ActionArgValue.OfConst(3, "value") });
        var leaf = new ActionCallTriggerPlanExecutable(call);
        var actions = new ActionRegistry();
        var ctx = CreateContext(actions);
        var payload = new object();
        double total = 0;
        actions.Register<NamedAction1<object, object, ObservingContext>>(id,
            (_, raw, _) => total += ((NamedArgsDict)raw).InnerDict["value"].Ref.ConstValue, true, borrowNamedArgs: true);
        ctx.Context.Entered.EnsureCapacity(128);
        ctx.Context.Exited.EnsureCapacity(128);
        for (var i = 0; i < 64; i++) leaf.Execute(payload, in ctx);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 64; i++) leaf.Execute(payload, in ctx);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(384, total);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void Flat_plan_resolves_all_actions_before_running_any_and_retries_after_binding_failure()
    {
        var first = new ActionId(23);
        var second = new ActionId(24);
        var plan = new TriggerPlan<object>(0, 0, actions: new[] { new ActionCallPlan(first), new ActionCallPlan(second) });
        var trigger = new PlannedTrigger<object, ObservingContext>(in plan);
        var registry = new ActionRegistry();
        var ctx = CreateContext(registry);
        var calls = new List<string>();

        void Register(ActionId id, string name) => registry.Register<NamedAction0<object, object, ObservingContext>>(
            id, (_, _, _) => calls.Add(name), isDeterministic: true);

        Register(first, "before failure");
        Assert.Throws<InvalidOperationException>(() => trigger.Execute(new object(), in ctx));
        Assert.Empty(calls);

        Register(first, "first");
        Register(second, "second");
        trigger.Execute(new object(), in ctx);
        Assert.Equal(new[] { "first", "second" }, calls);
    }

    [Fact]
    public void Action_failure_exits_each_scope_once_and_propagates_the_original_exception()
    {
        var actionId = new ActionId(22);
        var call = new ActionCallPlan(actionId);
        var flat = CreateTrigger(call);
        var leaf = new ActionCallTriggerPlanExecutable(call, originalActionIndex: 9);
        var error = new InvalidOperationException("fixture action failure");
        var actions = new ActionRegistry();
        actions.Register<NamedAction0<object, object, ObservingContext>>(actionId, (_, _, _) => throw error, isDeterministic: true);
        var ctx = CreateContext(actions);

        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => flat.Execute(new object(), in ctx)));
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => { leaf.Execute(new object(), in ctx); }));
        Assert.Equal(new[] { (0, actionId.Value), (9, actionId.Value) }, ctx.Context.Entered);
        Assert.Equal(new[] { (0, actionId.Value, false), (9, actionId.Value, false) }, ctx.Context.Exited);
    }

    private static PlannedTrigger<object, ObservingContext> CreateTrigger(ActionCallPlan call) =>
        new(new TriggerPlan<object>(0, 0, 2, actions: new[] { call }));

    private static ExecCtx<ObservingContext> CreateContext(ActionRegistry actions, FunctionRegistry? functions = null, bool requireDeterministic = false) =>
        new(new ObservingContext(), eventBus: new AbilityKit.Triggering.Eventing.EventBus(), functions: functions ?? new FunctionRegistry(), actions: actions,
            blackboards: null!, payloads: null!, idNames: null!, numericDomains: null!, numericFunctions: null!,
            policy: new ExecPolicy(requireDeterministic), control: new ExecutionControl());

    private sealed class ObservingContext : System.IServiceProvider, ITriggerActionExecutionScopeObserver
    {
        public List<(int Index, int Id)> Entered { get; } = new();
        public List<(int Index, int Id, bool Succeeded)> Exited { get; } = new();

        public object? GetService(Type serviceType) => serviceType == typeof(ITriggerActionExecutionScopeObserver) ? this : null;

        public void EnterActionExecution(int actionIndex, long actionId) => Entered.Add((actionIndex, (int)actionId));

        public void ExitActionExecution(int actionIndex, long actionId, bool succeeded) => Exited.Add((actionIndex, (int)actionId, succeeded));
    }
}
