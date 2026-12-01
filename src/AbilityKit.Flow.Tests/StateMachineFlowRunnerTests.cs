using System;
using AbilityKit.Ability.Flow;
using AbilityKit.HFSM;
using Xunit;

namespace AbilityKit.Flow.Tests;

public sealed class StateMachineFlowRunnerTests
{
    private sealed class CountingState : State
    {
        public int EnterCount;
        public int LogicCount;
        public int ExitCount;

        public CountingState(Action<CountingState>? onLogic = null, Action<CountingState>? onExit = null)
            : base(onEnter: s => ((CountingState)s).EnterCount++,
                   onLogic: s => { ((CountingState)s).LogicCount++; onLogic?.Invoke((CountingState)s); },
                   onExit: s => { ((CountingState)s).ExitCount++; onExit?.Invoke((CountingState)s); })
        {
        }
    }

    private static StateMachine<string, string, string> NewMachine(
        out CountingState a, out CountingState b)
    {
        a = new CountingState();
        b = new CountingState();
        var machine = new StateMachine<string, string, string>();
        machine.AddState("A", a);
        machine.AddState("B", b);
        machine.SetStartState("A");
        return machine;
    }

    [Fact]
    public void Ctor_rejects_null_arguments()
    {
        Assert.Throws<ArgumentNullException>(
            () => new StateMachineFlowRunner<string, string, string>(null, NewMachine(out _, out _), new FlowEventQueue<string>()));
        Assert.Throws<ArgumentNullException>(
            () => new StateMachineFlowRunner<string, string, string>(new FlowContext(), null, new FlowEventQueue<string>()));
        Assert.Throws<ArgumentNullException>(
            () => new StateMachineFlowRunner<string, string, string>(new FlowContext(), NewMachine(out _, out _), null));
    }

    [Fact]
    public void Exposes_context_machine_and_events()
    {
        var ctx = new FlowContext();
        var machine = NewMachine(out _, out _);
        var events = new FlowEventQueue<string>();
        using var runner = new StateMachineFlowRunner<string, string, string>(ctx, machine, events);

        Assert.Same(ctx, runner.Context);
        Assert.Same(machine, runner.Machine);
        Assert.Same(events, runner.Events);
    }

    [Fact]
    public void Start_enters_start_state_only_once()
    {
        var machine = NewMachine(out var a, out _);
        using var runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, new FlowEventQueue<string>());

        runner.Start();
        runner.Start();

