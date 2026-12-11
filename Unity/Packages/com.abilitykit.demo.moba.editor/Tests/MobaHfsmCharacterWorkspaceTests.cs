using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace AbilityKit.Demo.Moba.Diagnostics.Tests
{
    public sealed class MobaHfsmCharacterWorkspaceTests
    {
        [Test]
        public void EditingKnownOperationsPreservesUnknownCodesAndDoesNotMutateTheInput()
        {
            var original = JArray.Parse("[2, 123, 1, 456, 123]");
            var overrideMask = MobaStateMachineAuthoringWindow.ParameterOperationMask(new JArray(2));
            var addMask = MobaStateMachineAuthoringWindow.ParameterOperationMask(new JArray(0));
            Assert.That(overrideMask, Is.Not.Zero);
            Assert.That(addMask, Is.Not.EqualTo(overrideMask));
            Assert.That(MobaStateMachineAuthoringWindow.ParameterOperationMask(JArray.Parse("[123, 456]")), Is.Zero);

            var edited = MobaStateMachineAuthoringWindow.WithParameterOperationMask(original, overrideMask | addMask);
            Assert.That(JToken.DeepEquals(edited, JArray.Parse("[2, 123, 456, 123, 0]")), Is.True);
            Assert.That(JToken.DeepEquals(original, JArray.Parse("[2, 123, 1, 456, 123]")), Is.True);
        }

        [Test]
        public void ParameterReferencesIncludeNestedConditionsAndBothCastSnapshotEndpoints()
        {
            var binding = JObject.Parse(@"{
                ""Conditions"": [{""Expression"": {""Any"": [{""Not"": {""ParameterId"": 2}}, {""ParameterId"": 3}]}}],
                ""Casts"": [{""ParameterSnapshots"": [{""SourceParameterId"": 2, ""TargetParameterId"": 2}]}],
                ""States"": [{""ParameterId"": 2}]
            }");
            Assert.That(MobaStateMachineAuthoringWindow.BindingParameterReferences(binding, 2), Is.EqualTo(3));
            Assert.That(MobaStateMachineAuthoringWindow.BindingParameterReferences(binding, 3), Is.EqualTo(1));
            Assert.That(MobaStateMachineAuthoringWindow.BindingParameterReferences(binding, 4), Is.Zero);
        }

        [Test]
        public void ConditionChoicesIncludeBuiltinAndDeclaredKeysButRejectInvalidKeys()
        {
            var draft = JObject.Parse(@"{
                ""parameters"": [{""id"": 2}],
                ""machines"": [{""transitions"": [
                    {""conditionKey"": ""moving""},
                    {""conditionKey"": ""parameter.2.eq.1""},
                    {""conditionKey"": ""parameter.3.eq.1""},
                    {""conditionKey"": ""not.registered""}
                ]}]
            }");
            var binding = JObject.Parse(@"{""Conditions"": [{""Key"": ""declared.condition""}]}");
            var keys = MobaStateMachineAuthoringWindow.CharacterConditionKeys(draft, binding);
            Assert.That(keys, Does.Contain("moving"));
            Assert.That(keys, Does.Contain("declared.condition"));
            Assert.That(keys, Does.Contain("parameter.2.eq.1"));
            Assert.That(keys, Does.Not.Contain("not.registered"));
            Assert.That(keys, Does.Not.Contain("parameter.3.eq.1"));
            Assert.That(MobaStateMachineAuthoringWindow.InlineParameterReferences(draft, 2), Is.EqualTo(1));
        }
    }
}
