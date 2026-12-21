using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.GameplayTags;
using GameplayTagContainer = AbilityKit.GameplayTags.GameplayTagContainer;
using GameplayTagDelta = AbilityKit.GameplayTags.GameplayTagDelta;
using GameplayTagSource = AbilityKit.GameplayTags.GameplayTagSource;
using GameplayTag = AbilityKit.GameplayTags.GameplayTag;
using ITagTemplateRegistry = AbilityKit.GameplayTags.ITagTemplateRegistry;

namespace AbilityKit.Ability.Tags
{
    /// <summary>
    /// 管理所有者的有效标签，并按标签和来源记录引用次数。
    /// </summary>
    public sealed class GameplayTagService : IGameplayTagService, IWorldInitializable
    {
        /// <summary>
        /// 保存单个所有者的当前标签与引用账目。
        /// </summary>
        private sealed class OwnerState
        {
            /// <summary>
            /// 存放当前存在的标签，用于匹配查询和变更后的读取。
            /// </summary>
            public readonly GameplayTagContainer Tags = new GameplayTagContainer();

            /// <summary>
            /// 先按标签标识索引，再按来源标识保存持有次数。
            /// </summary>
            public readonly Dictionary<int, Dictionary<long, int>> Refs = new Dictionary<int, Dictionary<long, int>>();
        }

        private readonly Dictionary<int, OwnerState> _owners = new Dictionary<int, OwnerState>();
        private ITagTemplateRegistry _templates;

        /// <summary>
        /// 标签操作产生非空增量后，同步通知订阅者所有者标识、增量和本次操作的来源。
        /// </summary>
        /// <remarks>仅改变引用次数而不改变标签是否存在时不通知。直接订阅者抛出的异常会传播给调用方，已写入的状态不会回滚。</remarks>
        public event Action<int, GameplayTagDelta, GameplayTagSource> TagsChanged;

        /// <summary>
        /// 从当前世界解析可选的标签模板表；未注册时仍可直接应用模板对象。
        /// </summary>
        /// <param name="services">当前世界的服务解析器。</param>
        /// <exception cref="ArgumentNullException">服务解析器为空。</exception>
        public void OnInit(IWorldResolver services)
        {
            if (services == null) throw new ArgumentNullException(nameof(services));
            services.TryResolve(out _templates);
        }

        /// <summary>
        /// 丢弃全部所有者的标签和引用记录，不逐个发送移除通知。
        /// </summary>
        public void Dispose()
        {
            _owners.Clear();
        }

        /// <summary>
        /// 返回所有者当前使用的标签容器；有效标识尚无状态时会创建空容器。
        /// </summary>
        /// <param name="ownerId">所有者标识，必须为正数。</param>
        /// <returns>当前标签容器；标识无效时返回空引用。</returns>
        /// <remarks>这是服务内部容器，不是快照。应通过服务修改标签，否则会绕过计数和变更通知。</remarks>
        public GameplayTagContainer GetTags(int ownerId)
        {
            if (ownerId <= 0) return null;
            return GetOrCreate(ownerId).Tags;
        }

        /// <summary>
        /// 清除所有者的状态和引用记录；原容器非空时，以系统来源通知整组标签已移除。
        /// </summary>
        /// <param name="ownerId">要清除的所有者标识；无效或不存在时不操作。</param>
        public void ClearOwner(int ownerId)
        {
            if (ownerId <= 0) return;
            if (!_owners.TryGetValue(ownerId, out var state)) return;
            _owners.Remove(ownerId);
            if (state.Tags.Count > 0)
                Raise(ownerId, new GameplayTagDelta(null, new GameplayTagContainer(state.Tags)), GameplayTagSource.System);
        }

        /// <summary>
        /// 查询当前标签是否匹配，不为缺少状态的所有者创建容器。
        /// </summary>
        /// <param name="ownerId">要查询的所有者标识。</param>
        /// <param name="tag">要匹配的标签。</param>
        /// <param name="exact">为真时只匹配同一标签，否则使用标签层级匹配。</param>
        /// <returns>找到匹配项时返回真；标识或标签无效时返回假。</returns>
        public bool HasTag(int ownerId, GameplayTag tag, bool exact = false)
        {
            if (ownerId <= 0) return false;
            if (!tag.IsValid) return false;

            if (!_owners.TryGetValue(ownerId, out var state) || state == null)
            {
                return false;
            }

            return exact
                ? state.Tags.HasTagExact(tag)
                : state.Tags.HasTag(tag);
        }

