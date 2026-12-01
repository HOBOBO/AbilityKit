using AbilityKit.Core.Pooling;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace AbilityKit.Core.Tests;

public sealed class PoolManagerTests
{
    [Fact]
    public void Pool_config_provider_info_normalizes_missing_source()
    {
        var info = new PoolConfigProviderInfo("test", null, priority: 1, registrationOrder: 2);

        Assert.Equal(string.Empty, info.Source);
        Assert.DoesNotContain("source=", info.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Pool_config_center_registers_provider_without_source_metadata()
    {
        var provider = new EmptyPoolConfigProvider();
        PoolConfigCenter.ClearProviders();
        try
        {
            using var registration = PoolConfigCenter.RegisterProvider(provider, "test", source: null);

            Assert.Equal(string.Empty, registration.Info.Source);
            Assert.Equal(string.Empty, Assert.Single(PoolConfigCenter.GetProviderInfos()).Source);
        }
        finally
        {
            PoolConfigCenter.ClearProviders();
        }
    }

    [Fact]
    public void Pool_config_queries_agree_on_winner_and_provider_order()
    {
        var request = new PoolConfigRequest("config-priority-test", typeof(PoolItem));
        var calls = new List<string>();
        using var first = Register("first", PoolItemConfig.Default(), priority: 10);
        using var disabled = Register("disabled", PoolItemConfig.Disabled, priority: 10);
        using var lower = Register("lower", PoolItemConfig.Default(), priority: 1);
        using var unspecified = Register("unspecified", PoolItemConfig.Unspecified, priority: 20);
        using var unhandled = Register("unhandled", PoolItemConfig.Default(), priority: 30, handles: false);
        var expectedOrder = new[] { "first", "disabled", "lower", "unspecified", "unhandled" };

        Assert.True(PoolConfigCenter.TryGetConfig(request, out var config));
        Assert.True(config.IsSpecified);
        Assert.False(config.Enabled);
        Assert.Equal(expectedOrder, calls);
        calls.Clear();

        Assert.True(PoolConfigCenter.TryGetConfigSnapshot(request, out var snapshot));
        Assert.Equal(disabled.Info.RegistrationOrder, snapshot.Provider.RegistrationOrder);
        Assert.Equal(config, snapshot.Config);
        Assert.Equal(expectedOrder, calls);
        calls.Clear();

        Assert.True(PoolConfigCenter.TryGetConfigReport(request, out var report));
        Assert.True(report.HasWinner);
        Assert.Equal(new[] { "first", "disabled", "lower" }, report.Matches.Select(match => match.Provider.Name));
        var markedWinner = Assert.Single(report.Matches, match => match.IsWinner);
        Assert.Equal(disabled.Info.RegistrationOrder, markedWinner.Provider.RegistrationOrder);
        Assert.Equal(snapshot.Config, markedWinner.Config);
        Assert.Equal(markedWinner, report.Winner);
        Assert.Equal(expectedOrder, calls);

        PoolConfigRegistration Register(string name, PoolItemConfig candidate, int priority, bool handles = true)
        {
            return PoolConfigCenter.RegisterProvider(
                new TestPoolConfigProvider(request, candidate, () => calls.Add(name), handles), name, priority: priority);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pool_config_and_snapshot_queries_do_not_allocate_a_report(bool hasMatch)
    {
        var request = new PoolConfigRequest("config-allocation-test", typeof(PoolItem));
        var candidate = hasMatch ? PoolItemConfig.Default() : PoolItemConfig.Unspecified;
        using var registration = PoolConfigCenter.RegisterProvider(new TestPoolConfigProvider(request, candidate));
        Assert.Equal(hasMatch, PoolConfigCenter.TryGetConfig(request, out _));
        Assert.Equal(hasMatch, PoolConfigCenter.TryGetConfigSnapshot(request, out _));

        var hitCount = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var query = 0; query < 64; query++)
        {
            if (PoolConfigCenter.TryGetConfig(request, out _)) hitCount++;
            if (PoolConfigCenter.TryGetConfigSnapshot(request, out _)) hitCount++;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(hasMatch ? 128 : 0, hitCount);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void GetOrCreate_constructs_one_pool_for_concurrent_requests()
    {
        var manager = new PoolManager();
        var createCount = 0;
        var pools = new ConcurrentBag<ObjectPool<PoolItem>>();
        var options = new ObjectPoolOptions<PoolItem>(() =>
        {
            Interlocked.Increment(ref createCount);
            return new PoolItem();
        })
        {
            DefaultCapacity = 1,
        };

        Parallel.For(0, 16, _ => pools.Add(manager.GetOrCreate(PoolKey.Default, options)));

        Assert.Single(pools.Distinct());
        Assert.Equal(1, createCount);
    }

    [Fact]
    public void ClearAll_snapshots_registry_before_destroy_callbacks_reenter()
    {
        var manager = new PoolManager();
        var reentered = false;
        var pool = manager.GetOrCreate(
            PoolKey.Default,
            new ObjectPoolOptions<PoolItem>(() => new PoolItem())
            {
                DefaultCapacity = 1,
                OnDestroy = _ =>
                {
                    reentered = true;
                    manager.GetOrCreate(new PoolKey("reentered"), new ObjectPoolOptions<PoolItem>(() => new PoolItem()));
                },
            });

        manager.ClearAll(destroy: true);

        Assert.True(reentered);
        Assert.False(manager.TryGet(PoolKey.Default, out ObjectPool<PoolItem> _));
        Assert.True(manager.TryGet(new PoolKey("reentered"), out ObjectPool<PoolItem> _));
        Assert.Equal(0, pool.InactiveCount);
    }

    [Fact]
    public void ClearAll_continues_after_one_pool_destroy_failure()
    {
        var manager = new PoolManager();
        var destroyed = 0;
        manager.GetOrCreate(new PoolKey("first"), new ObjectPoolOptions<PoolItem>(() => new PoolItem())
        {
            DefaultCapacity = 1,
            OnDestroy = _ => throw new InvalidOperationException("first failed"),
        });
        manager.GetOrCreate(new PoolKey("second"), new ObjectPoolOptions<PoolItem>(() => new PoolItem())
        {
            DefaultCapacity = 1,
            OnDestroy = _ => Interlocked.Increment(ref destroyed),
        });

        var exception = Assert.Throws<InvalidOperationException>(() => manager.ClearAll(destroy: true));

        Assert.Equal("first failed", exception.Message);
        Assert.Equal(1, destroyed);
        Assert.False(manager.TryGet(new PoolKey("first"), out ObjectPool<PoolItem> _));
        Assert.False(manager.TryGet(new PoolKey("second"), out ObjectPool<PoolItem> _));
    }

    [Fact]
    public void Registered_pool_get_has_zero_steady_state_allocation()
    {
        var manager = new PoolManager();
        var pool = manager.GetOrCreate(
            PoolKey.Default,
            new ObjectPoolOptions<PoolItem>(() => new PoolItem()) { MaxSize = 1 });
        var item = pool.Get();
        pool.Release(item);

        for (var i = 0; i < 64; i++)
        {
            item = pool.Get();
            pool.Release(item);
        }

        long allocatedBytes = 0;
        for (var i = 0; i < 256; i++)
        {
            var allocationStart = GC.GetAllocatedBytesForCurrentThread();
            item = pool.Get();
            allocatedBytes += GC.GetAllocatedBytesForCurrentThread() - allocationStart;
            pool.Release(item);
        }

        Assert.Equal(0, allocatedBytes);
    }

    [Fact]
    public void Untyped_release_handle_tracks_an_item_moved_to_another_pool()
    {
        var manager = new PoolManager();
        var first = manager.GetOrCreate(
            new PoolKey("first"),
            new ObjectPoolOptions<PoolItem>(() => new PoolItem()));
        var second = manager.GetOrCreate(
            new PoolKey("second"),
            new ObjectPoolOptions<PoolItem>(() => new PoolItem()));
        var item = first.Get();
        second.Release(item);

        item = second.Get();
        Assert.True(manager.TryRelease(item));

        Assert.Equal(0, first.InactiveCount);
        Assert.Equal(1, second.InactiveCount);
    }

    [Fact]
    public async Task ClearAll_removes_registry_before_waiting_for_inflight_pool_construction()
    {
        using var prewarmCallbackEntered = new ManualResetEventSlim();
        using var allowPrewarmCallback = new ManualResetEventSlim();
        var manager = new PoolManager();
        var markerKey = new PoolKey("marker");
        manager.GetOrCreate(markerKey, new ObjectPoolOptions<PoolItem>(() => new PoolItem()));
        var options = new ObjectPoolOptions<PoolItem>(() => new PoolItem())
        {
            DefaultCapacity = 1,
            OnRelease = _ =>
            {
                prewarmCallbackEntered.Set();
                allowPrewarmCallback.Wait(TimeSpan.FromSeconds(5));
            },
        };

        var getTask = Task.Run(() => manager.GetOrCreate(PoolKey.Default, options));
        Assert.True(prewarmCallbackEntered.Wait(TimeSpan.FromSeconds(2)));
        var clearTask = Task.Run(() => manager.ClearAll(destroy: true));
        Assert.True(SpinWait.SpinUntil(() => !manager.TryGet(markerKey, out ObjectPool<PoolItem> _), TimeSpan.FromSeconds(2)));

        allowPrewarmCallback.Set();
        var removedPool = await getTask.WaitAsync(TimeSpan.FromSeconds(2));
        await clearTask.WaitAsync(TimeSpan.FromSeconds(2));

        var replacement = manager.GetOrCreate(PoolKey.Default, new ObjectPoolOptions<PoolItem>(() => new PoolItem()));
        Assert.NotSame(removedPool, replacement);
        Assert.Equal(0, removedPool.InactiveCount);
    }

    [Fact]
    public void PoolRegistry_ClearAll_continues_after_one_scope_fails()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var failingName = "failing-" + suffix;
        var succeedingName = "succeeding-" + suffix;
        var destroyed = 0;
        var failingScope = PoolRegistry.GetOrCreateScope(failingName);
        var succeedingScope = PoolRegistry.GetOrCreateScope(succeedingName);
        failingScope.GetPool(new ObjectPoolOptions<PoolItem>(() => new PoolItem())
        {
            DefaultCapacity = 1,
            OnDestroy = _ => throw new InvalidOperationException("scope failed"),
        });
        succeedingScope.GetPool(new ObjectPoolOptions<PoolItem>(() => new PoolItem())
        {
            DefaultCapacity = 1,
            OnDestroy = _ => Interlocked.Increment(ref destroyed),
        });

        try
        {
            var exception = Assert.Throws<InvalidOperationException>(
                () => PoolRegistry.ClearAll(destroy: true, includeGlobal: false));

            Assert.Equal("scope failed", exception.Message);
            Assert.Equal(1, destroyed);
        }
        finally
        {
            PoolRegistry.DestroyScope(failingName, destroy: false);
            PoolRegistry.DestroyScope(succeedingName, destroy: false);
        }
    }

    private sealed class PoolItem
    {
    }

    private sealed class EmptyPoolConfigProvider : IPoolConfigProvider
    {
        public bool TryGetConfig(PoolConfigRequest request, out PoolItemConfig config)
        {
            config = PoolItemConfig.Unspecified;
            return false;
        }
    }

    private sealed class TestPoolConfigProvider : IPoolConfigProvider
    {
        private readonly PoolConfigRequest _request;
        private readonly PoolItemConfig _candidate;
        private readonly Action? _onQuery;
        private readonly bool _handles;

        public TestPoolConfigProvider(PoolConfigRequest request, PoolItemConfig candidate, Action? onQuery = null, bool handles = true)
        {
            _request = request;
            _candidate = candidate;
            _onQuery = onQuery;
            _handles = handles;
        }

        public bool TryGetConfig(PoolConfigRequest request, out PoolItemConfig config)
        {
            config = PoolItemConfig.Unspecified;
            if (!_request.Equals(request)) return false;
            _onQuery?.Invoke();
            config = _candidate;
            return _handles;
        }
    }
}
