using AbilityKit.Core.Pooling;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.ActionScheduler;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Dispatcher;
using AbilityKit.Triggering.Runtime.Executable;
using AbilityKit.Triggering.Runtime.Plan;
using System.Reflection;
using Xunit;
using RuntimeActionScheduler = AbilityKit.Triggering.Runtime.ActionScheduler.ActionScheduler;

namespace AbilityKit.Triggering.ActionScheduling.Tests;

public sealed class ActionSchedulerManagerTests
{
    [Fact]
    public void Adapter_exports_only_the_host_manager_and_pool_owner()
    {
        var exported = typeof(ActionSchedulerManager).Assembly.GetExportedTypes();
        Assert.Equal(new[] { typeof(ActionSchedulerManager), typeof(ActionSchedulerPools) }, exported.OrderBy(type => type.Name));
    }

    [Fact]
    public void Host_member_signatures_do_not_expose_scheduler_internals()
    {
        Assert.Equal(new[]
        {
            "Int32 SchedulerCount", "Int32 TotalActionCount", "Void Clear()",
            "Boolean RemoveScheduler(Int32)", "Void Update(Single, AbilityKit.Triggering.Runtime.Dispatcher.ITriggerDispatcherContext)",
            "Void .ctor(AbilityKit.Triggering.Runtime.ActionScheduler.ActionSchedulerPools)"
        }.OrderBy(signature => signature, StringComparer.Ordinal), PublicSignatures(typeof(ActionSchedulerManager)));
        Assert.Equal(new[] { "Void .ctor(System.String)", "Void Dispose()", "Void Prewarm()" }, PublicSignatures(typeof(ActionSchedulerPools)));
    }

    private static string[] PublicSignatures(Type type) => type
        .GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(member => member is not MethodInfo { IsSpecialName: true })
        .Select(member => member.ToString()!)
        .OrderBy(signature => signature, StringComparer.Ordinal)
        .ToArray();

