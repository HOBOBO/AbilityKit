using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile.AreaSweeps
{
    /// <summary>
    /// 矩形绕端点的可选扫掠算法；不持有碰撞世界或事件队列。
    /// </summary>
    public sealed class EndpointRotationSweepExtension : IAreaSweepExtension
    {
        /// <summary>
        /// 端点旋转的稳定能力标识。
        /// </summary>
        public const string ExtensionKey = "abilitykit.area.endpoint-rotation";

        /// <summary>
        /// 获取用于注册和查找端点旋转扩展的稳定标识，与定义载荷的版本无关。
        /// </summary>
        public string Key => ExtensionKey;

        /// <summary>
        /// 解析端点旋转定义，为近端锚定的固定尺寸矩形创建按帧求值的扫掠实例。
        /// </summary>
        /// <param name="definition">版本一的定义，载荷为小端序浮点偏航角和整数持续帧数，共八字节。</param>
        /// <param name="initialShape">宽、长为有限正数且锚点位于起始边中点的矩形。</param>
        /// <returns>根据经过帧数计算当前朝向与跨帧查询的扫掠实例。</returns>
        /// <exception cref="InvalidOperationException">版本或载荷不符，或形状、偏航角或持续帧数不支持。</exception>
        public IAreaSweep Create(AreaSweepDefinition definition, in OverlapShapeQuery initialShape)
        {
            if (definition.Version != 1 || definition.Payload.Length != 8)
                throw new InvalidOperationException("Unsupported endpoint rotation sweep version or payload.");
            var yaw = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(definition.Payload));
            var duration = BinaryPrimitives.ReadInt32LittleEndian(definition.Payload.Slice(4));
            if (!new AreaRotationSweep(yaw, duration).IsSupported(initialShape.Kind, initialShape.Width, initialShape.Length,
                    initialShape.AnchorAtOrigin, false, default) || duration == 0)
                throw new InvalidOperationException("Invalid endpoint rotation sweep parameters.");
            return new RotationSweep(yaw, duration);
        }

        /// <summary>
        /// 围绕矩形近端锚点按帧插值偏航角，用加宽加长的分段矩形近似跨帧覆盖范围。
        /// </summary>
        private sealed class RotationSweep : IAreaSweep
        {
            private readonly float _yaw;
            private readonly int _duration;

            public RotationSweep(float yaw, int duration)
            {
                _yaw = yaw;
                _duration = duration;
            }

            /// <summary>
            /// 返回当前帧的矩形；旋转期间按角差分段并向列表追加跨帧查询，覆盖锚点移动。
            /// 超过持续帧数后保留终止角度，不再追加旋转扫掠查询。
            /// </summary>
            public OverlapShapeQuery Evaluate(in OverlapShapeQuery baseShape, in Vec3 previousAnchor,
                int elapsedFrames, List<OverlapShapeQuery> sweepQueries)
            {
                var end = AngleAt(Math.Min(elapsedFrames, _duration));
                if (elapsedFrames > 0 && elapsedFrames <= _duration)
                {
                    var start = AngleAt(elapsedFrames - 1);
                    var delta = end - start;
                    var steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / 4f));
                    var travel = baseShape.Anchor - previousAnchor;
                    var tipRadiusBound = baseShape.Length + baseShape.Width * 0.5f;
                    var padding = (tipRadiusBound * (Math.Abs(delta) * (float)(Math.PI / 180d)) + travel.Magnitude) / (2f * steps);
                    for (var step = 0; step < steps; step++)
                    {
                        var mid = (step + 0.5f) / steps;
                        var forward = Rotate(in baseShape.Forward, start + delta * mid);
                        var pivot = previousAnchor + travel * mid - forward * padding;
                        sweepQueries.Add(new OverlapShapeQuery(OverlapShapeKind.Rectangle, in pivot, in forward, baseShape.Radius,
                            width: baseShape.Width + 2f * padding, length: baseShape.Length + 2f * padding, anchorAtOrigin: true));
                    }
                }

                var endpoint = Rotate(in baseShape.Forward, end);
                return new OverlapShapeQuery(OverlapShapeKind.Rectangle, in baseShape.Anchor, in endpoint, baseShape.Radius,
                    baseShape.HalfAngleDeg, baseShape.Width, baseShape.Length, true, baseShape.InnerRadius);
            }

            private float AngleAt(int elapsedFrames) => _yaw * ((float)elapsedFrames / _duration);

            private static Vec3 Rotate(in Vec3 forward, float angle)
            {
                if (angle == 0f) return forward;
                var radians = angle * (float)(Math.PI / 180d);
                var sin = DeterministicMathBridge.Sin(radians);
                var cos = DeterministicMathBridge.Cos(radians);
                return new Vec3(forward.X * cos + forward.Z * sin, 0f, forward.Z * cos - forward.X * sin);
            }
        }
    }
}
