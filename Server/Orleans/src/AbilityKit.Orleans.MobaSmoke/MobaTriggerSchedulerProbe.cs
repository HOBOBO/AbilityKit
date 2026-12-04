using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Plan;

/*
 * 显式测试装配，不是生产技能定义。权威进度只在正式 Scheduler/10019 中；
 * 下列见证数据每帧消费，既不决定下一次执行，也不参与回滚恢复。
 */
internal sealed class MobaTriggerSchedulerProbe(MobaTriggerExecutionRuntimeService scheduler, IFrameTime clock)
{
    internal const string Tag = "frame-rollback-trigger-scheduler-probe";
    private readonly List<string> _calls = new();
    internal string Before { get; private set; } = "";

    internal void BeginFrame()
    {
        if (_calls.Count != 0)
            throw new InvalidOperationException("Trigger callbacks occurred outside the observed simulation frame.");
        Before = Convert.ToBase64String(scheduler.Export(clock.Frame));
    }

    internal string[] DrainCalls()
    {
        var result = _calls.ToArray();
        _calls.Clear();
        return result;
    }

    private void Initialize()
    {
        var context = new ExecCtx<object>(null!, null!, null!, null!, null!, null!, null!, null!, null!,
            default, null!, executionScheduler: scheduler);
        var sequence = new SequenceTriggerPlanExecutable(new ITriggerPlanExecutable[]
        {
            new Witness("root", this),
            new ScheduledTriggerPlanExecutable(new Witness("timed-a", this), EScheduleMode.Timed, 50, 1),
            new ScheduledTriggerPlanExecutable(new Witness("timed-b", this), EScheduleMode.Timed, 50, 1),
            new ScheduledTriggerPlanExecutable(new Witness("timed-c", this), EScheduleMode.Timed, 90, 1),
            new ScheduledTriggerPlanExecutable(new Witness("periodic", this), EScheduleMode.Periodic, 70, 3)
        });
        var root = new ScheduledTriggerPlanExecutable(sequence, EScheduleMode.Periodic, 200);
        var result = root.Execute(null!, in context);
        if (result.IsFailed) throw new InvalidOperationException(result.Reason);
    }

    /*
     * 30Hz 下人工列出的到期合同；不是第二个 Scheduler。
     * 根每六帧登记一组，50/90ms 子项分别于后一/二帧到期，70ms 子项间隔三帧。
     */
    internal static string[] ExpectedCalls(int frame)
    {
        var calls = new List<string>();
        if (frame > 0 && frame % 6 == 0) calls.Add("root");
        for (var root = Math.Max(6, (frame - 8 + 5) / 6 * 6); root <= frame; root += 6)
        {
            var offset = frame - root;
            if (offset == 1) { calls.Add("timed-a"); calls.Add("timed-b"); }
            if (offset == 2) calls.Add("timed-c");
            if (offset is 2 or 5 or 8) calls.Add("periodic");
        }
        return calls.ToArray();
    }

    private sealed class Witness(string label, MobaTriggerSchedulerProbe probe) : ITriggerPlanExecutable
    {
        public string Name => "network-scheduler-witness";
        public ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Succeed;
        public float Weight => 1;
        public TriggerPlanExecutionResult Execute<TCtx>(object args, in ExecCtx<TCtx> context) where TCtx : class
        {
            probe._calls.Add(label);
            return TriggerPlanExecutionResult.Success();
        }
    }

    internal sealed class Module : IWorldModule, IEntitasSystemsInstaller
    {
        public void Configure(WorldContainerBuilder builder) => builder.Register<MobaTriggerSchedulerProbe>(WorldLifetime.Scoped,
            services => new(services.Resolve<MobaTriggerExecutionRuntimeService>(), services.Resolve<IFrameTime>()));
        public void Install(Entitas.IContexts contexts, Entitas.Systems systems, IWorldResolver services) =>
            services.Resolve<MobaTriggerSchedulerProbe>().Initialize();
    }
}
