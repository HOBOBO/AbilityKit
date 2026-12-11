using AbilityKit.HFSM;
using AbilityKit.HFSM.Runtime;
using AbilityKit.HFSM.Definition;
using Xunit;

namespace AbilityKit.HFSM.Core.Tests;

public sealed class DefinitionJsonTests
{
    [Fact]
    public void TypedParametersRoundTripAndOnlyNonFloatChangesTheLegacyHash()
    {
        var definition = Fixtures.Flat(Fixtures.State("a"));
        var parameter = new StateMachineParameterDefinition { Id = 1, Name = "Mode", DefaultValue = 1 };
        definition.Parameters.Add(parameter);
        var legacy = DefinitionJson.Save(definition);
        var legacyHash = definition.ComputeDefinitionHash();
        Assert.DoesNotContain("\"type\"", legacy);
        var explicitFloat = legacy.Replace("\"defaultValue\"", "\"type\": \"Float\", \"defaultValue\"");
        Assert.Equal(legacyHash, DefinitionJson.Load(explicitFloat).ComputeDefinitionHash());
        Assert.Equal(legacy, DefinitionJson.Save(DefinitionJson.Load(explicitFloat)));

        parameter.Type = StateMachineParameterType.Bool;
        var boolHash = definition.ComputeDefinitionHash();
        Assert.NotEqual(legacyHash, boolHash);
        parameter.Type = StateMachineParameterType.Int;
        var restored = DefinitionJson.Load(DefinitionJson.Save(definition));
        Assert.Equal(StateMachineParameterType.Int, Assert.Single(restored.Parameters).Type);
        Assert.Equal(definition.ComputeDefinitionHash(), restored.ComputeDefinitionHash());
        Assert.NotEqual(boolHash, definition.ComputeDefinitionHash());
    }

    [Theory]
    [InlineData("Bool", "0.5", "defaultValue")]
    [InlineData("Bool", "1.00000001", "defaultValue")]
    [InlineData("Int", "16777217", "defaultValue")]
    [InlineData("Int", "3.5", "defaultValue")]
    [InlineData("Trigger", "0", "type")]
    public void JsonRejectsInvalidTypedDefaultsBeforeNarrowing(string type, string value, string field)
    {
        var definition = Fixtures.Flat(Fixtures.State("a"));
        definition.Parameters.Add(new StateMachineParameterDefinition { Id = 1, Name = "Mode" });
        var json = DefinitionJson.Save(definition).Replace("\"defaultValue\": 0.0", $"\"type\": \"{type}\", \"defaultValue\": {value}");
        var exception = Assert.Throws<DefinitionJsonException>(() => DefinitionJson.Load(json));
        Assert.Contains("$.parameters[0]." + field, exception.Message);
    }

    [Fact]
    public void SaveUsesCanonicalOrderAndRawIntegerValues()
    {
        var definition = Fixtures.Flat(
            Fixtures.State("z"),
            Fixtures.State("a", "behavior"));
        definition.DefinitionId = "combat";
        definition.Machines[0].InitialStateId = "a";
        definition.Machines[0].Transitions.Add(Fixtures.Transition(
            "go",
            "a",
            "z",
            condition: "ready",
            priority: 7,
            force: true,
            minimumDurationRaw: 4294967296L));

        var json = DefinitionJson.Save(definition);

        Assert.Equal(GoldenJson, json);
    }

    [Fact]
    public void RoundTripPreservesSemanticHashAndCanonicalBytes()
    {
        var definition = Fixtures.Flat(
            Fixtures.State("z"),
            Fixtures.State("a"));
        definition.Machines[0].InitialStateId = "a";
        definition.Machines[0].Transitions.Add(Fixtures.Transition("go", "a", "z"));

        var first = DefinitionJson.Save(definition);
        var restored = DefinitionJson.Load(first);
        var second = DefinitionJson.Save(restored);

        Assert.Equal(definition.ComputeDefinitionHash(), restored.ComputeDefinitionHash());
        Assert.Equal(first, second);
    }

