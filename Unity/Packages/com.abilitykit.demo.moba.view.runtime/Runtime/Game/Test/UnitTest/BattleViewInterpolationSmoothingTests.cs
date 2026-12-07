using System.Collections.Generic;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Flow;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.World.ECS;
using NUnit.Framework;
using UnityEngine;

namespace AbilityKit.Game.Test.UnitTest
{
    /// <summary>
    /// Headless coverage for the role-follow interpolation pipeline:
    /// position sample buffer (extrapolation) and the position applier
    /// (frame-rate independent smoothing).
    /// </summary>
    public sealed class BattleViewInterpolationSmoothingTests
    {
        [Test]
        public void SampleBuffer_LinearInterpolation_BetweenSamples()
        {
            var buffer = new BattleViewPositionSampleBuffer();
            buffer.Add(time: 0.0d, pos: new Vector3(0f, 0f, 0f));
            buffer.Add(time: 1.0d, pos: new Vector3(10f, 0f, 0f));

            var resolved = buffer.TryEvaluate(0.5d, out var pos);

            Assert.IsTrue(resolved);
            Assert.AreEqual(5f, pos.x, 0.0001f);
            Assert.AreEqual(0f, pos.y, 0.0001f);
            Assert.AreEqual(0f, pos.z, 0.0001f);
        }

        [Test]
        public void SampleBuffer_HoldsLastPosition_WhenFewerThanTwoSamples()
        {
            var buffer = new BattleViewPositionSampleBuffer();
            buffer.Add(time: 0.0d, pos: new Vector3(2f, 3f, 4f));

            // Even far past the only sample, extrapolation cannot derive velocity.
            var resolved = buffer.TryEvaluate(5.0d, out var pos);

            Assert.IsTrue(resolved);
            Assert.AreEqual(new Vector3(2f, 3f, 4f), pos);
        }

        [Test]
        public void SampleBuffer_ExtrapolatesBeyondLastSample_UsingLinearVelocity()
        {
            var buffer = new BattleViewPositionSampleBuffer();
            buffer.Add(time: 0.0d, pos: new Vector3(0f, 0f, 0f));
            buffer.Add(time: 1.0d, pos: new Vector3(10f, 0f, 0f));

            // Stay inside the separately tested 1/15s lead cap: 0.025s at 10/s => +0.25 on X.
            var resolved = buffer.TryEvaluate(1.025d, out var pos);

            Assert.IsTrue(resolved);
            Assert.AreEqual(10.25f, pos.x, 0.0001f);
            Assert.AreEqual(0f, pos.y, 0.0001f);
            Assert.AreEqual(0f, pos.z, 0.0001f);
        }

        [Test]
        public void SampleBuffer_Extrapolation_ClampsAtMaxLeadTime()
        {
            var buffer = new BattleViewPositionSampleBuffer();
            buffer.Add(time: 0.0d, pos: new Vector3(0f, 0f, 0f));
            buffer.Add(time: 1.0d, pos: new Vector3(10f, 0f, 0f));

            // 100s past the latest sample should be clamped to MaxExtrapolationLeadSeconds.
            // With clamp = 1/15s (~0.0667s), position advances by velocity * clamp.
            var resolved = buffer.TryEvaluate(101.0d, out var pos);

            Assert.IsTrue(resolved);
            var clampedX = 10f + 10f * (1f / 15f);
            Assert.AreEqual(clampedX, pos.x, 0.05f);
        }

        [Test]
        public void SampleBuffer_CapacityAtLeastEight_RetainsRecentSamples()
        {
            var buffer = new BattleViewPositionSampleBuffer();
            // Push 10 samples; the buffer should retain the most recent 8.
            for (var i = 0; i < 10; i++)
            {
                buffer.Add(time: i, pos: new Vector3(i, 0f, 0f));
            }

            // The earliest retained time must be 2 (= 10 - 8).
            var resolved = buffer.TryEvaluate(2d, out var firstPos);
            Assert.IsTrue(resolved);
            Assert.AreEqual(2f, firstPos.x, 0.0001f);

            // The latest retained time must be 9.
            var resolvedLast = buffer.TryEvaluate(9d, out var lastPos);
            Assert.IsTrue(resolvedLast);
            Assert.AreEqual(9f, lastPos.x, 0.0001f);
        }

