using System;
using System.Collections.Generic;
using AbilityKit.Core.Eventing;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Dispatcher;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Testing;
using AbilityKit.Triggering.Runtime;
using NUnit.Framework;

namespace AbilityKit.Triggering.Tests
{
    public sealed class TriggeringTestHarnessTests
    {
        /// <summary>
        /// 验证测试夹具由独立程序集提供，运行时程序集不再导出夹具类型。
        /// </summary>
        [Test]
        public void TestHarness_IsOwnedByTestSupportAssembly()
        {
            var harnessType = typeof(TriggeringTestHarness<>);

            Assert.That(harnessType.Assembly.GetName().Name, Is.EqualTo("AbilityKit.Triggering.TestSupport"));
            Assert.That(typeof(TriggerRunner<>).Assembly.GetType(harnessType.FullName), Is.Null);
        }

        private sealed class TestContext
        {
            public TestContext(int value)
            {
                Value = value;
            }

            public int Value { get; set; }
        }

        private sealed class Ping
        {
            public Ping(int amount)
            {
                Amount = amount;
            }

            public int Amount { get; }
        }

        [Test]
        public void Publish_RegisteredPlan_ExecutesActionWithCurrentContext()
        {
            var observed = new List<int>();
            var key = new EventKey<Ping>(1001);
            var actionId = new ActionId(2001);

            using (var harness = new TriggeringTestHarness<TestContext>(new TestContext(7)))
            {
                harness.RegisterAction<NamedAction0<Ping, object, TestContext>>(
                    actionId,
                    (triggerArgs, actionArgs, ctx) => observed.Add(ctx.Context.Value + triggerArgs.Amount));

                var plan = new TriggerPlan<Ping>(
                    phase: 0,
                    priority: 0,
                    triggerId: 3001,
                    actions: new[] { new ActionCallPlan(actionId) });

                harness.RegisterPlan(key, in plan);
                harness.Publish(key, new Ping(5));
            }

            Assert.That(observed, Is.EqualTo(new[] { 12 }));
        }

        [Test]
        public void RegisterPlan_WithoutExplicitScheduler_RejectsBeforeSubscribing()
        {
            var key = new EventKey<Ping>(1002);
            var actionId = new ActionId(2002);

            using (var harness = new TriggeringTestHarness<TestContext>(new TestContext(3)))
            {
                var plan = new TriggerPlan<Ping>(
                    phase: 0,
                    priority: 0,
                    triggerId: 3002,
                    actions: new[] { actionId.Delayed(10f) });

                var failure = Assert.Throws<InvalidOperationException>(() => harness.RegisterPlan(key, in plan));
                StringAssert.Contains(nameof(IFlatActionScheduler), failure.Message);
                Assert.That(harness.EventBus.HasSubscribers(key), Is.False);
            }
        }

        /// <summary>
        /// 验证宿主仅通过公开契约接收延迟动作，并按自己的时钟执行一次。
        /// </summary>
        [Test]
        public void Publish_DelayedPlan_UsesHostProvidedScheduler()
        {
            var scheduler = new SingleDelayScheduler();
            using var harness = new TriggeringTestHarness<TestContext>(
                new TestContext(7), flatActionScheduler: scheduler);
            var observed = new List<int>();
            var key = new EventKey<Ping>(1003);
            var actionId = new ActionId(2003);
            harness.RegisterAction<NamedAction0<Ping, object, TestContext>>(
                actionId, (ping, _, ctx) => observed.Add(ctx.Context.Value + ping.Amount));
            var plan = new TriggerPlan<Ping>(0, 0, 3003, actions: new[] { actionId.Delayed(10f) });

            harness.RegisterPlan(key, in plan);
            harness.Publish(key, new Ping(5));
            Assert.That(observed, Is.Empty);
            scheduler.Advance(9f);
            Assert.That(observed, Is.Empty);
            scheduler.Advance(1f);
            Assert.That(observed, Is.EqualTo(new[] { 12 }));
            scheduler.Advance(10f);
            Assert.That(observed, Is.EqualTo(new[] { 12 }));
        }

        private sealed class SingleDelayScheduler : IFlatActionScheduler, IFlatActionScheduleGroup
        {
            private object _owner;
            private int _triggerId;
            private float _remainingMs;
            private Action _pending;

            /// <inheritdoc />
            public IFlatActionScheduleGroup BindPlan(int triggerId, object owner, ReadOnlySpan<ActionCallPlan> actions)
            {
                if (actions.Length != 1 || actions[0].Schedule.Mode != EActionScheduleMode.Delayed ||
                    actions[0].Execution.Policy != EActionExecutionPolicy.Immediate)
                    throw new NotSupportedException("测试宿主只接收一个使用默认执行策略的延迟动作。");
                if (_owner != null && (_triggerId != triggerId || !ReferenceEquals(_owner, owner)))
                    throw new InvalidOperationException("测试宿主只接收一个计划所有者。");

                _owner = owner;
                _triggerId = triggerId;
                return this;
            }

            /// <inheritdoc />
            public void RegisterOrReplace(int planIndex, in ActionCallPlan plan,
                Action<object, ITriggerDispatcherContext> action, TriggerPredicate<object> condition, object boundArgs)
            {
                _remainingMs = plan.Schedule.Param;
                _pending = () =>
                {
                    if (condition == null || condition(boundArgs, null))
                        action(boundArgs, null);
                };
            }

            /// <summary>
            /// 由测试宿主推进指定的毫秒数，到期后只执行本次登记一次。
            /// </summary>
            public void Advance(float deltaMs)
            {
                if (_pending == null)
                    return;

                _remainingMs -= deltaMs;
                if (_remainingMs > 0f)
                    return;
                var pending = _pending;
                _pending = null;
                pending();
            }
        }
    }
}
