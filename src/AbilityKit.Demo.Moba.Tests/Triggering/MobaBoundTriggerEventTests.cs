using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Eventing;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Triggering;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Triggering;

public sealed class MobaBoundTriggerEventTests
{
    private static readonly MobaBoundTriggerEvent<int> BoundEvent = new("test.moba.bound_event");

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Presentation_action_preserves_existing_bus_keys_payload_and_unsubscribe(bool emit, bool stop)
    {
        const int templateId = 123;
        const int emitterId = 456;
        const int triggerId = 7006;
        var bus = new EventBus();
        var actions = new ActionRegistry();
        var plans = new TriggerPlanJsonDatabase();
        using var executionContexts = new MobaExecutionContextRegistry();
        var source = executionContexts.Create(new MobaExecutionContextCreateRequest(MobaExecutionKind.SkillCast, 11, 7, 9));
        var builder = new WorldContainerBuilder();
        builder.RegisterInstance<IEventBus>(bus);
        builder.RegisterInstance(actions);
        builder.RegisterInstance(plans);
        builder.RegisterInstance(executionContexts);
        builder.RegisterInstance<IFrameTime>(new FrameTime());
        builder.RegisterInstance<IPayloadAccessorRegistry>(new PayloadAccessorRegistry());
        builder.RegisterInstance(new FunctionRegistry());
        builder.RegisterType<MobaEffectExecutionService, MobaEffectExecutionService>();
        if (emit)
        {
            var configs = new MobaConfigDatabase();
            var reload = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(EmitterDTO)] = new[] { new EmitterDTO { Id = emitterId, TemplateId = templateId } }
            }, strict: false);
            Assert.True(reload.Succeeded, reload.Error);
            builder.RegisterInstance(configs);
        }

        using var services = builder.Build().CreateScope();
        var effects = services.Resolve<MobaEffectExecutionService>();
        new EmitPlanActionModule().Register(actions, services);
        new PlayPresentationPlanActionModule().Register(actions, services);
        var actionId = emit ? EmitSchema.Instance.ActionId : PlayPresentationSchema.Instance.ActionId;
        var args = emit
            ? new Dictionary<string, ActionArgValue> { ["emitter_id"] = ActionArgValue.OfConst(emitterId, "emitter_id") }
            : new Dictionary<string, ActionArgValue>
            {
                ["template_id"] = ActionArgValue.OfConst(templateId, "template_id"),
                ["stop"] = ActionArgValue.OfConst(stop ? 1 : 0, "stop")
            };
        var call = new ActionCallPlan(actionId, 0, default, default, args,
            EActionScheduleMode.Immediate, 0, -1, true, EActionExecutionPolicy.Immediate);
        var plan = new TriggerPlan<object>(0, 0, triggerId, actions: new[] { call });
        const string castEvent = MobaSkillTriggering.Events.CastStart;
        plans.AddRecord(new TriggerPlanJsonDatabase.Record(triggerId, castEvent, TriggeringIdUtil.GetEventEid(castEvent),
            TriggerPlanScope.Global, in plan));

        var eventName = stop ? "presentation.stop" : "presentation.play";
        var previousId = TriggeringIdUtil.GetEventEid(eventName);
        var key = new EventKey<PresentationEventArgs>(previousId);
        var boxedKey = new EventKey<object>(previousId);
        var otherEvent = stop ? MobaPresentationTriggering.Bound.Play : MobaPresentationTriggering.Bound.Stop;
        var calls = new List<string>();
        using var other = bus.Subscribe(otherEvent.Key, _ => calls.Add("wrong-event"));
        using (bus.Subscribe(key, payload => VerifyPayload("typed", payload)))
        using (bus.Subscribe(boxedKey, payload => VerifyPayload("object", Assert.IsType<PresentationEventArgs>(payload))))
        {
            Execute();
            Assert.Equal(new[] { "typed", "object" }, calls);
        }

        Assert.False(bus.HasSubscribers(key));
        Assert.False(bus.HasSubscribers(boxedKey));
        Execute();
        Assert.Equal(new[] { "typed", "object" }, calls);

        void Execute()
        {
            var payload = new SkillCastContext { SkillId = 11, CasterActorId = 7, TargetActorId = 9, SourceContextId = source.ContextId };
            Assert.True(effects.ExecuteRulePlan(triggerId, payload));
        }

        void VerifyPayload(string channel, PresentationEventArgs payload)
        {
            Assert.Equal(templateId, payload.TemplateId);
            Assert.Equal(eventName, payload.EventId);
            Assert.Equal(7, payload.SourceActorId);
            Assert.Equal(9, payload.TargetActorId);
            calls.Add(channel);
        }
    }

    [Fact]
    public void Publishes_identical_payload_on_the_same_id_typed_first()
    {
        var bus = new EventBus();
        var eventId = TriggeringIdUtil.GetEventEid(BoundEvent.Name);
        var calls = new List<string>();
        using var typed = bus.Subscribe(new EventKey<int>(eventId), value => calls.Add($"typed:{value}"));
        using var boxed = bus.Subscribe(new EventKey<object>(eventId), value => calls.Add($"object:{Assert.IsType<int>(value)}"));

        BoundEvent.PublishTypedThenObjectIfSubscribed(bus, 42);

        Assert.Equal(new[] { "typed:42", "object:42" }, calls);
    }

    [Fact]
    public void Publishes_only_typed_when_same_id_has_no_object_subscriber()
    {
        var bus = new EventBus();
        var typedPayloads = new List<int>();
        var otherPayloads = new List<object>();
        var other = new MobaBoundTriggerEvent<int>("test.moba.other_event");
        using var typed = bus.Subscribe(BoundEvent.Key, typedPayloads.Add);
        using var unrelated = bus.Subscribe(other.ObjectKey, otherPayloads.Add);

        BoundEvent.PublishTypedThenObjectIfSubscribed(bus, 42);

        Assert.Equal(42, Assert.Single(typedPayloads));
        Assert.Empty(otherPayloads);
    }

    [Fact]
    public void Typed_callback_can_add_an_object_subscriber_for_this_publish()
    {
        var bus = new EventBus();
        var boxedPayloads = new List<object>();
        IDisposable? boxed = null;
        using var typed = bus.Subscribe(BoundEvent.Key,
            _ => boxed = bus.Subscribe(BoundEvent.ObjectKey, boxedPayloads.Add));

        try
        {
            BoundEvent.PublishTypedThenObjectIfSubscribed(bus, 42);

            Assert.Equal(42, Assert.IsType<int>(Assert.Single(boxedPayloads)));
        }
        finally
        {
            boxed?.Dispose();
        }
    }

    [Fact]
    public void Typed_callback_can_remove_the_last_object_subscriber_before_it_is_called()
    {
        var bus = new EventBus();
        var boxedPayloads = new List<object>();
        using var boxed = bus.Subscribe(BoundEvent.ObjectKey, boxedPayloads.Add);
        using var typed = bus.Subscribe(BoundEvent.Key, _ => boxed.Dispose());

        BoundEvent.PublishTypedThenObjectIfSubscribed(bus, 42);

        Assert.False(bus.HasSubscribers(BoundEvent.ObjectKey));
        Assert.Empty(boxedPayloads);
    }

    [Fact]
    public void Typed_callback_exception_reaches_caller_without_publishing_object_channel()
    {
        var bus = new EventBus();
        var expected = new InvalidOperationException("typed subscriber failed");
        var boxedPayloads = new List<object>();
        using var typed = bus.Subscribe(BoundEvent.Key, _ => throw expected);
        using var boxed = bus.Subscribe(BoundEvent.ObjectKey, boxedPayloads.Add);

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(
            () => BoundEvent.PublishTypedThenObjectIfSubscribed(bus, 42)));
        Assert.Empty(boxedPayloads);
    }

    [Fact]
    public void Typed_only_does_not_publish_to_object_subscribers()
    {
        var bus = new EventBus();
        var typedPayloads = new List<int>();
        var boxedPayloads = new List<object>();
        using var typed = bus.Subscribe(BoundEvent.Key, typedPayloads.Add);
        using var boxed = bus.Subscribe(BoundEvent.ObjectKey, boxedPayloads.Add);
        BoundEvent.PublishTyped(bus, 42);
        Assert.Equal(42, Assert.Single(typedPayloads));
        Assert.Empty(boxedPayloads);
    }

    [Fact]
    public void Distinct_object_payload_is_delivered_after_typed_callback()
    {
        var bus = new EventBus();
        var calls = new List<object>();
        var transaction = new object();
        using var typed = bus.Subscribe(BoundEvent.Key, value => calls.Add(value));
        using var boxed = bus.Subscribe(BoundEvent.ObjectKey, calls.Add);
        BoundEvent.PublishTypedThenObjectIfSubscribed(bus, 42, transaction);
        Assert.Equal(2, calls.Count);
        Assert.Equal(42, Assert.IsType<int>(calls[0]));
        Assert.Same(transaction, calls[1]);
    }

    [Fact]
    public void Initial_subscriber_check_does_not_include_a_new_subscription_created_by_typed_callback()
    {
        var bus = new EventBus();
        var binding = new MobaBoundTriggerEvent<string>("test.initial_subscriber_check");
        var boxedPayloads = new List<object>();
        IDisposable? boxed = null;
        using var typed = bus.Subscribe(binding.Key, _ => boxed = bus.Subscribe(binding.ObjectKey, boxedPayloads.Add));
        try
        {
            binding.PublishNonNullTypedThenObjectIfInitiallySubscribed(bus, "payload");
            Assert.NotNull(boxed);
            Assert.Empty(boxedPayloads);
        }
        finally { boxed?.Dispose(); }
    }

    [Fact]
    public void Initial_subscriber_check_preserves_typed_first_and_null_object_payload()
    {
        var bus = new EventBus();
        var binding = new MobaBoundTriggerEvent<string>("test.initial_subscriber_check");
        var calls = new List<object?>();
        using var typed = bus.Subscribe(binding.Key, value => calls.Add("typed:" + value));
        using var boxed = bus.Subscribe(binding.ObjectKey, calls.Add);
        binding.PublishNonNullTypedThenObjectIfInitiallySubscribed(bus, "payload");
        binding.PublishNonNullTypedThenObjectIfInitiallySubscribed(bus, null);
        Assert.Equal(new object?[] { "typed:payload", "payload", null }, calls);
    }
}