    [Fact]
    public void RoundTripPreservesOrderedLogicLifecycleActionBindings()
    {
        var definition = Fixtures.Flat(Fixtures.State("a"));
        var state = definition.Machines[0].States[0];
        state.LogicEntryActionKeys.Add("trigger.enter.30010490");
        state.LogicEntryActionKeys.Add("trigger.enter.30010491");
        state.LogicExitActionKeys.Add("trigger.exit.30010492");

        var json = DefinitionJson.Save(definition);
        var restored = DefinitionJson.Load(json);
        var restoredState = restored.Machines[0].States[0];

        Assert.Equal(state.LogicEntryActionKeys, restoredState.LogicEntryActionKeys);
        Assert.Equal(state.LogicExitActionKeys, restoredState.LogicExitActionKeys);
        Assert.Equal(definition.ComputeDefinitionHash(), restored.ComputeDefinitionHash());
        Assert.True(json.IndexOf("trigger.enter.30010490", StringComparison.Ordinal) <
                    json.IndexOf("trigger.enter.30010491", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{\"formatVersion\":1,\"formatVersion\":1}")]
    [InlineData("{\"formatVersion\":1,\"definitionId\":\"x\",\"rootMachineId\":\"root\",\"machines\":[],\"unknown\":true}")]
    public void LoadRejectsDuplicateAndUnknownProperties(string json)
    {
        Assert.Throws<DefinitionJsonException>(() => DefinitionJson.Load(json));
    }

    [Fact]
    public void LoadRunsDefinitionValidation()
    {
        var json = GoldenJson.Replace("\"rootMachineId\": \"root\"", "\"rootMachineId\": \"missing\"");

        var exception = Assert.Throws<DefinitionException>(() => DefinitionJson.Load(json));

        Assert.Contains(exception.Issues, issue => issue.Code == "HFSM007");
    }

    [Fact]
    public void LoadMigratesVersionOneDefinitionsToCurrentDefaults()
    {
        var versionOne = GoldenJson
            .Replace("\"formatVersion\": 2", "\"formatVersion\": 1")
            .Replace("          \"isGhostState\": false,\n", string.Empty)
            .Replace("          \"parallelBehaviorKeys\": [],\n", string.Empty)
            .Replace("          \"parallelExitPolicy\": \"Any\"\n", string.Empty)
            .Replace("          \"requiresExitApproval\": false,\n", "          \"requiresExitApproval\": false\n")
            .Replace("          \"exitMachine\": false,\n", string.Empty);

        var definition = DefinitionJson.Load(versionOne);

        Assert.Equal(StateMachineDefinition.CurrentFormatVersion, definition.FormatVersion);
        Assert.All(definition.Machines.SelectMany(machine => machine.States), state =>
        {
            Assert.False(state.IsGhostState);
            Assert.Empty(state.ParallelBehaviorKeys);
            Assert.Equal(ParallelExitPolicy.Any, state.ParallelExitPolicy);
        });
        Assert.False(definition.Machines[0].Transitions[0].ExitMachine);
    }

    private const string GoldenJson = """
{
  "formatVersion": 2,
  "definitionId": "combat",
  "rootMachineId": "root",
  "parameters": [],
  "machines": [
    {
      "id": "root",
      "initialStateId": "a",
      "rememberLastState": false,
      "states": [
        {
          "id": "a",
          "behaviorKey": "behavior",
          "logicEntryActionKeys": [],
          "logicExitActionKeys": [],
          "childMachineId": "",
          "requiresExitApproval": false,
          "isGhostState": false,
          "parallelBehaviorKeys": [],
          "parallelExitPolicy": "Any"
        },
        {
          "id": "z",
          "behaviorKey": "",
          "logicEntryActionKeys": [],
          "logicExitActionKeys": [],
          "childMachineId": "",
          "requiresExitApproval": false,
          "isGhostState": false,
          "parallelBehaviorKeys": [],
          "parallelExitPolicy": "Any"
        }
      ],
      "transitions": [
        {
          "id": "go",
          "fromAnyState": false,
          "fromStateId": "a",
          "toStateId": "z",
          "triggerId": "",
          "conditionKey": "ready",
          "actionKey": "",
          "priority": 7,
          "forceImmediate": true,
          "exitMachine": false,
          "minimumActiveDurationRaw": 4294967296
        }
      ]
    }
  ]
}
""";
}
