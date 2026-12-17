using System;
using System.Collections.Generic;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 区域扫掠的实例配置。负载格式由能力实现定义，同一标识下按版本解释。
    /// </summary>
    public sealed class AreaSweepDefinition
    {
        private readonly byte[] _payload;

        /// <summary>
        /// 能力的稳定标识，不随类型名或程序集名称变化。
        /// </summary>
        public string Key { get; }

        /// <summary>
        /// 能力负载及执行语义的版本。
        /// </summary>
        public int Version { get; }

        /// <summary>
        /// 只读的能力配置；由构造函数复制输入。
        /// </summary>
        public ReadOnlySpan<byte> Payload => _payload;

        /// <summary>
        /// 创建一个可用于生成及恢复的能力标识和负载。
        /// </summary>
        public AreaSweepDefinition(string key, int version, ReadOnlySpan<byte> payload)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Missing Area sweep key.", nameof(key));
            if (version <= 0) throw new ArgumentOutOfRangeException(nameof(version));
            Key = key;
            Version = version;
            _payload = payload.ToArray();
        }
    }

    /// <summary>
    /// 区域扫掠扩展工厂。只解析数据和校验形状，不产生事件或修改世界。
    /// </summary>
    public interface IAreaSweepExtension
    {
        /// <summary>
        /// 本工厂负责的稳定能力标识。
        /// </summary>
        string Key { get; }

        /// <summary>
        /// 校验并创建本区域的算法；不支持的版本、数据或形状须抛出 InvalidOperationException。
        /// </summary>
        IAreaSweep Create(AreaSweepDefinition definition, in OverlapShapeQuery initialShape);
    }

    /// <summary>
    /// 从区域逻辑步数推导查询形状的确定性算法。不得保存影响后续结果的隐式状态。
    /// </summary>
    public interface IAreaSweep
    {
        /// <summary>
        /// 给出本步末姿态及按时间顺序追加的扫掠查询；第零步只能给末姿态。
        /// 核心保留缓冲区所有权，最多接受 128 条扫掠查询；停留/退出只使用末姿态。
        /// </summary>
        OverlapShapeQuery Evaluate(in OverlapShapeQuery baseShape, in Vec3 previousAnchor, int elapsedFrames, List<OverlapShapeQuery> sweepQueries);
    }

    /// <summary>
    /// 装配时冻结的能力表；不使用进程全局注册，共享工厂不能携带区域实例状态。
    /// </summary>
    public sealed class AreaSweepCatalog
    {
        private readonly Dictionary<string, IAreaSweepExtension> _extensions = new Dictionary<string, IAreaSweepExtension>(StringComparer.Ordinal);

        /// <summary>
        /// 显式安装能力，重复标识在装配时拒绝。
        /// </summary>
        public AreaSweepCatalog(params IAreaSweepExtension[] extensions)
        {
            if (extensions == null) throw new ArgumentNullException(nameof(extensions));
            foreach (var extension in extensions)
            {
                if (extension == null || string.IsNullOrWhiteSpace(extension.Key))
                    throw new ArgumentException("Missing Area sweep extension key.", nameof(extensions));
                if (_extensions.ContainsKey(extension.Key))
                    throw new ArgumentException($"Duplicate Area sweep extension '{extension.Key}'.", nameof(extensions));
                _extensions.Add(extension.Key, extension);
            }
        }

        internal IAreaSweep Create(AreaSweepDefinition definition, in OverlapShapeQuery shape)
        {
            if (!_extensions.TryGetValue(definition.Key, out var extension))
                throw new InvalidOperationException($"Missing Area sweep extension '{definition.Key}'.");
            return extension.Create(definition, in shape) ?? throw new InvalidOperationException($"Area sweep '{definition.Key}' returned no implementation.");
        }
    }
}
