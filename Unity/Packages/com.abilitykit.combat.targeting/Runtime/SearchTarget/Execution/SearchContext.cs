#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 搜索上下文中的强类型数据键。键按实例身份区分，名称仅用于诊断。
    /// </summary>
    public sealed class SearchContextKey<T>
    {
        /// <summary>
        /// 获取诊断名称；同名键仍是不同的键。
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// 创建一个独立数据键，未指定名称时使用类型参数的名称。
        /// </summary>
        public SearchContextKey(string? name = null)
        {
            Name = name ?? typeof(T).Name;
        }

        /// <summary>
        /// 返回用于诊断的名称，而非唯一标识。
        /// </summary>
        public override string ToString() => Name;
    }

    /// <summary>
    /// 搜索上下文。框架能力使用显式属性，包外扩展数据使用强类型键。
    /// </summary>
    /// <remarks>
    /// 用于同步查询或串行复用；不要在并发查询之间共享可变上下文，也不要在使用时释放。
    /// 实例归还后、再次租出前，访问上下文会抛出 <see cref="ObjectDisposedException"/>。
    /// 实例复用后旧引用不能区分新旧租约，不得再访问或归还旧引用。
    /// </remarks>
    public sealed class SearchContext : IDisposable
    {
        private readonly Dictionary<object, object> _typedData = new Dictionary<object, object>();
        private bool _poolOwned;
        private int _poolLeaseState;
        private IPositionProvider? _positionProvider;
        private IEntityKeyProvider? _entityKeyProvider;
        private ISearchStats? _searchStats;

        /// <summary>
        /// 获取或设置供位置规则与评分器查询的可选位置来源。
        /// </summary>
        public IPositionProvider? PositionProvider
        {
            get
            {
                ThrowIfReleased();
                return _positionProvider;
            }
            set
            {
                ThrowIfReleased();
                _positionProvider = value;
            }
        }

        /// <summary>
        /// 获取或设置可选的实体键来源；缺省时使用实体句柄的值。
        /// </summary>
        public IEntityKeyProvider? EntityKeyProvider
        {
            get
            {
                ThrowIfReleased();
                return _entityKeyProvider;
            }
            set
            {
                ThrowIfReleased();
                _entityKeyProvider = value;
            }
        }

        /// <summary>
        /// 获取或设置本次查询使用的统计回调；空引用关闭统计。
        /// </summary>
        public ISearchStats? SearchStats
        {
            get
            {
                ThrowIfReleased();
                return _searchStats;
            }
            set
            {
                ThrowIfReleased();
                _searchStats = value;
            }
        }

        /// <summary>
        /// 写入或覆盖指定键的数据；空值移除数据，键不能为 null。
        /// </summary>
        public void SetData<T>(SearchContextKey<T> key, [AllowNull] T value)
        {
            ThrowIfReleased();
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (value is null)
            {
                _typedData.Remove(key);
                return;
            }
            _typedData[key] = value;
        }

        /// <summary>
        /// 按键实例读取数据；缺失时返回失败及类型默认值，键不能为 null。
        /// </summary>
        public bool TryGetData<T>(SearchContextKey<T> key, [MaybeNullWhen(false)] out T value)
        {
            ThrowIfReleased();
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (_typedData.TryGetValue(key, out var stored) && stored is T typed)
            {
                value = typed;
                return true;
            }
            value = default;
            return false;
        }

        /// <summary>
        /// 仅清空按键注入的扩展数据，保留位置、实体键来源和统计配置。
        /// </summary>
        public void ClearData()
        {
            ThrowIfReleased();
            _typedData.Clear();
        }

        /// <summary>
        /// 清空框架能力引用和扩展数据，但不归还上下文。
        /// </summary>
        public void Clear()
        {
            ThrowIfReleased();
            ClearCore();
        }

        /// <summary>
        /// 归还池化上下文；直接创建的上下文只清空状态，允许重新配置后复用。
        /// </summary>
        public void Dispose()
        {
            if (_poolOwned)
            {
                TargetingPool.Release(this);
                return;
            }

            ClearCore();
        }

        internal void ResetForRent()
        {
            _poolOwned = true;
            Volatile.Write(ref _poolLeaseState, 1);
            ClearCore();
        }

        internal bool TryBeginPoolRelease()
        {
            return _poolOwned && Interlocked.Exchange(ref _poolLeaseState, 0) == 1;
        }

        internal void ResetForRelease()
        {
            ClearCore();
        }

        private void ThrowIfReleased()
        {
            if (_poolOwned && Volatile.Read(ref _poolLeaseState) != 1)
            {
                throw new ObjectDisposedException(nameof(SearchContext));
            }
        }

        private void ClearCore()
        {
            _positionProvider = null;
            _entityKeyProvider = null;
            _searchStats = null;
            _typedData.Clear();
        }
    }
}
