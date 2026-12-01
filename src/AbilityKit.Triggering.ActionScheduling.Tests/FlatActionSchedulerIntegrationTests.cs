using AbilityKit.Core.Eventing;
using AbilityKit.Core.Pooling;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.ActionScheduler;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Dispatcher;
using AbilityKit.Triggering.Runtime.Plan;
using Xunit;

namespace AbilityKit.Triggering.ActionScheduling.Tests;

public sealed class FlatActionSchedulerIntegrationTests
{
    private static readonly EventKey<object> Event = new(9121);
    private static readonly ActionId Immediate = new(9122);
    private static readonly ActionId Delayed = new(9123);
    private const int PlanId = 9124;

    [Fact]
    public void Registered_plan_waits_for_the_configured_manager_and_deadline()
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var manager = new ActionSchedulerManager();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(calls), flatActionScheduler: manager);
        var plan = CreateMixedPlan();
        using var registration = runner.RegisterPlan(Event, in plan);

        bus.Publish(Event, new object());
        new ActionSchedulerManager().Update(10f, null!);
        manager.Update(9f, null!);
        Assert.Equal(new[] { Immediate }, calls);

        manager.Update(1f, null!);
        manager.Update(10f, null!);
        Assert.Equal(new[] { Immediate, Delayed }, calls);
    }

    [Fact]
    public void Zero_delta_runs_eligible_actions_and_reclaims_completed_slots_without_advancing_delays()
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var manager = new ActionSchedulerManager();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(calls), flatActionScheduler: manager);
        var continuous = new ActionCallPlan(Immediate).WithSchedule(EActionScheduleMode.Continuous, 0f, 2);
        var plan = new TriggerPlan<object>(0, 0, PlanId, actions: new[] { continuous, Delayed.Delayed(10f) });
        using var registration = runner.RegisterPlan(Event, in plan);

        bus.Publish(Event, new object());
        Assert.Empty(calls);
        manager.Update(0f, null!);
        Assert.Equal(Immediate, Assert.Single(calls));
        manager.Update(0f, null!);
        Assert.Equal(new[] { Immediate, Immediate }, calls);

        manager.Update(0f, null!);
        Assert.Equal(new[] { Immediate, Immediate }, calls);
        Assert.Equal(1, manager.TotalActionCount);
        manager.Update(9f, null!);
        Assert.Equal(new[] { Immediate, Immediate }, calls);
        manager.Update(1f, null!);
        Assert.Equal(new[] { Immediate, Immediate, Delayed }, calls);
        manager.Update(0f, null!);
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Theory]
    [InlineData(0f, 2, 2, 0)]
    [InlineData(10f, 2, 2, 0)]
    [InlineData(10f, -1, 3, 1)]
    public void Continuous_action_respects_execution_limit_and_keeps_unlimited_mode(
        float intervalMs, int maxExecutions, int expectedCalls, int expectedPending)
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var manager = new ActionSchedulerManager();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(calls), flatActionScheduler: manager);
        var continuous = new ActionCallPlan(Delayed).WithSchedule(EActionScheduleMode.Continuous, intervalMs, maxExecutions);
        var plan = new TriggerPlan<object>(0, 0, PlanId, actions: new[] { continuous });
        using var registration = runner.RegisterPlan(Event, in plan);

        bus.Publish(Event, new object());
        Assert.Empty(calls);
        manager.Update(10f, null!);
        Assert.Equal(Delayed, Assert.Single(calls));
        manager.Update(10f, null!);
        Assert.Equal(2, calls.Count);
        manager.Update(10f, null!);

        Assert.Equal(Enumerable.Repeat(Delayed, expectedCalls), calls);
        Assert.Equal(expectedPending, manager.TotalActionCount);
        Assert.Equal(expectedPending, manager.SchedulerCount);
        manager.Clear();
    }

    [Theory]
    [InlineData(EActionScheduleMode.Periodic)]
    [InlineData(EActionScheduleMode.Continuous)]
    public void Repeating_action_skips_missed_intervals_and_restarts_from_the_actual_execution(EActionScheduleMode mode)
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var manager = new ActionSchedulerManager();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(calls), flatActionScheduler: manager);
        var repeating = new ActionCallPlan(Delayed).WithSchedule(mode, 10f, 2);
        var plan = new TriggerPlan<object>(0, 0, PlanId, actions: new[] { repeating });
        using var registration = runner.RegisterPlan(Event, in plan);

        bus.Publish(Event, new object());
        manager.Update(35f, null!);
        Assert.Equal(Delayed, Assert.Single(calls));
        Assert.Equal(1, manager.TotalActionCount);

        manager.Update(0f, null!);
        Assert.Equal(Delayed, Assert.Single(calls));
        manager.Update(5f, null!);
        Assert.Equal(Delayed, Assert.Single(calls));
        manager.Update(4f, null!);
        Assert.Equal(Delayed, Assert.Single(calls));
        manager.Update(1f, null!);
        Assert.Equal(new[] { Delayed, Delayed }, calls);

        manager.Update(0f, null!);
        Assert.Equal(new[] { Delayed, Delayed }, calls);
        Assert.Equal(0, manager.TotalActionCount);
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Theory]
    [InlineData(EActionScheduleMode.Periodic)]
    [InlineData(EActionScheduleMode.Continuous)]
    public void Repeating_action_keeps_millisecond_steps_after_long_elapsed_time(EActionScheduleMode mode)
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var manager = new ActionSchedulerManager();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(calls), flatActionScheduler: manager);
        var repeating = new ActionCallPlan(Delayed).WithSchedule(mode, 2f, 2);
        var plan = new TriggerPlan<object>(0, 0, PlanId, actions: new[] { repeating });
        using var registration = runner.RegisterPlan(Event, in plan);

        bus.Publish(Event, new object());
        manager.Update(16_777_216f, null!);
        Assert.Equal(Delayed, Assert.Single(calls));

        manager.Update(1f, null!);
        Assert.Equal(Delayed, Assert.Single(calls));
        manager.Update(1f, null!);
        Assert.Equal(new[] { Delayed, Delayed }, calls);
        manager.Update(0f, null!);
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Delayed_retry_preserves_short_deadlines_after_long_elapsed_time(bool pooled)
    {
        using var pools = pooled ? new ActionSchedulerPools() : null;
        var bus = new EventBus();
        var attempts = 0;
        var actions = new ActionRegistry();
        actions.Register<NamedAction0<object, object, object>>(Delayed, (_, _, _) =>
        {
            if (++attempts == 1) throw new InvalidOperationException("首次执行失败");
        }, isDeterministic: true);
        var manager = new ActionSchedulerManager(pools!);
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), actions, flatActionScheduler: manager);
        var retrying = Delayed.Delayed(10f).WithRetry(maxRetries: 1, retryDelayMs: 1f);
        var plan = new TriggerPlan<object>(0, 0, PlanId, actions: new[] { retrying });
        using var registration = runner.RegisterPlan(Event, in plan);

        bus.Publish(Event, new object());
        manager.Update(16_777_216f, null!);
        Assert.Equal(1, attempts);

        manager.Update(0f, null!);
        Assert.Equal(1, attempts);
        manager.Update(1f, null!);
        Assert.Equal(2, attempts);
        manager.Update(0f, null!);
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Theory]
    [InlineData(EActionScheduleMode.Timeline, EActionExecutionPolicy.Immediate, "调度模式 Timeline")]
    [InlineData(EActionScheduleMode.Delayed, EActionExecutionPolicy.WithRollback, "执行策略 WithRollback")]
    [InlineData((EActionScheduleMode)255, EActionExecutionPolicy.Immediate, "调度模式 255")]
    [InlineData(EActionScheduleMode.Delayed, (EActionExecutionPolicy)255, "执行策略 255")]
    public void Dispatch_rejects_unsupported_scheduling_before_any_action_or_group_is_created(
        EActionScheduleMode mode, EActionExecutionPolicy policy, string expectedDiagnostic)
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var manager = new ActionSchedulerManager();
        var observer = new ActionFailureObserver();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(calls), observer: observer, flatActionScheduler: manager);
        var invalid = Delayed.Delayed(10f).WithSchedule(mode, 10f).WithExecutionPolicy(policy);
        var plan = new TriggerPlan<object>(0, 0, PlanId,
            actions: new[] { new ActionCallPlan(Immediate), Delayed.Delayed(10f), invalid });
        using var registration = runner.RegisterPlan(Event, in plan);

        bus.Publish(Event, new object());

        var report = Assert.Single(observer.Failures);
        Assert.Contains($"TriggerId={PlanId}, Actions[2]", report.Message);
        Assert.Contains(expectedDiagnostic, report.Message);
        Assert.Equal(0, manager.SchedulerCount);
        Assert.Equal(0, manager.TotalActionCount);
        manager.Update(10f, null!);
        Assert.Empty(calls);
    }

    [Fact]
    public void Dispatch_reports_old_slot_cleanup_failure_but_runs_the_committed_replacement()
    {
        using var pools = new ActionSchedulerPools();
        var failNextReturn = false;
        var failure = new InvalidOperationException("旧槽实例归还失败");
        pools.Scope.GetPool(new PoolKey("triggering.action-instance"), () => new ActionInstance(), onRelease: _ =>
        {
            if (!failNextReturn) return;
            failNextReturn = false;
            throw failure;
        });

        var bus = new EventBus();
        var manager = new ActionSchedulerManager(pools);
        var observer = new ActionFailureObserver();
        var calls = new List<(ActionId Action, object Payload)>();
        var trailingAction = new ActionId(9126);
        var actions = new ActionRegistry();
        foreach (var id in new[] { Immediate, Delayed, trailingAction })
            actions.Register<NamedAction0<object, object, object>>(id, (payload, _, _) => calls.Add((id, payload)), isDeterministic: true);

        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), actions, observer: observer, flatActionScheduler: manager);
        var plan = new TriggerPlan<object>(0, 0, PlanId,
            actions: new[] { new ActionCallPlan(Immediate), Delayed.Delayed(10f), new ActionCallPlan(trailingAction) });
        using var registration = runner.RegisterPlan(Event, in plan);

        var originalPayload = new object();
        var replacementPayload = new object();
        bus.Publish(Event, originalPayload);
        manager.Update(5f, null!);
        Assert.Empty(observer.Failures);

        failNextReturn = true;
        bus.Publish(Event, replacementPayload);

        var report = Assert.Single(observer.Failures);
        Assert.Same(replacementPayload, report.Payload);
        Assert.Equal(failure.Message, report.Message);
        Assert.Equal(1, manager.TotalActionCount);

        manager.Update(9f, null!);
        var immediateCalls = new[] { (Immediate, originalPayload), (trailingAction, originalPayload), (Immediate, replacementPayload) };
        Assert.Equal(immediateCalls, calls);

        manager.Update(1f, null!);
        manager.Update(10f, null!);
        Assert.Equal(immediateCalls.Append((Delayed, replacementPayload)), calls);
        Assert.Equal(0, manager.TotalActionCount);
        Assert.Single(observer.Failures);
    }

    [Fact]
    public void Conflicting_plan_cannot_run_partial_actions_or_replace_another_plans_slot()
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var manager = new ActionSchedulerManager();
        var context = CreateContext(bus, CreateActions(calls), manager);
        var firstPlan = CreateMixedPlan();
        var secondPlan = CreateMixedPlan(new TriggerExecutionControlPlan(ETriggerExecutionMode.Once));
        var first = new PlannedTrigger<object, object>(in firstPlan);
        var second = new PlannedTrigger<object, object>(in secondPlan);

        first.Execute(new object(), in context);
        manager.Update(5f, null!);
        var failure = Assert.Throws<InvalidOperationException>(() => second.Execute(new object(), in context));
        Assert.Contains($"TriggerId={PlanId}", failure.Message);
        Assert.Equal(new[] { Immediate }, calls);
        Assert.Equal(1, manager.TotalActionCount);
        manager.Update(5f, null!);
        Assert.Equal(new[] { Immediate, Delayed }, calls);

        Assert.True(manager.RemoveScheduler(PlanId));
        second.Execute(new object(), in context);
        manager.Update(10f, null!);
        Assert.Equal(new[] { Immediate, Delayed, Immediate, Delayed }, calls);
    }

    [Fact]
    public void Unsubscribing_leaves_pending_actions_until_host_removes_the_group()
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var manager = new ActionSchedulerManager();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(calls), flatActionScheduler: manager);
        var plan = CreateMixedPlan();
        using (runner.RegisterPlan(Event, in plan))
            bus.Publish(Event, new object());

        Assert.False(bus.HasSubscribers(Event));
        Assert.Equal(1, manager.TotalActionCount);
        Assert.True(manager.RemoveScheduler(PlanId));
        manager.Update(10f, null!);
        Assert.Equal(new[] { Immediate }, calls);
        Assert.Equal(0, manager.TotalActionCount);
    }

    [Theory]
    [InlineData(ETriggerExecutionMode.Once)]
    [InlineData(ETriggerExecutionMode.Always)]
    public void Delayed_action_and_condition_use_the_context_of_the_accepted_registration(ETriggerExecutionMode mode)
    {
        var manager = new ActionSchedulerManager();
        var functions = new FunctionRegistry();
        var actions = new ActionRegistry();
        var predicate = new FunctionId(9125);
        var conditionCalls = new List<(string Payload, string Context, ExecutionControl Control, float TimeMs)>();
        var actionCalls = new List<(string Payload, string Context, ExecutionControl Control, float TimeMs)>();
        functions.Register<Predicate0<string, string>>(predicate, (payload, ctx) =>
        {
            conditionCalls.Add((payload, ctx.Context, ctx.Control, ctx.Policy.TotalTimeMs));
            return true;
        }, isDeterministic: true);
        actions.Register<NamedAction0<string, object, string>>(Delayed, (payload, _, ctx) =>
            actionCalls.Add((payload, ctx.Context, ctx.Control, ctx.Policy.TotalTimeMs)), isDeterministic: true);

        var plan = new TriggerPlan<string>(0, 0, PlanId, predicate, predicateArgs: null!,
            actions: new[] { Delayed.Delayed(10f) }, executionControl: new TriggerExecutionControlPlan(mode));
        var trigger = new PlannedTrigger<string, string>(in plan);
        var first = CreateActivation("首次上下文", 100f);
        var second = CreateActivation("后续上下文", 200f);
        var tickControl = new ExecutionControl();

        trigger.Execute("首次参数", in first);
        manager.Update(5f, null!, tickControl);
        trigger.Execute("后续参数", in second);
        manager.Update(4f, null!, tickControl);
        Assert.Empty(conditionCalls);
        Assert.Empty(actionCalls);

        var once = mode == ETriggerExecutionMode.Once;
        manager.Update(1f, null!, tickControl);
        if (!once)
        {
            Assert.Empty(conditionCalls);
            Assert.Empty(actionCalls);
            manager.Update(5f, null!, tickControl);
        }

        var expected = once
            ? ("首次参数", first.Context, first.Control, first.Policy.TotalTimeMs)
            : ("后续参数", second.Context, second.Control, second.Policy.TotalTimeMs);
        Assert.Equal(expected, Assert.Single(conditionCalls));
        Assert.Equal(expected, Assert.Single(actionCalls));

        ExecCtx<string> CreateActivation(string context, float timeMs) =>
            new(context, null!, functions, actions, blackboards: null!, payloads: null!, idNames: null!,
                numericDomains: null!, numericFunctions: null!, policy: new ExecPolicy(false, totalTimeMs: timeMs),
                control: new ExecutionControl(), flatActionScheduler: manager);
    }

    private static TriggerPlan<object> CreateMixedPlan(TriggerExecutionControlPlan control = default) =>
        new(0, 0, PlanId, actions: new[] { new ActionCallPlan(Immediate), Delayed.Delayed(10f) }, executionControl: control);

    private static ActionRegistry CreateActions(List<ActionId> calls, Action<object>? observeDelayedContext = null)
    {
        var actions = new ActionRegistry();
        actions.Register<NamedAction0<object, object, object>>(Immediate, (_, _, _) => calls.Add(Immediate), isDeterministic: true);
        actions.Register<NamedAction0<object, object, object>>(Delayed, (_, _, ctx) =>
        {
            calls.Add(Delayed);
            observeDelayedContext?.Invoke(ctx.Context);
        }, isDeterministic: true);
        return actions;
    }

    private static ExecCtx<object> CreateContext(EventBus bus, ActionRegistry actions, ActionSchedulerManager manager) =>
        new(new object(), bus, new FunctionRegistry(), actions,
            blackboards: null!, payloads: null!, idNames: null!, numericDomains: null!, numericFunctions: null!,
            policy: default, control: new ExecutionControl(), flatActionScheduler: manager);

    private sealed class ActionFailureObserver : ITriggerObserver<object>
    {
        public List<(object? Payload, string Message)> Failures { get; } = new();

        public void OnActionFailed<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order,
            int actionId, string actionName, int actionIndex, int totalActions, string errorMessage, in ExecCtx<object> ctx) =>
            Failures.Add((args, errorMessage));

        public void OnEvaluate<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, bool passed, in ExecCtx<object> ctx) { }
        public void OnExecute<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, in ExecCtx<object> ctx) { }
        public void OnShortCircuit<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, ETriggerShortCircuitReason reason, in ExecCtx<object> ctx) { }
        public void OnConditionPassed<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName, in ExecCtx<object> ctx) { }
        public void OnConditionFailed<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName, in ExecCtx<object> ctx) { }
        public void OnActionExecuting<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, in ExecCtx<object> ctx) { }
        public void OnActionExecuted<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, bool wasInterrupted, in ExecCtx<object> ctx) { }
    }
}
