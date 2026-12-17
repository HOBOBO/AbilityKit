using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Dispatcher;
using AbilityKit.Triggering.Runtime.Plan;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Triggering;

public sealed class MobaTriggerPlanExecutionRunnerTests
{
    private static readonly FunctionId Predicate = new(7001);
    private static readonly ActionId First = new(7002);
    private static readonly ActionId Delayed = new(7003);

    [Theory]
    [InlineData(true, false, false, true, true, "Executed")]
    [InlineData(false, true, false, true, false, "PredicateMiss")]
    [InlineData(false, false, false, false, false, "PredicateMiss")]
    [InlineData(true, false, true, true, false, "StoppedBeforeActions")]
    [InlineData(false, true, true, false, false, "StoppedBeforeActions")]
    public void Execution_root_preserves_predicate_and_short_circuit_outcomes(bool predicateResult,
        bool predicateMissIsSuccess, bool stopPropagation, bool expectedResult, bool expectRoot, string expectedStatus)
    {
        var calls = new List<string>();
        var payload = new object();
        var functions = new FunctionRegistry();
        var control = new ExecutionControl();
        functions.Register<Predicate0<object, IWorldResolver>>(Predicate, (args, ctx) =>
        {
            Assert.Same(payload, args);
            Assert.Same(control, ctx.Control);
            calls.Add("predicate");
            if (stopPropagation) ctx.Control.StopAll();
            return predicateResult;
        }, isDeterministic: true);
        var actions = new ActionRegistry();
        actions.Register<NamedAction0<object, object, IWorldResolver>>(First, (_, _, _) => calls.Add("root"), isDeterministic: true);
        var plan = new TriggerPlan<object>(0, 0, 7004, Predicate, predicateArgs: null,
            actions: [new ActionCallPlan(Delayed).WithSchedule(EActionScheduleMode.Delayed, 10f)]);
        var context = CreateContext(functions, actions, control);
        var root = new ActionCallTriggerPlanExecutable(new ActionCallPlan(First));

        var result = new MobaTriggerPlanExecutionRunner().Execute(plan, root, true, payload, in context, control, predicateMissIsSuccess);

        Assert.Equal(expectedResult, result.Succeeded);
        Assert.Equal(expectedStatus, result.Status.ToString());
        Assert.Equal(expectRoot ? new[] { "predicate", "root" } : new[] { "predicate" }, calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Both_plan_paths_keep_the_first_action_rejection_reason(bool useExecutionRoot)
    {
        var control = new ExecutionControl();
        var actions = new ActionRegistry();
        actions.Register<NamedAction0<object, object, IWorldResolver>>(First,
            (_, _, ctx) =>
            {
                ctx.Control.RejectAction("rejected");
                ctx.Control.RejectAction("subsequent rejection");
            }, isDeterministic: true);
        var context = CreateContext(new FunctionRegistry(), actions, control);
        var action = new ActionCallPlan(First);
        var root = useExecutionRoot ? new ActionCallTriggerPlanExecutable(action) : null;
        var plan = new TriggerPlan<object>(0, 0, 7004, actions: [action]);

        var result = new MobaTriggerPlanExecutionRunner().Execute(plan, root, useExecutionRoot,
            new object(), in context, control, predicateMissIsSuccess: true);
        Assert.False(result.Succeeded);
        Assert.Equal(MobaTriggerPlanRunStatus.ActionRejected, result.Status);
        Assert.Equal("rejected", result.Reason);
    }

    [Fact]
    public void Flat_plan_keeps_immediate_and_delayed_actions_on_the_original_scheduler()
    {
        var calls = new List<ActionId>();
        var payload = new object();
        var actions = new ActionRegistry();
        actions.Register<NamedAction0<object, object, IWorldResolver>>(First,
            (args, _, _) => { Assert.Same(payload, args); calls.Add(First); }, isDeterministic: true);
        actions.Register<NamedAction0<object, object, IWorldResolver>>(Delayed,
            (args, _, _) => { Assert.Same(payload, args); calls.Add(Delayed); }, isDeterministic: true);
        var control = new ExecutionControl();
        var scheduler = new RecordingScheduler();
        var context = CreateContext(new FunctionRegistry(), actions, control, scheduler);
        var plan = new TriggerPlan<object>(0, 0, 7005,
            actions: [new ActionCallPlan(First), new ActionCallPlan(Delayed).WithSchedule(EActionScheduleMode.Delayed, 10f)]);

        Assert.True(new MobaTriggerPlanExecutionRunner().Execute(plan, null, false, payload, in context, control, predicateMissIsSuccess: false).Succeeded);
        Assert.Equal(new[] { First }, calls);
        Assert.Equal(plan.TriggerId, scheduler.TriggerId);
        scheduler.RunDelayed();
        Assert.Equal(new[] { First, Delayed }, calls);
    }

    private static ExecCtx<IWorldResolver> CreateContext(FunctionRegistry functions, ActionRegistry actions,
        ExecutionControl control, IFlatActionScheduler scheduler = null) =>
        new(null, new EventBus(), functions, actions, blackboards: null, payloads: null, idNames: null,
            numericDomains: null, numericFunctions: null, policy: default, control: control, flatActionScheduler: scheduler);

    private sealed class RecordingScheduler : IFlatActionScheduler, IFlatActionScheduleGroup
    {
        private Action _pending;
        public int TriggerId { get; private set; }

        public IFlatActionScheduleGroup BindPlan(int triggerId, object owner, ReadOnlySpan<ActionCallPlan> actions)
        {
            Assert.NotNull(owner);
            Assert.Equal(2, actions.Length);
            TriggerId = triggerId;
            return this;
        }

        public void RegisterOrReplace(int planIndex, in ActionCallPlan plan,
            Action<object, ITriggerDispatcherContext> action, TriggerPredicate<object> condition, object boundArgs)
        {
            Assert.Equal(1, planIndex);
            Assert.Equal(10f, plan.Schedule.Param);
            Assert.Null(_pending);
            _pending = () =>
            {
                if (condition == null || condition(boundArgs, null)) action(boundArgs, null);
            };
        }

        public void RunDelayed()
        {
            Assert.NotNull(_pending);
            _pending();
        }
    }
}
