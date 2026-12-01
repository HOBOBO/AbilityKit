using System;
using System.Collections.Generic;
using System.ComponentModel;
using AbilityKit.Scenario;
using Newtonsoft.Json;

namespace AbilityKit.BattleScenario
{
    /// <summary>Configures deterministic scenario execution independently of world setup.</summary>
    public sealed class ExecutionSettingsBlock : BattleAtomicBlock
    {
        /// <inheritdoc/>
        public override BattleBlockSection Section => BattleBlockSection.Settings;

        /// <summary>Fixed simulation ticks per second.</summary>
        public int TickRate { get; set; } = 30;
        /// <summary>Hard safety ceiling for the complete run.</summary>
        public int MaxDurationMs { get; set; } = 30_000;
        /// <summary>Observation window after normal completion.</summary>
        public int SettleDurationMs { get; set; } = 500;
        /// <summary>Normal completion condition kind.</summary>
        public string EndCondition { get; set; } = TestEndConditionKinds.TimelineComplete;
        /// <summary>Duration used when <see cref="EndCondition"/> is duration-based.</summary>
        public int DurationMs { get; set; }

        /// <inheritdoc/>
        public override void Compile(BattleScenarioBuilder builder) => builder.SetExecution(
            TickRate,
            MaxDurationMs,
            SettleDurationMs,
            EndCondition,
            DurationMs);
    }

    /// <summary>Sets the deterministic seed stored in the neutral scenario IR.</summary>
    public sealed class SetScenarioSeedBlock : BattleAtomicBlock
    {
        /// <inheritdoc/>
        public override BattleBlockSection Section => BattleBlockSection.Settings;

        /// <summary>Deterministic random seed.</summary>
        public int Seed { get; set; }

        /// <inheritdoc/>
        public override void Compile(BattleScenarioBuilder builder) => builder.SetSeed(Seed);
    }

    /// <summary>A timestamped command compiled into the neutral scenario IR.</summary>
    public sealed class CommandBlock : BattleAtomicBlock
    {
        /// <inheritdoc/>
        public override BattleBlockSection Section => BattleBlockSection.Timeline;

        /// <summary>Virtual scenario timestamp in milliseconds.</summary>
        public int AtMs { get; set; }
        /// <summary>Runtime-neutral command name.</summary>
        public string Name { get; set; } = string.Empty;
        /// <summary>Optional actor selected by the command.</summary>
        public string? ActorAlias { get; set; }
        /// <summary>Optional target selected by the command.</summary>
        public string? TargetAlias { get; set; }
        /// <summary>Opaque parameters interpreted by the owning runtime adapter.</summary>
        public IReadOnlyDictionary<string, string> Parameters { get; set; } =
            new Dictionary<string, string>();

        /// <inheritdoc/>
        public override void Compile(BattleScenarioBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            builder.AddCommand(new TestCommand
            {
                AtMs = AtMs,
                Name = Name,
                ActorAlias = ActorAlias,
                TargetAlias = TargetAlias,
                Parameters = new Dictionary<string, string>(Parameters),
            });
        }
    }

    /// <summary>设置环境 Profile（引用 com.abilitykit.environment 的 EnvironmentProfileCatalog 里的具名场景）。</summary>
    public sealed class SetEnvironmentBlock : BattleAtomicBlock
    {
        /// <summary>环境 Profile id。</summary>
        public string ProfileId { get; set; } = string.Empty;

        /// <inheritdoc/>
        public override void Compile(BattleScenarioBuilder builder) => builder.SetEnvironment(ProfileId);
    }

    /// <summary>生成一个 actor（施法者/目标）。</summary>
    public sealed class SpawnActorBlock : BattleAtomicBlock
    {
        /// <summary>actor 别名（供后续时间线步骤引用）。</summary>
        public string Alias { get; set; } = string.Empty;

        /// <summary>所属玩家（施法者绑本地玩家，如 "player_1"）。</summary>
        public string? PlayerId { get; set; }

        /// <summary>英雄/模板 id（不透明 int，项目语义）。</summary>
        public int HeroId { get; set; }

        /// <summary>属性模板 id（决定英雄的属性+技能 loadout）。</summary>
        public int AttributeTemplateId { get; set; }

        /// <summary>技能 id 列表（信息性，真实技能由属性模板的 ActiveSkills/PassiveSkills 解析）。</summary>
        public int[] SkillIds { get; set; } = System.Array.Empty<int>();

        /// <summary>阵营。</summary>
        public int TeamId { get; set; }

        /// <summary>生成位置（可选）。</summary>
        public TestVector3? Position { get; set; }

        /// <inheritdoc/>
        public override void Compile(BattleScenarioBuilder builder) => builder.AddActor(new TestActor
        {
            Alias = Alias,
            PlayerId = PlayerId,
            HeroId = HeroId,
            AttributeTemplateId = AttributeTemplateId,
            SkillIds = SkillIds,
            TeamId = TeamId,
            Position = Position,
        });
    }

