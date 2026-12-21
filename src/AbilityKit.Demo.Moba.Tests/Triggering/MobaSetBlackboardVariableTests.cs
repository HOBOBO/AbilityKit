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

public sealed class MobaSetBlackboardVariableTests
{
    [Fact]
    public void Schema_requires_target_before_value_and_only_accepts_materialized_values()
    {
        var schema = SetBlackboardVariableSchema.Instance;
        var target = new BlackboardWriteTarget(1, 2, BlackboardKeyType.Bool, "local");
        var source = new BlackboardValueRef(1, 3, BlackboardKeyType.Bool);
        var args = new Dictionary<string, ActionArgValue> { ["VALUE"] = ActionArgValue.OfBlackboardValue(in source, "VALUE") };
        const string targetException = "set_var requires a BlackboardTarget parameter named 'target'.";
        const string valueException = "set_var requires a numeric, Boolean, or String value.";

        AssertInvalid("set_var is missing required parameter 'target'", targetException);
        args["TARGET"] = ActionArgValue.OfConst(1, "TARGET");
        AssertInvalid("set_var parameter 'target' must be a BlackboardTarget", targetException);

        args["TARGET"] = ActionArgValue.OfBlackboardTarget(in target, "TARGET");
        AssertInvalid("set_var value must be numeric, Boolean, or String.", valueException);
        args.Remove("VALUE");
        AssertInvalid("set_var is missing required parameter 'value'.", valueException);

        var value = ActionArgValue.OfBool(true, "VALUE");
        args["VALUE"] = value;
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        var parsed = schema.ParseArgs(args, default);
        Assert.Equal(target, parsed.Target);
        Assert.Equal(value, parsed.Value);

        void AssertInvalid(string diagnostic, string exceptionMessage)
        {
            Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
            Assert.Equal(diagnostic, error);
            Assert.Equal(exceptionMessage, Assert.Throws<InvalidOperationException>(() => schema.ParseArgs(args, default)).Message);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plan_writes_typed_literals_and_copies_blackboard_values(bool useExecutionRoot)
    {
        const int boardId = 1;
        const int boolKey = 2, stringKey = 3, numericKey = 4, boolCopyKey = 5, stringCopyKey = 6;
        const string text = "Stance:Ready";
        const double number = 16_777_217.125d;
        var board = new DictionaryBlackboard();
        board.DefineKey(boolKey, BlackboardKeyType.Bool);
        board.DefineKey(stringKey, BlackboardKeyType.String);
        board.DefineKey(numericKey, BlackboardKeyType.Double);
        board.DefineKey(boolCopyKey, BlackboardKeyType.Bool);
        board.DefineKey(stringCopyKey, BlackboardKeyType.String);
        var blackboards = new DictionaryBlackboardResolver();
        blackboards.Register(boardId, board);
        var calls = new[]
        {
            Write(boolKey, BlackboardKeyType.Bool, ActionArgValue.OfBool(true, "VALUE")),
            Write(stringKey, BlackboardKeyType.String, ActionArgValue.OfString(text, "VALUE")),
            Write(numericKey, BlackboardKeyType.Double, ActionArgValue.OfConst(number, "VALUE")),
            Copy(boolKey, boolCopyKey, BlackboardKeyType.Bool),
            Copy(stringKey, stringCopyKey, BlackboardKeyType.String)
        };
        using var services = new WorldContainerBuilder().Build().CreateScope();
        var actions = new ActionRegistry();
        new SetBlackboardVariablePlanActionModule().Register(actions, services);
        var control = new ExecutionControl();
        var context = new ExecCtx<IWorldResolver>(services, new EventBus(), new FunctionRegistry(), actions,
            blackboards: blackboards, payloads: null!, idNames: null!, numericDomains: null!, numericFunctions: null!, policy: default, control: control);
        var plan = new TriggerPlan<object>(0, 0, 7006, actions: calls);
        var root = useExecutionRoot ? TriggerPlanExecutableDsl.Sequence(calls.Select(call => TriggerPlanExecutableDsl.Action(call)).ToArray()) : null;

        var result = new MobaTriggerPlanExecutionRunner().Execute(plan, root!, useExecutionRoot, new object(), in context, control, predicateMissIsSuccess: false);

        Assert.True(result.Succeeded, result.Reason);
        Assert.True(board.TryGetBool(boolKey, out var flag) && flag);
        Assert.True(board.TryGetString(stringKey, out var label));
        Assert.Equal(text, label);
        Assert.True(board.TryGetDouble(numericKey, out var value));
        Assert.Equal(number, value);
        Assert.True(board.TryGetBool(boolCopyKey, out var copiedFlag) && copiedFlag);
        Assert.True(board.TryGetString(stringCopyKey, out var copiedLabel));
        Assert.Equal(text, copiedLabel);

        static ActionCallPlan Copy(int from, int to, BlackboardKeyType type)
        {
            var source = new BlackboardValueRef(boardId, from, type);
            return Write(to, type, ActionArgValue.OfBlackboardValue(in source, "VALUE"));
        }

        static ActionCallPlan Write(int key, BlackboardKeyType type, ActionArgValue value)
        {
            var target = new BlackboardWriteTarget(boardId, key, type, "local");
            var args = new Dictionary<string, ActionArgValue>
            {
                ["TARGET"] = ActionArgValue.OfBlackboardTarget(in target, "TARGET"),
                ["VALUE"] = value
            };
            return new ActionCallPlan(SetBlackboardVariableSchema.Instance.ActionId, 0, default, default, args,
                EActionScheduleMode.Immediate, 0, -1, true, EActionExecutionPolicy.Immediate);
        }
    }
}
