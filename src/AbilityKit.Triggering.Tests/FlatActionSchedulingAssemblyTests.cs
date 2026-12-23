using System.Reflection;
using System.Runtime.CompilerServices;
using AbilityKit.Core.Eventing;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Dispatcher;
using AbilityKit.Triggering.Runtime.Plan;
using Xunit;

namespace AbilityKit.Triggering.Tests;

public sealed class FlatActionSchedulingAssemblyTests
{
    private static readonly EventKey<object> Event = new(9121);
    private static readonly ActionId Immediate = new(9122);
    private static readonly ActionId Delayed = new(9123);
    private const int PlanId = 9124;

    [Fact]
    public void Core_runtime_does_not_reference_or_export_the_optional_scheduler()
    {
        var core = typeof(TriggerRunner<>).Assembly;

        Assert.DoesNotContain(core.GetReferencedAssemblies(), name => name.Name == "AbilityKit.Triggering.ActionScheduling");
        Assert.DoesNotContain(core.GetExportedTypes(), type => type.Namespace == "AbilityKit.Triggering.Runtime.ActionScheduler");
    }

    [Fact]
    public void Optional_scheduler_is_not_a_friend_of_its_core_dependencies()
    {
        var assemblies = new[] { typeof(TriggerRunner<>).Assembly, typeof(EventKey<>).Assembly };

        foreach (var assembly in assemblies)
        {
            Assert.DoesNotContain(assembly.GetCustomAttributes<InternalsVisibleToAttribute>(),
                attribute => new AssemblyName(attribute.AssemblyName).Name == "AbilityKit.Triggering.ActionScheduling");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plan_registration_without_manager_rejects_before_subscribing(bool dynamicRegistration)
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(calls));
        var mixed = CreateMixedPlan();

        void RegisterMixed()
        {
            using var registration = dynamicRegistration
                ? runner.RegisterPlan(Event.IntId, typeof(object), in mixed)
                : runner.RegisterPlan(Event, in mixed);
        }

        AssertMissingManager(Assert.Throws<InvalidOperationException>(RegisterMixed));
        Assert.False(bus.HasSubscribers(Event));

        var immediate = new TriggerPlan<object>(0, 0, 1, actions: new[] { new ActionCallPlan(Immediate) });
        using var existing = runner.RegisterPlan(Event, in immediate);
        AssertMissingManager(Assert.Throws<InvalidOperationException>(RegisterMixed));
        bus.Publish(Event, new object());
        Assert.Equal(new[] { Immediate }, calls);
    }

    [Fact]
    public void Typed_and_dynamic_root_registration_share_effective_plan_contract()
    {
        var bus = new EventBus();
        var rootCalls = new List<(string Name, int Value)>();
        var flatCalls = new List<ActionId>();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(flatCalls));
        var key = new EventKey<int>(Event.IntId);
        var control = new TriggerExecutionControlPlan(ETriggerExecutionMode.Once);
        var firstPlan = new TriggerPlan<object>(0, 10, PlanId, actions: CreateMixedPlan().Actions, executionControl: in control);
        var secondPlan = new TriggerPlan<object>(0, 1, PlanId + 1, actions: CreateMixedPlan().Actions);
        var firstRoot = new RecordingRoot("first", rootCalls);
        var secondRoot = new RecordingRoot("second", rootCalls);
        var typed = secondPlan.AsArgs<int>();

