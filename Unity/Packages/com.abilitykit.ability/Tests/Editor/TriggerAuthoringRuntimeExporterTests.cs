#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Ability.Editor.Utilities;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using NUnit.Framework;
using UnityEngine;
using RuntimeStableStringId = AbilityKit.Triggering.Eventing.StableStringId;

namespace AbilityKit.Ability.Editor.Tests
{
    public sealed class TriggerAuthoringRuntimeExporterTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void Build_ConditionOnlyGlobalCallable_ExportsPredicateWithoutActions(bool useGroup)
        {
            var module = CreateConditionOnlyModule();
            if (useGroup)
            {
                module.ConditionGroups.Add(new TriggerNodeGroupData
                {
                    Id = "condition.threshold",
                    Root = module.Triggers[0].Condition
                });
                module.Triggers[0].Condition = new TriggerNodeData
                {
                    Kind = TriggerNodeKind.Condition, GroupReference = "condition.threshold"
                };
            }
            var context = new TriggerAuthoringValidationContext();
            var result = TriggerAuthoringRuntimeExporter.Build(module, context);
            Assert.That(result.Success, Is.True, result.BuildMessage());
            var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
            Assert.That(prevalidated.Success, Is.True, prevalidated.BuildMessage());
            var json = TriggerAuthoringRuntimeExporter.Serialize(result.Database);
            Assert.That(TriggerAuthoringRuntimeExporter.Serialize(prevalidated.Database), Is.EqualTo(json));
            Assert.That(result.Database.Triggers[0].ExecutionRoot, Is.Null);
            Assert.That(result.Database.Triggers[0].Actions, Is.Empty);
            var database = new TriggerPlanJsonDatabase();
            database.LoadFromJson(json);
            Assert.That(database.TryGetRecordByTriggerId(1001, out var record), Is.True);
            Assert.That(record.Scope, Is.EqualTo(TriggerPlanScope.Global));
            Assert.That(record.EventId, Is.Zero);
            Assert.That(record.Plan.HasPredicate, Is.True);
            Assert.That(record.Plan.PredicateExpr.Nodes, Has.Length.EqualTo(1));
            Assert.That(record.Plan.PredicateExpr.Nodes[0].Kind, Is.EqualTo(EBoolExprNodeKind.CompareNumeric));
            Assert.That(record.Plan.Actions, Is.Empty);
        }

