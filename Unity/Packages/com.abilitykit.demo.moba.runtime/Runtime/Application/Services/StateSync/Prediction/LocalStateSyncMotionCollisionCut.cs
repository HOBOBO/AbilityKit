using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 有限运动的碰撞依赖证明。完整世界只允许所列角色碰撞体，显式证明 World 层为空；
    /// 导入前检查候选后端、形状、层和遍历次序，不将局部 ColliderId 当跨世界身份。
    /// </summary>
    internal sealed class LocalStateSyncMotionCollisionCut
    {
        internal readonly MobaSkillRecoveryMotionCollider[] Colliders;
        internal readonly int Broadphase;
        internal readonly float GridCellSize;

        internal LocalStateSyncMotionCollisionCut(int broadphase, float gridCellSize, MobaSkillRecoveryMotionCollider[] colliders)
        {
            if (!Enum.IsDefined(typeof(BroadphaseType), broadphase) || !LocalStateSyncMotionValues.Finite(gridCellSize) || gridCellSize <= 0)
                throw new InvalidOperationException("运动碰撞后端参数无效。");
            Broadphase = broadphase; GridCellSize = gridCellSize; Colliders = colliders.ToArray();
            foreach (var value in Colliders) ReadShape(in value);
        }

        internal static LocalStateSyncMotionCollisionCut Capture(IWorldResolver services)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var ids = registry.CopyActorIdsInOrder();
            var source = services.Resolve<ICollisionService>().World as ICollisionShapeSnapshotSource ??
                throw new InvalidOperationException("运动碰撞世界不提供完整只读形状覆盖。");
            var shapes = new List<CollisionShapeState>();
            source.CaptureShapes(0, shapes);
            if (shapes.Count != ids.Count || shapes.Count == 0 || shapes.Count > MobaSkillRecoveryCodec.MaxRoles)
                throw new InvalidOperationException($"有限运动碰撞世界含有额外形状或缺少角色：形状={shapes.Count}，角色={ids.Count}。");
            var entries = shapes.Select(shape =>
            {
                var actorId = ids.SingleOrDefault(id => registry.TryGet(id, out var actor) && actor.hasCollisionId &&
                    actor.collisionId.Value.Equals(shape.Id));
                if (actorId <= 0 || shape.LayerId != MobaCollisionLayers.UnitId ||
                    !registry.TryGet(actorId, out var member) || !member.hasCollider || !member.hasTransform ||
                    !member.collider.LocalShape.Equals(shape.Shape))
                    throw new InvalidOperationException($"运动碰撞形状不能唯一绑定完整角色名单：Actor={actorId}，Collider={shape.Id}，Layer={shape.LayerId}，Shape={shape.Shape}，Pose={shape.Transform}。");
                return WriteShape(actorId, in shape);
            }).ToArray();
            var options = source.CaptureQueryOptions();
            return new LocalStateSyncMotionCollisionCut((int)options.BroadphaseType, options.GridCellSize, entries);
        }

        internal void Validate(IWorldResolver services)
        {
            var actual = Capture(services);
            if (actual.Broadphase != Broadphase || actual.GridCellSize != GridCellSize || actual.Colliders.Length != Colliders.Length)
                throw new InvalidOperationException("候选碰撞后端或完整覆盖不匹配。");
            for (var index = 0; index < Colliders.Length; index++)
                if (Colliders[index].ActorId != actual.Colliders[index].ActorId || Colliders[index].LayerId != actual.Colliders[index].LayerId ||
                    !ReadShape(in Colliders[index]).Equals(ReadShape(in actual.Colliders[index])))
                    throw new InvalidOperationException("候选碰撞形状、层或角色注册次序不匹配。");
        }

        internal void Restore(IWorldResolver services)
        {
            /*
             * CollisionWorldSync 在 PreExecute 取样，帧末碰撞姿态可以早于 Actor 的运动结果。
             * 保留原截面，不以当前角色姿态覆盖；下一帧仍由正式同步系统更新。
             */
            var registry = services.Resolve<MobaActorRegistry>();
            var world = services.Resolve<ICollisionService>().World;
            foreach (var value in Colliders)
            {
                if (!registry.TryGet(value.ActorId, out var actor) || !actor.hasCollisionId)
                    throw new InvalidOperationException("运动碰撞恢复缺少预检通过的角色绑定。");
                world.Update(actor.collisionId.Value, LocalStateSyncSkillValues.Pose(in value.Pose), ReadShape(in value));
            }
        }

        private static MobaSkillRecoveryMotionCollider WriteShape(int actorId, in CollisionShapeState value)
        {
            var shape = value.Shape;
            var a = shape.Type == ColliderShapeType.Sphere ? shape.Sphere.Center : shape.Type == ColliderShapeType.Aabb
                ? shape.Aabb.Min : shape.Type == ColliderShapeType.Capsule ? shape.Capsule.A : shape.Obb.Center;
            var b = shape.Type == ColliderShapeType.Aabb ? shape.Aabb.Max : shape.Type == ColliderShapeType.Capsule
                ? shape.Capsule.B : shape.Type == ColliderShapeType.OBB ? shape.Obb.HalfExtents : Vec3.Zero;
            var radius = shape.Type == ColliderShapeType.Sphere ? shape.Sphere.Radius : shape.Type == ColliderShapeType.Capsule ? shape.Capsule.Radius : 0;
            var rotation = shape.Type == ColliderShapeType.OBB ? shape.Obb.Rotation : Quat.Identity;
            return new MobaSkillRecoveryMotionCollider
            {
                ActorId = actorId, LayerId = value.LayerId, Pose = LocalStateSyncSkillValues.Pose(value.Transform), ShapeKind = (int)shape.Type,
                CenterX = a.X, CenterY = a.Y, CenterZ = a.Z, HalfX = b.X, HalfY = b.Y, HalfZ = b.Z, Radius = radius,
                RotationX = rotation.X, RotationY = rotation.Y, RotationZ = rotation.Z, RotationW = rotation.W
            };
        }

        private static ColliderShape ReadShape(in MobaSkillRecoveryMotionCollider value)
        {
            LocalStateSyncSkillValues.Pose(in value.Pose);
            if (value.ActorId <= 0 || value.LayerId != MobaCollisionLayers.UnitId ||
                !LocalStateSyncMotionValues.Finite(value.CenterX, value.CenterY, value.CenterZ, value.HalfX, value.HalfY,
                    value.HalfZ, value.Radius, value.RotationX, value.RotationY, value.RotationZ, value.RotationW) || value.Radius < 0)
                throw new InvalidOperationException("运动碰撞形状值无效。");
            var a = new Vec3(value.CenterX, value.CenterY, value.CenterZ);
            var b = new Vec3(value.HalfX, value.HalfY, value.HalfZ);
            switch ((ColliderShapeType)value.ShapeKind)
            {
                case ColliderShapeType.Sphere: return ColliderShape.CreateSphere(a, value.Radius);
                case ColliderShapeType.Aabb:
                    if (a.X > b.X || a.Y > b.Y || a.Z > b.Z) break;
                    return ColliderShape.CreateAabb(a, b);
                case ColliderShapeType.Capsule: return ColliderShape.CreateCapsule(a, b, value.Radius);
                case ColliderShapeType.OBB:
                    if (b.X < 0 || b.Y < 0 || b.Z < 0 || Math.Abs(value.RotationX * value.RotationX + value.RotationY * value.RotationY +
                        value.RotationZ * value.RotationZ + value.RotationW * value.RotationW - 1f) > .001f) break;
                    return ColliderShape.CreateObb(a, new Quat(value.RotationX, value.RotationY, value.RotationZ, value.RotationW), b);
            }
            throw new InvalidOperationException("运动碰撞形状分类或范围无效。");
        }
    }
}
