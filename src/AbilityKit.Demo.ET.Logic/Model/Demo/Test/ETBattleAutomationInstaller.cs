using AbilityKit.Ability.Host;
using AbilityKit.Demo.Moba.Services;

namespace ET.Logic
{
    /// <summary>
    /// Installs opt-in demo battle automation components outside the formal battle startup path.
    /// </summary>
    public static class ETBattleAutomationInstaller
    {
        public static void Install(Scene scene, ETBattleComponent battle, ETBattleAutomationOptions options)
        {
            if (scene == null || options == null || !options.HasAnyAutomationEnabled)
            {
                return;
            }

            var playerId = battle.PlayerId.ToString();
            var driver = battle.BattleHost;
            var spawn = driver?.PlayerSpawnData.Find(entry => entry.PlayerId == playerId);
            if (spawn == null || !driver.TryResolve<MobaPlayerActorMapService>(out var bindings) ||
                !bindings.TryGetActorId(new PlayerId(playerId), out var actorId))
            {
                Log.Warning($"[ETBattleAutomation] No runtime actor binding for local player {playerId}");
                return;
            }

            if (options.EnableAutoMoveTest)
            {
                var autoTest = scene.GetComponent<ETBattleAutoTestComponent>() ?? scene.AddComponent<ETBattleAutoTestComponent>();
                autoTest.MoveIntervalFrames = options.MoveIntervalFrames;
                autoTest.MoveSpeed = options.MoveSpeed;
                autoTest.Initialize(actorId, playerId, spawn.PositionX, spawn.PositionZ);
                autoTest.Enable();
                Log.Info($"[ETBattleAutomation] Auto move installed: IntervalFrames={autoTest.MoveIntervalFrames}, MoveSpeed={autoTest.MoveSpeed:F2}");
            }

            if (options.EnableSkillTest)
            {
                var skillTest = scene.GetComponent<ETBattleSkillTestComponent>() ?? scene.AddComponent<ETBattleSkillTestComponent>();
                skillTest.SkillIntervalFrames = options.SkillIntervalFrames;
                skillTest.Initialize(actorId, playerId, options.SkillSlot);
                skillTest.Enable();
                Log.Info($"[ETBattleAutomation] Skill test installed: IntervalFrames={skillTest.SkillIntervalFrames}, Slot={skillTest.SkillSlot}");
            }
        }

    }
}