        /// <summary>
        /// 只执行模板的移除列表，清除列出的标签及其全部来源引用，不撤销模板的授予列表。
        /// </summary>
        /// <param name="ownerId">目标所有者标识。</param>
        /// <param name="template">提供移除列表的模板，不检查其应用条件。</param>
        /// <param name="source">通知中使用的有效来源，不限制被移除的来源。</param>
        /// <returns>参数有效且所有者已有状态时返回真，即使没有实际移除标签。</returns>
        public bool RemoveTemplate(int ownerId, GameplayTagTemplate template, GameplayTagSource source)
        {
            if (ownerId <= 0) return false;
            if (template == null) return false;
            if (!source.IsValid) return false;

            if (!_owners.TryGetValue(ownerId, out var state) || state == null)
            {
                return false;
            }

            if (template.RemoveTags == null || template.RemoveTags.Count == 0)
            {
                return true;
            }

            GameplayTagContainer removed = null;
            foreach (var t in template.RemoveTags)
            {
                if (!t.IsValid) continue;

                if (TryRemoveAllRefs(state, t.Value, out var becameAbsent) && becameAbsent)
                {
                    state.Tags.Remove(t);
                    removed ??= new GameplayTagContainer();
                    removed.Add(t);
                }
            }

            if (removed != null)
            {
                Raise(ownerId, new GameplayTagDelta(null, removed), source);
            }

            return true;
        }

        /// <summary>
        /// 先按移除列表清除标签的全部来源引用，再按授予列表为当前来源增加引用；有增量时合并通知一次。
        /// </summary>
        /// <param name="ownerId">目标所有者标识。</param>
        /// <param name="template">包含应用条件、移除列表和授予列表的模板。</param>
        /// <param name="source">用于授予计数及变更通知的有效来源。</param>
        /// <param name="checkRequirements">为真时，在修改标签之前检查模板的应用条件。</param>
        /// <returns>参数有效且通过所请求的条件检查时返回真，不要求实际发生标签变更。</returns>
        public bool ApplyTemplate(int ownerId, GameplayTagTemplate template, GameplayTagSource source, bool checkRequirements = false)
        {
            if (ownerId <= 0) return false;
            if (template == null) return false;
            if (!source.IsValid) return false;

            var state = GetOrCreate(ownerId);

            if (checkRequirements)
            {
                if (!template.Requirements.IsSatisfiedBy(state.Tags))
                {
                    return false;
                }
            }

            GameplayTagContainer added = null;
            GameplayTagContainer removed = null;

            if (template.RemoveTags != null && template.RemoveTags.Count > 0)
            {
                foreach (var t in template.RemoveTags)
                {
                    if (!t.IsValid) continue;

                    if (TryRemoveAllRefs(state, t.Value, out var becameAbsent) && becameAbsent)
                    {
                        state.Tags.Remove(t);
                        removed ??= new GameplayTagContainer();
                        removed.Add(t);
                    }
                }
            }

            if (template.GrantTags != null && template.GrantTags.Count > 0)
            {
                foreach (var t in template.GrantTags)
                {
                    if (!t.IsValid) continue;

                    if (TryAddRef(state, t.Value, source.Value, out var becamePresent) && becamePresent)
                    {
                        state.Tags.Add(t);
                        added ??= new GameplayTagContainer();
                        added.Add(t);
                    }
                }
            }

            if (added != null || removed != null)
            {
                Raise(ownerId, new GameplayTagDelta(added, removed), source);
            }

            return true;
        }

        /// <summary>
        /// 为指定来源增加一次标签引用；标签从不存在变为存在时通知订阅者。
        /// </summary>
        /// <param name="ownerId">目标所有者标识。</param>
        /// <param name="tag">要增加引用的标签。</param>
        /// <param name="source">持有该引用的有效来源；同一来源可以重复增加引用。</param>
        /// <returns>引用成功增加时返回真，即使标签原已存在。</returns>
        public bool AddTag(int ownerId, GameplayTag tag, GameplayTagSource source)
        {
            if (ownerId <= 0) return false;
            if (!tag.IsValid) return false;
            if (!source.IsValid) return false;

            var state = GetOrCreate(ownerId);
            if (!TryAddRef(state, tag.Value, source.Value, out var becamePresent))
            {
                return false;
            }

            if (!becamePresent)
            {
                return true;
            }

            state.Tags.Add(tag);

            var added = new GameplayTagContainer();
            added.Add(tag);
            Raise(ownerId, new GameplayTagDelta(added, null), source);
            return true;
        }

        /// <summary>
        /// 释放指定来源的一次标签引用；最后一次引用释放后才移除标签并通知订阅者。
        /// </summary>
        /// <param name="ownerId">目标所有者标识。</param>
        /// <param name="tag">要释放引用的标签。</param>
        /// <param name="source">原引用的持有来源，不影响其他来源的计数。</param>
        /// <returns>找到并释放该来源的引用时返回真，即使标签仍然存在。</returns>
        public bool RemoveTag(int ownerId, GameplayTag tag, GameplayTagSource source)
        {
            if (ownerId <= 0) return false;
            if (!tag.IsValid) return false;
            if (!source.IsValid) return false;

            if (!_owners.TryGetValue(ownerId, out var state) || state == null)
            {
                return false;
            }

            if (!TryRemoveRef(state, tag.Value, source.Value, out var becameAbsent))
            {
                return false;
            }

            if (!becameAbsent)
            {
                return true;
            }

            state.Tags.Remove(tag);

            var removed = new GameplayTagContainer();
            removed.Add(tag);
            Raise(ownerId, new GameplayTagDelta(null, removed), source);
            return true;
        }

