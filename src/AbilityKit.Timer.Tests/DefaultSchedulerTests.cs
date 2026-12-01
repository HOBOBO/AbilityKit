using AbilityKit.Timer;
using Xunit;

namespace AbilityKit.Timer.Tests;

public sealed class DefaultSchedulerTests
{
    [Theory]
    [InlineData(-0.125f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(2147483648f)]
    [InlineData(float.MaxValue)]
    public void Invalid_step_does_not_update_callbacks_or_remove_pending_tasks(float invalidStep)
    {
        var scheduler = new DefaultScheduler();
        var continuousSteps = new List<float>();
        var delayCalls = 0;
        var periodicCalls = 0;
        var delay = scheduler.ScheduleDelay(() => delayCalls++, 0.5f);
        var periodic = scheduler.SchedulePeriodic(() => periodicCalls++, 0.5f);
        var continuous = scheduler.ScheduleContinuous(continuousSteps.Add);
        scheduler.Tick(0.25f);
        var queued = scheduler.ScheduleDelay(() => delayCalls++, 2f);
        var canceled = scheduler.ScheduleDelay(() => throw new InvalidOperationException("Canceled task ran."), 0f);
        canceled.RequestCancel();

        Assert.Throws<ArgumentOutOfRangeException>("deltaTime", () => scheduler.Tick(invalidStep));

        Assert.Equal(0.25f, delay.ElapsedTime);
        Assert.Equal(0.25f, periodic.ElapsedTime);
        Assert.Equal(0.25f, continuous.ElapsedTime);
        Assert.Equal(0f, queued.ElapsedTime);
        Assert.Equal(new[] { 0.25f }, continuousSteps);
        Assert.Equal(5, scheduler.Count);
        Assert.Equal(0, delayCalls);
        Assert.Equal(0, periodicCalls);

        scheduler.Tick(0.25f);

        Assert.Equal(1, delayCalls);
        Assert.Equal(1, periodicCalls);
        Assert.Equal(new[] { 0.25f, 0.25f }, continuousSteps);
        Assert.Equal(3, scheduler.Count);
    }

    [Fact]
    public void Unrepresentable_step_is_rejected_even_when_the_queue_is_empty()
    {
        var scheduler = new DefaultScheduler();

        Assert.Throws<ArgumentOutOfRangeException>("deltaTime", () => scheduler.Tick(float.MaxValue));
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Largest_representable_float_step_reaches_the_callback_unchanged()
    {
        var scheduler = new DefaultScheduler();
        var receivedSteps = new List<float>();
        var step = MathF.BitDecrement(2147483648f);
        scheduler.ScheduleContinuous(receivedSteps.Add, durationSeconds: 1f);

        scheduler.Tick(step);

        Assert.Equal(new[] { step }, receivedSteps);
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Count_tracks_scheduled_tasks()
    {
        var scheduler = new DefaultScheduler();

        scheduler.ScheduleDelay(() => { }, 1f);
        scheduler.ScheduleDelay(() => { }, 2f);

        Assert.Equal(2, scheduler.Count);
    }

    [Fact]
    public void Completed_tasks_are_removed_after_tick()
    {
        var scheduler = new DefaultScheduler();
        scheduler.ScheduleDelay(() => { }, 1f);
        scheduler.ScheduleDelay(() => { }, 5f);

        scheduler.Tick(2f);

        Assert.Equal(1, scheduler.Count);
    }

    [Fact]
    public void Canceled_tasks_are_removed_after_tick()
    {
        var scheduler = new DefaultScheduler();
        var task = scheduler.ScheduleDelay(() => { }, 5f);

        task.RequestCancel();
        scheduler.Tick(0.1f);

        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Cancel_all_marks_every_task_and_defers_removal_to_tick()
    {
        var scheduler = new DefaultScheduler();
        var a = scheduler.ScheduleDelay(() => { }, 1f);
        var b = scheduler.ScheduleDelay(() => { }, 1f);

        scheduler.CancelAll();

        Assert.True(a.IsCanceled);
        Assert.True(b.IsCanceled);
        Assert.Equal("Canceled by CancelAll", a.CancelReason);
        Assert.Equal(2, scheduler.Count);

        scheduler.Tick(0.1f);
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Cancel_by_name_matches_exact_name_only()
    {
        var scheduler = new DefaultScheduler();
        var named = scheduler.ScheduleDelay(() => { }, 1f);
        named.Name = "special";
        var unnamed = scheduler.ScheduleDelay(() => { }, 1f);

        scheduler.CancelByName("special");

        Assert.True(named.IsCanceled);
        Assert.Equal("Canceled by name: special", named.CancelReason);
        Assert.False(unnamed.IsCanceled);
    }

    [Fact]
    public void Tasks_fire_exactly_once_in_time_order()
    {
        var order = new System.Collections.Generic.List<string>();
        var scheduler = new DefaultScheduler();
        scheduler.ScheduleDelay(() => order.Add("slow"), 3f);
        scheduler.ScheduleDelay(() => order.Add("fast"), 1f);
        scheduler.ScheduleDelay(() => order.Add("mid"), 2f);

        for (int i = 0; i < 8; i++)
            scheduler.Tick(0.5f);

        Assert.Equal(new[] { "fast", "mid", "slow" }, order);
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Removing_middle_task_does_not_break_other_tasks()
    {
        // 中间任务先完成触发 swap-remove，其余任务必须不受影响、各恰好执行一次。
        int aFired = 0, bFired = 0, cFired = 0;
        var scheduler = new DefaultScheduler();
        scheduler.ScheduleDelay(() => aFired++, 5f);
        scheduler.ScheduleDelay(() => bFired++, 1f);
        scheduler.ScheduleDelay(() => cFired++, 3f);

        for (int i = 0; i < 12; i++)
            scheduler.Tick(0.5f);

        Assert.Equal(1, aFired);
        Assert.Equal(1, bFired);
        Assert.Equal(1, cFired);
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Scheduling_from_callback_is_safe()
    {
        int secondFired = 0;
        var scheduler = new DefaultScheduler();

        scheduler.ScheduleDelay(
            () => scheduler.ScheduleDelay(() => secondFired++, 0.5f),
            1f);

        for (int i = 0; i < 6; i++)
            scheduler.Tick(0.5f);

        Assert.Equal(1, secondFired);
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Callback_cannot_reenter_tick_or_advance_another_task_twice()
    {
        var scheduler = new DefaultScheduler();
        var other = scheduler.ScheduleDelay(null, 10f);
        var calls = 0;
        Exception reentry = null;
        scheduler.ScheduleContinuous(_ =>
        {
            if (++calls == 1)
            {
                reentry = Record.Exception(() => scheduler.Tick(1f));
            }
        });

        scheduler.Tick(1f);

        Assert.IsType<InvalidOperationException>(reentry);
        Assert.Equal(1, calls);
        Assert.Equal(1f, other.ElapsedTime);

        scheduler.Tick(1f);
        Assert.Equal(2, calls);
        Assert.Equal(2f, other.ElapsedTime);
    }

    [Fact]
    public void Failing_task_is_removed_without_retry_and_unvisited_tasks_run_on_the_next_tick()
    {
        var scheduler = new DefaultScheduler();
        var error = new InvalidOperationException("callback failed");
        var order = new System.Collections.Generic.List<string>();
        scheduler.ScheduleDelay(() => order.Add("waiting"), 0f);
        var failing = scheduler.ScheduleDelay(() =>
        {
            order.Add("failed");
            scheduler.ScheduleDelay(() => order.Add("added"), 0f);
            throw error;
        }, 0f);

        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => scheduler.Tick(0f)));
        Assert.True(failing.IsCanceled);
        Assert.Equal(2, scheduler.Count);
        Assert.Equal(new[] { "failed" }, order);

        scheduler.Tick(0f);

        Assert.Equal(new[] { "failed", "added", "waiting" }, order);
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Periodic_task_completes_via_scheduler_removal()
    {
        int fired = 0;
        var scheduler = new DefaultScheduler();
        scheduler.SchedulePeriodic(() => fired++, 1f, -1f, 3);

        for (int i = 0; i < 8; i++)
            scheduler.Tick(0.5f);

        Assert.Equal(3, fired);
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Continuous_task_ticks_through_scheduler()
    {
        var deltas = new System.Collections.Generic.List<float>();
        var scheduler = new DefaultScheduler();
        scheduler.ScheduleContinuous(deltas.Add, null, 1f);

        scheduler.Tick(0.5f);
        scheduler.Tick(0.5f);

        Assert.Equal(new[] { 0.5f, 0.5f }, deltas);
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Tick_with_no_tasks_is_noop()
    {
        var scheduler = new DefaultScheduler();

        scheduler.Tick(1f);

        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Non_positive_period_rejected_through_scheduler()
    {
        var scheduler = new DefaultScheduler();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => scheduler.SchedulePeriodic(() => { }, 0f));
        Assert.Equal(0, scheduler.Count);
    }
}
