using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Deterministic;
using AbilityKit.Protocol.Moba;
using AbilityKit.Scenario;

namespace AbilityKit.Game.Battle.Testing
{
    /// <summary>
    /// 已绑定的场景输入。普通玩法保留原步骤，GM 参数在加载时转成类型化协议数据。
    /// 不持有世界对象、撤销闭包或宿主时钟。
    /// </summary>
    public sealed class MobaScenarioInput
    {
        private readonly byte[] _payload;
        private readonly int _opCode;

        /// <summary>
        /// 包装已有玩法步骤。
        /// </summary>
        public MobaScenarioInput(TestTimelineStep step)
        {
            Step = step ?? throw new ArgumentNullException(nameof(step));
            ActorAlias = step.ActorAlias;
            Action = step.Action;
        }

        private MobaScenarioInput(TestCommand command, int opCode, byte[] payload)
        {
            ActorAlias = command.ActorAlias;
            Action = command.Name;
            _opCode = opCode;
            _payload = payload;
        }

        /// <summary>
        /// 原玩法步骤；GM 输入没有该步骤。
        /// </summary>
        public TestTimelineStep Step { get; }
        /// <summary>
        /// 稳定场景角色别名，由宿主解析为对应提交玩家。
        /// </summary>
        public string ActorAlias { get; }
        /// <summary>
        /// 用于诊断与场景选择的动作名称。
        /// </summary>
        public string Action { get; }
        /// <summary>
        /// 普通技能槽；GM 为零。
        /// </summary>
        public int Slot => Step?.Slot ?? 0;
        /// <summary>
        /// 普通移动/技能方向。
        /// </summary>
        public TestVector3? Direction => Step?.Direction;

        /// <summary>
        /// 为目标提交帧构建独立载荷，不直接执行世界。
        /// </summary>
        public PlayerInputCommand CreateInput(PlayerId player, IReadOnlyDictionary<string, int> targets, int frame) =>
            _payload != null ? new PlayerInputCommand(new FrameIndex(frame), player, _opCode, (byte[])_payload.Clone()) :
                MobaBattleScenarioFrameInputs.CreateInput(Step, player, targets, frame);

        /// <summary>
        /// 绑定可选 GM 命令。严格检查参数，不进行夹取、反射或世界写入。
        /// </summary>
        public static bool TryBind(TestCommand command, out MobaScenarioInput input)
        {
            input = null;
            if (command == null || string.IsNullOrEmpty(command.ActorAlias) || !string.IsNullOrEmpty(command.TargetAlias)) return false;
            var values = command.Parameters;
            if (values == null) return false;
            try
            {
                switch (command.Name)
                {
                    case "gm.reset_cooldowns":
                        if (!Keys(values)) return false;
                        input = new MobaScenarioInput(command, MobaOpCodes.Input.DebugResetCooldowns,
                            MobaGmInputCodec.SerializeResetCooldowns());
                        return true;
                    case "gm.set_position":
                        if (!Keys(values, "x", "y", "z")) return false;
                        input = new MobaScenarioInput(command, MobaOpCodes.Input.DebugSetPosition,
                            MobaGmInputCodec.SerializePosition(Float(values["x"]), Float(values["y"]), Float(values["z"])));
                        return true;
                    case "gm.set_resource":
                        if (!Keys(values, "resource", "value") || !Enum.TryParse(values["resource"], true, out MobaGmResource resource)) return false;
                        input = new MobaScenarioInput(command, MobaOpCodes.Input.DebugSetResource,
                            MobaGmInputCodec.SerializeResource(resource, Fixed64.FromDecimal(decimal.Parse(values["value"], NumberStyles.Float, CultureInfo.InvariantCulture)).RawValue));
                        return true;
                    case "gm.replace_hero":
                        if (!Keys(values, "heroId")) return false;
                        input = new MobaScenarioInput(command, MobaOpCodes.Input.DebugReplaceHero,
                            AbilityKit.Protocol.Moba.StateSync.MobaDebugReplaceHeroCodec.Serialize(int.Parse(values["heroId"], CultureInfo.InvariantCulture)));
                        return true;
                    default: return false;
                }
            }
            catch (FormatException) { return false; }
            catch (OverflowException) { return false; }
            catch (ArgumentException) { return false; }
        }

        private static float Float(string value) => float.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
        private static bool Keys(IReadOnlyDictionary<string, string> values, params string[] keys) =>
            values.Count == keys.Length && keys.All(values.ContainsKey);
    }
}
