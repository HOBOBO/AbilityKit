#nullable enable

using System;
using NUnit.Framework;

namespace AbilityKit.Compute.UnityJobs.Tests
{
    public sealed class UnityComputeBufferTests
    {
        [Test]
        public void EnsureCapacity_ReusesGrowsAndRejectsAccessAfterDispose()
        {
            var buffer = new UnityComputeBuffer<int>();
            try
            {
                Assert.That(buffer.EnsureCapacity(0).IsCreated, Is.False);
                Assert.That(buffer.IsCreated, Is.False);
                var initial = buffer.EnsureCapacity(1);
                initial[0] = 42;
                Assert.That(buffer.Capacity, Is.EqualTo(64));

                var reused = buffer.EnsureCapacity(32);
                Assert.That(buffer.Capacity, Is.EqualTo(64));
                Assert.That(reused[0], Is.EqualTo(42));

                buffer.EnsureCapacity(65);
                Assert.That(buffer.Capacity, Is.EqualTo(128));
            }
            finally
            {
                buffer.Dispose();
            }

            Assert.That(buffer.IsCreated, Is.False);
            Assert.Throws<ObjectDisposedException>(() => buffer.EnsureCapacity(1));
            Assert.Throws<ObjectDisposedException>(() => _ = buffer.Array);
            buffer.Dispose();
        }

        [Test]
        public void EnsureCapacity_OverflowPreservesCurrentArray()
        {
            using (var buffer = new UnityComputeBuffer<int>())
            {
                var current = buffer.EnsureCapacity(1);
                current[0] = 42;

                Assert.Throws<OverflowException>(() => buffer.EnsureCapacity(int.MaxValue));

                Assert.That(buffer.IsCreated, Is.True);
                Assert.That(buffer.Capacity, Is.EqualTo(64));
                Assert.That(buffer.Array[0], Is.EqualTo(42));
            }
        }
    }
}
