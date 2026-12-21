using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Plan;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Triggering;

public sealed class MobaNumericBlackboardSchemaTests
{
    [Fact]
    public void Add_numeric_blackboard_keeps_strict_target_and_double_value()
    {
        AssertStrictContract(AddNumericBlackboardSchema.Instance, "add_num_var", args => (args.Target, args.Value));
    }

    [Fact]
    public void Set_numeric_blackboard_keeps_strict_target_and_double_value()
    {
        AssertStrictContract(SetNumericBlackboardSchema.Instance, "set_num_var", args => (args.Target, args.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plan_sets_and_adds_blackboard_values_without_narrowing_to_float(bool useExecutionRoot)
    {
        const int boardId = 1, targetKey = 2, deltaKey = 3;
        const double initialValue = 16_777_217.125d;
        const double delta = 16_777_219.25d;
        var board = new DictionaryBlackboard();
        board.DefineKey(targetKey, BlackboardKeyType.Double);
        board.DefineKey(deltaKey, BlackboardKeyType.Double);
        board.SetDouble(deltaKey, delta);
        var blackboards = new DictionaryBlackboardResolver();
        blackboards.Register(boardId, board);

        var target = new BlackboardWriteTarget(boardId, targetKey, BlackboardKeyType.Double, "local");
        var deltaRef = new BlackboardValueRef(boardId, deltaKey, BlackboardKeyType.Double);
        var calls = new[]
        {
            Write(SetNumericBlackboardSchema.Instance.ActionId, ActionArgValue.OfConst(initialValue, "value")),
            Write(AddNumericBlackboardSchema.Instance.ActionId, ActionArgValue.OfBlackboardValue(in deltaRef, "value"))
        };
        using var services = new WorldContainerBuilder().Build().CreateScope();
        var actions = new ActionRegistry();
        new SetNumericBlackboardPlanActionModule().Register(actions, services);
        new AddNumericBlackboardPlanActionModule().Register(actions, services);
        var control = new ExecutionControl();
        var context = new ExecCtx<IWorldResolver>(services, new EventBus(), new FunctionRegistry(), actions,
            blackboards: blackboards, payloads: null!, idNames: null!, numericDomains: null!, numericFunctions: null!, policy: default, control: control);
        var plan = new TriggerPlan<object>(0, 0, 7006, actions: calls);
        var root = useExecutionRoot ? TriggerPlanExecutableDsl.Sequence(calls.Select(call => TriggerPlanExecutableDsl.Action(call)).ToArray()) : null;

        var result = new MobaTriggerPlanExecutionRunner().Execute(plan, root!, useExecutionRoot, new object(), in context, control, predicateMissIsSuccess: false);

        Assert.True(result.Succeeded, result.Reason);
        Assert.True(board.TryGetDouble(targetKey, out var value));
        Assert.Equal(initialValue + delta, value);

        ActionCallPlan Write(ActionId actionId, ActionArgValue value) =>
            new(actionId, 0, default, default, new Dictionary<string, ActionArgValue>
            {
                ["target"] = ActionArgValue.OfBlackboardTarget(in target, "target"),
                ["value"] = value
            }, EActionScheduleMode.Immediate, 0, -1, true, EActionExecutionPolicy.Immediate);
    }

    private static void AssertStrictContract<TArgs>(
        MobaPlanActionSchemaBase<TArgs> schema, string actionName, Func<TArgs, (BlackboardWriteTarget Target, double Value)> project)
    {
        const double preciseValue = 16_777_217.125d;
        var target = new BlackboardWriteTarget(1, 2, BlackboardKeyType.Double, "local");
        var args = new Dictionary<string, ActionArgValue>();
        var targetException = $"{actionName} requires a BlackboardTarget parameter named 'target'.";
        var valueException = $"{actionName} requires a numeric parameter named 'value'.";

        AssertInvalid(schema, args, $"{actionName} is missing required parameter 'target'", targetException);
        args["TARGET"] = ActionArgValue.OfConst(1, "TARGET");
        args["VALUE"] = ActionArgValue.OfBool(true, "VALUE");
        AssertInvalid(schema, args, $"{actionName} parameter 'target' must be a BlackboardTarget", targetException);

        args["TARGET"] = ActionArgValue.OfBlackboardTarget(in target, "TARGET");
        AssertInvalid(schema, args, $"{actionName} parameter 'value' must be numeric", valueException);
        args.Remove("VALUE");
        AssertInvalid(schema, args, $"{actionName} is missing required parameter 'value'", valueException);

        args["VALUE"] = ActionArgValue.Of(NumericValueRef.Blackboard(10, 20), "VALUE");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        Assert.Equal(valueException, Assert.Throws<InvalidOperationException>(() => schema.ParseArgs(args, default)).Message);

        args["VALUE"] = ActionArgValue.OfConst(preciseValue, "VALUE");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        Assert.Equal((target, preciseValue), project(schema.ParseArgs(args, default)));
    }

    private static void AssertInvalid<TArgs>(
        MobaPlanActionSchemaBase<TArgs> schema, Dictionary<string, ActionArgValue> args, string diagnostic, string exceptionMessage)
    {
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal(diagnostic, error);
        Assert.Equal(exceptionMessage, Assert.Throws<InvalidOperationException>(() => schema.ParseArgs(args, default)).Message);
    }
}