        [Test]
        public void PositionApplier_Smoothing_ApproachesTargetOverMultipleFrames()
        {
            var go = new GameObject("TestActor");
            try
            {
                var handle = new BattleViewHandle { GameObject = go };
                var applier = new BattleViewPositionApplier(handles: null, attachedVfx: null)
                {
                    SmoothingHz = 12f,
                };

                go.transform.position = new Vector3(-20f, 0f, -10f);
                var initialPosition = new Vector3(7f, 0f, 1f);
                applier.ApplyPendingPositionsForTest(handle, initialPosition, deltaTime: 0.05f);
                Assert.AreEqual(initialPosition, go.transform.position);

                // Second frame: target is at +10 X. With Hz=12 and dt=0.05, alpha = 1 - exp(-0.6) ~ 0.451.
                applier.ApplyPendingPositionsForTest(handle, new Vector3(10f, 0f, 0f), deltaTime: 0.05f);
                Assert.Less(go.transform.position.x, 10f);
                Assert.Greater(go.transform.position.x, initialPosition.x);

                // After many frames the position should converge to the target.
                for (var i = 0; i < 60; i++)
                {
                    applier.ApplyPendingPositionsForTest(handle, new Vector3(10f, 0f, 0f), deltaTime: 0.05f);
                }
                Assert.AreEqual(10f, go.transform.position.x, 0.01f);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SettledPose_ContinuesMovingThenBlendsOnlyTheCorrectedActor(bool interpolation)
        {
            var context = ConfirmedViewContextFactory.Create(null, new WorldId("settled-view-test"));
            var localObject = new GameObject("本地角色");
            var remoteObject = new GameObject("远端角色");
            try
            {
                var local = context.EntityFactory.CreateCharacter(new BattleNetId(1));
                var remote = context.EntityFactory.CreateCharacter(new BattleNetId(2));
                Assert.IsTrue(local.TryGetRef(out BattleTransformComponent localPose));
                Assert.IsTrue(remote.TryGetRef(out BattleTransformComponent remotePose));
                var handles = new BattleViewHandleStore();
                handles.GetOrCreate(local.Id).GameObject = localObject;
                handles.GetOrCreate(remote.Id).GameObject = remoteObject;
                var projection = new TestPoseProducer();
                var bridge = new PredictionViewBridge(context.EntityWorld, context.EntityLookup);
                var controller = new BattleViewTransformController(handles, attachedVfx: null)
                {
                    InterpolationEnabled = interpolation
                };
                projection.RemoteX = 0f;
                context.Presentation.SettledPoseFrame = 30;
                bridge.PublishSettledActorTransforms(projection);
                controller.Tick(context, context, 1f);

                projection.RemoteX = 4f;
                bridge.FindSettledPoseCorrections(projection, context.Presentation.SettledPoseCorrections);
                CollectionAssert.AreEquivalent(new[] { 2 }, context.Presentation.SettledPoseCorrections);
                bridge.PublishSettledActorTransforms(projection);
                controller.Tick(context, context, 1f / 60f);
                Assert.That(remoteObject.transform.position.x, Is.InRange(0.001f, 3.999f));

                context.Presentation.SettledPoseCorrections.Clear();
                for (var step = 1; step <= 20; step++)
                {
                    var previous = remoteObject.transform.position.x;
                    context.Presentation.SettledPoseFrame++;
                    projection.RemoteX = 4f + step;
                    bridge.PublishSettledActorTransforms(projection);
                    controller.Tick(context, context, 1f / 30f);
                    Assert.That(remoteObject.transform.position.x, Is.GreaterThan(previous));
                }

                const float stopX = 14f;
                var overrunX = remoteObject.transform.position.x;
                Assert.That(overrunX, Is.GreaterThan(stopX));
                projection.RemoteX = stopX;
                bridge.FindSettledPoseCorrections(projection, context.Presentation.SettledPoseCorrections);
                CollectionAssert.AreEquivalent(new[] { 2 }, context.Presentation.SettledPoseCorrections);
                bridge.PublishSettledActorTransforms(projection);
                controller.Tick(context, context, 1f / 60f);
                Assert.That(remoteObject.transform.position.x, Is.InRange(stopX + 0.001f, overrunX - 0.001f));
                context.Presentation.SettledPoseCorrections.Clear();
                for (var step = 0; step < 8; step++)
                {
                    var previous = remoteObject.transform.position.x;
                    controller.Tick(context, context, 1f / 60f);
                    Assert.That(remoteObject.transform.position.x, Is.InRange(stopX - 0.001f, previous + 0.001f));
                }

                Assert.That(remoteObject.transform.position.x, Is.EqualTo(stopX).Within(0.001f));
                Assert.That(localObject.transform.position.x, Is.EqualTo(9f).Within(0.001f));
                Assert.That(Vector3.Distance(localPose.Position, localObject.transform.position), Is.LessThan(0.001f));
                Assert.IsTrue(controller.TryGetInterpolatedPos(remote.Id, out var corrected));
                Assert.AreEqual(remotePose.Position, corrected);
            }
            finally
            {
                Object.DestroyImmediate(localObject);
                Object.DestroyImmediate(remoteObject);
                ConfirmedViewContextDisposer.Dispose(context, parent => parent.Destroy());
            }
        }

        [Test]
        public void SettledPose_FirstDisplayUsesLatestSampleAndNeverReturnsToPreDisplayHistory()
        {
            var context = ConfirmedViewContextFactory.Create(null, new WorldId("settled-first-display"));
            var model = new GameObject("追帧后出现的模型");
            try
            {
                var actor = context.EntityFactory.CreateCharacter(new BattleNetId(2));
                var handles = new BattleViewHandleStore();
                var handle = handles.GetOrCreate(actor.Id);
                var controller = new BattleViewTransformController(handles, attachedVfx: null);
                var bridge = new PredictionViewBridge(context.EntityWorld, context.EntityLookup);
                var projection = new TestPoseProducer { RemoteX = 0f };
                context.Presentation.SettledPoseFrame = 30;
                bridge.PublishSettledActorTransforms(projection);
                controller.Tick(context, context, 1f / 60f);

                projection.RemoteX = 9f;
                context.Presentation.SettledPoseFrame = 34;
                bridge.PublishSettledActorTransforms(projection);
                handle.GameObject = model;
                controller.Tick(context, context, 1f / 60f);
                Assert.That(model.transform.position.x, Is.EqualTo(9f).Within(0.0001f));

                controller.Tick(context, context, 1f / 60f);
                Assert.That(model.transform.position.x, Is.EqualTo(9f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(model);
                ConfirmedViewContextDisposer.Dispose(context, parent => parent.Destroy());
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PoseInterpolation_OnlyNonSettledPathRetainsOrdinaryDamping(bool settled)
        {
            var context = ConfirmedViewContextFactory.Create(null, new WorldId("pose-single-smoothing"));
            var model = new GameObject("位姿插值模型");
            try
            {
                var actor = context.EntityFactory.CreateCharacter(new BattleNetId(2));
                var handles = new BattleViewHandleStore();
                var handle = handles.GetOrCreate(actor.Id);
                handle.GameObject = model;
                handle.HasPendingPos = true;
                var applier = new BattleViewPositionApplier(handles, attachedVfx: null);
                var origin = Vector3.zero;
                var destination = new Vector3(10f, 0f, 0f);
                handle.Pos.Add(1d, in origin);
                applier.ApplyInterpolatedPositions(1d, 1f / 60f, settled ? (double?)1d : null);
                handle.PendingPos = destination;
                handle.Pos.Add(2d, in destination);

                applier.ApplyInterpolatedPositions(1.5d, 1f / 60f, settled ? (double?)2d : null);
                if (settled) Assert.That(model.transform.position.x, Is.EqualTo(5f).Within(0.0001f));
                else Assert.That(model.transform.position.x, Is.InRange(0.001f, 4.999f));
            }
            finally
            {
                Object.DestroyImmediate(model);
                ConfirmedViewContextDisposer.Dispose(context, parent => parent.Destroy());
            }
        }

        private sealed class TestPoseProducer : IActorProjectionProducer
        {
            internal float RemoteX = 12f;

            public ActorProjectionData ExtractFull(int actorId) => new ActorProjectionData(
                actorId, actorId == 1 ? 9f : RemoteX, 0f, 0f, 0f, 0f, 0f, 1f,
                1f, 1f, 1f, 0f, 0f, 0, 0f, 0f, 0, 0, 0, ActorProjectionFields.Core);

            public ActorProjectionData ExtractSpawn(int actorId) => default;

            public void ExtractAll(List<ActorProjectionData> buffer)
            {
                buffer.Clear();
                buffer.Add(ExtractFull(1));
                buffer.Add(ExtractFull(2));
            }
        }

        [Test]
        public void PositionApplier_SmoothingDisabled_WritesTargetDirectly()
        {
            var go = new GameObject("TestActor");
            try
            {
                var handle = new BattleViewHandle { GameObject = go };
                var applier = new BattleViewPositionApplier(handles: null, attachedVfx: null)
                {
                    SmoothingHz = 0f,
                };

                applier.ApplyPendingPositionsForTest(handle, new Vector3(0f, 0f, 0f), deltaTime: 0.05f);
                applier.ApplyPendingPositionsForTest(handle, new Vector3(7f, 0f, 0f), deltaTime: 0.05f);

                Assert.AreEqual(7f, go.transform.position.x, 0.0001f);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PositionApplier_TurnsTowardForwardAtConfiguredRateAndRetainsTargetForZeroForward()
        {
            var go = new GameObject("TestActor");
            try
            {
                var handle = new BattleViewHandle { GameObject = go };
                var applier = new BattleViewPositionApplier(handles: null, attachedVfx: null)
                {
                    TurnSpeedDegreesPerSecond = 180f,
                };

                applier.ApplyPendingPositionsForTest(handle, Vector3.zero, Vector3.forward, deltaTime: 0f);
                Assert.That(Vector3.Dot(go.transform.forward, Vector3.forward), Is.GreaterThan(0.999f));

                applier.ApplyPendingPositionsForTest(handle, Vector3.right, Vector3.right, deltaTime: 0.1f);
                Assert.That(Quaternion.Angle(Quaternion.identity, go.transform.rotation), Is.EqualTo(18f).Within(0.1f));

                var lastRotation = go.transform.rotation;
                applier.ApplyPendingPositionsForTest(handle, Vector3.right * 2f, Vector3.zero, deltaTime: 0.1f);
                Assert.That(Quaternion.Angle(go.transform.rotation, lastRotation), Is.EqualTo(18f).Within(0.1f));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
