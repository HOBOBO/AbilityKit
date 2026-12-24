namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 绑定已有事件名与稳定 ID，供类型化派发复用；不改变订阅或序列化契约。
    /// </summary>
    internal readonly struct MobaBoundTriggerEvent<TArgs>
    {
        internal MobaBoundTriggerEvent(string name)
        {
            Name = name;
            Id = TriggeringIdUtil.GetEventEid(name);
        }

        internal string Name { get; }
        internal int Id { get; }
        internal AbilityKit.Core.Eventing.EventKey<TArgs> Key => new AbilityKit.Core.Eventing.EventKey<TArgs>(Id);
        internal AbilityKit.Core.Eventing.EventKey<object> ObjectKey => new AbilityKit.Core.Eventing.EventKey<object>(Id);

        /// <summary>仅发布类型化事实，不检查或发布 object 通道。</summary>
        internal void PublishTyped(AbilityKit.Triggering.Eventing.IEventBus bus, in TArgs args)
            => bus.Publish(Key, in args);

        /// <summary>
        /// 为已有的同载荷双通道发布先发类型化事件，再检查同 ID 的 object 订阅并按需发布。
        /// 立即模式下，类型化回调对订阅的变更在本次检查生效；异常交由调用方处理。
        /// </summary>
        internal void PublishTypedThenObjectIfSubscribed(AbilityKit.Triggering.Eventing.IEventBus bus, in TArgs args)
            => PublishTypedThenObjectIfSubscribed(bus, in args, in args);

        /// <summary>先发布类型化事实，再按需发布另一个明确提供的 object 通道载荷。</summary>
        internal void PublishTypedThenObjectIfSubscribed<TObject>(AbilityKit.Triggering.Eventing.IEventBus bus,
            in TArgs args, in TObject objectPayload)
        {
#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("moba.event.typed"))
#endif
            {
                PublishTyped(bus, in args);
            }

            var objectKey = ObjectKey;
#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("moba.event.objectCheck"))
#endif
            {
                if (!bus.HasSubscribers(objectKey)) return;
            }

#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("moba.event.object"))
#endif
            {
                object boxed = objectPayload;
                bus.Publish(objectKey, in boxed);
            }
        }

        /// <summary>保留先检查 object 订阅、跳过空类型化载荷的既有管线派发契约。</summary>
        internal void PublishNonNullTypedThenObjectIfInitiallySubscribed(AbilityKit.Triggering.Eventing.IEventBus bus, in TArgs args)
        {
            var objectKey = ObjectKey;
            var publishObject = bus.HasSubscribers(objectKey);
            if (args is not null) PublishTyped(bus, in args);
            if (!publishObject) return;

            object boxed = args;
            bus.Publish(objectKey, in boxed);
        }
    }

    public static class TriggeringIdUtil
    {
        private static readonly object _lock = new object();
        private static readonly System.Collections.Generic.Dictionary<string, int> _eventEidCache = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.Ordinal);
        private static readonly System.Collections.Generic.Dictionary<string, int> _actionAidCache = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.Ordinal);

        public static int GetEventEid(string eventId)
        {
            var key = eventId ?? string.Empty;
            lock (_lock)
            {
                if (_eventEidCache.TryGetValue(key, out var cached)) return cached;
                var eid = AbilityKit.Triggering.Eventing.StableStringId.Get("event:" + eventId);
                _eventEidCache[key] = eid;
                return eid;
            }
        }

        public static int GetActionAid(string actionId)
        {
            var key = actionId ?? string.Empty;
            lock (_lock)
            {
                if (_actionAidCache.TryGetValue(key, out var cached)) return cached;
                var aid = AbilityKit.Triggering.Eventing.StableStringId.Get("action:" + actionId);
                _actionAidCache[key] = aid;
                return aid;
            }
        }
    }
}
