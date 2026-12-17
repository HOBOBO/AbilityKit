using AbilityKit.Core.Eventing;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Triggering.Eventing;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Triggering;

public sealed class MobaBoundTriggerEventTests
{
    private static readonly MobaBoundTriggerEvent<int> BoundEvent = new("test.moba.bound_event");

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
}
