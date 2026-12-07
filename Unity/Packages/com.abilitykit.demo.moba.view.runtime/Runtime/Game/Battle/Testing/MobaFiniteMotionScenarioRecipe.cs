using System;
using System.Globalization;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Systems;

namespace AbilityKit.Game.Battle.Testing
{
    /// <summary>
    /// 显式测试宿主的有限 Dash 配方，使用正式 SkillInput、Flow 和 Dash 动作。
    /// 与弹体共用初始化前覆盖及指纹入口，不修改生产内容或添加共享执行特例。
    /// </summary>
    public sealed class MobaFiniteMotionScenarioRecipe : IWorldModule, IWorldModuleInfo
    {
        /// <summary>
        /// 有限运动使用独立测试内容和空弹体层；单位及 World 碰撞另由完整覆盖验证。
        /// </summary>
        public const int Mask = 1 << 24, FlowId = 982201, TriggerId = 982202, IdleFlowId = 982205;
        private readonly int _speed, _durationMs;
        private readonly bool _twoSources;

        /// <summary>
        /// 运动参数只属于测试装配，恢复链不读取配方名称或参数作特殊处理。
        /// </summary>
        public MobaFiniteMotionScenarioRecipe(int speed = 6, int durationMs = 800, bool twoSources = false)
        {
            if (speed <= 0 || durationMs <= 0) throw new ArgumentOutOfRangeException(nameof(speed));
            _speed = speed; _durationMs = durationMs; _twoSources = twoSources;
        }

        /// <summary>
        /// 唯一测试模块身份。
        /// </summary>
        public string Id => "moba.test.finite-motion";
        /// <summary>
        /// 正式配置和服务装配后安装。
        /// </summary>
        public int Order => 0;
        /// <summary>
        /// 覆盖工厂需要的正式装配依赖。
        /// </summary>
        public Type[] DependsOn => new[] { typeof(MobaServicesAutoModule), typeof(MobaWorldBootstrapModule) };
        /// <summary>
        /// 本配方不能同时使用单弹体配方覆盖同一技能槽。
        /// </summary>
        public Type[] ConflictsWith => new[] { typeof(MobaStraightFlightScenarioRecipe) };

        /// <summary>
        /// 注册受控内容。两来源使用同一正式 Dash 动作的优先级组合，不另造测试执行器。
        /// </summary>
        public void Configure(WorldContainerBuilder builder)
        {
            var actionId = TriggeringConstants.GetActionId(TriggeringConstants.Actions.Dash).Value;
            string Action(int priority, int speed) => "{\"actionId\":" + actionId + ",\"arity\":0,\"args\":{" +
                "\"speed\":{\"Kind\":\"Const\",\"ConstValue\":" + speed.ToString(CultureInfo.InvariantCulture) + "}," +
                "\"duration_ms\":{\"Kind\":\"Const\",\"ConstValue\":" + _durationMs.ToString(CultureInfo.InvariantCulture) + "}," +
                "\"priority\":{\"Kind\":\"Const\",\"ConstValue\":" + priority + "}}}";
            var actions = Action(10, _speed) + (_twoSources ? "," + Action(20, _speed + 2) : string.Empty);
            var json = "{\"format\":\"runtime\",\"formatVersion\":1,\"triggers\":[{\"triggerId\":" + TriggerId +
                ",\"actions\":[" + actions + "]}]}";
            new MobaSkillScenarioOverlay(Mask, 2, FlowId, IdleFlowId, TriggerId,
                new object[] { "moba-finite-motion-n2-v2", _speed, _durationMs, _twoSources }, json, (rows, _) => rows).Configure(builder);
        }
    }
}