        [TestCase("event")]
        [TestCase("owner")]
        [TestCase("missing-condition")]
        [TestCase("disabled-condition")]
        [TestCase("empty-group")]
        [TestCase("missing-group")]
        [TestCase("disabled-action")]
        [TestCase("empty-actions")]
        public void Build_ConditionOnlyException_DoesNotAcceptInvalidRules(string scenario)
        {
            var module = CreateConditionOnlyModule();
            var trigger = module.Triggers[0];
            switch (scenario)
            {
                case "event":
                    trigger.EntryMode = TriggerEntryMode.Event;
                    trigger.Event = "skill.cast";
                    break;
                case "owner":
                    trigger.Scope = "owner";
                    break;
                case "missing-condition":
                    trigger.Condition = null;
                    break;
                case "disabled-condition":
                    trigger.Condition.Enabled = false;
                    break;
                case "empty-group":
                    trigger.Condition = new TriggerNodeData { Kind = TriggerNodeKind.Condition, Type = "all" };
                    break;
                case "missing-group":
                    trigger.Condition = new TriggerNodeData { Kind = TriggerNodeKind.Condition, GroupReference = "missing" };
                    break;
                case "disabled-action":
                    trigger.Actions = DebugLog("disabled");
                    trigger.Actions.Enabled = false;
                    break;
                case "empty-actions":
                    trigger.Actions = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "seq" };
                    break;
            }
            var context = new TriggerAuthoringValidationContext();
            var result = TriggerAuthoringRuntimeExporter.Build(module, context);
            Assert.That(result.Success, Is.False, result.BuildMessage());
            var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
            Assert.That(prevalidated.Success, Is.False, prevalidated.BuildMessage());
        }

        private static TriggerAuthoringModuleData CreateConditionOnlyModule()
        {
            var module = CreateModule(null);
            var trigger = module.Triggers[0];
            trigger.Scope = "global";
            trigger.EntryMode = TriggerEntryMode.Callable;
            trigger.Event = null;
            trigger.Condition = Compare("arg_gt", 5, 2);
            return module;
        }

        [Test]
        public void Build_ConditionOnlyGlobalCallable_RejectsEmptyExtensionCompilerOutput()
        {
            const string type = "empty_condition";
            var catalog = TriggerTypeDescriptorCatalog.CreateProjectDefaults();
            catalog.Register(new TriggerTypeDescriptor(TriggerNodeKind.Condition, type, "Empty", "Condition/Test", 0, 0));
            catalog.RegisterConditionCompiler(type, new EmptyConditionCompiler());
            var module = CreateConditionOnlyModule();
            module.Triggers[0].Condition = new TriggerNodeData { Kind = TriggerNodeKind.Condition, Type = type };
            var context = new TriggerAuthoringValidationContext { Types = catalog };
            var result = TriggerAuthoringRuntimeExporter.Build(module, context);
            Assert.That(result.Success, Is.False, result.BuildMessage());
            var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
            Assert.That(prevalidated.Success, Is.False, prevalidated.BuildMessage());
            Assert.That(prevalidated.Diagnostics.Exists(diagnostic => diagnostic.Code == "TRG2005"), Is.True);
        }

        private sealed class EmptyConditionCompiler : ITriggerAuthoringConditionCompiler
        {
            public void Compile(TriggerAuthoringConditionCompilerContext context) { }
        }

        [TestCase("valid", null)]
        [TestCase("invalid", "TEST-CONDITION-RANGE")]
        [TestCase("missing", "TRG1212")]
        [TestCase("throw", "TRG1220")]
        public void ConditionArgumentValidation_UsesRegisteredCompilerWithoutEmittingPlan(string mode, string errorCode)
        {
            const string type = "validated_condition";
            var catalog = TriggerTypeDescriptorCatalog.CreateProjectDefaults();
            var compiler = new ValidatedConditionCompiler(mode == "throw");
            catalog.Register(new TriggerTypeDescriptor(TriggerNodeKind.Condition, type, "Validated", "Condition/Test", 0, 0,
                new TriggerParameterDescriptor("amount", TriggerValueType.Number)));
            catalog.RegisterConditionCompiler(type, compiler);
            var module = CreateConditionOnlyModule();
            var condition = new TriggerNodeData { Kind = TriggerNodeKind.Condition, Type = type };
            module.Triggers[0].Condition = condition;
            if (mode != "missing") condition.Arguments.Add(new TriggerArgumentData
            {
                Name = "amount",
                Value = new TriggerValueRefData { Type = TriggerValueType.Number, NumberValue = mode == "invalid" ? -1 : 2 },
            });
            var context = new TriggerAuthoringValidationContext { Types = catalog };
            var diagnostics = TriggerAuthoringValidator.Validate(module, context);
            Assert.That(TriggerAuthoringValidator.HasErrors(diagnostics), Is.EqualTo(errorCode != null), FormatDiagnostics(diagnostics));
            if (errorCode != null) Assert.That(diagnostics.Exists(item => item.Code == errorCode), Is.True, FormatDiagnostics(diagnostics));
            Assert.That(compiler.ValidationCalls, Is.EqualTo(mode == "missing" ? 0 : 1));
            Assert.That(compiler.CompileCalls, Is.Zero);
            var result = TriggerAuthoringRuntimeExporter.Build(module, context);
            Assert.That(result.Success, Is.EqualTo(errorCode == null), result.BuildMessage());
            Assert.That(compiler.CompileCalls, Is.EqualTo(errorCode == null ? 1 : 0));
        }

        private sealed class ValidatedConditionCompiler : ITriggerAuthoringConditionCompiler, ITriggerAuthoringConditionArgumentValidator
        {
            private readonly bool _throwOnValidation;
            internal int ValidationCalls;
            internal int CompileCalls;

            internal ValidatedConditionCompiler(bool throwOnValidation) => _throwOnValidation = throwOnValidation;

            private static bool Read(TriggerAuthoringConditionArgumentContext context)
            {
                if (context.TryGetConstantNumber(out var value, "amount") && value > 0) return true;
                context.ReportError("TEST-CONDITION-RANGE", ".arguments.amount", "Amount must be positive.");
                return false;
            }

            public void ValidateArguments(TriggerAuthoringConditionArgumentContext context)
            {
                ValidationCalls++;
                if (_throwOnValidation) throw new InvalidOperationException("test argument validator failure");
                Read(context);
            }

            public void Compile(TriggerAuthoringConditionCompilerContext context)
            {
                CompileCalls++;
                if (Read(context)) context.EmitConstant(true);
            }
        }

        [Test]
        public void Build_ConditionOnlyGlobalCallableTemplate_ExportsPredicateWithoutActions()
        {
            var asset = ScriptableObject.CreateInstance<TriggerAuthoringTemplateAsset>();
            try
            {
                var module = CreateConditionOnlyModule();
                asset.Template = new TriggerAuthoringTemplateData
                {
                    TemplateId = "template.threshold",
                    TemplateVersion = "1.0.0",
                    Definition = TriggerAuthoringTemplateDefinition.CloneDefinition(module.Triggers[0])
                };
                var trigger = module.Triggers[0];
                trigger.Condition = null;
                trigger.Template = new TriggerTemplateReferenceData { TemplateId = "template.threshold", Version = "1.0.0" };
                var context = new TriggerAuthoringValidationContext
                {
                    Templates = new TriggerTemplateDescriptorCatalog(new[] { asset })
                };
                var diagnostics = TriggerAuthoringTemplateValidator.Validate(asset.Template, context);
                Assert.That(TriggerAuthoringValidator.HasErrors(diagnostics), Is.False, FormatDiagnostics(diagnostics));
                var result = TriggerAuthoringRuntimeExporter.Build(module, context);
                Assert.That(result.Success, Is.True, result.BuildMessage());
                Assert.That(result.Database.Triggers[0].Actions, Is.Empty);
                Assert.That(result.Database.Triggers[0].Predicate.Nodes, Has.Count.EqualTo(1));

                asset.Template.Definition.Condition = null;
                diagnostics = TriggerAuthoringTemplateValidator.Validate(asset.Template, context);
                Assert.That(diagnostics.Exists(diagnostic => diagnostic.Code == "TRG1616"), Is.True);
                Assert.That(TriggerAuthoringRuntimeExporter.Build(module, context).Success, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void PresenceValidator_UsesFlattenedKeysInValidationAndPrevalidatedExport()
        {
            const string actionType = "presence_contract";
            const string message = "second list item is required";
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var catalog = TriggerTypeDescriptorCatalog.CreateProjectDefaults();
            catalog.Register(new TriggerTypeDescriptor(TriggerNodeKind.Action, actionType, "Presence", "Action/Test", 0, 0, true,
                new TriggerParameterDescriptor("envelope", TriggerValueType.Object, false, TriggerValueSourceMask.Constant,
                    TriggerParameterAccess.Read, null, new[] { new TriggerParameterDescriptor("items", TriggerValueType.IntegerList, false) }),
                new TriggerParameterDescriptor("dynamic", TriggerValueType.Number, false))
            {
                RuntimeArgumentPresenceValidator = names =>
                {
                    keys = new HashSet<string>(names, StringComparer.Ordinal);
                    return keys.Contains("envelope_items1") ? null : message;
                }
            });
            var list = new TriggerValueRefData
            {
                Type = TriggerValueType.IntegerList, Source = TriggerValueSource.Constant,
                IntegerListValue = new List<long> { 0, 7 }
            };
            var node = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action, Type = actionType,
                Arguments =
                {
                    Arg("envelope", new TriggerValueRefData
                    {
                        Type = TriggerValueType.Object, Source = TriggerValueSource.Constant,
                        Fields = { Arg("items", list) }
                    }),
                    Arg("dynamic", new TriggerValueRefData { Type = TriggerValueType.Number, Source = TriggerValueSource.Expression, Expression = "1" })
                }
            };
            var module = CreateModule(node);
            var context = new TriggerAuthoringValidationContext { Types = catalog };
            var immediate = TriggerAuthoringValidator.Validate(module, context);
            Assert.That(TriggerAuthoringValidator.HasErrors(immediate), Is.False, FormatDiagnostics(immediate));
            Assert.That(keys, Is.EquivalentTo(new[] { "envelope_items", "envelope_items1", "dynamic" }));
            var exported = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, immediate);
            Assert.That(exported.Success, Is.True, exported.BuildMessage());
            Assert.That(keys, Is.EquivalentTo(new[] { "envelope_items", "envelope_items1", "dynamic" }));

            list.IntegerListValue.RemoveAt(1);
            immediate = TriggerAuthoringValidator.Validate(module, context);
            Assert.That(immediate, Has.Some.Matches<TriggerAuthoringDiagnostic>(item => item.Code == "TRG1215" && item.Message == message));
            var rejected = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
            Assert.That(rejected.Success, Is.False);
            Assert.That(rejected.Diagnostics, Has.Some.Matches<TriggerAuthoringDiagnostic>(item => item.Code == "TRG1215" && item.Message == message));
            Assert.That(keys, Is.EquivalentTo(new[] { "envelope_items", "dynamic" }));

            list.IntegerListValue.Clear();
            TriggerAuthoringValidator.Validate(module, context);
            Assert.That(keys, Is.EquivalentTo(new[] { "dynamic" }));
            rejected = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
            Assert.That(rejected.Success, Is.False);
            Assert.That(keys, Is.EquivalentTo(new[] { "dynamic" }));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void ConstantValidators_UseSeparateFlattenedProjectionsAndIsolateExceptions(bool numericThrows, bool textThrows)
        {
            const string actionType = "numeric_contract";
            var catalog = TriggerTypeDescriptorCatalog.CreateProjectDefaults();
            var constants = new Dictionary<string, double>();
            KeyValuePair<string, ActionArgValue>[] texts = null;
            catalog.Register(new TriggerTypeDescriptor(TriggerNodeKind.Action, actionType, "Numeric", "Action/Test", 0, 0, true,
                new TriggerParameterDescriptor("envelope", TriggerValueType.Object, false, TriggerValueSourceMask.Constant,
                    TriggerParameterAccess.Read, null, new[] { new TriggerParameterDescriptor("items", TriggerValueType.IntegerList, false),
                        new TriggerParameterDescriptor("text", TriggerValueType.String, false) }),
                new TriggerParameterDescriptor("dynamic", TriggerValueType.Number, false),
                new TriggerParameterDescriptor("enabled", TriggerValueType.Boolean, false),
                new TriggerParameterDescriptor("text", TriggerValueType.String, false))
            {
                RuntimeNumericConstantValidator = args =>
                {
                    constants.Clear();
                    foreach (var arg in args) constants.Add(arg.Key, arg.Value.Ref.ConstValue);
                    if (numericThrows) throw new InvalidOperationException("test numeric validation failure");
                    return constants["envelope_items1"] < 0 ? "negative list item" : null;
                },
                RuntimeTextLiteralValidator = args =>
                {
                    texts = args;
                    if (textThrows) throw new InvalidOperationException("test text validation failure");
                    return null;
                }
            });
            var list = new TriggerValueRefData
                { Type = TriggerValueType.IntegerList, Source = TriggerValueSource.Constant, IntegerListValue = new List<long> { 0, 7 } };
            var node = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action, Type = actionType,
                Arguments =
                {
                    Arg("envelope", new TriggerValueRefData { Type = TriggerValueType.Object, Source = TriggerValueSource.Constant,
                        Fields = { Arg("items", list), Arg("text", new TriggerValueRefData { Type = TriggerValueType.String, StringValue = "nested" }) } }),
                    Arg("dynamic", new TriggerValueRefData { Type = TriggerValueType.Number, Source = TriggerValueSource.Expression, Expression = "-1" }),
                    Arg("enabled", new TriggerValueRefData { Type = TriggerValueType.Boolean, Source = TriggerValueSource.Constant, BooleanValue = true }),
                    Arg("text", new TriggerValueRefData { Type = TriggerValueType.String, Source = TriggerValueSource.Constant, StringValue = "test" })
                }
            };
            var module = CreateModule(node);
            var context = new TriggerAuthoringValidationContext { Types = catalog };
            var throws = numericThrows || textThrows;
            var immediate = TriggerAuthoringValidator.Validate(module, context);
            Assert.That(TriggerAuthoringValidator.HasErrors(immediate), Is.EqualTo(throws), FormatDiagnostics(immediate));
            var expected = new Dictionary<string, double>
                { ["envelope_items"] = 0, ["envelope_items1"] = 7, ["enabled"] = 1, ["text"] = RuntimeStableStringId.Get("str:test"),
                    ["envelope_text"] = RuntimeStableStringId.Get("str:nested") };
            var expectedTexts = new[] { ("envelope_text", ActionArgKind.StringValue, "nested"), ("text", ActionArgKind.StringValue, "test") };
            Assert.That(constants, Is.EquivalentTo(expected));
            if (!numericThrows) Assert.That(texts.Select(item => (item.Key, item.Value.Kind, item.Value.StringValue)), Is.EquivalentTo(expectedTexts));
            texts = null;
            var exported = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
            Assert.That(exported.Success, Is.EqualTo(!throws), exported.BuildMessage());
            Assert.That(constants, Is.EquivalentTo(expected));
            if (!numericThrows) Assert.That(texts.Select(item => (item.Key, item.Value.Kind, item.Value.StringValue)), Is.EquivalentTo(expectedTexts));
            if (textThrows)
            {
                foreach (var diagnostics in new[] { immediate, exported.Diagnostics })
                    Assert.That(diagnostics.Single(item => item.Code == "TRG1221").Message, Does.Contain("test text validation failure"));
            }
            list.IntegerListValue[1] = -1;
            var code = numericThrows ? "TRG1221" : "TRG1216";
            Assert.That(TriggerAuthoringValidator.Validate(module, context), Has.Some.Matches<TriggerAuthoringDiagnostic>(item => item.Code == code));
            var rejected = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
            Assert.That(rejected.Success, Is.False, rejected.BuildMessage());
            Assert.That(rejected.Diagnostics, Has.Some.Matches<TriggerAuthoringDiagnostic>(item => item.Code == code));
        }

        [Test]
        public void BuildPrevalidated_ReusesSuppliedDiagnosticsWithoutWeakeningDefaultBuild()
        {
            var module = CreateModule(DebugLog("prevalidated"));
            var context = new TriggerAuthoringValidationContext
            {
                Types = TriggerTypeDescriptorCatalog.CreateProjectDefaults()
            };
            var diagnostics = TriggerAuthoringValidator.Validate(module, context);

            var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(
                module,
                context,
                diagnostics);
            var regular = TriggerAuthoringRuntimeExporter.Build(module, context);
            var rejected = TriggerAuthoringRuntimeExporter.BuildPrevalidated(
                module,
                context,
                new[]
                {
                    new TriggerAuthoringDiagnostic(
                        "TRG_TEST_PREVALIDATED",
                        TriggerAuthoringDiagnosticSeverity.Error,
                        "module",
                        "Synthetic prevalidated error")
                });

            Assert.That(prevalidated.Success, Is.True, prevalidated.BuildMessage());
            Assert.That(TriggerAuthoringRuntimeExporter.Serialize(prevalidated.Database),
                Is.EqualTo(TriggerAuthoringRuntimeExporter.Serialize(regular.Database)));
            Assert.That(rejected.Success, Is.False);
            Assert.That(rejected.Database, Is.Null);
            Assert.That(rejected.Diagnostics.Exists(item => item.Code == "TRG_TEST_PREVALIDATED"), Is.True);
        }

        [Test]
        public void Build_DebugLog_ProducesLoadableGoldenRuntimeJson()
        {
            var module = CreateModule(DebugLog("cast"));

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            Assert.That(result.ExportedTriggerCount, Is.EqualTo(1));
            var json = TriggerAuthoringRuntimeExporter.Serialize(result.Database);
            var stringId = RuntimeStableStringId.Get("str:cast");
            var expected = "{\n" +
                           "  \"FormatVersion\": 1,\n" +
                           "  \"Triggers\": [\n" +
                           "    {\n" +
                           "      \"TriggerId\": 1001,\n" +
                           "      \"EventName\": \"skill.cast\",\n" +
                           $"      \"EventId\": {RuntimeStableStringId.Get("event:skill.cast")},\n" +
                           "      \"AllowExternal\": false,\n" +
                           "      \"Phase\": 0,\n" +
                           "      \"Priority\": 0,\n" +
                           "      \"Scope\": 1,\n" +
                           "      \"Predicate\": {\n" +
                           "        \"Kind\": \"none\"\n" +
                           "      },\n" +
                           "      \"Actions\": [\n" +
                           "        {\n" +
                           $"          \"ActionId\": {RuntimeStableStringId.Get("action:debug_log")},\n" +
                           "          \"Arity\": 1,\n" +
                           "          \"Args\": {\n" +
                           "            \"message\": {\n" +
                           "              \"Kind\": \"Const\",\n" +
                           $"              \"ConstValue\": {stringId}.0,\n" +
                           "              \"BoardId\": 0,\n" +
                           "              \"KeyId\": 0,\n" +
                           "              \"FieldId\": 0,\n" +
                           "              \"HasScale\": false,\n" +
                           "              \"Scale\": 1.0\n" +
                           "            }\n" +
                           "          }\n" +
                           "        }\n" +
                           "      ]\n" +
                           "    }\n" +
                           "  ],\n" +
                           "  \"Strings\": {\n" +
                           $"    \"{stringId}\": \"cast\"\n" +
                           "  }\n" +
                           "}\n";
            Assert.That(NormalizeLineEndings(json), Is.EqualTo(expected));

            var database = new TriggerPlanJsonDatabase();
            Assert.DoesNotThrow(() => database.LoadFromJson(json, "authoring-test"));
            Assert.That(database.Records.Count, Is.EqualTo(1));
        }

        [Test]
        public void Build_CompilesPostfixConditionsAndNestedActionGroups()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                GroupReference = "outer"
            });
            module.ActionGroups.Add(new TriggerNodeGroupData { Id = "log", Root = DebugLog("group") });
            module.ActionGroups.Add(new TriggerNodeGroupData
            {
                Id = "outer",
                Root = new TriggerNodeData
                {
                    Kind = TriggerNodeKind.Action,
                    Type = "seq",
                    Children =
                    {
                        new TriggerNodeData { Kind = TriggerNodeKind.Action, GroupReference = "log" },
                        DebugLog("tail")
                    }
                }
            });
            module.Triggers[0].Condition = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                Type = "all",
                Children =
                {
                    Compare("arg_gt", 5, 2),
                    new TriggerNodeData
                    {
                        Kind = TriggerNodeKind.Condition,
                        Type = "not",
                        Children = { new TriggerNodeData { Kind = TriggerNodeKind.Condition, Type = "always_false" } }
                    }
                }
            };

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var trigger = result.Database.Triggers[0];
            Assert.That(trigger.Actions.Count, Is.EqualTo(2));
            CollectionAssert.AreEqual(
                new[] { "CompareNumeric", "Const", "Not", "And" },
                trigger.Predicate.Nodes.ConvertAll(node => node.Kind));
        }

        [Test]
        public void Build_SkipsDisabledNodesAndKeepsSourceJsonState()
        {
            var disabledAction = DebugLog("ignored");
            disabledAction.Enabled = false;
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "seq",
                Children =
                {
                    disabledAction,
                    DebugLog("kept")
                }
            });
            module.Triggers[0].Condition = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                Type = "all",
                Children =
                {
                    Compare("arg_gt", 5, 2),
                    new TriggerNodeData
                    {
                        Enabled = false,
                        Kind = TriggerNodeKind.Condition,
                        Type = "missing_condition_type"
                    }
                }
            };

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var trigger = result.Database.Triggers[0];
            Assert.That(trigger.Actions.Count, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { "CompareNumeric" }, trigger.Predicate.Nodes.ConvertAll(node => node.Kind));
            var sourceJson = new TriggerSourceModuleJsonCodec().Serialize(new TriggerAuthoringSourceDocument
            {
                Module = module
            });
            StringAssert.Contains("\"enabled\": false", sourceJson);
            StringAssert.DoesNotContain("ignored", TriggerAuthoringRuntimeExporter.Serialize(result.Database));
        }

        [Test]
        public void EventCatalogAssemblyScanner_ReadsAttributePayloadFields()
        {
            var scan = TriggerEventCatalogAssemblyScanner.ScanLoadedAssemblies();

            var definition = scan.Events.Find(item => item.Id == "scanner.test" &&
                                                      item.MatchMode == TriggerEventMatchMode.Exact);
            Assert.That(definition, Is.Not.Null);
            Assert.That(definition.PayloadType, Is.EqualTo(typeof(ScannerPayload).FullName));
            Assert.That(definition.PayloadFields.Exists(field =>
                field.Path == "actor_id" && field.Type == TriggerValueType.Integer), Is.True);
            Assert.That(definition.PayloadFields.Exists(field =>
                field.Path == "damage_value" && field.Type == TriggerValueType.Number), Is.True);
            Assert.That(definition.PayloadFields.Exists(field =>
                field.Path == "critical" && field.Type == TriggerValueType.Boolean), Is.True);
            Assert.That(definition.PayloadFields.Exists(field =>
                field.Path == "context" && field.Type == TriggerValueType.Object), Is.True);
            Assert.That(definition.PayloadFields.Exists(field =>
                field.Path == "context.stack_count" && field.Type == TriggerValueType.Integer), Is.True);
        }

        [Test]
        public void Validator_AcceptsCompositeObjectArgumentsAndJsonRoundTrips()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "emit_payload",
                Arguments =
                {
                    Arg("payload", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Object,
                        Fields =
                        {
                            Arg("amount", new TriggerValueRefData
                            {
                                Source = TriggerValueSource.Constant,
                                Type = TriggerValueType.Number,
                                NumberValue = 12.5d
                            }),
                            Arg("source", Ref(TriggerValueSource.Payload, TriggerValueType.Integer, "source_actor_id")),
                            Arg("nested", new TriggerValueRefData
                            {
                                Source = TriggerValueSource.Constant,
                                Type = TriggerValueType.Object,
                                Fields =
                                {
                                    Arg("flag", new TriggerValueRefData
                                    {
                                        Source = TriggerValueSource.Constant,
                                        Type = TriggerValueType.Boolean,
                                        BooleanValue = true
                                    })
                                }
                            })
                        }
                    })
                }
            });

            var diagnostics = TriggerAuthoringValidator.Validate(module, CreateCompositeValidationContext());
            var codec = new TriggerSourceModuleJsonCodec();
            var json = codec.Serialize(new TriggerAuthoringSourceDocument { Module = module });
            var roundTripped = codec.Deserialize(json);

            Assert.That(TriggerAuthoringValidator.HasErrors(diagnostics), Is.False, FormatDiagnostics(diagnostics));
            StringAssert.Contains("\"type\": \"Object\"", json);
            Assert.That(roundTripped.Module.Triggers[0].Actions.Arguments[0].Value.Fields.Count, Is.EqualTo(3));
            Assert.That(roundTripped.Module.Triggers[0].Actions.Arguments[0].Value.Fields[2].Value.Fields[0].Name, Is.EqualTo("flag"));
        }

        [Test]
        public void Validator_RejectsDuplicateCompositeObjectFields()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "emit_payload",
                Arguments =
                {
                    Arg("payload", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Object,
                        Fields =
                        {
                            Arg("amount", ConstInt(1)),
                            Arg("amount", ConstInt(2))
                        }
                    })
                }
            });

            var diagnostics = TriggerAuthoringValidator.Validate(module, CreateCompositeValidationContext());

            Assert.That(diagnostics.Exists(item => item.Code == "TRG1321"), Is.True, FormatDiagnostics(diagnostics));
        }

        [Test]
        public void Validator_RejectsMissingCompositeObjectSchemaFields()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "emit_payload",
                Arguments =
                {
                    Arg("payload", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Object
                    })
                }
            });

            var diagnostics = TriggerAuthoringValidator.Validate(module, CreateCompositeValidationContext());

            Assert.That(diagnostics.Exists(item => item.Code == "TRG1322"), Is.True, FormatDiagnostics(diagnostics));
        }

        [Test]
        public void Validator_RejectsCompositeObjectFieldTypeMismatch()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "emit_payload",
                Arguments =
                {
                    Arg("payload", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Object,
                        Fields =
                        {
                            Arg("amount", new TriggerValueRefData
                            {
                                Source = TriggerValueSource.Constant,
                                Type = TriggerValueType.String,
                                StringValue = "bad"
                            })
                        }
                    })
                }
            });

            var diagnostics = TriggerAuthoringValidator.Validate(module, CreateCompositeValidationContext());

            Assert.That(diagnostics.Exists(item =>
                item.Code == "TRG1301" &&
                item.Path == "module.triggers[0].actions.arguments.payload.fields[0].value.type"), Is.True, FormatDiagnostics(diagnostics));
        }

        [Test]
        public void ValueRefEditor_CreatesDefaultCompositeObjectFieldsFromDescriptor()
        {
            var parameter = CreatePayloadParameterDescriptor();

            var value = TriggerAuthoringValueRefEditor.CreateDefaultValue(parameter);

            Assert.That(value.Type, Is.EqualTo(TriggerValueType.Object));
            Assert.That(value.Fields.Count, Is.EqualTo(1));
            Assert.That(value.Fields[0].Name, Is.EqualTo("amount"));
            Assert.That(value.Fields[0].Value.Type, Is.EqualTo(TriggerValueType.Number));
        }

        [TestCase(TriggerValueType.Integer, 10d)]
        [TestCase(TriggerValueType.Number, 1.25d)]
        [TestCase(TriggerValueType.Boolean, 1d)]
        public void ValueRefEditor_CreatesIndependentScalarDefaultsFromDescriptor(TriggerValueType type, double initial)
        {
            var parameter = new TriggerParameterDescriptor("optional", type, false) { NumericCreationDefault = initial };
            var projected = parameter.WithName("alias").WithSourceRestriction(TriggerValueSourceMask.Constant, ("TEST", "constant only"));
            var value = TriggerAuthoringValueRefEditor.CreateDefaultValue(projected);
            var second = TriggerAuthoringValueRefEditor.CreateDefaultValue(projected);
            Assert.That(value, Is.Not.SameAs(second));
            Assert.That(value.Source, Is.EqualTo(TriggerValueSource.Constant));
            Assert.That(value.Type, Is.EqualTo(type));
            Assert.That(type switch
            {
                TriggerValueType.Integer => (double)value.IntegerValue,
                TriggerValueType.Boolean => value.BooleanValue ? 1d : 0d,
                _ => value.NumberValue
            }, Is.EqualTo(initial));
        }

        [Test]
        public void ValueRefEditor_DoesNotSeedOutputOrNonConstantParameter()
        {
            var output = new TriggerParameterDescriptor("out", TriggerValueType.Integer, false,
                TriggerValueSourceMask.All, TriggerParameterAccess.Output) { NumericCreationDefault = 10d };
            var reference = new TriggerParameterDescriptor("ref", TriggerValueType.Number, false,
                TriggerValueSourceMask.Payload) { NumericCreationDefault = 2d };
            Assert.That(TriggerAuthoringValueRefEditor.CreateDefaultValue(output).IntegerValue, Is.Zero);
            Assert.That(TriggerAuthoringValueRefEditor.CreateDefaultValue(reference).NumberValue, Is.Zero);
        }

        [Test]
        public void ArgumentPathResolver_ResolvesNestedObjectAliasesAndReportsUnsupportedContainer()
        {
            var node = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                Type = "test_nested_condition",
                Arguments =
                {
                    Arg("options", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Object,
                        Fields =
                        {
                            Arg("check_stack", new TriggerValueRefData
                            {
                                Source = TriggerValueSource.Constant,
                                Type = TriggerValueType.Boolean,
                                BooleanValue = true
                            })
                        }
                    }),
                    Arg("target", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Payload,
                        Type = TriggerValueType.Object,
                        Path = "target",
                        Fields = { Arg("mode", ConstInt(1)) }
                    })
                }
            };

            var match = TriggerAuthoringArgumentPathResolver.FindValue(node, "check_stack", "options.check_stack");
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            var rejected = TriggerAuthoringArgumentPathResolver.FindValue(
                diagnostics,
                node,
                "module.triggers[0].condition",
                true,
                "TRG2080",
                "Object fields require a constant container.",
                "target.mode",
                "target.target_mode");

            Assert.That(match, Is.Not.Null);
            Assert.That(match.Alias, Is.EqualTo("options.check_stack"));
            Assert.That(match.PathSuffix, Is.EqualTo(".arguments.options.fields.check_stack"));
            Assert.That(match.Value.BooleanValue, Is.True);
            Assert.That(rejected, Is.Null);
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0].Path, Is.EqualTo("module.triggers[0].condition.arguments.target.source"));
        }

        [Test]
        public void ValueRefEditor_CollectsReadableVarnumberOptionsAcrossSources()
        {
            var module = CreateModule(DebugLog("value"));
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "module.damage_bonus",
                Type = TriggerValueType.Number,
                DefaultValue = new TriggerValueRefData { Source = TriggerValueSource.Constant, Type = TriggerValueType.Number }
            });
            module.Triggers[0].Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "trigger.stack_count",
                Type = TriggerValueType.Integer,
                DefaultValue = ConstInt(0)
            });
            var context = new TriggerAuthoringValueRefEditorContext
            {
                Module = module,
                Trigger = module.Triggers[0],
                Events = new TriggerEventDescriptorCatalog(new[]
                {
                    new TriggerEventDefinitionData
                    {
                        Id = "skill.cast",
                        PayloadFields =
                        {
                            new TriggerPayloadFieldData
                            {
                                Path = "damage",
                                Type = TriggerValueType.Number,
                                DisplayName = "Damage"
                            }
                        }
                    }
                }),
                GlobalBlackboard = new TriggerGlobalBlackboardDescriptorCatalog(new[]
                {
                    new TriggerGlobalBlackboardKeyData
                    {
                        Key = "global.combo",
                        Domain = "combat",
                        Type = TriggerValueType.Integer
                    }
                }),
                TemplateParameters = new[]
                {
                    new TriggerAuthoringTemplateParameterData
                    {
                        Name = "scale",
                        Type = TriggerValueType.Number
                    }
                }
            };

            var options = TriggerAuthoringValueRefEditor.CollectReadableNumberPathOptions(context);

            Assert.That(options.Exists(item => item.Source == TriggerValueSource.Payload &&
                                               item.Path == "damage"), Is.True);
            Assert.That(options.Exists(item => item.Source == TriggerValueSource.Context &&
                                               item.Path == "delta_time"), Is.True);
            Assert.That(options.Exists(item => item.Source == TriggerValueSource.LocalBlackboard &&
                                               item.Path == "trigger:trigger.stack_count"), Is.True);
            Assert.That(options.Exists(item => item.Source == TriggerValueSource.LocalBlackboard &&
                                               item.Path == "module:module.damage_bonus"), Is.True);
            Assert.That(options.Exists(item => item.Source == TriggerValueSource.GlobalBlackboard &&
                                               item.Path == "global.combo"), Is.True);
            Assert.That(options.Exists(item => item.Source == TriggerValueSource.TemplateParameter &&
                                               item.Path == "scale"), Is.True);
        }

        [Test]
        public void Build_CompilesRuntimeValueReferencesAndIndexedIntegerLists()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "add_buff",
                Arguments =
                {
                    Arg("buff_ids", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.IntegerList,
                        IntegerListValue = new List<long> { 11, 22 }
                    }),
                    Arg("target_actor_id", Ref(TriggerValueSource.Payload, TriggerValueType.Integer, "target_actor_id")),
                    Arg("target_query_id", Ref(TriggerValueSource.Context, TriggerValueType.Integer, "query.id")),
                    Arg("target_filter_param", Ref(TriggerValueSource.Context, TriggerValueType.Integer, "filter.param")),
                    Arg("target_radius", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Expression,
                        Type = TriggerValueType.Number,
                        Expression = "payload.radius * 2"
                    })
                }
            });
            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var action = result.Database.Triggers[0].Actions[0];
            var args = action.Args;
            Assert.That(action.Arity, Is.EqualTo(2));
            Assert.That(args["buff_ids"].ConstValue, Is.EqualTo(11));
            Assert.That(args["buff_ids1"].ConstValue, Is.EqualTo(22));
            Assert.That(args["target_actor_id"].Kind, Is.EqualTo("PayloadField"));
            Assert.That(args["target_query_id"].Kind, Is.EqualTo("Var"));
            Assert.That(args["target_filter_param"].Kind, Is.EqualTo("Var"));
            Assert.That(args["target_radius"].Kind, Is.EqualTo("Expr"));
        }

        [Test]
        public void Build_FlattensCompositeObjectActionArgumentsIntoNamedArgs()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "add_buff",
                Arguments =
                {
                    Arg("buff_ids", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.IntegerList,
                        IntegerListValue = new List<long> { 11 }
                    }),
                    Arg("target", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Object,
                        Fields =
                        {
                            Arg("actor_id", Ref(TriggerValueSource.Payload, TriggerValueType.Integer, "target_actor_id")),
                            Arg("radius", new TriggerValueRefData
                            {
                                Source = TriggerValueSource.Expression,
                                Type = TriggerValueType.Number,
                                Expression = "payload.radius * 2"
                            }),
                            Arg("self", new TriggerValueRefData
                            {
                                Source = TriggerValueSource.Constant,
                                Type = TriggerValueType.Boolean,
                                BooleanValue = true
                            })
                        }
                    })
                }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var args = result.Database.Triggers[0].Actions[0].Args;
            Assert.That(args["buff_ids"].ConstValue, Is.EqualTo(11));
            Assert.That(args["target_actor_id"].Kind, Is.EqualTo("PayloadField"));
            Assert.That(args["target_radius"].Kind, Is.EqualTo("Expr"));
            Assert.That(args["target_self"].ConstValue, Is.EqualTo(1d));
        }

        [Test]
        public void Build_RejectsCompositeObjectActionArgumentNameCollision()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "add_buff",
                Arguments =
                {
                    Arg("buff_ids", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.IntegerList,
                        IntegerListValue = new List<long> { 11 }
                    }),
                    Arg("target", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Object,
                        Fields =
                        {
                            Arg("actor_id", ConstInt(1))
                        }
                    }),
                    Arg("target_actor_id", ConstInt(2))
                }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG2081"), Is.True, result.BuildMessage());
        }

        [TestCase("has_buff")]
        [TestCase("health_percent")]
        [TestCase("owner_matches_payload_source")]
        [TestCase("owner_matches_payload_target")]
        [TestCase("target_is_flying_projectile")]
        public void Build_RejectsMobaConditionWithoutProjectExtension(string type)
        {
            Assert.That(TriggerTypeDescriptorCatalog.CreateProjectDefaults().TryGet(TriggerNodeKind.Condition, type, out _), Is.False);
            Assert.That(TriggerTypeDescriptorCatalog.CreateForProject(null).TryGet(TriggerNodeKind.Condition, type, out _), Is.False);

            var module = CreateModule(DebugLog("condition"));
            module.Triggers[0].Condition = new TriggerNodeData { Kind = TriggerNodeKind.Condition, Type = type };
            const string path = "module.triggers[0].condition.type";

            var validated = TriggerAuthoringRuntimeExporter.Build(module);
            Assert.That(validated.Success, Is.False);
            Assert.That(validated.Diagnostics.Exists(item => item.Code == "TRG1203" && item.Path == path), Is.True,
                validated.BuildMessage());

            var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, null, Array.Empty<TriggerAuthoringDiagnostic>());
            Assert.That(prevalidated.Success, Is.False);
            Assert.That(prevalidated.Diagnostics.Exists(item => item.Code == "TRG2020" && item.Path == path), Is.True,
                prevalidated.BuildMessage());
        }

        [Test]
        public void Build_CompilesModuleAndTriggerLocalBlackboardsForOwnerScope()
        {
            var module = CreateModule(DebugLog("local"));
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "module.count",
                Type = TriggerValueType.Integer,
                DefaultValue = ConstInt(2)
            });
            module.Triggers[0].Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "trigger.count",
                Type = TriggerValueType.Integer,
                DefaultValue = ConstInt(5)
            });
            module.Triggers[0].Condition = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                Type = "all",
                Children =
                {
                    new TriggerNodeData
                    {
                        Kind = TriggerNodeKind.Condition,
                        Type = "arg_eq",
                        Arguments =
                        {
                            Arg("left", Ref(TriggerValueSource.LocalBlackboard, TriggerValueType.Integer, "module.count")),
                            Arg("right", ConstInt(2))
                        }
                    },
                    new TriggerNodeData
                    {
                        Kind = TriggerNodeKind.Condition,
                        Type = "arg_eq",
                        Arguments =
                        {
                            Arg("left", Ref(TriggerValueSource.LocalBlackboard, TriggerValueType.Integer, "trigger.count")),
                            Arg("right", ConstInt(5))
                        }
                    }
                }
            };

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var nodes = result.Database.Triggers[0].Predicate.Nodes;
            Assert.That(nodes[0].Left.BoardId, Is.EqualTo(BlackboardIdMapper.BoardId("local.module:skill.fireball")));
            Assert.That(nodes[1].Left.BoardId, Is.EqualTo(BlackboardIdMapper.BoardId("local.trigger:skill.fireball:1001")));
            Assert.That(result.Database.Blackboards, Has.Count.EqualTo(2));
            Assert.That(result.Database.Blackboards.TrueForAll(board => board.Scope == BlackboardInitializationScopes.Owner), Is.True);
        }

        [Test]
        public void Build_CompilesExplicitLocalBlackboardScopeWhenKeysOverlap()
        {
            var module = CreateModule(DebugLog("local"));
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "count",
                Type = TriggerValueType.Integer,
                DefaultValue = ConstInt(2)
            });
            module.Triggers[0].Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "count",
                Type = TriggerValueType.Integer,
                DefaultValue = ConstInt(5)
            });
            module.Triggers[0].Condition = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                Type = "all",
                Children =
                {
                    new TriggerNodeData
                    {
                        Kind = TriggerNodeKind.Condition,
                        Type = "arg_eq",
                        Arguments =
                        {
                            Arg("left", Ref(TriggerValueSource.LocalBlackboard, TriggerValueType.Integer, "module:count")),
                            Arg("right", ConstInt(2))
                        }
                    },
                    new TriggerNodeData
                    {
                        Kind = TriggerNodeKind.Condition,
                        Type = "arg_eq",
                        Arguments =
                        {
                            Arg("left", Ref(TriggerValueSource.LocalBlackboard, TriggerValueType.Integer, "trigger:count")),
                            Arg("right", ConstInt(5))
                        }
                    }
                }
            };

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var nodes = result.Database.Triggers[0].Predicate.Nodes;
            Assert.That(nodes[0].Left.BoardId, Is.EqualTo(BlackboardIdMapper.BoardId("local.module:skill.fireball")));
            Assert.That(nodes[1].Left.BoardId, Is.EqualTo(BlackboardIdMapper.BoardId("local.trigger:skill.fireball:1001")));
            Assert.That(nodes[0].Left.KeyId, Is.EqualTo(BlackboardIdMapper.KeyId("count")));
            Assert.That(nodes[1].Left.KeyId, Is.EqualTo(BlackboardIdMapper.KeyId("count")));
        }

        [Test]
        public void Build_RejectsLocalBlackboardForGlobalTrigger()
        {
            var module = CreateModule(DebugLog("blocked"));
            module.Triggers[0].Scope = "global";
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "query.id",
                Type = TriggerValueType.Integer,
                DefaultValue = ConstInt(0)
            });
            module.Triggers[0].Condition = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                Type = "arg_eq",
                Arguments =
                {
                    Arg("left", Ref(TriggerValueSource.LocalBlackboard, TriggerValueType.Integer, "query.id")),
                    Arg("right", ConstInt(1))
                }
            };

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Database, Is.Null);
            Assert.That(result.Diagnostics.Exists(d => d.Code == "TRG2057"), Is.True, result.BuildMessage());
        }

        [Test]
        public void Build_CompilesAndInitializesGlobalBlackboard()
        {
            var module = CreateModule(DebugLog("blocked"));
            module.Triggers[0].Condition = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                Type = "arg_eq",
                Arguments =
                {
                    Arg("left", Ref(TriggerValueSource.GlobalBlackboard, TriggerValueType.Integer, "skill.hitCount")),
                    Arg("right", ConstInt(1))
                }
            };

            var globalKey = new TriggerGlobalBlackboardKeyData
            {
                Key = "skill.hitCount",
                Domain = "skill",
                Type = TriggerValueType.Integer,
                DefaultValue = new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.Integer,
                    IntegerValue = 3
                }
            };
            var context = new TriggerAuthoringValidationContext
            {
                Types = TriggerTypeDescriptorCatalog.CreateProjectDefaults(),
                GlobalBlackboard = new TriggerGlobalBlackboardDescriptorCatalog(new[] { globalKey })
            };

            var result = TriggerAuthoringRuntimeExporter.Build(module, context);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var value = result.Database.Triggers[0].Predicate.Nodes[0].Left;
            Assert.That(value.Kind, Is.EqualTo("Blackboard"));
            Assert.That(value.BoardId, Is.EqualTo(BlackboardIdMapper.BoardId("skill")));
            Assert.That(value.KeyId, Is.EqualTo(BlackboardIdMapper.KeyId("skill.hitCount")));
            Assert.That(result.Database.Blackboards, Has.Count.EqualTo(1));

            var database = new TriggerPlanJsonDatabase();
            database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(result.Database), "global-blackboard-test");
            var resolver = new DictionaryBlackboardResolver();
            database.InitializeBlackboards(resolver);
            Assert.That(resolver.TryResolve(value.BoardId, out var board), Is.True);
            Assert.That(board.TryGetInt(value.KeyId, out var initialValue), Is.True);
            Assert.That(initialValue, Is.EqualTo(3));
        }

        [Test]
        public void Build_ExpandsTemplateTreeAndAppliesInstanceBinding()
        {
            var templateAsset = ScriptableObject.CreateInstance<TriggerAuthoringTemplateAsset>();
            try
            {
                templateAsset.Template = new TriggerAuthoringTemplateData
                {
                    TemplateId = "template.log",
                    TemplateVersion = "1.0.0",
                    Parameters =
                    {
                        new TriggerAuthoringTemplateParameterData
                        {
                            Name = "message",
                            LocalVariableKey = "message",
                            Type = TriggerValueType.String,
                            Required = true,
                            HasDefault = true,
                            AllowedSources = TriggerTemplateValueSourceMask.Constant,
                            DefaultValue = new TriggerValueRefData
                            {
                                Source = TriggerValueSource.Constant,
                                Type = TriggerValueType.String,
                                StringValue = "default"
                            }
                        }
                    },
                    Definition = new TriggerDefinitionData
                    {
                        Event = "skill.cast",
                        Priority = 27,
                        Scope = "owner",
                        Actions = new TriggerNodeData
                        {
                            Kind = TriggerNodeKind.Action,
                            Type = "debug_log",
                            Arguments =
                            {
                                Arg("message", new TriggerValueRefData
                                {
                                    Source = TriggerValueSource.LocalBlackboard,
                                    Type = TriggerValueType.String,
                                    Path = "trigger:message"
                                })
                            }
                        }
                    }
                };
                var module = CreateModule(null);
                module.Triggers[0].Template = new TriggerTemplateReferenceData
                {
                    TemplateId = "template.log",
                    Version = "1.0.0",
                    Bindings =
                    {
                        Arg("message", new TriggerValueRefData
                        {
                            Source = TriggerValueSource.Constant,
                            Type = TriggerValueType.String,
                            StringValue = "override"
                        })
                    }
                };
                var context = new TriggerAuthoringValidationContext
                {
                    Types = TriggerTypeDescriptorCatalog.CreateProjectDefaults(),
                    Templates = new TriggerTemplateDescriptorCatalog(new[] { templateAsset })
                };

                Assert.That(context.Types.TryGet(TriggerNodeKind.Action, "debug_log", out var descriptor), Is.True);
                var literalChecks = 0;
                descriptor.RuntimeTextLiteralValidator = args =>
                {
                    literalChecks++;
                    return args.Length != 0 ? "template bindings must not be exposed as action literals" : null;
                };
                var result = TriggerAuthoringRuntimeExporter.Build(module, context);

                Assert.That(result.Success, Is.True, result.BuildMessage());
                Assert.That(literalChecks, Is.GreaterThan(0));
                var trigger = result.Database.Triggers[0];
                Assert.That(trigger.Priority, Is.EqualTo(27));
                Assert.That(trigger.Actions.Count, Is.EqualTo(1));
                Assert.That(trigger.Actions[0].Args["message"].Kind, Is.EqualTo("TemplateParam"));
                Assert.That(trigger.Template.TemplateId, Is.EqualTo("template.log"));
                var overrideId = RuntimeStableStringId.Get("str:override");
                Assert.That(trigger.Template.Bindings["message"].ConstValue, Is.EqualTo(overrideId));
                Assert.That(result.Database.Strings[overrideId], Is.EqualTo("override"));
                Assert.That(result.Database.Strings.ContainsValue("default"), Is.False);

                var json = TriggerAuthoringRuntimeExporter.Serialize(result.Database);
                var database = new TriggerPlanJsonDatabase();
                Assert.DoesNotThrow(() => database.LoadFromJson(json, "template-authoring-test"));
                Assert.That(database.Records.Count, Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(templateAsset);
            }
        }

        [Test]
        public void Build_SkipsDisabledTriggersAndIsDeterministic()
        {
            var module = CreateModule(DebugLog("enabled"));
            module.Triggers.Add(new TriggerDefinitionData
            {
                Id = 1002,
                Enabled = false,
                Event = "skill.cast",
                Actions = DebugLog("disabled")
            });

            var first = TriggerAuthoringRuntimeExporter.Build(module);
            var second = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(first.Success, Is.True, first.BuildMessage());
            Assert.That(first.ExportedTriggerCount, Is.EqualTo(1));
            Assert.That(first.SkippedDisabledCount, Is.EqualTo(1));
            Assert.That(TriggerAuthoringRuntimeExporter.Serialize(first.Database),
                Is.EqualTo(TriggerAuthoringRuntimeExporter.Serialize(second.Database)));
        }

        [Test]
        public void Build_RejectsUnsupportedRuntimeFieldsWithoutPartialOutput()
        {
            var module = CreateModule(DebugLog("blocked"));
            module.Triggers[0].Schedule.Mode = "periodic";
            module.Triggers[0].Schedule.IntervalMilliseconds = 100;

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Database, Is.Null);
            Assert.That(result.Diagnostics.Exists(d => d.Code == "TRG2011"), Is.True, result.BuildMessage());
        }

        [Test]
        public void Build_RejectsUnsupportedValueKindWithoutPartialOutput()
        {
            var module = CreateModule(DebugLog("blocked"));
            module.Triggers[0].Condition = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                Type = "arg_eq",
                Arguments =
                {
                    Arg("left", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Vector3,
                        Vector3Value = new TriggerVector3Data { X = 1, Y = 2, Z = 3 }
                    }),
                    Arg("right", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Vector3,
                        Vector3Value = new TriggerVector3Data { X = 1, Y = 2, Z = 3 }
                    })
                }
            };

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Database, Is.Null);
            Assert.That(result.Diagnostics.Exists(d => d.Code == "TRG2051"), Is.True, result.BuildMessage());
        }

        [Test]
        public void Build_CompilesNumericBlackboardWritesAsTargets()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "seq",
                Children =
                {
                    NumericWrite("set_num_var", 4),
                    NumericWrite("add_num_var", 2)
                }
            });
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "damageBoost",
                Type = TriggerValueType.Number,
                DefaultValue = new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.Number,
                    NumberValue = 1
                }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            Assert.That(result.Database.Triggers[0].Actions, Has.Count.EqualTo(2));
            foreach (var action in result.Database.Triggers[0].Actions)
            {
                var target = action.Args["target"];
                Assert.That(target.Kind, Is.EqualTo("BlackboardTarget"));
                Assert.That(target.BoardId, Is.EqualTo(BlackboardIdMapper.BoardId("local.module:skill.fireball")));
                Assert.That(target.KeyId, Is.EqualTo(BlackboardIdMapper.KeyId("damageBoost")));
                Assert.That(target.KeyType, Is.EqualTo(BlackboardKeyType.Double));
                Assert.That(target.Scope, Is.EqualTo(BlackboardInitializationScopes.Owner));
            }

            var json = TriggerAuthoringRuntimeExporter.Serialize(result.Database);
            var database = new TriggerPlanJsonDatabase();
            Assert.DoesNotThrow(() => database.LoadFromJson(json, "numeric-blackboard-write"));
            var targetArg = database.Records[0].Plan.Actions[0].Args["target"];
            Assert.That(targetArg.Kind, Is.EqualTo(ActionArgKind.BlackboardTarget));
            Assert.That(targetArg.BlackboardTarget.KeyType, Is.EqualTo(BlackboardKeyType.Double));
        }

        [Test]
        public void Build_RejectsReadOnlyNumericBlackboardWrite()
        {
            var module = CreateModule(NumericWrite("set_num_var", 4));
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "damageBoost",
                Type = TriggerValueType.Number,
                ReadOnly = true,
                DefaultValue = new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.Number,
                    NumberValue = 1
                }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG1314"), Is.True, result.BuildMessage());
        }

        [Test]
        public void Build_RewritesBlackboardReferencesInsideNumericExpressions()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "set_num_var",
                Arguments =
                {
                    Arg("target", Ref(TriggerValueSource.LocalBlackboard, TriggerValueType.Number, "result")),
                    Arg("value", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Expression,
                        Type = TriggerValueType.Number,
                        Expression = "module.baseDamage + payload.damage"
                    })
                }
            });
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "baseDamage",
                Type = TriggerValueType.Number,
                DefaultValue = new TriggerValueRefData
                    { Source = TriggerValueSource.Constant, Type = TriggerValueType.Number, NumberValue = 4 }
            });
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "result",
                Type = TriggerValueType.Number,
                DefaultValue = new TriggerValueRefData
                    { Source = TriggerValueSource.Constant, Type = TriggerValueType.Number }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var expression = result.Database.Triggers[0].Actions[0].Args["value"].ExprText;
            StringAssert.Contains("__bb", expression);
            StringAssert.Contains("payload.damage", expression);
            StringAssert.DoesNotContain("module.baseDamage", expression);
            var runtime = new TriggerPlanJsonDatabase();
            Assert.DoesNotThrow(() => runtime.LoadFromJson(
                TriggerAuthoringRuntimeExporter.Serialize(result.Database),
                "numeric-expression-rewrite"));
        }

        [Test]
        public void Build_CompilesTypedBlackboardWritesAndRuntimeJsonLoadsThem()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "seq",
                Children =
                {
                    TypedWrite("enabled", TriggerValueType.Boolean, new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Boolean,
                        BooleanValue = true
                    }),
                    TypedWrite("state", TriggerValueType.String, new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.String,
                        StringValue = "armed"
                    })
                }
            });
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "enabled",
                Type = TriggerValueType.Boolean,
                DefaultValue = new TriggerValueRefData { Source = TriggerValueSource.Constant, Type = TriggerValueType.Boolean }
            });
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "state",
                Type = TriggerValueType.String,
                DefaultValue = new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.String,
                    StringValue = "idle"
                }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            Assert.That(result.Database.Triggers[0].Actions[0].Args["value"].Kind, Is.EqualTo("Bool"));
            Assert.That(result.Database.Triggers[0].Actions[0].Args["value"].BoolValue, Is.True);
            Assert.That(result.Database.Triggers[0].Actions[1].Args["value"].Kind, Is.EqualTo("String"));
            Assert.That(result.Database.Triggers[0].Actions[1].Args["value"].StringValue, Is.EqualTo("armed"));

            var runtime = new TriggerPlanJsonDatabase();
            runtime.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(result.Database), "typed-blackboard-write");
            Assert.That(runtime.Records[0].Plan.Actions[0].Args["value"].Kind, Is.EqualTo(ActionArgKind.BooleanValue));
            Assert.That(runtime.Records[0].Plan.Actions[0].Args["value"].BooleanValue, Is.True);
            Assert.That(runtime.Records[0].Plan.Actions[1].Args["value"].Kind, Is.EqualTo(ActionArgKind.StringValue));
            Assert.That(runtime.Records[0].Plan.Actions[1].Args["value"].StringValue, Is.EqualTo("armed"));
        }

        [Test]
        public void Build_RejectsDynamicStringSetVariableValue()
        {
            var module = CreateModule(TypedWrite("state", TriggerValueType.String,
                Ref(TriggerValueSource.Payload, TriggerValueType.String, "state")));
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "state",
                Type = TriggerValueType.String,
                DefaultValue = new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.String,
                    StringValue = "idle"
                }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG2060"), Is.True, result.BuildMessage());
        }

        [Test]
        public void Build_CompilesBooleanAndStringBlackboardCopies()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "seq",
                Children =
                {
                    TypedWrite("enabledCopy", TriggerValueType.Boolean,
                        Ref(TriggerValueSource.LocalBlackboard, TriggerValueType.Boolean, "enabled")),
                    TypedWrite("stateCopy", TriggerValueType.String,
                        Ref(TriggerValueSource.LocalBlackboard, TriggerValueType.String, "state"))
                }
            });
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "enabled",
                Type = TriggerValueType.Boolean,
                DefaultValue = new TriggerValueRefData
                    { Source = TriggerValueSource.Constant, Type = TriggerValueType.Boolean, BooleanValue = true }
            });
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "enabledCopy",
                Type = TriggerValueType.Boolean,
                DefaultValue = new TriggerValueRefData
                    { Source = TriggerValueSource.Constant, Type = TriggerValueType.Boolean }
            });
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "state",
                Type = TriggerValueType.String,
                DefaultValue = new TriggerValueRefData
                    { Source = TriggerValueSource.Constant, Type = TriggerValueType.String, StringValue = "armed" }
            });
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "stateCopy",
                Type = TriggerValueType.String,
                DefaultValue = new TriggerValueRefData
                    { Source = TriggerValueSource.Constant, Type = TriggerValueType.String }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            Assert.That(result.Database.Triggers[0].Actions[0].Args["value"].Kind, Is.EqualTo("BlackboardValue"));
            Assert.That(result.Database.Triggers[0].Actions[0].Args["value"].KeyType, Is.EqualTo(BlackboardKeyType.Bool));
            Assert.That(result.Database.Triggers[0].Actions[1].Args["value"].Kind, Is.EqualTo("BlackboardValue"));
            Assert.That(result.Database.Triggers[0].Actions[1].Args["value"].KeyType, Is.EqualTo(BlackboardKeyType.String));

            var runtime = new TriggerPlanJsonDatabase();
            runtime.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(result.Database), "typed-blackboard-copy");
            Assert.That(runtime.Records[0].Plan.Actions[0].Args["value"].Kind, Is.EqualTo(ActionArgKind.BlackboardValue));
            Assert.That(runtime.Records[0].Plan.Actions[1].Args["value"].Kind, Is.EqualTo(ActionArgKind.BlackboardValue));
        }

        [Test]
        public void Build_RejectsSetVariableTargetValueTypeMismatchBeforeCompilation()
        {
            var module = CreateModule(TypedWrite("enabled", TriggerValueType.Boolean,
                new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.String,
                    StringValue = "true"
                }));
            module.Blackboard.Add(new TriggerBlackboardVariableData
            {
                Key = "enabled",
                Type = TriggerValueType.Boolean,
                DefaultValue = new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.Boolean
                }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG1315"), Is.True, result.BuildMessage());
        }

        [Test]
        public void Build_EmbeddedActionCondition_ReusesPredicateCompilerAndProducesLoadableExecutionTree()
        {
            var sharedCondition = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                Type = "arg_gte",
                Arguments =
                {
                    Arg("left", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Payload,
                        Type = TriggerValueType.Number,
                        Path = "amount"
                    }),
                    Arg("right", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Number,
                        NumberValue = 10d
                    })
                }
            };
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "conditional",
                Condition = new TriggerNodeData
                {
                    Kind = TriggerNodeKind.Condition,
                    GroupReference = "condition.shared.damage_threshold"
                },
                Children = { DebugLog("then") },
                ElseChildren =
                {
                    new TriggerNodeData
                    {
                        Kind = TriggerNodeKind.Action,
                        Type = "conditional",
                        Condition = new TriggerNodeData
                        {
                            Kind = TriggerNodeKind.Condition,
                            Type = "always_true"
                        },
                        Children = { DebugLog("else-if") },
                        ElseChildren = { DebugLog("else") }
                    }
                }
            });
            module.ConditionGroups.Add(new TriggerNodeGroupData
            {
                Id = "condition.shared.damage_threshold",
                DisplayName = "通用伤害阈值",
                Root = sharedCondition
            });
            module.Triggers[0].Condition = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                GroupReference = "condition.shared.damage_threshold"
            };

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var trigger = result.Database.Triggers[0];
            Assert.That(trigger.Actions, Is.Null);
            Assert.That(trigger.ExecutionRoot, Is.Not.Null);
            Assert.That(trigger.ExecutionRoot.Kind, Is.EqualTo("If"));
            Assert.That(trigger.ExecutionRoot.Condition.Kind, Is.EqualTo("expr"));
            Assert.That(trigger.Predicate.Nodes, Has.Count.EqualTo(1));
            Assert.That(trigger.ExecutionRoot.Condition.Nodes, Has.Count.EqualTo(1));
            Assert.That(trigger.Predicate.Nodes[0].Kind, Is.EqualTo("CompareNumeric"));
            Assert.That(trigger.ExecutionRoot.Condition.Nodes[0].Kind, Is.EqualTo(trigger.Predicate.Nodes[0].Kind));
            Assert.That(trigger.ExecutionRoot.Children, Has.Count.EqualTo(1));
            Assert.That(trigger.ExecutionRoot.ElseChildren, Has.Count.EqualTo(1));
            Assert.That(trigger.ExecutionRoot.ElseChildren[0].Kind, Is.EqualTo("If"));
            Assert.That(trigger.ExecutionRoot.ElseChildren[0].Children, Has.Count.EqualTo(1));
            Assert.That(trigger.ExecutionRoot.ElseChildren[0].ElseChildren, Has.Count.EqualTo(1));

            var runtimeDatabase = new TriggerPlanJsonDatabase();
            var json = TriggerAuthoringRuntimeExporter.Serialize(result.Database);
            Assert.DoesNotThrow(() => runtimeDatabase.LoadFromJson(json, "embedded-action-condition"));
            Assert.That(runtimeDatabase.TryGetExecutionRootByTriggerId(1001, out var executionRoot), Is.True);
            var conditional = executionRoot as IfTriggerPlanExecutable;
            Assert.That(conditional, Is.Not.Null);
            Assert.That(conditional.BranchCondition, Is.Not.Null);
            Assert.That(conditional.ThenBranch, Is.Not.Null);
            Assert.That(conditional.ElseBranch, Is.Not.Null);
        }

        [Test]
        public void Build_EmbeddedActionCondition_RejectsDisabledCondition()
        {
            var condition = new TriggerNodeData
            {
                Enabled = false,
                Kind = TriggerNodeKind.Condition,
                Type = "always_true"
            };
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "conditional",
                Condition = condition,
                Children = { DebugLog("then") }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(
                result.Diagnostics.Exists(diagnostic =>
                    diagnostic.Code == "TRG1230" &&
                    diagnostic.Path == "module.triggers[0].actions.condition"),
                Is.True,
                result.BuildMessage());
        }

        [Test]
        public void Build_CallableContract_CompilesInputCallAndOutputSequence()
        {
            var module = CreateCallableModule(
                new TriggerCallableParameterData
                {
                    Name = "damage",
                    LocalVariableKey = "inputDamage",
                    Type = TriggerValueType.Number,
                    Direction = TriggerCallableParameterDirection.Input
                },
                new TriggerCallableParameterData
                {
                    Name = "result",
                    LocalVariableKey = "outputDamage",
                    Type = TriggerValueType.Number,
                    Direction = TriggerCallableParameterDirection.Output
                });
            module.Triggers[0].Blackboard.Add(Variable("result", TriggerValueType.Number));
            module.Triggers[0].Actions = CallableReference(
                200,
                Arg("damage", new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.Number,
                    NumberValue = 12.5d
                }),
                Arg("result", Ref(
                    TriggerValueSource.LocalBlackboard,
                    TriggerValueType.Number,
                    TriggerAuthoringLocalBlackboardPath.Format(
                        TriggerAuthoringLocalBlackboardScope.Trigger,
                        "result"))));

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var root = result.Database.Triggers[0].ExecutionRoot;
            Assert.That(root.Kind, Is.EqualTo("Sequence"));
            Assert.That(root.Children, Has.Count.EqualTo(3));
            Assert.That(root.Children[0].Action.ActionId, Is.EqualTo(RuntimeStableStringId.Get("action:set_var")));
            Assert.That(root.Children[1].Action.ActionId, Is.EqualTo(RuntimeStableStringId.Get("action:execute_trigger")));
            Assert.That(root.Children[1].Action.Args.Keys, Is.EquivalentTo(new[] { "trigger_id" }));
            Assert.That(root.Children[2].Action.ActionId, Is.EqualTo(RuntimeStableStringId.Get("action:set_var")));
            Assert.That(root.Children[0].Action.Args["target"].Kind, Is.EqualTo("BlackboardTarget"));
            Assert.That(root.Children[2].Action.Args["value"].Kind, Is.EqualTo("Blackboard"));
            Assert.That(result.Database.Blackboards, Has.Count.EqualTo(2));
        }

        [Test]
        public void Build_CallableContract_PreservesTypedBooleanAndStringBlackboardValues()
        {
            var module = CreateCallableModule(
                new TriggerCallableParameterData
                {
                    Name = "enabled",
                    LocalVariableKey = "inputEnabled",
                    Type = TriggerValueType.Boolean,
                    Direction = TriggerCallableParameterDirection.Input
                },
                new TriggerCallableParameterData
                {
                    Name = "label",
                    LocalVariableKey = "outputLabel",
                    Type = TriggerValueType.String,
                    Direction = TriggerCallableParameterDirection.Output
                });
            module.Triggers[0].Blackboard.Add(Variable("label", TriggerValueType.String));
            module.Triggers[0].Actions = CallableReference(
                200,
                Arg("enabled", new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.Boolean,
                    BooleanValue = true
                }),
                Arg("label", Ref(
                    TriggerValueSource.LocalBlackboard,
                    TriggerValueType.String,
                    TriggerAuthoringLocalBlackboardPath.Format(
                        TriggerAuthoringLocalBlackboardScope.Trigger,
                        "label"))));

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var children = result.Database.Triggers[0].ExecutionRoot.Children;
            Assert.That(children[0].Action.Args["value"].Kind, Is.EqualTo("Bool"));
            Assert.That(children[2].Action.Args["value"].Kind, Is.EqualTo("BlackboardValue"));
            Assert.That(children[2].Action.Args["value"].KeyType, Is.EqualTo(BlackboardKeyType.String));
        }

        [Test]
        public void Build_CallableContract_RejectsMissingRequiredBinding()
        {
            var module = CreateCallableModule(new TriggerCallableParameterData
            {
                Name = "damage",
                LocalVariableKey = "inputDamage",
                Type = TriggerValueType.Number,
                Direction = TriggerCallableParameterDirection.Input
            });
            module.Triggers[0].Actions = CallableReference(200);

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Diagnostics.Exists(diagnostic => diagnostic.Code == "TRG1720"), Is.True);
        }

        [Test]
        public void Build_CallableContract_TreatsInputLocalAsReadOnlyInsideCallable()
        {
            var module = CreateCallableModule(new TriggerCallableParameterData
            {
                Name = "damage",
                LocalVariableKey = "inputDamage",
                Type = TriggerValueType.Number,
                Direction = TriggerCallableParameterDirection.Input
            });
            module.Triggers[0].Actions = CallableReference(
                200,
                Arg("damage", new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.Number,
                    NumberValue = 1d
                }));
            module.Triggers[1].Actions = TypedWrite(
                TriggerAuthoringLocalBlackboardPath.Format(
                    TriggerAuthoringLocalBlackboardScope.Trigger,
                    "inputDamage"),
                TriggerValueType.Number,
                new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.Number,
                    NumberValue = 2d
                });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Diagnostics.Exists(diagnostic => diagnostic.Code == "TRG1314"), Is.True);
        }

        private static TriggerAuthoringModuleData CreateCallableModule(
            params TriggerCallableParameterData[] parameters)
        {
            var module = CreateModule(DebugLog("caller"));
            var callable = new TriggerDefinitionData
            {
                Id = 200,
                Name = "Callable",
                EntryMode = TriggerEntryMode.Callable,
                Scope = "owner",
                Actions = DebugLog("callable"),
                CallableParameters = new List<TriggerCallableParameterData>(parameters)
            };
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                callable.Blackboard.Add(Variable(parameter.LocalVariableKey, parameter.Type));
            }
            module.Triggers.Add(callable);
            return module;
        }

        [Test]
        public void Build_ForEach_ExportsCollectionHandleAndItemTarget()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "for_each",
                Arguments =
                {
                    Arg("collection", Ref(
                        TriggerValueSource.LocalBlackboard,
                        TriggerValueType.Integer,
                        "targets")),
                    Arg("item", Ref(
                        TriggerValueSource.LocalBlackboard,
                        TriggerValueType.Integer,
                        "currentTarget")),
                    Arg("max_iterations", ConstInt(32))
                },
                Children = { DebugLog("target") }
            });
            module.Blackboard.Add(Variable("targets", TriggerValueType.Integer));
            module.Blackboard.Add(Variable("currentTarget", TriggerValueType.Integer));

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var executionRoot = result.Database.Triggers[0].ExecutionRoot;
            Assert.That(executionRoot.Kind, Is.EqualTo("ForEach"));
            Assert.That(executionRoot.Collection.Kind, Is.EqualTo("Blackboard"));
            Assert.That(executionRoot.ItemTarget.Kind, Is.EqualTo("BlackboardTarget"));
            Assert.That(executionRoot.MaxIterations, Is.EqualTo(32));
            Assert.That(executionRoot.Children, Has.Count.EqualTo(1));

            var database = new TriggerPlanJsonDatabase();
            var json = TriggerAuthoringRuntimeExporter.Serialize(result.Database);
            Assert.DoesNotThrow(() => database.LoadFromJson(json, "authoring-foreach-test"));
            Assert.That(database.TryGetExecutionRootByTriggerId(1001, out var runtimeRoot), Is.True);
            Assert.That(runtimeRoot, Is.TypeOf<ForEachTriggerPlanExecutable>());
        }

        [Test]
        public void Build_ForEach_RejectsNonPositiveIterationLimit()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "for_each",
                Arguments =
                {
                    Arg("collection", Ref(
                        TriggerValueSource.LocalBlackboard,
                        TriggerValueType.Integer,
                        "targets")),
                    Arg("item", Ref(
                        TriggerValueSource.LocalBlackboard,
                        TriggerValueType.Integer,
                        "currentTarget")),
                    Arg("max_iterations", ConstInt(0))
                },
                Children = { DebugLog("target") }
            });
            module.Blackboard.Add(Variable("targets", TriggerValueType.Integer));
            module.Blackboard.Add(Variable("currentTarget", TriggerValueType.Integer));

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Diagnostics, Has.Some.Matches<TriggerAuthoringDiagnostic>(diagnostic =>
                diagnostic.Code == "TRG1316"));
        }

        [Test]
        public void Build_AdvancedControlFlow_ExportsAndLoadsAllRuntimeNodeKinds()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "seq",
                Children =
                {
                    Flow("selector", DebugLog("selector")),
                    Flow("parallel", DebugLog("parallel-a"), DebugLog("parallel-b")),
                    new TriggerNodeData
                    {
                        Kind = TriggerNodeKind.Action,
                        Type = "repeat",
                        Arguments = { Arg("count", ConstInt(3)) },
                        Children = { DebugLog("repeat") }
                    },
                    new TriggerNodeData
                    {
                        Kind = TriggerNodeKind.Action,
                        Type = "until",
                        Condition = new TriggerNodeData
                        {
                            Kind = TriggerNodeKind.Condition,
                            Type = "always_false"
                        },
                        Arguments = { Arg("max_iterations", ConstInt(8)) },
                        Children = { DebugLog("until") }
                    },
                    Flow("invert", DebugLog("invert")),
                    Flow("succeed", DebugLog("succeed")),
                    new TriggerNodeData
                    {
                        Kind = TriggerNodeKind.Action,
                        Type = "fail",
                        Arguments =
                        {
                            Arg("reason", new TriggerValueRefData
                            {
                                Source = TriggerValueSource.Constant,
                                Type = TriggerValueType.String,
                                StringValue = "expected failure"
                            })
                        },
                        Children = { DebugLog("fail") }
                    }
                }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.True, result.BuildMessage());
            var dtoRoot = result.Database.Triggers[0].ExecutionRoot;
            CollectionAssert.AreEqual(
                new[] { "Selector", "Parallel", "Repeat", "Until", "Invert", "Succeed", "Fail" },
                dtoRoot.Children.ConvertAll(child => child.Kind));
            Assert.That(dtoRoot.Children[2].Count, Is.EqualTo(3));
            Assert.That(dtoRoot.Children[3].MaxIterations, Is.EqualTo(8));
            Assert.That(dtoRoot.Children[3].UntilCondition, Is.Not.Null);
            Assert.That(dtoRoot.Children[6].Reason, Is.EqualTo("expected failure"));

            var database = new TriggerPlanJsonDatabase();
            var json = TriggerAuthoringRuntimeExporter.Serialize(result.Database);
            Assert.DoesNotThrow(() => database.LoadFromJson(json, "authoring-control-flow-test"));
            Assert.That(database.TryGetExecutionRootByTriggerId(1001, out var runtimeRoot), Is.True);
            var sequence = runtimeRoot as SequenceTriggerPlanExecutable;
            Assert.That(sequence, Is.Not.Null);
            Assert.That(sequence.Children[0], Is.TypeOf<SelectorTriggerPlanExecutable>());
            Assert.That(sequence.Children[1], Is.TypeOf<ParallelTriggerPlanExecutable>());
            Assert.That(sequence.Children[2], Is.TypeOf<RepeatTriggerPlanExecutable>());
            Assert.That(sequence.Children[3], Is.TypeOf<UntilTriggerPlanExecutable>());
            Assert.That(sequence.Children[4], Is.TypeOf<InvertTriggerPlanExecutable>());
            Assert.That(sequence.Children[5], Is.TypeOf<SucceedTriggerPlanExecutable>());
            Assert.That(sequence.Children[6], Is.TypeOf<FailTriggerPlanExecutable>());
            Assert.That(((RepeatTriggerPlanExecutable)sequence.Children[2]).Count, Is.EqualTo(3));
            Assert.That(((UntilTriggerPlanExecutable)sequence.Children[3]).MaxIterations, Is.EqualTo(8));
            Assert.That(((UntilTriggerPlanExecutable)sequence.Children[3]).UntilCondition, Is.Not.Null);
            Assert.That(((FailTriggerPlanExecutable)sequence.Children[6]).Reason, Is.EqualTo("expected failure"));
        }

        [TestCase("repeat", "count", "TRG1317")]
        [TestCase("until", "max_iterations", "TRG1318")]
        public void Build_LoopNode_RejectsNonPositiveLimit(string type, string argumentName, string diagnosticCode)
        {
            var node = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = type,
                Arguments = { Arg(argumentName, ConstInt(0)) },
                Children = { DebugLog("loop") }
            };
            if (type == "until")
            {
                node.Condition = new TriggerNodeData
                {
                    Kind = TriggerNodeKind.Condition,
                    Type = "always_false"
                };
            }

            var result = TriggerAuthoringRuntimeExporter.Build(CreateModule(node));

            Assert.That(result.Success, Is.False);
            Assert.That(result.Diagnostics, Has.Some.Matches<TriggerAuthoringDiagnostic>(diagnostic =>
                diagnostic.Code == diagnosticCode));
        }

        [Test]
        public void Build_Until_RejectsMissingEndCondition()
        {
            var module = CreateModule(new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "until",
                Arguments = { Arg("max_iterations", ConstInt(4)) },
                Children = { DebugLog("until") }
            });

            var result = TriggerAuthoringRuntimeExporter.Build(module);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Diagnostics, Has.Some.Matches<TriggerAuthoringDiagnostic>(diagnostic =>
                diagnostic.Code == "TRG1231" &&
                diagnostic.Path == "module.triggers[0].actions.condition"));
        }

        private static TriggerNodeData CallableReference(int triggerId, params TriggerArgumentData[] bindings)
        {
            var node = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = TriggerAuthoringTriggerReuse.ExecuteTriggerType,
                Arguments = { Arg(TriggerAuthoringTriggerReuse.TriggerIdArgument, ConstInt(triggerId)) }
            };
            node.Arguments.AddRange(bindings);
            return node;
        }

        private static TriggerBlackboardVariableData Variable(string key, TriggerValueType type)
        {
            return new TriggerBlackboardVariableData
            {
                Key = key,
                Type = type,
                DefaultValue = new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = type
                }
            };
        }

        private static TriggerAuthoringModuleData CreateModule(TriggerNodeData actions)
        {
            return new TriggerAuthoringModuleData
            {
                ModuleId = "skill.fireball",
                Triggers =
                {
                    new TriggerDefinitionData
                    {
                        Id = 1001,
                        Name = "Cast",
                        Event = "skill.cast",
                        Actions = actions
                    }
                }
            };
        }

        private static TriggerNodeData DebugLog(string message)
        {
            return new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "debug_log",
                Arguments = { Arg("message", new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.String,
                    StringValue = message
                }) }
            };
        }

        private static TriggerNodeData Flow(string type, params TriggerNodeData[] children)
        {
            var node = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = type
            };
            node.Children.AddRange(children);
            return node;
        }

        private static TriggerNodeData NumericWrite(string type, double value)
        {
            return new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = type,
                Arguments =
                {
                    Arg("target", Ref(TriggerValueSource.LocalBlackboard, TriggerValueType.Number, "damageBoost")),
                    Arg("value", new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.Number,
                        NumberValue = value
                    })
                }
            };
        }

        private static TriggerNodeData TypedWrite(string key, TriggerValueType type, TriggerValueRefData value)
        {
            return new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "set_var",
                Arguments =
                {
                    Arg("target", Ref(TriggerValueSource.LocalBlackboard, type, key)),
                    Arg("value", value)
                }
            };
        }

        private static TriggerNodeData Compare(string type, long left, long right)
        {
            return new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition,
                Type = type,
                Arguments = { Arg("left", ConstInt(left)), Arg("right", ConstInt(right)) }
            };
        }

        private static TriggerArgumentData Arg(string name, TriggerValueRefData value)
        {
            return new TriggerArgumentData { Name = name, Value = value };
        }

        private static TriggerValueRefData ConstInt(long value)
        {
            return new TriggerValueRefData
            {
                Source = TriggerValueSource.Constant,
                Type = TriggerValueType.Integer,
                IntegerValue = value
            };
        }

        private static TriggerValueRefData Ref(TriggerValueSource source, TriggerValueType type, string path)
        {
            return new TriggerValueRefData { Source = source, Type = type, Path = path };
        }

        private static TriggerAuthoringValidationContext CreateCompositeValidationContext()
        {
            var catalog = TriggerTypeDescriptorCatalog.CreateProjectDefaults();
            catalog.Register(new TriggerTypeDescriptor(
                TriggerNodeKind.Action,
                "emit_payload",
                "Emit Payload",
                "Action/Test",
                0,
                0,
                false,
                CreatePayloadParameterDescriptor()));
            return new TriggerAuthoringValidationContext
            {
                Types = catalog,
                Events = new TriggerEventDescriptorCatalog(new[]
                {
                    new TriggerEventDefinitionData
                    {
                        Id = "skill.cast",
                        PayloadFields =
                        {
                            new TriggerPayloadFieldData
                            {
                                Path = "source_actor_id",
                                Type = TriggerValueType.Integer
                            }
                        }
                    }
                })
            };
        }

        private static TriggerParameterDescriptor CreatePayloadParameterDescriptor()
        {
            return new TriggerParameterDescriptor(
                "payload",
                TriggerValueType.Object,
                true,
                TriggerValueSourceMask.All,
                TriggerParameterAccess.Read,
                null,
                new[]
                {
                    new TriggerParameterDescriptor("amount", TriggerValueType.Number),
                    new TriggerParameterDescriptor("source", TriggerValueType.Integer, false),
                    new TriggerParameterDescriptor(
                        "nested",
                        TriggerValueType.Object,
                        false,
                        TriggerValueSourceMask.All,
                        TriggerParameterAccess.Read,
                        null,
                        new[]
                        {
                            new TriggerParameterDescriptor("flag", TriggerValueType.Boolean)
                        })
                });
        }

        private static string FormatDiagnostics(IReadOnlyList<TriggerAuthoringDiagnostic> diagnostics)
        {
            if (diagnostics == null) return string.Empty;
            var result = string.Empty;
            for (var i = 0; i < diagnostics.Count; i++)
                result += diagnostics[i].Code + " " + diagnostics[i].Path + ": " + diagnostics[i].Message + "\n";
            return result;
        }

        private static string NormalizeLineEndings(string value)
        {
            return value?.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
        private sealed class TriggerEventAttribute : Attribute
        {
            public string EventId { get; }
            public Type PayloadType { get; }
            public bool IsPrefix { get; set; }

            public TriggerEventAttribute(string eventId, Type payloadType)
            {
                EventId = eventId;
                PayloadType = payloadType;
            }
        }

        [TriggerEvent("scanner.test", typeof(ScannerPayload))]
        private sealed class ScannerEventMarker
        {
        }

        private sealed class ScannerPayload
        {
            public int ActorId { get; }
            public float DamageValue { get; }
            public bool Critical { get; }
            public ScannerNestedPayload Context { get; }
        }

        private sealed class ScannerNestedPayload
        {
            public int StackCount { get; }
        }
    }
}
#endif
