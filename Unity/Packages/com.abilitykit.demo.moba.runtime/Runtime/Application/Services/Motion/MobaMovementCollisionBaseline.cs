using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Demo.Moba.Services.Motion
{
    /// <summary>
    /// 标准普通移动使用的完整障碍构造截面。身份及修订只在所属权威流内有效；
    /// 宿主负责绑定同次快照、主控生命周期和输入终结，不替代帧同步检查点。
    /// </summary>
    public sealed class MobaMovementCollisionBaseline
    {
        /// <summary>
        /// 版本、数量、身份及字节预算；不表示已完成最大规模性能验收。
        /// </summary>
        public const int Version = 1, MaxShapes = 2048, MaxColliderId = 16384, MaxBytes = 262144;
        /// <summary>
        /// 权威世界内的数据源身份，不作为网络快照或输入代际。
        /// </summary>
        public Guid Source { get; }
        /// <summary>
        /// 所选障碍层的单调修订，包含两次捕获间改回原值的变更。
        /// </summary>
        public long Revision { get; }
        /// <summary>
        /// 首次观测到本修订的权威 Tick，不推断此前历史。
        /// </summary>
        public int StableSinceTick { get; }
        /// <summary>
        /// 与原查询后端相同的构造参数。
        /// </summary>
        public BroadphaseType Backend { get; }
        /// <summary>
        /// 原 Grid 后端的单元尺寸；Naive 保留该构造值但不使用空间网格。
        /// </summary>
        public float CellSize { get; }
        /// <summary>
        /// 完整、不可变且按原身份递增的 WorldMask 障碍。
        /// </summary>
        public ReadOnlyCollection<CollisionShapeState> Shapes { get; }

        /// <summary>
        /// 复制并预检完整构造值，拒绝无法安全重建的形状与配置。
        /// </summary>
        public MobaMovementCollisionBaseline(Guid source, long revision, int stableSinceTick,
            BroadphaseType backend, float cellSize, IReadOnlyList<CollisionShapeState> shapes)
        {
            if (source == Guid.Empty || revision < 0 || stableSinceTick < 0 || shapes == null || shapes.Count > MaxShapes ||
                (backend != BroadphaseType.Naive && backend != BroadphaseType.Grid) || !Finite(cellSize) || cellSize < 1 || cellSize > 128)
                throw new ArgumentException("Invalid movement collision baseline header.");
            Source = source; Revision = revision; StableSinceTick = stableSinceTick; Backend = backend; CellSize = cellSize;
            var copy = new CollisionShapeState[shapes.Count];
            var lastId = 0;
            double cells = 0;
            for (var i = 0; i < copy.Length; i++)
            {
                var entry = shapes[i];
                if (entry.Id.Value <= lastId || entry.Id.Value > MaxColliderId || entry.LayerId != MobaCollisionLayers.WorldId)
                    throw new ArgumentException("Invalid movement collision identity or layer.");
                Validate(entry);
                if (backend == BroadphaseType.Grid)
                {
                    var extent = ConservativeExtent(entry);
                    cells += (Math.Ceiling(extent.X * 2 / cellSize) + 2) *
                        (Math.Ceiling(extent.Y * 2 / cellSize) + 2) * (Math.Ceiling(extent.Z * 2 / cellSize) + 2);
                    if (cells > 1048576) throw new ArgumentException("Collision grid reconstruction exceeds cell budget.");
                }
                lastId = entry.Id.Value;
                copy[i] = entry;
            }
            Shapes = Array.AsReadOnly(copy);
        }

        /// <summary>
        /// 同依赖身份、修订及完整值一致才能继续同一候选区间；不只比较哈希。
        /// </summary>
        public bool SameDependencies(MobaMovementCollisionBaseline other)
        {
            if (other == null || Source != other.Source || Revision != other.Revision || Backend != other.Backend ||
                CellSize != other.CellSize || StableSinceTick != other.StableSinceTick || Shapes.Count != other.Shapes.Count) return false;
            for (var i = 0; i < Shapes.Count; i++)
            {
                var a = Shapes[i]; var b = other.Shapes[i];
                if (a.Id != b.Id || a.LayerId != b.LayerId || !a.Transform.Equals(b.Transform) || !a.Shape.Equals(b.Shape)) return false;
            }
            return true;
        }

        /// <summary>
        /// 在私有世界构造碰撞数据；原身份间隙保持缺席，不调用 Actor 或玩法出生入口。
        /// 调用前已完成数量、几何及复杂度预算预检。
        /// </summary>
        public ICollisionWorld CreateWorld()
        {
            var world = CollisionWorldFactory.Create(new CollisionWorldOptions { BroadphaseType = Backend,
                GridCellSize = CellSize, InitialCapacity = Math.Max(64, Shapes.Count == 0 ? 64 : Shapes[Shapes.Count - 1].Id.Value + 1) });
            var nextId = 1;
            foreach (var entry in Shapes)
            {
                while (nextId < entry.Id.Value)
                {
                    var gap = world.Add(Transform3.Identity, ColliderShape.CreateSphere(Vec3.Zero, 0), MobaCollisionLayers.UnitId);
                    world.Remove(gap); nextId++;
                }
                var id = world.Add(entry.Transform, entry.Shape, entry.LayerId);
                if (id != entry.Id) throw new InvalidOperationException("Collision identity reconstruction failed.");
                nextId++;
            }
            return world;
        }

        /// <summary>
        /// 有界二进制 section；包络的同次快照证明负责归属绑定，不重复定义网络游标。
        /// </summary>
        public byte[] Encode()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Version); writer.Write(Source.ToByteArray()); writer.Write(Revision); writer.Write(StableSinceTick);
                writer.Write((int)Backend); writer.Write(CellSize); writer.Write(Shapes.Count);
                foreach (var entry in Shapes)
                {
                    writer.Write(entry.Id.Value); writer.Write(entry.LayerId); writer.Write((int)entry.Shape.Type);
                    Write(writer, entry.Transform.Position); Write(writer, entry.Transform.Rotation); Write(writer, entry.Transform.Scale);
                    var s = entry.Shape;
                    switch (s.Type)
                    {
                        case ColliderShapeType.Sphere: Write(writer, s.Sphere.Center); writer.Write(s.Sphere.Radius); break;
                        case ColliderShapeType.Aabb: Write(writer, s.Aabb.Min); Write(writer, s.Aabb.Max); break;
                        case ColliderShapeType.Capsule: Write(writer, s.Capsule.A); Write(writer, s.Capsule.B); writer.Write(s.Capsule.Radius); break;
                        case ColliderShapeType.OBB: Write(writer, s.Obb.Center); Write(writer, s.Obb.Rotation); Write(writer, s.Obb.HalfExtents); break;
                    }
                }
                if (stream.Length > MaxBytes) throw new ArgumentException("Collision baseline exceeds byte budget.");
                return stream.ToArray();
            }
        }

        /// <summary>
        /// 分配集合前核对数量和最小剩余字节，拒绝旧版本、截断和尾随数据。
        /// 缺少 section 由宿主按不可预测处理，不在此解释为空障碍。
        /// </summary>
        public static MobaMovementCollisionBaseline Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 44 || bytes.Length > MaxBytes) throw new ArgumentException("Invalid collision baseline size.");
            using (var stream = new MemoryStream(bytes, false))
            using (var reader = new BinaryReader(stream))
            {
                if (reader.ReadInt32() != Version) throw new ArgumentException("Unsupported collision baseline version.");
                var source = new Guid(reader.ReadBytes(16)); var revision = reader.ReadInt64(); var since = reader.ReadInt32();
                var backend = (BroadphaseType)reader.ReadInt32(); var cellSize = reader.ReadSingle(); var count = reader.ReadInt32();
                if (count < 0 || count > MaxShapes || (long)count * 68 > stream.Length - stream.Position)
                    throw new ArgumentException("Collision baseline count exceeds bounds.");
                var shapes = new CollisionShapeState[count];
                for (var i = 0; i < count; i++)
                {
                    var id = new ColliderId(reader.ReadInt32()); var layer = reader.ReadInt32(); var type = (ColliderShapeType)reader.ReadInt32();
                    var transform = new Transform3(ReadVec(reader), ReadQuat(reader), ReadVec(reader));
                    ColliderShape shape;
                    switch (type)
                    {
                        case ColliderShapeType.Sphere: { var c = ReadVec(reader); var r = ReadNonnegative(reader); shape = ColliderShape.CreateSphere(c, r); break; }
                        case ColliderShapeType.Aabb: shape = ColliderShape.CreateAabb(ReadVec(reader), ReadVec(reader)); break;
                        case ColliderShapeType.Capsule: { var a = ReadVec(reader); var b = ReadVec(reader); var r = ReadNonnegative(reader); shape = ColliderShape.CreateCapsule(a, b, r); break; }
                        case ColliderShapeType.OBB: { var c = ReadVec(reader); var q = ReadQuat(reader); var h = ReadVec(reader); Nonnegative(h); shape = ColliderShape.CreateObb(c, q, h); break; }
                        default: throw new ArgumentException("Unsupported collision shape.");
                    }
                    shapes[i] = new CollisionShapeState(id, transform, shape, layer);
                }
                if (stream.Position != stream.Length) throw new ArgumentException("Trailing collision data.");
                return new MobaMovementCollisionBaseline(source, revision, since, backend, cellSize, shapes);
            }
        }

        private static void Validate(CollisionShapeState entry)
        {
            var t = entry.Transform; Vector(t.Position); Rotation(t.Rotation); Vector(t.Scale); Nonnegative(t.Scale);
            if (t.Scale.X > 100 || t.Scale.Y > 100 || t.Scale.Z > 100) throw new ArgumentException("Collision scale exceeds budget.");
            var s = entry.Shape;
            switch (s.Type)
            {
                case ColliderShapeType.Sphere: Vector(s.Sphere.Center); Scalar(s.Sphere.Radius); if (s.Sphere.Radius < 0) throw new ArgumentException(); break;
                case ColliderShapeType.Aabb: Vector(s.Aabb.Min); Vector(s.Aabb.Max); Nonnegative(s.Aabb.Max - s.Aabb.Min); break;
                case ColliderShapeType.Capsule: Vector(s.Capsule.A); Vector(s.Capsule.B); Scalar(s.Capsule.Radius); if (s.Capsule.Radius < 0) throw new ArgumentException(); break;
                case ColliderShapeType.OBB: Vector(s.Obb.Center); Rotation(s.Obb.Rotation); Vector(s.Obb.HalfExtents); Nonnegative(s.Obb.HalfExtents); break;
                default: throw new ArgumentException("Unsupported collision shape.");
            }
        }
        /*
         * 只用于限制重建分配的保守外包，不参与碰撞求解；实际几何仍由原后端变换。
         */
        private static Vec3 ConservativeExtent(CollisionShapeState entry)
        {
            var s = entry.Shape;
            var t = entry.Transform;
            var scale = Math.Max(t.Scale.X, Math.Max(t.Scale.Y, t.Scale.Z));
            Vec3 half;
            switch (s.Type)
            {
                case ColliderShapeType.Sphere: half = Vec3.One * s.Sphere.Radius; break;
                case ColliderShapeType.Capsule:
                    var d = s.Capsule.B - s.Capsule.A;
                    half = new Vec3(Math.Abs(d.X), Math.Abs(d.Y), Math.Abs(d.Z)) * .5f + Vec3.One * s.Capsule.Radius; break;
                case ColliderShapeType.Aabb: half = (s.Aabb.Max - s.Aabb.Min) * .5f; break;
                default: half = s.Obb.HalfExtents; break;
            }
            var q = s.Type == ColliderShapeType.OBB ? t.Rotation * s.Obb.Rotation : t.Rotation;
            var right = q.Rotate(Vec3.Right); var up = q.Rotate(Vec3.Up); var forward = q.Rotate(Vec3.Forward);
            return new Vec3(Math.Abs(right.X)*half.X + Math.Abs(up.X)*half.Y + Math.Abs(forward.X)*half.Z,
                Math.Abs(right.Y)*half.X + Math.Abs(up.Y)*half.Y + Math.Abs(forward.Y)*half.Z,
                Math.Abs(right.Z)*half.X + Math.Abs(up.Z)*half.Y + Math.Abs(forward.Z)*half.Z) * scale;
        }
        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static void Scalar(float v) { if (!Finite(v) || Math.Abs(v) > 10000) throw new ArgumentException("Collision scalar exceeds budget."); }
        private static void Vector(Vec3 v) { Scalar(v.X); Scalar(v.Y); Scalar(v.Z); }
        private static void Nonnegative(Vec3 v) { if (v.X < 0 || v.Y < 0 || v.Z < 0) throw new ArgumentException("Negative collision extent."); }
        private static void Rotation(Quat q)
        {
            var n = q.X*q.X + q.Y*q.Y + q.Z*q.Z + q.W*q.W;
            if (!Finite(n) || Math.Abs(n-1) > .001f) throw new ArgumentException("Invalid collision rotation.");
        }
        private static float ReadNonnegative(BinaryReader r) { var v=r.ReadSingle(); Scalar(v); if (v<0) throw new ArgumentException(); return v; }
        private static void Write(BinaryWriter w, Vec3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        private static void Write(BinaryWriter w, Quat q) { w.Write(q.X); w.Write(q.Y); w.Write(q.Z); w.Write(q.W); }
        private static Vec3 ReadVec(BinaryReader r) => new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        private static Quat ReadQuat(BinaryReader r) => new Quat(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    }
}
