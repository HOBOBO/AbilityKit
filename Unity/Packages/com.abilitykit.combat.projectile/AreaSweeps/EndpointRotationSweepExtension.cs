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

        /// <inheritdoc />
        public string Key => ExtensionKey;

        /// <inheritdoc />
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

        private sealed class RotationSweep : IAreaSweep
        {
            private readonly float _yaw;
            private readonly int _duration;

            public RotationSweep(float yaw, int duration)
            {
                _yaw = yaw;
                _duration = duration;
            }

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
