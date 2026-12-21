using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.GameplayTags;
using IGameplayTagService = AbilityKit.GameplayTags.IGameplayTagService;
using ITagEffectRouter = AbilityKit.GameplayTags.ITagEffectRouter;
using ITagChangeSubscriber = AbilityKit.GameplayTags.ITagChangeSubscriber;
using GameplayTagContainer = AbilityKit.GameplayTags.GameplayTagContainer;
using GameplayTagDelta = AbilityKit.GameplayTags.GameplayTagDelta;
using GameplayTagSource = AbilityKit.GameplayTags.GameplayTagSource;

namespace AbilityKit.Ability.Tags
{
    /// <summary>
    /// 订阅当前世界的标签服务，将标签增量和变更后的标签容器同步分发给订阅者。
    /// </summary>
    /// <remarks>通常按注册顺序分发，不复制订阅列表或标签容器；回调中不应修改订阅列表。单个订阅者的异常不会中断后续分发。</remarks>
    public sealed class TagEffectRouter : ITagEffectRouter, IWorldInitializable
    {
        private readonly List<ITagChangeSubscriber> _subscribers = new List<ITagChangeSubscriber>(8);

        private IGameplayTagService _tagService;

        /// <summary>
        /// 解析必需的标签服务并绑定变更事件；已绑定时不要重复初始化。
        /// </summary>
        /// <param name="services">当前世界的服务解析器。</param>
        /// <exception cref="ArgumentNullException">服务解析器为空。</exception>
        public void OnInit(IWorldResolver services)
        {
            if (services == null) throw new ArgumentNullException(nameof(services));
            _tagService = services.Resolve<IGameplayTagService>();
            _tagService.TagsChanged += OnTagsChanged;
        }

        /// <summary>
        /// 解除对标签服务的事件订阅并清空本路由器的订阅列表，不释放标签服务或订阅者。
        /// </summary>
        public void Dispose()
        {
            if (_tagService != null)
            {
                _tagService.TagsChanged -= OnTagsChanged;
            }

            _subscribers.Clear();
            _tagService = null;
        }

        /// <summary>
        /// 将订阅者加入分发列表末尾；已登记时保持原顺序。
        /// </summary>
        /// <param name="subscriber">接收标签变更的订阅者。</param>
        /// <exception cref="ArgumentNullException">订阅者为空。</exception>
        public void Register(ITagChangeSubscriber subscriber)
        {
            if (subscriber == null) throw new ArgumentNullException(nameof(subscriber));
            if (!_subscribers.Contains(subscriber))
            {
                _subscribers.Add(subscriber);
            }
        }

        /// <summary>
        /// 从分发列表移除订阅者。
        /// </summary>
        /// <param name="subscriber">要移除的订阅者；允许为空。</param>
        /// <returns>实际移除时返回真。</returns>
        public bool Unregister(ITagChangeSubscriber subscriber)
        {
            if (subscriber == null) return false;
            return _subscribers.Remove(subscriber);
        }

        /// <summary>
        /// 按注册顺序读取当前订阅者。
        /// </summary>
        /// <returns>内部列表的只读接口，不是快照；枚举期间不要修改订阅列表。</returns>
        public IReadOnlyList<ITagChangeSubscriber> GetSubscribers()
        {
            return _subscribers;
        }

        private void OnTagsChanged(int ownerId, GameplayTagDelta delta, GameplayTagSource source)
        {
            if (_tagService == null) return;

            var currentTags = _tagService.GetTags(ownerId);
            for (int i = 0; i < _subscribers.Count; i++)
            {
                try
                {
                    _subscribers[i]?.OnTagsChanged(ownerId, currentTags, delta, source);
                }
                catch
                {
                    /*
                     * 隔离当前订阅者的异常，使后续订阅者仍能收到本次变更。
                     */
                }
            }
        }
    }
}