        Assert.Equal(1, a.EnterCount);
    }

    [Fact]
    public void Step_before_start_is_noop()
    {
        var machine = NewMachine(out var a, out _);
        using var runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, new FlowEventQueue<string>());

        runner.Step(0.1f);

        Assert.Equal(0, a.EnterCount);
        Assert.Equal(0, a.LogicCount);
    }

    [Fact]
    public void Step_runs_active_state_logic()
    {
        var machine = NewMachine(out var a, out _);
        using var runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, new FlowEventQueue<string>());

        runner.Start();
        runner.Step(0.1f);
        runner.Step(0.1f);

        Assert.Equal(1, a.EnterCount);
        Assert.Equal(2, a.LogicCount);
    }

    [Fact]
    public void Step_drains_all_queued_events_before_logic()
    {
        var machine = NewMachine(out var a, out var b);
        machine.AddTriggerTransition("go", new Transition<string>("A", "B"));
        machine.AddTriggerTransition("back", new Transition<string>("B", "A"));

        var events = new FlowEventQueue<string>();
        events.Enqueue("go");
        events.Enqueue("back");
        using var runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, events);

        runner.Start();
        runner.Step(0f); // 两个事件在同一 Step 内依次触发，最后跑当前状态 Logic

        Assert.Equal(0, events.Count);
        // A→B→A：a 两次进入，b 一次进入；最终 logic 跑在 A 上。
        Assert.Equal(2, a.EnterCount);
        Assert.Equal(1, b.EnterCount);
        Assert.Equal(1, a.LogicCount);
        Assert.Equal(0, b.LogicCount);
    }

    [Fact]
    public void Stop_exits_state_and_clears_pending_events()
    {
        var machine = NewMachine(out var a, out var b);
        machine.AddTriggerTransition("go", new Transition<string>("A", "B"));
        var events = new FlowEventQueue<string>();
        using var runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, events);

        runner.Start();
        events.Enqueue("go"); // 尚未 Step，事件仍在队列
        runner.Stop();
        runner.Stop(); // 幂等

        Assert.Equal(1, a.ExitCount);

        // 重新启动后，Stop 前积压的事件已被清空：Step 不应再触发 A→B。
        runner.Start();
        runner.Step(0f);

        Assert.Equal(0, b.EnterCount);
        Assert.Equal(1, a.LogicCount);
    }

    [Fact]
    public void Dispose_stops_machine()
    {
        var machine = NewMachine(out var a, out _);
        var runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, new FlowEventQueue<string>());

        runner.Start();
        runner.Dispose();

        Assert.Equal(1, a.ExitCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stop_or_dispose_clears_events_when_exit_throws(bool dispose)
    {
        var events = new FlowEventQueue<string>();
        var error = new InvalidOperationException("state exit failed");
        var exitCount = 0;
        var eventsAtExit = -1;
        var machine = new StateMachine<string, string, string>();
        machine.AddState("A", new State(onExit: _ =>
        {
            exitCount++;
            eventsAtExit = events.Count;
            events.Enqueue("queued by exit");
            throw error;
        }));
        machine.SetStartState("A");
        using var runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, events);

        runner.Start();
        events.Enqueue("pending before exit");

        var caught = Assert.Throws<InvalidOperationException>(() =>
        {
            if (dispose) runner.Dispose();
            else runner.Stop();
        });

        Assert.Same(error, caught);
        Assert.Equal(1, eventsAtExit);
        Assert.Equal(0, events.Count);
        runner.Stop();
        runner.Dispose();
        Assert.Equal(1, exitCount);
    }

    [Fact]
    public void Step_dispatches_events_enqueued_by_transition_callbacks_before_logic()
    {
        var events = new FlowEventQueue<string>();
        var machine = new StateMachine<string, string, string>();
        var first = new CountingState(onExit: current =>
        {
            if (current.ExitCount == 1)
                events.Enqueue("back");
        });
        var second = new CountingState();
        machine.AddState("A", first);
        machine.AddState("B", second);
        machine.SetStartState("A");
        machine.AddTriggerTransition("go", new Transition<string>("A", "B"));
        machine.AddTriggerTransition("back", new Transition<string>("B", "A"));
        using var runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, events);

        runner.Start();
        events.Enqueue("go");
        runner.Step(0f);

        Assert.Equal(0, events.Count);
        Assert.Equal(2, first.EnterCount);
        Assert.Equal(1, first.LogicCount);
        Assert.Equal(1, second.EnterCount);
        Assert.Equal(0, second.LogicCount);
    }

    [Fact]
    public void Stop_rejects_restart_from_exit_and_allows_next_host_start()
    {
        StateMachineFlowRunner<string, string, string> runner = null!;
        Exception? restartError = null;
        var state = new CountingState(onExit: current =>
        {
            if (current.ExitCount == 1)
                restartError = Record.Exception(runner.Start);
        });
        var machine = new StateMachine<string, string, string>();
        machine.AddState("A", state);
        machine.SetStartState("A");
        var events = new FlowEventQueue<string>();
        runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, events);

        runner.Start();
        events.Enqueue("pending");
        runner.Stop();
        runner.Step(0f);

        Assert.IsType<InvalidOperationException>(restartError);
        Assert.Equal(1, state.EnterCount);
        Assert.Equal(0, state.LogicCount);
        Assert.Equal(0, events.Count);

        runner.Start();
        runner.Step(0f);
        runner.Dispose();

        Assert.Equal(2, state.EnterCount);
        Assert.Equal(1, state.LogicCount);
        Assert.Equal(2, state.ExitCount);
    }

    [Theory]
    [InlineData("Start")]
    [InlineData("Stop")]
    [InlineData("Step")]
    [InlineData("Dispose")]
    public void Step_rejects_reentry_and_releases_guard_after_callback_failure(string operation)
    {
        Action reenter = null!;
        var state = new CountingState(current =>
        {
            if (current.LogicCount == 1)
                reenter();
        });
        var machine = new StateMachine<string, string, string>();
        machine.AddState("A", state);
        machine.SetStartState("A");
        var events = new FlowEventQueue<string>();
        using var runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, events);
        reenter = operation switch
        {
            "Start" => runner.Start,
            "Stop" => runner.Stop,
            "Step" => () => runner.Step(0f),
            "Dispose" => runner.Dispose,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        runner.Start();
        Assert.Throws<InvalidOperationException>(() => runner.Step(0f));
        Assert.Equal(1, state.LogicCount);
        Assert.Equal(0, state.ExitCount);

        runner.Step(0f);
        runner.Stop();

        Assert.Equal(2, state.LogicCount);
        Assert.Equal(1, state.ExitCount);
    }

    [Fact]
    public void Unknown_event_does_not_throw()
    {
        var machine = NewMachine(out var a, out _);
        var events = new FlowEventQueue<string>();
        using var runner = new StateMachineFlowRunner<string, string, string>(new FlowContext(), machine, events);

        runner.Start();
        events.Enqueue("no-such-trigger");
        runner.Step(0f);

        Assert.Equal(1, a.LogicCount);
    }
}

public sealed class FlowEventQueueTests
{
    [Fact]
    public void Enqueue_TryDequeue_is_fifo()
    {
        var queue = new FlowEventQueue<string>();
        queue.Enqueue("a");
        queue.Enqueue("b");
        queue.Enqueue("c");

        Assert.Equal(3, queue.Count);
        Assert.True(queue.TryDequeue(out var first));
        Assert.Equal("a", first);
        Assert.True(queue.TryDequeue(out var second));
        Assert.Equal("b", second);
        Assert.True(queue.TryDequeue(out var third));
        Assert.Equal("c", third);
    }

    [Fact]
    public void TryDequeue_empty_returns_false_and_default()
    {
        var queue = new FlowEventQueue<int>();

        Assert.False(queue.TryDequeue(out var value));
        Assert.Equal(0, value);
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void Clear_drops_all_events()
    {
        var queue = new FlowEventQueue<string>();
        queue.Enqueue("a");
        queue.Enqueue("b");

        queue.Clear();

        Assert.Equal(0, queue.Count);
        Assert.False(queue.TryDequeue(out _));
    }

    [Fact]
    public void Count_tracks_enqueue_and_dequeue()
    {
        var queue = new FlowEventQueue<string>();

        Assert.Equal(0, queue.Count);
        queue.Enqueue("a");
        Assert.Equal(1, queue.Count);
        queue.TryDequeue(out _);
        Assert.Equal(0, queue.Count);
    }
}