    /// <summary>一条时间线步骤（通用：Action 决定语义，如 cast_skill/wait/move_to）。项目可继承或复合成「施放技能」等语义积木。</summary>
    public sealed class TimelineStepBlock : BattleAtomicBlock
    {
        /// <summary>可选的世界空间瞄准落点。</summary>
        public TestVector3? Position { get; set; }

        /// <summary>可选的世界空间瞄准方向。</summary>
        public TestVector3? Direction { get; set; }

        /// <inheritdoc/>
        public override BattleBlockSection Section => BattleBlockSection.Timeline;

        /// <summary>触发时刻（毫秒）。</summary>
        public int AtMs { get; set; }

        /// <summary>动作语义（cast_skill/wait/move_to…）。</summary>
        public string Action { get; set; } = string.Empty;

        /// <summary>施动者别名。</summary>
        public string? ActorAlias { get; set; }

        /// <summary>目标别名。</summary>
        public string? TargetAlias { get; set; }

        /// <summary>技能槽位/编号（不透明 int，项目语义）。</summary>
        public int Slot { get; set; }

        /// <inheritdoc/>
        public override void Compile(BattleScenarioBuilder builder) => builder.AddTimelineStep(new TestTimelineStep
        {
            AtMs = AtMs,
            Action = Action,
            ActorAlias = ActorAlias,
            TargetAlias = TargetAlias,
            Slot = Slot,
            Position = Position,
            Direction = Direction,
        });
    }

    /// <summary>等待一段时间（wait）。</summary>
    public sealed class WaitBlock : BattleAtomicBlock
    {
        /// <inheritdoc/>
        public override BattleBlockSection Section => BattleBlockSection.Timeline;

        /// <summary>触发时刻（毫秒）。</summary>
        public int AtMs { get; set; }

        /// <summary>等待时长（毫秒）。</summary>
        public int DurationMs { get; set; } = 500;

        /// <inheritdoc/>
        public override void Compile(BattleScenarioBuilder builder) => builder.AddTimelineStep(new TestTimelineStep
        {
            AtMs = AtMs,
            Action = "wait",
            DurationMs = DurationMs,
        });
    }

    /// <summary>把 actor 移动到某位置（move_to）。</summary>
    public sealed class MoveToBlock : BattleAtomicBlock
    {
        /// <inheritdoc/>
        public override BattleBlockSection Section => BattleBlockSection.Timeline;

        /// <summary>触发时刻（毫秒）。</summary>
        public int AtMs { get; set; }

        /// <summary>施动者别名。</summary>
        public string ActorAlias { get; set; } = string.Empty;

        /// <summary>目标位置。</summary>
        public TestVector3? Position { get; set; }

        /// <inheritdoc/>
        public override void Compile(BattleScenarioBuilder builder) => builder.AddTimelineStep(new TestTimelineStep
        {
            AtMs = AtMs,
            Action = "move_to",
            ActorAlias = ActorAlias,
            Position = Position,
        });
    }

    /// <summary>
    /// 声明一个场景障碍；模板注册键和障碍的场景标识互不影响。
    /// </summary>
    public sealed class PlaceObstacleBlock : BattleAtomicBlock
    {
        /// <summary>
        /// 积木库使用的模板注册键，未注册时可以为空。
        /// </summary>
        [DefaultValue("")]
        [JsonProperty("templateId", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public string TemplateId { get => base.Id; init => base.Id = value; }

        /// <summary>
        /// 编译进场景的障碍标识，对应资产中的 id 字段。
        /// </summary>
        [JsonProperty("id")]
        public string ObstacleId { get; set; } = string.Empty;

        /// <summary>
        /// 保留旧代码对障碍标识的读写；新代码使用 ObstacleId。
        /// </summary>
        [JsonIgnore]
        public new string Id { get => ObstacleId; set => ObstacleId = value; }

        /// <summary>
        /// 由执行载体解释的障碍形状，默认为盒体。
        /// </summary>
        public string Shape { get; set; } = "box";

        /// <summary>
        /// 场景坐标系中的障碍尺寸。
        /// </summary>
        public TestVector3 Size { get; set; } = new(1, 1, 1);

        /// <summary>
        /// 场景坐标系中的障碍位置。
        /// </summary>
        public TestVector3 Position { get; set; }

        /// <summary>
        /// 由执行载体解析的碰撞配置引用。
        /// </summary>
        public string CollisionProfileId { get; set; } = "default";

        /// <summary>
        /// 将障碍声明加入场景数据，不把模板注册键传给场景。
        /// </summary>
        public override void Compile(BattleScenarioBuilder builder) => builder.AddObstacle(new TestObstacle
        {
            Id = ObstacleId,
            Shape = Shape,
            Size = Size,
            Position = Position,
            CollisionProfileId = CollisionProfileId,
        });
    }
}
