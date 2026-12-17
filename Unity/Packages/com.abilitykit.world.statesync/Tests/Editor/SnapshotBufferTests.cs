using AbilityKit.Ability.StateSync.Buffer;
using AbilityKit.Ability.StateSync.Snapshot;
using NUnit.Framework;

namespace AbilityKit.World.StateSync.Editor.Tests
{
    /// <summary>
    /// 验证状态同步包中快照缓冲区的隔离及淘汰行为。
    /// </summary>
    public sealed class SnapshotBufferTests
    {
        /// <summary>
        /// 验证写入和读取副本不共享可变状态，并检查乱序写入后仍保留最新帧。
        /// </summary>
        [Test]
        public void StateSyncPackage_BufferOwnsCopiesAndKeepsLatestFrames()
        {
            var history = new SnapshotBuffer();
            Assert.That(history.Capacity, Is.EqualTo(128));
            Assert.That(history.TrySetCapacity(2), Is.True);
            var submitted = new WorldStateSnapshot { Frame = 1, WorldFlags = 10 };
            history.Store(1, submitted);
            submitted.WorldFlags = 99;
            var retrieved = history.Get(1);
            Assert.That(retrieved.WorldFlags, Is.EqualTo(10));
            retrieved.WorldFlags = 77;
            Assert.That(history.Get(1).WorldFlags, Is.EqualTo(10));

            history.Store(3, new WorldStateSnapshot { Frame = 3 });
            history.Store(2, new WorldStateSnapshot { Frame = 2 });
            Assert.That(history.Count, Is.EqualTo(2));
            Assert.That(history.GetCapturedFrames(), Is.EqualTo(new[] { 2, 3 }));
            Assert.That(history.TryGet(1, out _), Is.False);
        }
    }
}