        using var second = runner.RegisterPlan(key, in typed, secondRoot);
        using var first = runner.RegisterPlan(key.IntId, typeof(int), in firstPlan, firstRoot);
        Assert.True(bus.HasSubscribers(key));
        Assert.False(bus.HasSubscribers(Event));
        bus.Publish(key, 12);
        bus.Publish(key, 34);
        Assert.Equal(new[] { ("first", 12), ("second", 12), ("second", 34) }, rootCalls);
        Assert.Empty(flatCalls);
        first.Dispose();
        second.Dispose();
        Assert.False(bus.HasSubscribers(key));
        bus.Publish(key, 56);
        Assert.Equal(3, rootCalls.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_null_root_still_requires_flat_action_scheduler(bool dynamicRegistration)
    {
        var bus = new EventBus();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), new ActionRegistry());
        var mixed = CreateMixedPlan();
        var error = Assert.Throws<InvalidOperationException>(() =>
        {
            using var registration = dynamicRegistration
                ? runner.RegisterPlan(Event.IntId, typeof(object), in mixed, executionRoot: null!)
                : runner.RegisterPlan(Event, in mixed, executionRoot: null!);
        });
        AssertMissingManager(error);
        Assert.False(bus.HasSubscribers(Event));
    }

    private sealed class RecordingRoot(string name, List<(string Name, int Value)> calls) : ITriggerPlanExecutable
    {
        public string Name => name;
        public ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Action;
        public float Weight => 1f;

        public TriggerPlanExecutionResult Execute<TCtx>(object args, in ExecCtx<TCtx> ctx) where TCtx : class
        {
            calls.Add((Name, Assert.IsType<int>(args)));
            return TriggerPlanExecutionResult.Success();
        }
    }

    [Fact]
    public void Decorated_registrations_keep_typed_payload_and_independent_execution_state()
    {
        var bus = new EventBus();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), new ActionRegistry());
        var key = new EventKey<int>(Event.IntId);
        var calls = new List<(string Name, int Value)>();
        var control = new TriggerExecutionControlPlan(ETriggerExecutionMode.Once);
        var plan = new TriggerPlan<object>(0, 1, PlanId, actions: CreateMixedPlan().Actions, executionControl: in control);
        var typed = plan.AsArgs<int>();
        var firstDecorator = new PayloadDecorator(12);
        var secondDecorator = new PayloadDecorator(34);

        using var first = runner.RegisterPlan(key.IntId, typeof(int), in plan, new RecordingRoot("first", calls), firstDecorator);
        using var second = runner.RegisterPlan(key, in typed, new RecordingRoot("second", calls), secondDecorator);
        Assert.Equal(typeof(int), firstDecorator.ArgsType);
        Assert.Equal(typeof(int), secondDecorator.ArgsType);
        Assert.True(TriggerRunner<object>.TryGetRegistrationOrder(first, out var firstOrder));
        Assert.True(TriggerRunner<object>.TryGetRegistrationOrder(second, out var secondOrder));
        Assert.True(firstOrder < secondOrder);
        bus.Publish(key, 99);
        bus.Publish(key, 12);
        bus.Publish(key, 12);
        bus.Publish(key, 34);
        bus.Publish(key, 34);
        Assert.Equal(new[] { ("first", 12), ("second", 34) }, calls);
        first.Dispose();
        Assert.True(bus.HasSubscribers(key));
        second.Dispose();
        Assert.False(bus.HasSubscribers(key));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decoration_failure_does_not_register_a_partial_trigger(bool dynamicRegistration)
    {
        var bus = new EventBus();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), new ActionRegistry());
        var plan = new TriggerPlan<object>(0, 0, PlanId);
        var decorator = new RejectingDecorator();
        var error = Assert.Throws<InvalidOperationException>(() =>
        {
            using var registration = dynamicRegistration
                ? runner.RegisterPlan(Event.IntId, typeof(object), in plan, null!, decorator)
                : runner.RegisterPlan(Event, in plan, null!, decorator);
        });
        Assert.Same(decorator.Error, error);
        Assert.False(bus.HasSubscribers(Event));
    }

    private sealed class PayloadDecorator(int accepted) : ITriggerPlanDecorator<object>
    {
        public Type? ArgsType { get; private set; }

        public ITrigger<TArgs, object> Decorate<TArgs>(PlannedTrigger<TArgs, object> trigger)
        {
            ArgsType = typeof(TArgs);
            return new PayloadGate<TArgs>(trigger, accepted);
        }
    }

    private sealed class PayloadGate<TArgs>(PlannedTrigger<TArgs, object> inner, int accepted) : ITrigger<TArgs, object>, ITriggerWithId
    {
        public int TriggerId => inner.TriggerId;
        public ITriggerCue Cue => inner.Cue;
        public bool Evaluate(in TArgs args, in ExecCtx<object> ctx) => Equals(args, accepted) && inner.Evaluate(in args, in ctx);
        public void Execute(in TArgs args, in ExecCtx<object> ctx) => inner.Execute(in args, in ctx);
    }

    private sealed class RejectingDecorator : ITriggerPlanDecorator<object>
    {
        public InvalidOperationException Error { get; } = new("Decoration rejected.");
        public ITrigger<TArgs, object> Decorate<TArgs>(PlannedTrigger<TArgs, object> trigger) => throw Error;
    }

    [Fact]
    public void Assembly_failure_keeps_the_context_of_already_scheduled_actions()
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var delayedContexts = new List<object>();
        var actions = CreateActions(calls, ctx => delayedContexts.Add(ctx));
        var manager = new OneShotDelayExtension();
        var trigger = new PlannedTrigger<object, object>(CreateMixedPlan());
        var configured = CreateContext(bus, actions, manager);
        var missing = CreateContext(bus, actions, null);

        trigger.Execute(new object(), in configured);
        AssertMissingManager(Assert.Throws<InvalidOperationException>(() => trigger.Execute(new object(), in missing)));
        manager.Advance(10f);

        Assert.Equal(new[] { Immediate, Delayed }, calls);
        Assert.Same(configured.Context, Assert.Single(delayedContexts));
    }

    [Fact]
    public void Direct_mixed_plan_failure_has_no_partial_actions_or_consumed_once_eligibility()
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var plan = CreateMixedPlan(new TriggerExecutionControlPlan(ETriggerExecutionMode.Once));
        var trigger = new PlannedTrigger<object, object>(plan);
        var actions = CreateActions(calls);
        var missing = CreateContext(bus, actions, null);
        var payload = new object();

        AssertMissingManager(Assert.Throws<InvalidOperationException>(() => trigger.Execute(in payload, in missing)));
        Assert.Empty(calls);

        var manager = new OneShotDelayExtension();
        var configured = CreateContext(bus, actions, manager);
        trigger.Execute(in payload, in configured);
        trigger.Execute(in payload, in configured);
        Assert.Equal(new[] { Immediate }, calls);
        manager.Advance(10f);
        Assert.Equal(new[] { Immediate, Delayed }, calls);
    }

    [Fact]
    public void Generic_registration_isolates_the_failure_and_keeps_other_rules_running()
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(calls));
        var mixed = new PlannedTrigger<object, object>(CreateMixedPlan());
        var immediate = new TriggerPlan<object>(1, 0, 1, actions: new[] { new ActionCallPlan(Immediate) });
        using var invalid = runner.Register(Event, mixed);
        using var valid = runner.RegisterPlan(Event, in immediate);

        bus.Publish(Event, new object());

        Assert.Equal(new[] { Immediate }, calls);
    }

    [Fact]
    public void Flat_delay_can_be_driven_by_an_external_implementation_without_the_default_manager()
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var extension = new OneShotDelayExtension();
        var runner = new TriggerRunner<object>(bus, new FunctionRegistry(), CreateActions(calls), flatActionScheduler: extension);
        var plan = CreateMixedPlan();
        using var registration = runner.RegisterPlan(Event, in plan);

        bus.Publish(Event, new object());
        extension.Advance(9f);
        Assert.Equal(new[] { Immediate }, calls);
        extension.Advance(1f);
        extension.Advance(10f);
        Assert.Equal(new[] { Immediate, Delayed }, calls);
    }

    [Fact]
    public void External_implementation_can_refuse_unsupported_modes_before_immediate_actions()
    {
        var bus = new EventBus();
        var calls = new List<ActionId>();
        var extension = new OneShotDelayExtension();
        var context = new ExecCtx<object>(new object(), bus, new FunctionRegistry(), CreateActions(calls),
            blackboards: null!, payloads: null!, idNames: null!, numericDomains: null!, numericFunctions: null!,
            policy: default, control: new ExecutionControl(), flatActionScheduler: extension);
        var plan = new TriggerPlan<object>(0, 0, PlanId,
            actions: new[] { new ActionCallPlan(Immediate), new ActionCallPlan(Delayed).WithSchedule(EActionScheduleMode.Periodic, 10f) });
        var trigger = new PlannedTrigger<object, object>(in plan);

        Assert.Throws<NotSupportedException>(() => trigger.Execute(new object(), in context));
        Assert.Empty(calls);
    }

    [Fact]
    public void Execution_root_ignores_unused_flat_actions()
    {
        var executed = 0;
        var plan = CreateMixedPlan();
        var trigger = new PlannedTrigger<object, object>(plan, (in object payload, in ExecCtx<object> context) =>
        {
            executed++;
            return TriggerPlanExecutionResult.Success();
        });

        trigger.Execute(new object(), default(ExecCtx<object>));

        Assert.Equal(1, executed);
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

    private static ExecCtx<object> CreateContext(EventBus bus, ActionRegistry actions, IFlatActionScheduler? manager) =>
        new(new object(), bus, new FunctionRegistry(), actions,
            blackboards: null!, payloads: null!, idNames: null!, numericDomains: null!, numericFunctions: null!,
            policy: default, control: new ExecutionControl(), flatActionScheduler: manager!);

    private static void AssertMissingManager(InvalidOperationException exception)
    {
        Assert.Contains($"TriggerId={PlanId}", exception.Message);
        Assert.Contains("Actions[1]", exception.Message);
        Assert.Contains("Mode=Delayed", exception.Message);
        Assert.Contains(nameof(IFlatActionScheduler), exception.Message);
    }

    private sealed class OneShotDelayExtension : IFlatActionScheduler, IFlatActionScheduleGroup
    {
        private object? _owner;
        private float _remainingMs;
        private Action? _pending;

        public IFlatActionScheduleGroup BindPlan(int triggerId, object owner, ReadOnlySpan<ActionCallPlan> actions)
        {
            if (triggerId != PlanId || (_owner != null && !ReferenceEquals(_owner, owner)))
                throw new InvalidOperationException("Test extension accepts one plan owner.");
            var delayed = 0;
            foreach (ref readonly var action in actions)
            {
                if (action.Schedule.Mode == EActionScheduleMode.Immediate) continue;
                if (action.Schedule.Mode != EActionScheduleMode.Delayed ||
                    action.Execution.Policy != EActionExecutionPolicy.Immediate || ++delayed > 1)
                    throw new NotSupportedException("Test extension accepts one delayed action with the default execution policy.");
            }
            _owner = owner;
            return this;
        }

        public void RegisterOrReplace(int planIndex, in ActionCallPlan plan,
            Action<object, ITriggerDispatcherContext> action, TriggerPredicate<object> condition, object boundArgs)
        {
            _remainingMs = plan.Schedule.Param;
            _pending = () =>
            {
                if (condition == null || condition(boundArgs, null!)) action(boundArgs, null!);
            };
        }

        public void Advance(float deltaMs)
        {
            _remainingMs -= deltaMs;
            if (_pending == null || _remainingMs > 0) return;
            var pending = _pending;
            _pending = null;
            pending();
        }
    }
}
