using System;
using System.Collections.Generic;
using System.Linq;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 候选恢复的状态所有权。窄域基线是原有附加截面的依赖，不由名单基线提供。
    /// </summary>
    [Flags]
    internal enum LocalStateSyncRecoveryState { None = 0, ActorBaseline = 1, NarrowBaseline = 2, Windup = 4, Flight = 16 }

    /// <summary>
    /// 类型化恢复单元。预检不修改世界，导入复用状态所有者的恢复入口。
    /// </summary>
    internal interface ILocalStateSyncBattleRecoveryUnit
    {
        LocalStateSyncRecoveryState Owns { get; }
        LocalStateSyncRecoveryState Requires { get; }
        void Preflight(LocalStateSyncBattleCastWorld.RecoveryContext target);
        void Import(LocalStateSyncBattleCastWorld.RecoveryContext target);
    }

    /// <summary>
    /// 在任何写入前核验唯一所有权、依赖和目标。失败的私有候选不进入追平。
    /// </summary>
    internal sealed class LocalStateSyncBattleRecoveryPlan
    {
        private readonly ILocalStateSyncBattleRecoveryUnit[] _units;

        internal LocalStateSyncBattleRecoveryPlan(IEnumerable<ILocalStateSyncBattleRecoveryUnit> units)
        {
            _units = units.ToArray();
            var provided = LocalStateSyncRecoveryState.None;
            foreach (var unit in _units)
            {
                if (unit == null || unit.Owns == LocalStateSyncRecoveryState.None || (provided & unit.Owns) != 0)
                    throw new InvalidOperationException("候选恢复计划包含空单元或重复状态所有者。");
                if ((provided & unit.Requires) != unit.Requires)
                    throw new InvalidOperationException("候选恢复计划缺少先行依赖。");
                provided |= unit.Owns;
            }
            if ((provided & LocalStateSyncRecoveryState.ActorBaseline) == 0)
                throw new InvalidOperationException("候选恢复计划缺少角色基线。");
        }

        internal void Restore(LocalStateSyncBattleCastWorld.RecoveryContext target)
        {
            foreach (var unit in _units) unit.Preflight(target);
            foreach (var unit in _units) unit.Import(target);
        }
    }
}
