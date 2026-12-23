using System.Text;
using System.Text.RegularExpressions;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Hierarchy;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.View;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.World.ECS;
using NUnit.Framework;
using UnityEngine;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class BattleViewHierarchyTests
    {
        [SetUp]
        public void SetUp()
        {
            DestroyExistingRoot();
        }

        [TearDown]
        public void TearDown()
        {
            DestroyExistingRoot();
        }

        [Test]
        public void Acquire_PrecreatesStableCategoryLayout_AndUsesSharedLease()
        {
            var first = BattleViewHierarchyRoot.Acquire();
            var second = BattleViewHierarchyRoot.Acquire();

            Assert.AreSame(first, second);
            Assert.AreEqual(2, first.LeaseCount);
            Assert.IsNotNull(first.transform.Find("_Active/_Character"));
            Assert.IsNotNull(first.transform.Find("_Active/_Area"));
            Assert.IsNotNull(first.transform.Find("_Active/_FloatingText"));
            Assert.IsNotNull(first.transform.Find("_Pool/_Shell"));
            Assert.IsNotNull(first.transform.Find("_Pool/_FloatingText"));
            Assert.IsNotNull(first.transform.Find("_Debug/_Inspector"));

            first.Release();

            Assert.IsNotNull(second);
            Assert.AreEqual(1, second.LeaseCount);

            second.Release();

            if (Application.isPlaying)
            {
                Assert.AreEqual(0, second.LeaseCount);
            }
            else
            {
                Assert.IsTrue(second == null);
            }
        }

        [Test]
        public void SharedOverlay_KeepsOtherViewProviderAfterOneLeaseDetaches()
        {
            var predicted = BattleViewHierarchyRoot.Acquire();
            var confirmed = BattleViewHierarchyRoot.Acquire();
            var overlay = predicted.GetOrAddStatsOverlay();
            var predictedStats = new NamedStatsProvider("predicted");
            var confirmedStats = new NamedStatsProvider("confirmed");
            try
            {
                overlay.RegisterProvider(predictedStats);
                overlay.RegisterProvider(confirmedStats);
                overlay.RefreshNow();
                StringAssert.Contains("predicted", predicted.gameObject.name);
                StringAssert.Contains("confirmed", predicted.gameObject.name);

                overlay.UnregisterProvider(predictedStats);
                overlay.UnregisterProvider(predictedStats);
                predicted.Release();
                overlay.RefreshNow();
                StringAssert.DoesNotContain("predicted", confirmed.gameObject.name);
                StringAssert.Contains("confirmed", confirmed.gameObject.name);
            }
            finally
            {
                overlay.UnregisterProvider(confirmedStats);
                confirmed.Release();
            }
        }

        [Test]
        public void EventSinks_RemoveOnlyTheirOwnProjectileStatsFromSharedOverlay()
        {
            var root = BattleViewHierarchyRoot.Acquire();
            var overlay = root.GetOrAddStatsOverlay();
            var hierarchy = new BattleViewHierarchyManager(root);
            var world = new EntityWorld();
            var vfxRoot = world.Create("event-sink-vfx");
            BattleViewEventSink first = null;
            BattleViewEventSink second = null;
            try
            {
                first = new BattleViewEventSink(null, null, null, null, in vfxRoot, null, null, null, hierarchy);
                second = new BattleViewEventSink(null, null, null, null, in vfxRoot, null, null, null, hierarchy);
                overlay.RefreshNow();
                Assert.AreEqual(2, Regex.Matches(root.gameObject.name, "P:").Count);

                first.Clear();
                first.Clear();
                overlay.RefreshNow();
                Assert.AreEqual(1, Regex.Matches(root.gameObject.name, "P:").Count);

                second.Clear();
                overlay.RefreshNow();
                StringAssert.DoesNotContain("P:", root.gameObject.name);
            }
            finally
            {
                first?.Clear();
                second?.Clear();
                world.DestroyRecursive(vfxRoot.Id);
                root.Release();
            }
        }

        [Test]
        public void ViewInstanceResources_ReleasesOnlyItsOwnHierarchyAndCapabilityResources()
        {
            const string actorsName = "[Battle:test:Actors]";
            const string fullName = "[Battle:test:Full]";
            var actors = ViewInstanceResources.Create(
                actorsName, null, BattleProjectionViewCapabilities.Actors);
            var full = ViewInstanceResources.Create(
                fullName, null, BattleProjectionViewCapabilities.Full);
            var actorsRoot = BattleViewHierarchyRoot.CreateOrFind(actorsName);
            var fullRoot = BattleViewHierarchyRoot.CreateOrFind(fullName);
            try
            {
                Assert.IsNotNull(actors.ShellPool);
                Assert.IsNull(actors.AreaVfxPool);
                Assert.IsNull(actors.CameraController);
                Assert.IsNotNull(full.AreaVfxPool);
                Assert.IsNotNull(full.CameraController);

                actors.Dispose();
                Assert.AreEqual(1, fullRoot.LeaseCount);
            }
            finally
            {
                actors.Dispose();
                full.Dispose();
            }

            if (Application.isPlaying)
            {
                Assert.AreEqual(0, actorsRoot.LeaseCount);
                Assert.AreEqual(0, fullRoot.LeaseCount);
            }
            else
            {
                Assert.IsTrue(actorsRoot == null);
                Assert.IsTrue(fullRoot == null);
            }
        }

        private sealed class NamedStatsProvider : IPoolStatsProvider
        {
            private readonly string _name;
            public NamedStatsProvider(string name) => _name = name;
            public void AppendStats(StringBuilder builder) => builder.Append(_name);
        }

        [Test]
        public void FloatingText_MovesBetweenActiveAndPoolCategories()
        {
            var root = BattleViewHierarchyRoot.CreateOrFind();
            var factory = new BattleWorldFloatingTextFactory(root.Manager);
            var text = factory.Create("100", Vector3.one, Color.red);

            Assert.AreSame(
                root.Manager.GetCategoryRoot(BattleViewCategory.ActiveFloatingText),
                text.GameObject.transform.parent);

            factory.Release(text);

            Assert.AreSame(
                root.Manager.GetCategoryRoot(BattleViewCategory.PoolFloatingText),
                text.GameObject.transform.parent);
            Assert.IsFalse(text.GameObject.activeSelf);

            factory.ClearPool();
        }

        [Test]
        public void PooledShellLoader_MovesRentedShellToEntityCategory()
        {
            var root = BattleViewHierarchyRoot.CreateOrFind();
            var pool = new BattleViewShellPool(
                _ => new GameObject("Shell"),
                defaultCapacity: 0,
                maxSize: 2,
                hierarchy: root.Manager);
            var loader = new PooledBattleViewShellLoader(pool, root.Manager);

            var shell = loader.CreateShellGameObject(10, 42, BattleEntityKind.Monster);

            Assert.AreSame(
                root.Manager.GetCategoryRoot(BattleViewCategory.ActiveMonster),
                shell.transform.parent);

            pool.Return(42, shell);

            Assert.AreSame(
                root.Manager.GetBucketRoot(BattleViewCategory.PoolShell, 42),
                shell.transform.parent);
            Assert.IsFalse(shell.activeSelf);

            pool.Clear();
        }

        [Test]
        public void AreaPlacer_GroupsWorldAreaButPreservesEntityAttachment()
        {
            var root = BattleViewHierarchyRoot.CreateOrFind();
            var placer = new BattleAreaViewObjectPlacer(root.Manager);
            var area = new GameObject("Area");
            var attach = new GameObject("Attach");

            placer.Place(area, 77, null, new Vector3(1f, 2f, 3f));

            Assert.AreSame(
                root.Manager.GetBucketRoot(BattleViewCategory.ActiveArea, 77),
                area.transform.parent);
            Assert.AreEqual(new Vector3(1f, 2f, 3f), area.transform.position);

            placer.Place(area, 77, attach.transform, Vector3.zero);

            Assert.AreSame(attach.transform, area.transform.parent);
            Assert.AreEqual(Vector3.zero, area.transform.localPosition);

            Object.DestroyImmediate(attach);
        }

        private static void DestroyExistingRoot()
        {
            var root = BattleViewHierarchyRoot.FindAny();
            if (root != null)
            {
                root.DestroyHierarchy();
            }
        }
    }
}
