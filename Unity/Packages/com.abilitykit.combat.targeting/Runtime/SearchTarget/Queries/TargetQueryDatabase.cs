#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 根据运行时上下文构建查询。业务包可实现该接口来扩展目标查找查询。
    /// </summary>
    public interface ITargetQueryFactory
    {
        /// <summary>
        /// 根据上下文尝试构建查询；无法构建时返回失败，目录不会执行失败输出。
        /// </summary>
        bool TryBuild(SearchContext context, out SearchQuery query);
    }

    /// <summary>
    /// 静态查询工厂，适用于不需要根据上下文动态重建的查询。
    /// </summary>
    public sealed class StaticTargetQueryFactory : ITargetQueryFactory
    {
        private readonly SearchQuery _query;

        /// <summary>
        /// 保存查询值，沿用该查询持有的策略实例。
        /// </summary>
        public StaticTargetQueryFactory(in SearchQuery query)
        {
            _query = query;
        }

        /// <summary>
        /// 返回原查询而不读取上下文；查询缺少候选提供者时返回失败。
        /// </summary>
        public bool TryBuild(SearchContext context, out SearchQuery query)
        {
            query = _query;
            return query.Provider != null;
        }
    }

    /// <summary>
    /// 按标识登记并执行目标查询工厂的目录。
    /// </summary>
    /// <remarks>
    /// 仅目录读写受锁保护；工厂与查询在锁外执行，移除注册不会取消已取得工厂的查询。
    /// 并发调用需要独立的上下文和结果容器，并由调用方保证共享策略的并发安全。
    /// </remarks>
    public sealed class TargetQueryDatabase
    {
        private readonly Dictionary<int, ITargetQueryFactory> _queries = new Dictionary<int, ITargetQueryFactory>();
        private readonly object _syncRoot = new object();
        private readonly TargetSearchEngine _engine;

        /// <summary>
        /// 创建使用默认搜索引擎的空目录。
        /// </summary>
        public TargetQueryDatabase()
            : this(new TargetSearchEngine())
        {
        }

        /// <summary>
        /// 创建使用指定搜索引擎的空目录；空引擎参数使用新建的默认引擎。
        /// </summary>
        public TargetQueryDatabase(TargetSearchEngine? engine)
        {
            _engine = engine ?? new TargetSearchEngine();
        }

        /// <summary>
        /// 获取当前已登记的查询标识数。
        /// </summary>
        public int Count
        {
            get
            {
                lock (_syncRoot)
                {
                    return _queries.Count;
                }
            }
        }

        /// <summary>
        /// 新增或替换指定标识的工厂；空工厂参数表示移除注册。
        /// </summary>
        public void Register(int queryId, ITargetQueryFactory? factory)
        {
            lock (_syncRoot)
            {
                if (factory == null)
                {
                    _queries.Remove(queryId);
                    return;
                }

                _queries[queryId] = factory;
            }
        }

        /// <summary>
        /// 将现有查询作为静态工厂登记，替换同标识的旧注册。
        /// </summary>
        public void Register(int queryId, in SearchQuery query)
        {
            Register(queryId, new StaticTargetQueryFactory(in query));
        }

        /// <summary>
        /// 移除指定标识，返回是否实际移除了注册。
        /// </summary>
        public bool Unregister(int queryId)
        {
            lock (_syncRoot)
            {
                return _queries.Remove(queryId);
            }
        }

        /// <summary>
        /// 读取当前工厂引用；未注册时返回失败和空引用，不调用工厂。
        /// </summary>
        public bool TryGetFactory(int queryId, [NotNullWhen(true)] out ITargetQueryFactory? factory)
        {
            lock (_syncRoot)
            {
                return _queries.TryGetValue(queryId, out factory);
            }
        }

        /// <summary>
        /// 验证参数并清空输出，按标识构建查询并写入目标句柄。
        /// </summary>
        /// <remarks>
        /// 未注册、工厂返回失败或缺少提供者时返回失败；执行成功但未命中仍返回成功。
        /// 工厂及查询异常继续传播，异常时的已写入结果不回滚。
        /// </remarks>
        public bool TrySearchIds(int queryId, SearchContext context, List<EntityId> results)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (results == null) throw new ArgumentNullException(nameof(results));
            results.Clear();

            if (!TryGetFactory(queryId, out var factory)) return false;
            if (!factory.TryBuild(context, out var query) || query.Provider == null) return false;

            _engine.SearchIds(in query, context, results);
            return true;
        }

        /// <summary>
        /// 按标识构建并执行查询；成功时由调用方释放结果租约。
        /// </summary>
        /// <remarks>
        /// 未注册、工厂返回失败或缺少提供者时返回失败与空结果引用；工厂及查询异常继续传播。
        /// </remarks>
        public bool TrySearchIds(int queryId, SearchContext context, [NotNullWhen(true)] out SearchResult? result)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            result = null;

            if (!TryGetFactory(queryId, out var factory)) return false;
            if (!factory.TryBuild(context, out var query) || query.Provider == null) return false;

            result = _engine.SearchIds(in query, context);
            return true;
        }

        /// <summary>
        /// 删除目录中的所有注册，不销毁已登记的策略实例。
        /// </summary>
        public void Clear()
        {
            lock (_syncRoot)
            {
                _queries.Clear();
            }
        }
    }
}
