using System;
using AbilityKit.Demo.Moba.Share;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 将当前有效路由的玩法结果写入结算状态，不改变结算身份与权威结果规则。
    /// </summary>
    public sealed class BattleOutcomeFeature : IGamePhaseFeature
    {
        private IBattleGameplayPresentationSource _context;
        private BattleOutcomeState _outcome;
        private readonly BattleSubscriptionGroup _subscriptions = new BattleSubscriptionGroup();
        private BattleSnapshotBinding _binding;

        /// <summary>
        /// 取得投影来源与结算状态并建立订阅；更换目标时撤销旧订阅。
        /// </summary>
        public void OnAttach(in GamePhaseContext ctx)
        {
            var source = ctx.RequireFeature<IBattleGameplayPresentationSource>(nameof(BattleOutcomeFeature));
            var outcome = ctx.BattleOutcome ?? throw new InvalidOperationException("Battle outcome state is required.");
            if (!ReferenceEquals(_context, source) || !ReferenceEquals(_outcome, outcome))
                ClearSubscriptions();
            _context = source;
            _outcome = outcome;
            TryBind();
        }

        /// <summary>
        /// 检查路由更换或换代；来源退役到本次检查之间的回调也会被绑定校验拦截。
        /// </summary>
        public void Tick(in GamePhaseContext ctx, float deltaTime) => TryBind();

        /// <summary>
        /// 撤销结果订阅并丢弃来源引用。
        /// </summary>
        public void OnDetach(in GamePhaseContext ctx)
        {
            ClearSubscriptions();
            _context = null;
            _outcome = null;
        }

        private void TryBind()
        {
            if (_context == null || _outcome == null) return;
            var launch = _context.LaunchSpec;
            _outcome.SetIdentity(launch.GameplayId, launch.MatchId);
            var snapshots = _context.TryGetFrameSnapshots(out var current) ? current : null;
            if (_binding.IsFor(_context)) return;
            ClearSubscriptions();
            if (snapshots == null) return;
            var binding = new BattleSnapshotBinding(_context, snapshots);
            try
            {
                var outcome = _outcome;
                _subscriptions.Subscribe<GameplayMatchData>(in binding,
                    GameplayMatchSnapshotRoute.OpCode, (_, match) => outcome.Apply(in match));
                _binding = binding;
            }
            catch
            {
                ClearSubscriptions();
                throw;
            }
        }

        private void ClearSubscriptions()
        {
            _binding = default;
            _subscriptions.Clear();
        }
    }
}
