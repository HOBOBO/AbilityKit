using System;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Variables.Numeric.Domains
{
    /// <summary>
    /// 将数值变量键路由到执行上下文中的黑板值。
    /// </summary>
    public sealed class BlackboardNumericVarDomain : INumericVarDomain
    {
        private readonly string _domainId;
        private readonly int _boardId;
        private readonly IBlackboardDomainResolver _domainResolver;

        /// <summary>
        /// 保存黑板域解析所需的映射服务。
        /// </summary>
        public BlackboardNumericVarDomain(string domainId, int boardId)
        {
            if (string.IsNullOrEmpty(domainId)) throw new ArgumentNullException(nameof(domainId));
            if (boardId == 0) throw new ArgumentOutOfRangeException(nameof(boardId), "boardId must not be 0");

            _domainId = domainId;
            _boardId = boardId;
            _domainResolver = null;
        }

        /// <summary>
        /// 保存黑板域解析所需的映射服务。
        /// </summary>
        public BlackboardNumericVarDomain(string domainId, IBlackboardDomainResolver domainResolver)
        {
            if (string.IsNullOrEmpty(domainId)) throw new ArgumentNullException(nameof(domainId));
            if (domainResolver == null) throw new ArgumentNullException(nameof(domainResolver));

            _domainId = domainId;
            _boardId = 0;
            _domainResolver = domainResolver;
        }

        /// <summary>
        /// 向变量注册表标明此实现处理的黑板域。
        /// </summary>
        public string DomainId => _domainId;

        /// <summary>
        /// 按键解析黑板位置并读取数值；无法定位时返回 false。
        /// </summary>
        public bool TryGet<TCtx>(in ExecCtx<TCtx> ctx, string key, out double value)
        {
            value = 0d;
            if (string.IsNullOrEmpty(key)) return false;

            var boardId = _boardId;
            if (boardId == 0)
            {
                if (_domainResolver == null) return false;
                if (!_domainResolver.TryResolveBoardId(in ctx, _domainId, out boardId)) return false;
                if (boardId == 0) return false;
            }

            var resolver = ctx.Blackboards;
            if (resolver == null) return false;
            if (!resolver.TryResolve(boardId, out var bb) || bb == null) return false;

            var normalizedDomain = BlackboardNameUtil.Normalize(_domainId);
            var normalizedKey = BlackboardNameUtil.Normalize(key);
            var keyId = BlackboardIdMapper.KeyId($"{normalizedDomain}.{normalizedKey}");
            return bb.TryGetDouble(keyId, out value);
        }

        /// <summary>
        /// 尝试解析位置并写入数值；不能定位或写入时报告失败。
        /// </summary>
        public bool TrySet<TCtx>(in ExecCtx<TCtx> ctx, string key, double value)
        {
            if (string.IsNullOrEmpty(key)) return false;

            var boardId = _boardId;
            if (boardId == 0)
            {
                if (_domainResolver == null) return false;
                if (!_domainResolver.TryResolveBoardId(in ctx, _domainId, out boardId)) return false;
                if (boardId == 0) return false;
            }

            var resolver = ctx.Blackboards;
            if (resolver == null) return false;
            if (!resolver.TryResolve(boardId, out var bb) || bb == null) return false;

            var normalizedDomain = BlackboardNameUtil.Normalize(_domainId);
            var normalizedKey = BlackboardNameUtil.Normalize(key);
            var keyId = BlackboardIdMapper.KeyId($"{normalizedDomain}.{normalizedKey}");
            bb.SetDouble(keyId, value);
            return true;
        }
    }
}
