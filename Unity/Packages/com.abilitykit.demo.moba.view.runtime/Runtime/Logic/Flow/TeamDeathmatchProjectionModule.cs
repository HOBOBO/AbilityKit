using System;
using AbilityKit.Core.Snapshots.Routing;
using AbilityKit.Demo.Moba.Share;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 将玩法快照投影到纯表现状态；模块不拥有分发器，也不依赖战斗会话。
    /// </summary>
    public interface IGameplayProjectionModule : IDisposable
    {
        /// <summary>
        /// 借用宿主提供的分发接口并建立订阅；释放模块时撤销自身订阅。
        /// 宿主可提供绑定作用域，模块不得要求或转换为具体分发器。
        /// </summary>
        void Bind(ISnapshotDispatcher snapshots, BattleGameplayPresentationState state);
    }

    /// <summary>
    /// 将团队竞技的比分与重生快照投影为表现状态。
    /// </summary>
    public sealed class TeamDeathmatchProjectionModule : IGameplayProjectionModule
    {
        private IDisposable _match;
        private IDisposable _respawn;

        /// <summary>
        /// 替换既有订阅；建立订阅失败时释放本次已取得的令牌并继续抛出异常。
        /// </summary>
        public void Bind(ISnapshotDispatcher snapshots, BattleGameplayPresentationState state)
        {
            if (snapshots == null) throw new ArgumentNullException(nameof(snapshots));
            if (state == null) throw new ArgumentNullException(nameof(state));
            Dispose();
            try
            {
                _match = snapshots.Subscribe<GameplayMatchData>(GameplayMatchSnapshotRoute.OpCode,
                    (_, value) => state.Apply(in value));
                _respawn = snapshots.Subscribe<GameplayRespawnData[]>(GameplayRespawnSnapshotRoute.OpCode,
                    (_, value) => state.Apply(value));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>
        /// 撤销全部订阅；单个令牌释放失败也继续释放其余令牌。
        /// </summary>
        public void Dispose()
        {
            var match = _match;
            var respawn = _respawn;
            _match = null;
            _respawn = null;
            try { match?.Dispose(); }
            finally { respawn?.Dispose(); }
        }
    }
}
