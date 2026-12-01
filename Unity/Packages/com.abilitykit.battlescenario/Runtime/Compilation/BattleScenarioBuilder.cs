using System.Collections.Generic;
using AbilityKit.Scenario;

namespace AbilityKit.BattleScenario
{
    /// <summary>
    /// 在一次编译内按追加顺序累积场景构件，不执行或校验项目动作。
    /// </summary>
    public sealed class BattleScenarioBuilder
    {
        private readonly List<TestActor> _actors = new List<TestActor>();
        private readonly List<TestSetupAction> _setup = new List<TestSetupAction>();
        private readonly List<TestObstacle> _obstacles = new List<TestObstacle>();
        private readonly List<TestTimelineStep> _timeline = new List<TestTimelineStep>();
        private readonly List<TestCommand> _commands = new List<TestCommand>();
        private string? _environmentProfileId;
        private int _seed;
        private int _tickRate = 30;
        private int _maxDurationMs = 30_000;
        private int _settleDurationMs = 500;
        private string _endConditionKind = TestEndConditionKinds.TimelineComplete;
        private int _endConditionDurationMs;

        /// <summary>
        /// 获取或设置输出场景的用例标识。
        /// </summary>
        public string CaseId { get; set; } = string.Empty;

        /// <summary>
        /// 获取或设置由项目解释的断言数据；编译器透传该引用。
        /// </summary>
        public object? Expectations { get; set; }

        /// <summary>
        /// 设置由载体解释的环境配置引用。
        /// </summary>
        public void SetEnvironment(string profileId) => _environmentProfileId = profileId;

        /// <summary>
        /// 设置交给场景载体使用的随机种子。
        /// </summary>
        public void SetSeed(int seed) => _seed = seed;

        /// <summary>
        /// 替换整组执行策略；时长参数的单位为毫秒。
        /// </summary>
        public void SetExecution(
            int tickRate,
            int maxDurationMs,
            int settleDurationMs,
            string endConditionKind,
            int endConditionDurationMs)
        {
            _tickRate = tickRate;
            _maxDurationMs = maxDurationMs;
            _settleDurationMs = settleDurationMs;
            _endConditionKind = endConditionKind;
            _endConditionDurationMs = endConditionDurationMs;
        }

        /// <summary>
        /// 替换输出场景的断言引用，不求值或复制内容。
        /// </summary>
        public void SetExpectations(object? expectations) => Expectations = expectations;

        /// <summary>
        /// 追加一条角色描述。
        /// </summary>
        public void AddActor(TestActor actor) => _actors.Add(actor);

        /// <summary>
        /// 追加角色创建后、时间线开始前执行的布置动作。
        /// </summary>
        public void AddSetupAction(TestSetupAction action) => _setup.Add(action);

        /// <summary>
        /// 追加一条障碍描述。
        /// </summary>
        public void AddObstacle(TestObstacle obstacle) => _obstacles.Add(obstacle);

        /// <summary>
        /// 追加一条时间线步骤，不按时间戳重新排序。
        /// </summary>
        public void AddTimelineStep(TestTimelineStep step) => _timeline.Add(step);

        /// <summary>
        /// 追加一条由载体解释的命令，不按时间戳重新排序。
        /// </summary>
        public void AddCommand(TestCommand command) => _commands.Add(command);

        /// <summary>
        /// 产出场景描述；集合沿用累积器的列表，而非独立快照。
        /// </summary>
        /// <remarks>
        /// 调用方应在编译结束时构建，不应在交付结果后继续向此累积器追加内容。
        /// </remarks>
        public TestScenario Build() => new TestScenario
        {
            CaseId = CaseId,
            EnvironmentProfileId = _environmentProfileId,
            Seed = _seed,
            TickRate = _tickRate,
            TimeoutMs = _maxDurationMs,
            Execution = new TestExecutionSpec
            {
                TickRate = _tickRate,
                MaxDurationMs = _maxDurationMs,
                SettleDurationMs = _settleDurationMs,
                EndCondition = new TestEndCondition
                {
                    Kind = _endConditionKind,
                    DurationMs = _endConditionDurationMs,
                },
            },
            Actors = _actors,
            Setup = _setup,
            Obstacles = _obstacles,
            Timeline = _timeline,
            Commands = _commands,
            Expectations = Expectations,
        };
    }
}