    private static readonly ActionCallPlan Delayed = new(
        default, 0, default, default, null!, EActionScheduleMode.Delayed, 100f, 1, true, EActionExecutionPolicy.Immediate);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_payload_and_dispatcher_context_are_forwarded_to_bound_callbacks(bool pooled)
    {
        using var pools = pooled ? new ActionSchedulerPools() : null;
        var manager = new ActionSchedulerManager(pools);
        var scheduler = manager.GetOrCreateScheduler(10);
        var observed = new List<(string Callback, object? Payload, ITriggerDispatcherContext? Context)>();
        scheduler.RegisterPlannedOrReplace(0, in Delayed,
            (payload, context) => observed.Add(("动作", payload, context)),
            (payload, context) =>
            {
                observed.Add(("条件", payload, context));
                return true;
            }, boundArgs: null);

        manager.Update(100f, context: null);
        manager.Update(0f, context: null);

        Assert.Equal(new (string, object?, ITriggerDispatcherContext?)[] { ("条件", null, null), ("动作", null, null) }, observed);
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void Invalid_delta_is_rejected_before_reading_context_and_preserves_pending_time(float deltaTimeMs)
    {
        var manager = new ActionSchedulerManager();
        var scheduler = manager.GetOrCreateScheduler(10);
        var calls = 0;
        var instance = scheduler.RegisterPlannedOrReplace(0, in Delayed, (_, _) => calls++, null!, null!);
        manager.Update(40f, null!);

        Assert.Throws<ArgumentOutOfRangeException>("deltaTimeMs", () => manager.Update(deltaTimeMs, new FailingDispatcherContext()));
        Assert.Equal(40f, instance.ElapsedMs);
        Assert.Equal(0, calls);
        Assert.Equal(1, manager.TotalActionCount);

        manager.Update(59f, null!);
        Assert.Equal(0, calls);
        manager.Update(1f, null!);
        Assert.Equal(1, calls);
        manager.Update(0f, null!);
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Fact]
    public void Prewarming_a_scheduler_pool_does_not_touch_another_scope_with_the_same_name()
    {
        using var first = new ActionSchedulerPools("test-battle", ActionSchedulerPoolProfile.Small);
        using var second = new ActionSchedulerPools("test-battle");
        var manager = new ActionSchedulerManager(second);
        var scheduler = manager.GetOrCreateScheduler(10);
        var calls = 0;
        scheduler.RegisterPlannedOrReplace(0, in Delayed, (_, _) => calls++, null!, null!);

        first.Prewarm();
        var firstInstances = first.Scope.GetPool(new PoolKey("triggering.action-instance"), () => new ActionInstance());
        var config = first.Profile.ActionInstanceConfig;
        Assert.Equal(config.DefaultCapacity + config.PrewarmCount, firstInstances.InactiveCount);
        Assert.Equal(0, firstInstances.ActiveCount);
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(first.Prewarm);

        Assert.Equal(1, manager.TotalActionCount);
        manager.Update(100f, null!);
        manager.Clear();
        Assert.Equal(1, calls);
        Assert.Equal(0, manager.TotalActionCount);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Queued_plan_blocks_same_executor_reentry_with_or_without_pools(bool pooled)
    {
        using var pools = pooled ? new ActionSchedulerPools() : null;
        var manager = new ActionSchedulerManager(pools!);
        var scheduler = manager.GetOrCreateScheduler(10);
        var plan = new ActionCallPlan(default, 0, default, default, null!, EActionScheduleMode.Delayed,
            100f, 1, true, EActionExecutionPolicy.Queued);
        QueuedActionExecutor executor = null!;
        var calls = 0;
        bool? reentryExecuted = null;
        var instance = scheduler.RegisterPlannedOrReplace(0, in plan, (_, _) =>
        {
            if (++calls == 1)
                reentryExecuted = executor.TryExecute(default, out _);
        }, null!, null!);
        executor = Assert.IsType<QueuedActionExecutor>(instance.Executor);

        manager.Update(100f, null!);

        Assert.Equal(1, calls);
        Assert.Equal(false, reentryExecuted);
        Assert.False(executor.IsQueued);
        Assert.Equal(EActionInstanceState.Completed, instance.State);
    }

    [Fact]
    public void Total_counts_across_schedulers_without_waiting_for_update()
    {
        var manager = new ActionSchedulerManager();
        var first = manager.GetOrCreateScheduler(10);
        var second = manager.GetOrCreateScheduler(20);
        Assert.Equal(0, manager.TotalActionCount);

        var calls = 0;
        first.RegisterPlannedOrReplace(0, in Delayed, (_, _) => calls++, null!, null!);
        second.RegisterPlannedOrReplace(0, in Delayed, (_, _) => calls++, null!, null!);
        Assert.Equal(2, manager.TotalActionCount);

        second.RegisterPlannedOrReplace(0, in Delayed, (_, _) => calls++, null!, null!);
        Assert.Equal(2, manager.TotalActionCount);

        manager.Update(1f, null);
        Assert.Equal(2, manager.TotalActionCount);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Total_includes_terminal_action_until_cleanup(bool interrupt)
    {
        var manager = new ActionSchedulerManager();
        var scheduler = manager.GetOrCreateScheduler(10);
        var plan = new ActionCallPlan(default);
        var instance = scheduler.RegisterPlannedOrReplace(0, in plan, (_, _) => { }, null!, null!);

        if (interrupt)
            instance.RequestInterrupt("测试中断");
        else
            manager.Update(1f, null);

        Assert.Equal(interrupt ? EActionInstanceState.Interrupted : EActionInstanceState.Completed, instance.State);
        Assert.Equal(1, manager.TotalActionCount);

        manager.Update(1f, null);

        Assert.Equal(0, manager.TotalActionCount);
        Assert.Null(manager.GetScheduler(10));
    }

    [Fact]
    public void Total_reflects_remove_and_clear_without_waiting_for_update()
    {
        var manager = new ActionSchedulerManager();
        manager.GetOrCreateScheduler(10).RegisterPlannedOrReplace(0, in Delayed, (_, _) => { }, null!, null!);
        manager.GetOrCreateScheduler(20).RegisterPlannedOrReplace(0, in Delayed, (_, _) => { }, null!, null!);
        manager.Update(1f, null);

        Assert.True(manager.RemoveScheduler(10));
        Assert.Equal(1, manager.TotalActionCount);

        manager.Clear();
        Assert.Equal(0, manager.TotalActionCount);
    }

    [Fact]
    public void Manager_rejects_reentry_and_group_changes_without_stopping_other_actions()
    {
        var manager = new ActionSchedulerManager();
        var first = manager.GetOrCreateScheduler(10);
        var second = manager.GetOrCreateScheduler(20);
        var plan = new ActionCallPlan(default);
        var order = new List<int>();
        var nested = new List<Exception?>();
        RuntimeActionScheduler? queried = null;

        first.RegisterPlannedOrReplace(0, in plan, (_, _) => order.Add(1), null!, null!);
        second.RegisterPlannedOrReplace(0, in plan, (_, _) => order.Add(2), null!, null!);
        var rejected = second.RegisterPlannedOrReplace(1, in plan, (_, _) =>
        {
            if (order.Contains(3)) return;
            order.Add(3);
            queried = manager.GetOrCreateScheduler(20);
            nested.Add(Record.Exception(() => manager.Update(500f, null!)));
            nested.Add(Record.Exception(() => { manager.GetOrCreateScheduler(30); }));
            nested.Add(Record.Exception(() => { manager.RemoveScheduler(10); }));
            manager.Clear();
        }, null!, null!);

        manager.Update(1f, null!);

        Assert.Same(second, queried);
        Assert.Equal(3, nested.Count);
        Assert.All(nested, error => Assert.IsType<InvalidOperationException>(error));
        Assert.Equal(new[] { 3, 2, 1 }, order);
        Assert.Equal(EActionInstanceState.Failed, rejected.State);
        Assert.Equal(1f, first.ElapsedMs);
        Assert.Equal(1f, second.ElapsedMs);
        Assert.Null(manager.GetScheduler(30));
        Assert.Equal(3, manager.TotalActionCount);

        manager.Update(1f, null!);
        Assert.Equal(0, manager.TotalActionCount);
        Assert.Equal(0, manager.SchedulerCount);

        manager.GetOrCreateScheduler(30).RegisterPlannedOrReplace(0, in plan, (_, _) => order.Add(4), null!, null!);
        manager.Update(1f, null!);
        Assert.Equal(new[] { 3, 2, 1, 4 }, order);
        manager.Clear();
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Callback_cannot_replace_its_own_slot_before_the_old_execution_returns(bool pooled)
    {
        using var pools = pooled ? new ActionSchedulerPools() : null;
        var manager = new ActionSchedulerManager(pools!);
        var scheduler = manager.GetOrCreateScheduler(10);
        var plan = new ActionCallPlan(default);
        Exception? rejection = null;
        var calls = 0;
        var original = scheduler.RegisterPlannedOrReplace(0, in plan, (_, _) =>
        {
            rejection = Record.Exception(() =>
            {
                ((IFlatActionScheduleGroup)scheduler).RegisterOrReplace(0, in plan, (_, _) => calls++, null!, null!);
            });
        }, null!, null!);
        var originalId = original.InstanceId;

        manager.Update(1f, null!);

        Assert.IsType<InvalidOperationException>(rejection);
        Assert.Equal(EActionInstanceState.Completed, original.State);
        Assert.Null(original.InterruptReason);
        Assert.Equal(1, scheduler.ActionCount);

        var replacement = scheduler.RegisterPlannedOrReplace(0, in plan, (_, _) => calls++, null!, null!);
        Assert.Equal(originalId + 1, replacement.InstanceId);
        Assert.Equal(1, scheduler.ActionCount);

        manager.Update(1f, null!);
        Assert.Equal(1, calls);
        Assert.Equal(1, manager.TotalActionCount);
        manager.Update(1f, null!);
        Assert.Equal(0, manager.TotalActionCount);
    }

    [Fact]
    public void Direct_group_update_rejects_changes_before_registration_pipeline_runs()
    {
        using var pools = new ActionSchedulerPools();
        var manager = new ActionSchedulerManager(pools);
        var first = manager.GetOrCreateScheduler(10);
        var scheduler = manager.GetOrCreateScheduler(20);
        var last = manager.GetOrCreateScheduler(30);
        var plan = new ActionCallPlan(default);
        var nested = new List<Exception?>();
        var entered = false;
        Action<object, ITriggerDispatcherContext> noop = (_, _) => { };
        first.RegisterPlannedOrReplace(0, in plan, noop, null!, null!);
        last.RegisterPlannedOrReplace(0, in plan, noop, null!, null!);
        var instance = scheduler.RegisterPlannedOrReplace(0, in plan, (_, _) =>
        {
            if (entered) return;
            entered = true;
            nested.Add(Record.Exception(() => scheduler.Update(500f, default)));
            nested.Add(Record.Exception(() => ((IFlatActionScheduleGroup)scheduler).RegisterOrReplace(
                1, in plan, noop, null!, 0)));
            nested.Add(Record.Exception(() => { manager.RemoveScheduler(20); }));
            nested.Add(Record.Exception(() => manager.Clear()));
            nested.Add(Record.Exception(() => manager.Update(500f, null!)));
            nested.Add(Record.Exception(() => scheduler.Dispose()));
        }, null!, null!);

        scheduler.Update(1f, default);

        Assert.Equal(6, nested.Count);
        Assert.All(nested, error => Assert.IsType<InvalidOperationException>(error));
        Assert.Equal(EActionInstanceState.Completed, instance.State);
        Assert.Equal(1f, scheduler.ElapsedMs);
        Assert.Equal(0f, first.ElapsedMs);
        Assert.Equal(0f, last.ElapsedMs);
        Assert.Equal(3, manager.SchedulerCount);
        Assert.Equal(3, manager.TotalActionCount);
        Assert.True(manager.RemoveScheduler(20));
        manager.Clear();
    }

    [Fact]
    public void Manager_leaves_update_scope_when_host_context_throws()
    {
        var manager = new ActionSchedulerManager();
        var scheduler = manager.GetOrCreateScheduler(10);
        var context = new FailingDispatcherContext();

        Assert.Same(context.Failure, Record.Exception(() => manager.Update(1f, context)));
        Assert.Equal(0f, scheduler.ElapsedMs);
        Assert.True(manager.RemoveScheduler(10));
        manager.Update(1f, null!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalid_replacement_keeps_old_delay_and_slot(bool pooled)
    {
        using var pools = pooled ? new ActionSchedulerPools() : null;
        var scheduler = new RuntimeActionScheduler(10, pools!);
        var calls = 0;
        var original = scheduler.RegisterPlannedOrReplace(0, in Delayed, (_, _) => calls++, null!, null!);
        scheduler.Update(40f, default);

        var group = (IFlatActionScheduleGroup)scheduler;
        Assert.Throws<ArgumentNullException>(() => group.RegisterOrReplace(0, in Delayed, null!, null!, null!));
        Assert.Equal(1, scheduler.ActionCount);
        Assert.Equal(EActionInstanceState.WaitingDelay, original.State);
        Assert.Null(original.InterruptReason);
        scheduler.Update(59f, default);
        Assert.Equal(0, calls);
        scheduler.Update(1f, default);
        Assert.Equal(1, calls);
        scheduler.Dispose();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Planned_replacement_preserves_prepare_and_cleanup_failures_without_resetting_old_slot(
        bool failOnActionInstance, bool failOnReturn)
    {
        using var pools = new ActionSchedulerPools();
        var failure = new InvalidOperationException("测试装配时的池租借失败");
        var returnFailure = new InvalidOperationException("测试未提交执行器归还失败");
        var fail = false;
        var returns = 0;
        var instances = pools.Scope.GetPool(new PoolKey("triggering.action-instance"), () => new ActionInstance(),
            onGet: _ => { if (fail && failOnActionInstance) throw failure; });
        var defaults = pools.Scope.GetPool(new PoolKey("triggering.action-executor.default"), () => new DefaultActionExecutor(),
            onRelease: _ =>
            {
                returns++;
                if (fail && failOnReturn) throw returnFailure;
            });
        var retries = pools.Scope.GetPool(new PoolKey("triggering.action-executor.retry"), () => new RetryActionExecutor(),
            onGet: _ => { if (fail && !failOnActionInstance) throw failure; });
        var scheduler = new RuntimeActionScheduler(10, pools);
        var calls = 0;
        var original = scheduler.RegisterPlannedOrReplace(0, in Delayed, (_, _) => calls++, null!, null!);
        scheduler.Update(40f, default);
        var retry = Delayed.WithRetry();
        var replacementCalls = 0;
        fail = true;

        var thrown = Record.Exception(() => ((IFlatActionScheduleGroup)scheduler).RegisterOrReplace(
            0, in retry, (_, _) => replacementCalls++, null!, 0));
        fail = false;

        if (failOnReturn)
        {
            Assert.Collection(Assert.IsType<AggregateException>(thrown).InnerExceptions,
                error => Assert.Same(failure, error), error => Assert.Same(returnFailure, error));
        }
        else
        {
            Assert.Same(failure, thrown);
        }

        Assert.Equal(1, returns);
        Assert.Null(original.InterruptReason);
        Assert.Equal(EActionInstanceState.WaitingDelay, original.State);
        Assert.Equal(40d, original.ElapsedMs);
        Assert.Equal(1, scheduler.ActionCount);
        Assert.Equal(failOnReturn ? 0 : 1, defaults.InactiveCount);
        Assert.Equal(0, retries.ActiveCount);
        Assert.Equal(1, instances.ActiveCount);

        scheduler.Update(59f, default);
        Assert.Equal(0, calls);
        scheduler.Update(1f, default);
        Assert.Equal(1, calls);
        scheduler.Update(0f, default);
        Assert.Equal(0, replacementCalls);
        Assert.Equal(2, returns);
        Assert.Equal(failOnReturn ? 1 : 2, defaults.InactiveCount);
        Assert.Equal(0, instances.ActiveCount);
    }

    [Fact]
    public void Invalid_executor_bindings_are_rejected_before_renting_from_the_pool()
    {
        using var pools = new ActionSchedulerPools();
        var defaults = pools.Scope.GetPool(new PoolKey("triggering.action-executor.default"), () => new DefaultActionExecutor());
        var queues = pools.Scope.GetPool(new PoolKey("triggering.action-executor.queued"), () => new QueuedActionExecutor());
        var retries = pools.Scope.GetPool(new PoolKey("triggering.action-executor.retry"), () => new RetryActionExecutor());
        var inner = new DefaultActionExecutor((_, _) => { });

        Assert.Throws<ArgumentNullException>("action", () => pools.RentDefaultActionExecutor(null!));
        Assert.Throws<ArgumentNullException>("inner", () => pools.RentQueuedActionExecutor(null!));
        Assert.Throws<ArgumentNullException>("inner", () => pools.RentRetryActionExecutor(null!));
        Assert.Throws<ArgumentOutOfRangeException>("maxRetries", () => pools.RentRetryActionExecutor(inner, maxRetries: -1));
        Assert.Throws<ArgumentOutOfRangeException>("retryDelayMs", () => pools.RentRetryActionExecutor(inner, retryDelayMs: -1f));

        Assert.Equal(0, defaults.ActiveCount);
        Assert.Equal(0, queues.ActiveCount);
        Assert.Equal(0, retries.ActiveCount);
    }

    [Theory]
    [InlineData(EActionExecutionPolicy.Immediate)]
    [InlineData(EActionExecutionPolicy.WithRetry)]
    [InlineData(EActionExecutionPolicy.Queued)]
    public void Reused_executor_runs_only_the_new_binding_after_cancellation(EActionExecutionPolicy policy)
    {
        using var pools = new ActionSchedulerPools();
        var manager = new ActionSchedulerManager(pools);
        var plan = Delayed.WithExecutionPolicy(policy);
        var scheduler = manager.GetOrCreateScheduler(10);
        var oldCalls = 0;
        var retired = scheduler.RegisterPlannedOrReplace(0, in plan, (_, _) => oldCalls++, null!, null!).Executor;
        Assert.True(manager.RemoveScheduler(10));

        var newCalls = 0;
        var next = manager.GetOrCreateScheduler(10);
        var current = next.RegisterPlannedOrReplace(0, in plan, (_, _) => newCalls++, null!, null!).Executor;
        Assert.Same(retired, current);

        manager.Update(100f, null!);
        manager.Update(0f, null!);
        Assert.Equal(0, oldCalls);
        Assert.Equal(1, newCalls);
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Fact]
    public void Plan_slot_replacement_failure_does_not_undo_prior_slots()
    {
        using var pools = new ActionSchedulerPools();
        var scheduler = new RuntimeActionScheduler(10, pools);
        var group = (IFlatActionScheduleGroup)scheduler;
        var calls = new List<string>();
        group.RegisterOrReplace(0, in Delayed, (_, _) => calls.Add("旧槽 0"), null!, null!);
        group.RegisterOrReplace(1, in Delayed, (_, _) => calls.Add("旧槽 1"), null!, null!);

        group.RegisterOrReplace(0, in Delayed, (_, _) => calls.Add("新槽 0"), null!, null!);
        Assert.Throws<ArgumentNullException>(() => group.RegisterOrReplace(1, in Delayed, null!, null!, null!));

        Assert.Equal(2, scheduler.ActionCount);
        scheduler.Update(100f, default);
        Assert.Equal(new[] { "新槽 0", "旧槽 1" }, calls);
        scheduler.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Old_pool_return_failure_does_not_remove_committed_replacement(bool failInstanceReturn)
    {
        using var pools = new ActionSchedulerPools();
        var manager = new ActionSchedulerManager(pools);
        var group = ((IFlatActionScheduler)manager).BindPlan(10, new object(), new[] { Delayed });
        var failure = new InvalidOperationException("测试旧实例归还失败");
        var fail = true;
        var oldCalls = 0;
        var replacementCalls = 0;
        var heldDuringReturn = -1;
        Exception? reentrantClear = null;

        void FailFirstReturn()
        {
            if (!fail) return;
            fail = false;
            heldDuringReturn = manager.TotalActionCount;
            reentrantClear = Record.Exception(manager.Clear);
            throw failure;
        }

        var instances = pools.Scope.GetPool(new PoolKey("triggering.action-instance"), () => new ActionInstance(),
            onRelease: _ => { if (failInstanceReturn) FailFirstReturn(); });
        var executors = pools.Scope.GetPool(new PoolKey("triggering.action-executor.default"), () => new DefaultActionExecutor(),
            onRelease: _ => { if (!failInstanceReturn) FailFirstReturn(); });
        group.RegisterOrReplace(0, in Delayed, (_, _) => oldCalls++, null!, null!);

        Assert.Same(failure, Record.Exception(() => group.RegisterOrReplace(0, in Delayed, (_, _) => replacementCalls++, null!, null!)));
        Assert.IsType<InvalidOperationException>(reentrantClear);
        Assert.Equal(1, heldDuringReturn);
        Assert.Equal(1, manager.TotalActionCount);
        Assert.Equal(1, failInstanceReturn ? executors.InactiveCount : instances.InactiveCount);
        manager.Update(100f, null!);
        Assert.Equal(0, oldCalls);
        Assert.Equal(1, replacementCalls);
        manager.Clear();
        Assert.Equal(2, failInstanceReturn ? executors.InactiveCount : instances.InactiveCount);
        Assert.Equal(1, failInstanceReturn ? instances.InactiveCount : executors.InactiveCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Replacement_keeps_interrupt_and_return_failures_after_committing_the_new_slot(bool failReturn)
    {
        using var pools = new ActionSchedulerPools();
        var manager = new ActionSchedulerManager(pools);
        var calls = new List<string>();
        var interruptFailure = new InvalidOperationException("测试旧实例中断失败");
        var returnFailure = new InvalidOperationException("测试旧实例归还失败");
        var instances = pools.Scope.GetPool(new PoolKey("triggering.action-instance"), () => new ActionInstance(),
            onRelease: _ =>
            {
                calls.Add("归还");
                if (failReturn && calls.Count == 2) throw returnFailure;
            });
        var scheduler = manager.GetOrCreateScheduler(10);
        var original = scheduler.RegisterPlannedOrReplace(0, in Delayed, (_, _) => { }, null!, null!);
        pools.ReleaseActionExecutor(original.Executor);
        var originalExecutor = new InterruptFailureExecutor(interruptFailure, calls);
        original.Initialize(original.InstanceId, original.TriggerId, in Delayed, originalExecutor, null!, original.CreatedAtMs);

        var thrown = Record.Exception(() => scheduler.RegisterPlannedOrReplace(0, in Delayed,
            (_, _) => calls.Add("新动作"), null!, null!));

        if (failReturn)
        {
            Assert.Collection(Assert.IsType<AggregateException>(thrown).InnerExceptions,
                error => Assert.Same(interruptFailure, error), error => Assert.Same(returnFailure, error));
        }
        else
        {
            Assert.Same(interruptFailure, thrown);
        }

        Assert.Equal(new[] { "中断", "归还" }, calls);
        Assert.Equal(failReturn ? 0 : 1, instances.InactiveCount);
        Assert.Equal(1, manager.TotalActionCount);
        manager.Update(99f, null!);
        Assert.Equal(new[] { "中断", "归还" }, calls);
        manager.Update(1f, null!);
        manager.Update(0f, null!);
        Assert.Equal(new[] { "中断", "归还", "新动作", "归还" }, calls);
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Plan_callback_failure_keeps_order_and_cleanup_timing(bool pooled, bool conditionThrows)
    {
        using var pools = pooled ? new ActionSchedulerPools() : null;
        var manager = new ActionSchedulerManager(pools!);
        var earlierGroup = manager.GetOrCreateScheduler(10);
        var laterGroup = manager.GetOrCreateScheduler(20);
        var plan = new ActionCallPlan(default);
        var executionError = new InvalidOperationException("测试计划回调失败");
        var calls = new List<string>();

        earlierGroup.RegisterPlannedOrReplace(0, in plan, (_, _) => calls.Add("其他分组"), null!, null!);
        laterGroup.RegisterPlannedOrReplace(0, in plan, (_, _) => calls.Add("同组动作"), null!, null!);
        var failedAction = laterGroup.RegisterPlannedOrReplace(1, in plan,
            (_, _) =>
            {
                calls.Add("动作");
                throw executionError;
            },
            (_, _) =>
            {
                calls.Add("条件");
                if (conditionThrows) throw executionError;
                return true;
            }, null!);

        manager.Update(1f, null!);

        var expectedOrder = conditionThrows ? new[] { "条件", "同组动作", "其他分组" } : new[] { "条件", "动作", "同组动作", "其他分组" };
        Assert.Equal(expectedOrder, calls);
        Assert.Equal(EActionInstanceState.Failed, failedAction.State);
        if (conditionThrows) Assert.Equal(executionError.Message, failedAction.InterruptReason);
        Assert.Equal(3, manager.TotalActionCount);

        manager.Update(1f, null!);

        Assert.Equal(expectedOrder, calls);
        Assert.Equal(0, manager.TotalActionCount);
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Fact]
    public void Dispose_interrupts_only_live_interruptible_plan_actions()
    {
        var scheduler = new RuntimeActionScheduler(10);
        var calls = 0;
        var nonInterruptible = new ActionCallPlan(default, 0, default, default, null!,
            EActionScheduleMode.Delayed, 100f, 1, false, EActionExecutionPolicy.Immediate);
        var immediate = new ActionCallPlan(default);
        var live = scheduler.RegisterPlannedOrReplace(0, in Delayed, (_, _) => calls++, null!, null!);
        var fixedAction = scheduler.RegisterPlannedOrReplace(1, in nonInterruptible, (_, _) => calls++, null!, null!);
        var completed = scheduler.RegisterPlannedOrReplace(2, in immediate, (_, _) => calls++, null!, null!);
        scheduler.Update(1f, default);
        var interrupted = scheduler.RegisterPlannedOrReplace(3, in Delayed, (_, _) => calls++, null!, null!);
        interrupted.RequestInterrupt("测试中断");

        scheduler.Dispose();

        Assert.Equal(EActionInstanceState.Interrupted, live.State);
        Assert.Equal(EActionInstanceState.WaitingDelay, fixedAction.State);
        Assert.Equal(EActionInstanceState.Completed, completed.State);
        Assert.Equal("测试中断", interrupted.InterruptReason);
        Assert.Equal(1, calls);
        Assert.Equal(0, scheduler.ActionCount);
        Assert.Throws<InvalidOperationException>(() => ((IFlatActionScheduleGroup)scheduler).RegisterOrReplace(
            0, in Delayed, (_, _) => { }, null!, null!));
        scheduler.Dispose();
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Clear_cleans_all_groups_before_reporting_multiple_pool_failures(bool failInstanceReturn)
    {
        using var pools = new ActionSchedulerPools();
        var manager = new ActionSchedulerManager(pools);
        var failureA = new InvalidOperationException("测试分组 A 清理失败");
        var failureB = new InvalidOperationException("测试分组 B 清理失败");
        var returns = 0;
        var actionCalls = 0;
        Exception? reentrantCreate = null;
        void OnReturn()
        {
            switch (++returns)
            {
                case 1:
                    reentrantCreate = Record.Exception(() => ((IFlatActionScheduler)manager).BindPlan(40, new object(), new[] { Delayed }));
                    throw failureA;
                case 2:
                    throw failureB;
            }
        }

        var instances = pools.Scope.GetPool(new PoolKey("triggering.action-instance"), () => new ActionInstance(),
            onRelease: _ => { if (failInstanceReturn) OnReturn(); });
        var executors = pools.Scope.GetPool(new PoolKey("triggering.action-executor.default"), () => new DefaultActionExecutor(),
            onRelease: _ => { if (!failInstanceReturn) OnReturn(); });
        foreach (var triggerId in new[] { 10, 20, 30 })
        {
            var group = ((IFlatActionScheduler)manager).BindPlan(triggerId, new object(), new[] { Delayed });
            group.RegisterOrReplace(0, in Delayed, (_, _) => actionCalls++, null!, null!);
        }

        var thrown = Assert.Throws<AggregateException>(manager.Clear);

        Assert.Collection(thrown.InnerExceptions, error => Assert.Same(failureA, error), error => Assert.Same(failureB, error));
        Assert.IsType<InvalidOperationException>(reentrantCreate);
        Assert.Equal(3, returns);
        Assert.Equal(0, actionCalls);
        Assert.Equal(0, manager.SchedulerCount);
        Assert.Equal(0, manager.TotalActionCount);
        Assert.Equal(3, failInstanceReturn ? executors.InactiveCount : instances.InactiveCount);
        Assert.Equal(1, failInstanceReturn ? instances.InactiveCount : executors.InactiveCount);
        manager.Clear();
    }

    [Fact]
    public void Clear_reports_both_instance_and_executor_return_failures()
    {
        using var pools = new ActionSchedulerPools();
        var manager = new ActionSchedulerManager(pools);
        var instanceFailure = new InvalidOperationException("测试实例归还失败");
        var executorFailure = new InvalidOperationException("测试执行器归还失败");
        pools.Scope.GetPool(new PoolKey("triggering.action-instance"), () => new ActionInstance(),
            onRelease: _ => throw instanceFailure);
        pools.Scope.GetPool(new PoolKey("triggering.action-executor.default"), () => new DefaultActionExecutor(),
            onRelease: _ => throw executorFailure);
        var group = ((IFlatActionScheduler)manager).BindPlan(10, new object(), new[] { Delayed });
        group.RegisterOrReplace(0, in Delayed, (_, _) => { }, null!, null!);

        var thrown = Assert.Throws<AggregateException>(manager.Clear);

        Assert.Collection(thrown.InnerExceptions, error => Assert.Same(instanceFailure, error), error => Assert.Same(executorFailure, error));
        Assert.Equal(0, manager.TotalActionCount);
        Assert.Equal(0, manager.SchedulerCount);
    }

    [Theory]
    [InlineData(EActionExecutionPolicy.WithRetry, true, false)]
    [InlineData(EActionExecutionPolicy.WithRetry, false, true)]
    [InlineData(EActionExecutionPolicy.WithRetry, true, true)]
    [InlineData(EActionExecutionPolicy.Queued, true, false)]
    [InlineData(EActionExecutionPolicy.Queued, false, true)]
    [InlineData(EActionExecutionPolicy.Queued, true, true)]
    public void Clear_attempts_both_executor_returns_and_preserves_failures(
        EActionExecutionPolicy policy, bool failWrapper, bool failInner)
    {
        using var pools = new ActionSchedulerPools();
        var manager = new ActionSchedulerManager(pools);
        var returns = new List<string>();
        var wrapperFailure = new InvalidOperationException("测试包装执行器归还失败");
        var innerFailure = new InvalidOperationException("测试内部执行器归还失败");
        void ReleaseWrapper()
        {
            returns.Add("包装器");
            if (failWrapper) throw wrapperFailure;
        }

        if (policy == EActionExecutionPolicy.WithRetry)
        {
            pools.Scope.GetPool(new PoolKey("triggering.action-executor.retry"), () => new RetryActionExecutor(),
                onRelease: _ => ReleaseWrapper());
        }
        else
        {
            pools.Scope.GetPool(new PoolKey("triggering.action-executor.queued"), () => new QueuedActionExecutor(),
                onRelease: _ => ReleaseWrapper());
        }

        var defaults = pools.Scope.GetPool(new PoolKey("triggering.action-executor.default"), () => new DefaultActionExecutor(),
            onRelease: _ =>
            {
                returns.Add("内部执行器");
                if (failInner) throw innerFailure;
            });
        var plan = Delayed.WithExecutionPolicy(policy);
        var scheduler = manager.GetOrCreateScheduler(10);
        scheduler.RegisterPlannedOrReplace(0, in plan, (_, _) => { }, null!, null!);

        var thrown = Record.Exception(manager.Clear);

        if (failWrapper && failInner)
        {
            Assert.Collection(Assert.IsType<AggregateException>(thrown).InnerExceptions,
                error => Assert.Same(wrapperFailure, error), error => Assert.Same(innerFailure, error));
        }
        else
        {
            Assert.Same(failWrapper ? wrapperFailure : innerFailure, thrown);
        }

        Assert.Equal(failInner ? 0 : 1, defaults.InactiveCount);
        Assert.Equal(0, manager.TotalActionCount);
        Assert.Equal(0, manager.SchedulerCount);
        manager.Clear();
        Assert.Equal(new[] { "包装器", "内部执行器" }, returns);
    }

    [Fact]
    public void Remove_scheduler_detaches_failed_group_and_keeps_other_groups()
    {
        using var pools = new ActionSchedulerPools();
        var manager = new ActionSchedulerManager(pools);
        var failure = new InvalidOperationException("测试移除分组失败");
        var returns = 0;
        pools.Scope.GetPool(new PoolKey("triggering.action-executor.default"), () => new DefaultActionExecutor(),
            onRelease: _ => { if (++returns == 1) throw failure; });
        var removed = manager.GetOrCreateScheduler(10);
        var removedCalls = 0;
        removed.RegisterPlannedOrReplace(0, in Delayed, (_, _) => removedCalls++, null!, null!);
        var survivor = manager.GetOrCreateScheduler(20);
        var immediate = new ActionCallPlan(default);
        var calls = 0;
        survivor.RegisterPlannedOrReplace(0, in immediate, (_, _) => calls++, null!, null!);

        Assert.Same(failure, Record.Exception(() => { manager.RemoveScheduler(10); }));
        Assert.Null(manager.GetScheduler(10));
        Assert.Equal(0, removed.ActionCount);
        Assert.False(manager.RemoveScheduler(10));
        Assert.Same(survivor, manager.GetScheduler(20));
        manager.Update(100f, null!);
        Assert.Equal(1, calls);
        Assert.Equal(0, removedCalls);
        manager.Clear();
    }

    [Fact]
    public void Returning_plan_instance_to_pool_clears_bindings_and_executor()
    {
        using var pools = new ActionSchedulerPools();
        var calls = 0;
        var scheduler = new RuntimeActionScheduler(10, pools);
        var instance = scheduler.RegisterPlannedOrReplace(0, in Delayed, (_, _) => calls++, (_, _) => true, new object());
        var executors = pools.Scope.GetPool(new PoolKey("triggering.action-executor.default"), () => new DefaultActionExecutor());

        scheduler.Dispose();

        Assert.Equal(0, calls);
        Assert.Null(instance.Executor);
        Assert.Null(instance.ConditionDelegate);
        Assert.Null(instance.BoundArgs);
        Assert.Equal(0, executors.ActiveCount);
    }

    private sealed class InterruptFailureExecutor(Exception failure, List<string> calls) : IActionExecutor
    {
        public bool TryExecute(ActionExecutionContext context, out ExecutionResult result)
        {
            calls.Add("旧动作");
            result = ExecutionResult.Success();
            return true;
        }

        public void Cancel(string reason)
        {
            calls.Add("中断");
            throw failure;
        }
    }

    private sealed class FailingDispatcherContext : ITriggerDispatcherContext
    {
        public Exception Failure { get; } = new InvalidOperationException("测试宿主上下文读取失败");
        public object Context => throw Failure;
        public T GetService<T>() where T : class => null!;
        public float CurrentTimeMs => 0f;
    }
}