        /// <summary>
        /// 按标识查找模板并应用，先移除各指定标签的全部引用，再按当前来源授予标签。
        /// </summary>
        /// <param name="ownerId">目标所有者标识。</param>
        /// <param name="templateId">已注册的正数模板标识。</param>
        /// <param name="source">用于授予计数及变更通知的有效来源。</param>
        /// <param name="checkRequirements">为真时，在修改标签之前检查模板的应用条件。</param>
        /// <returns>参数有效、找到模板且通过所请求的条件检查时返回真；模板表缺失时返回假。</returns>
        public bool ApplyTemplate(int ownerId, int templateId, GameplayTagSource source, bool checkRequirements = false)
        {
            if (ownerId <= 0) return false;
            if (templateId <= 0) return false;
            if (!source.IsValid) return false;
            if (_templates == null) return false;

            if (!_templates.TryGet(templateId, out var template) || template == null)
            {
                return false;
            }

            var state = GetOrCreate(ownerId);

            if (checkRequirements)
            {
                if (!template.Requirements.IsSatisfiedBy(state.Tags))
                {
                    return false;
                }
            }

            GameplayTagContainer added = null;
            GameplayTagContainer removed = null;

            if (template.RemoveTags != null && template.RemoveTags.Count > 0)
            {
                foreach (var t in template.RemoveTags)
                {
                    if (!t.IsValid) continue;

                    if (TryRemoveAllRefs(state, t.Value, out var becameAbsent) && becameAbsent)
                    {
                        state.Tags.Remove(t);
                        removed ??= new GameplayTagContainer();
                        removed.Add(t);
                    }
                }
            }

            if (template.GrantTags != null && template.GrantTags.Count > 0)
            {
                foreach (var t in template.GrantTags)
                {
                    if (!t.IsValid) continue;

                    if (TryAddRef(state, t.Value, source.Value, out var becamePresent) && becamePresent)
                    {
                        state.Tags.Add(t);
                        added ??= new GameplayTagContainer();
                        added.Add(t);
                    }
                }
            }

            if (added != null || removed != null)
            {
                Raise(ownerId, new GameplayTagDelta(added, removed), source);
            }

            return true;
        }

        private OwnerState GetOrCreate(int ownerId)
        {
            if (!_owners.TryGetValue(ownerId, out var state) || state == null)
            {
                state = new OwnerState();
                _owners[ownerId] = state;
            }
            return state;
        }

        private static bool TryAddRef(OwnerState state, int tagId, long source, out bool becamePresent)
        {
            becamePresent = false;
            if (state == null) return false;
            if (tagId <= 0) return false;
            if (source == 0) return false;

            if (!state.Refs.TryGetValue(tagId, out var bySource) || bySource == null)
            {
                bySource = new Dictionary<long, int>();
                state.Refs[tagId] = bySource;
            }

            var wasPresent = state.Tags.HasTagExact(GameplayTag.FromId(tagId));

            bySource.TryGetValue(source, out var count);
            count++;
            bySource[source] = count;

            if (!wasPresent)
            {
                becamePresent = true;
            }

            return true;
        }

        private static bool TryRemoveRef(OwnerState state, int tagId, long source, out bool becameAbsent)
        {
            becameAbsent = false;
            if (state == null) return false;
            if (tagId <= 0) return false;
            if (source == 0) return false;

            if (!state.Refs.TryGetValue(tagId, out var bySource) || bySource == null)
            {
                return false;
            }

            if (!bySource.TryGetValue(source, out var count) || count <= 0)
            {
                return false;
            }

            count--;
            if (count <= 0)
            {
                bySource.Remove(source);
            }
            else
            {
                bySource[source] = count;
            }

            if (bySource.Count == 0)
            {
                state.Refs.Remove(tagId);

                becameAbsent = true;
            }

            return true;
        }

        private static bool TryRemoveAllRefs(OwnerState state, int tagId, out bool becameAbsent)
        {
            becameAbsent = false;
            if (state == null) return false;
            if (tagId <= 0) return false;

            if (!state.Refs.TryGetValue(tagId, out var bySource) || bySource == null || bySource.Count == 0)
            {
                /*
                 * 全量移除也处理容器中仍存在但没有引用记录的标签，避免残留。
                 */
                if (state.Tags.HasTagExact(GameplayTag.FromId(tagId)))
                {
                    becameAbsent = true;
                    return true;
                }
                return false;
            }

            state.Refs.Remove(tagId);
            becameAbsent = true;
            return true;
        }

        private void Raise(int ownerId, GameplayTagDelta delta, GameplayTagSource source)
        {
            if (delta.IsEmpty) return;
            TagsChanged?.Invoke(ownerId, delta, source);
        }
    }
}
