using System.Collections.Generic;
using AbilityKit.Core.Pooling;

namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 提供运动管线及内部工作集合的池化复用；来源本身不由此池管理。
    /// </summary>
    public static class MotionPipelinePool
    {
        private static readonly ObjectPool<List<IMotionSource>> SourceListPool = Pools.GetPool(
            createFunc: () => new List<IMotionSource>(4),
            onRelease: l => l.Clear(),
            defaultCapacity: 64,
            maxSize: 2048,
            collectionCheck: false);

        private static readonly ObjectPool<Dictionary<int, int>> BestIndexDictionaryPool = Pools.GetPool(
            createFunc: () => new Dictionary<int, int>(8),
            onRelease: d => d.Clear(),
            defaultCapacity: 64,
            maxSize: 2048,
            collectionCheck: false);

        private static readonly ObjectPool<List<int>> IntListPool = Pools.GetPool(
            createFunc: () => new List<int>(8),
            onRelease: l => l.Clear(),
            defaultCapacity: 64,
            maxSize: 2048,
            collectionCheck: false);

        private static readonly ObjectPool<MotionPipeline> Pool = Pools.GetPool(
            createFunc: () => new MotionPipeline(),
            onRelease: p => p.Reset(),
            defaultCapacity: 32,
            maxSize: 1024,
            collectionCheck: false);

        /// <summary>
        /// 租用可配置的运动管线；归还的实例已清空此前挂接的数据。
        /// </summary>
        public static MotionPipeline Rent()
        {
            return Pool.Get();
        }

        /// <summary>
        /// 将未释放的管线归还并重置，空引用忽略。
        /// 勿重复归还或在归还后继续使用；调用方仍须处理管线中来源的归属与清理。
        /// </summary>
        public static void Release(MotionPipeline pipeline)
        {
            if (pipeline == null) return;
            Pool.Release(pipeline);
        }

        internal static List<IMotionSource> RentSourceList()
        {
            return SourceListPool.Get();
        }

        internal static void ReleaseSourceList(List<IMotionSource> list)
        {
            if (list == null) return;
            SourceListPool.Release(list);
        }

        internal static Dictionary<int, int> RentBestIndexDictionary()
        {
            return BestIndexDictionaryPool.Get();
        }

        internal static void ReleaseBestIndexDictionary(Dictionary<int, int> dictionary)
        {
            if (dictionary == null) return;
            BestIndexDictionaryPool.Release(dictionary);
        }

        internal static List<int> RentIntList()
        {
            return IntListPool.Get();
        }

        internal static void ReleaseIntList(List<int> list)
        {
            if (list == null) return;
            IntListPool.Release(list);
        }
    }
}
