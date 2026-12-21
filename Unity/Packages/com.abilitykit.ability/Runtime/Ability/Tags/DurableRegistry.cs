using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.Services;
using AbilityKit.GameplayTags;
using IDurableRegistry = AbilityKit.GameplayTags.IDurableRegistry;
using IDurable = AbilityKit.GameplayTags.IDurable;

namespace AbilityKit.Ability.Tags
{
    /// <summary>
    /// 按正数所有者标识索引已登记的持久对象，不负责推进或销毁这些对象。
    /// </summary>
    public sealed class DurableRegistry : IDurableRegistry, IService
    {
        private readonly Dictionary<int, List<IDurable>> _byOwner = new Dictionary<int, List<IDurable>>();

        /// <summary>
        /// 清除全部登记，不调用已登记对象的生命周期方法。
        /// </summary>
        public void Dispose()
        {
            _byOwner.Clear();
        }

        /// <summary>
        /// 按对象当前的所有者登记；忽略非正数所有者和同一分组中的重复登记。
        /// </summary>
        /// <param name="durable">要登记的持久对象。</param>
        /// <exception cref="ArgumentNullException">持久对象为空。</exception>
        public void Register(IDurable durable)
        {
            if (durable == null) throw new ArgumentNullException(nameof(durable));
            var owner = durable.OwnerId;
            if (owner <= 0) return;

            if (!_byOwner.TryGetValue(owner, out var list) || list == null)
            {
                list = new List<IDurable>(8);
                _byOwner[owner] = list;
            }

            if (!list.Contains(durable))
            {
                list.Add(durable);
            }
        }

        /// <summary>
        /// 从对象当前所有者的分组注销对象，分组为空时一并删除索引项。
        /// </summary>
        /// <param name="durable">要注销的持久对象；允许为空。</param>
        /// <returns>实际移除登记时返回真。</returns>
        public bool Unregister(IDurable durable)
        {
            if (durable == null) return false;
            var owner = durable.OwnerId;
            if (owner <= 0) return false;

            if (!_byOwner.TryGetValue(owner, out var list) || list == null) return false;
            var removed = list.Remove(durable);
            if (list.Count == 0)
            {
                _byOwner.Remove(owner);
            }
            return removed;
        }

        /// <summary>
        /// 按登记顺序读取指定所有者的持久对象。
        /// </summary>
        /// <param name="ownerId">所有者标识。</param>
        /// <returns>现有分组的只读接口；标识无效或没有分组时返回空集合。</returns>
        /// <remarks>结果不是快照；枚举期间不要修改登记。</remarks>
        public IReadOnlyList<IDurable> GetByOwner(int ownerId)
        {
            if (ownerId <= 0) return Array.Empty<IDurable>();
            if (_byOwner.TryGetValue(ownerId, out var list) && list != null)
            {
                return list;
            }
            return Array.Empty<IDurable>();
        }
    }
}
