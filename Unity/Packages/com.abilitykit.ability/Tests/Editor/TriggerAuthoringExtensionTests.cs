#if UNITY_EDITOR
using System.Collections.Generic;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Ability.Editor.Utilities;
using AbilityKit.Ability.Editor.Windows;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace AbilityKit.Ability.Editor.Tests
{
    public sealed class TriggerAuthoringTestExtension : ITriggerAuthoringExtension
    {
        public const string ExtensionId = "abilitykit.tests.trigger-extension";

        public string Id => ExtensionId;

        public void Register(TriggerAuthoringExtensionContext context)
        {
            context.RegisterCondition(
                new TriggerTypeDescriptor(
                    TriggerNodeKind.Condition,
                    "test_condition",
                    "测试条件",
                    "Condition/Test"),
                new TestConditionCompiler());
            context.RegisterAction(new TriggerTypeDescriptor(
                TriggerNodeKind.Action,
                "test_action",
                "测试行为",
                "Action/Test",
                0,
                0,
                true,
                new TriggerParameterDescriptor("value", TriggerValueType.Number)));
            context.RegisterAction(new TriggerTypeDescriptor(
                TriggerNodeKind.Action,
                "test_output_action",
                "测试输出行为",
                "Action/Test",
                0,
                0,
                true,
                new TriggerParameterDescriptor(
                    "result",
                    TriggerValueType.Number,
                    false,
                    TriggerValueSourceMask.All,
                    TriggerParameterAccess.Output)));
            context.RegisterAction(new TriggerTypeDescriptor(
                TriggerNodeKind.Action,
                "test_reference_action",
                "测试配置引用行为",
                "Action/Test",
                0,
                0,
                true,
                new TriggerParameterDescriptor(
                    "config_id",
                    TriggerValueType.Integer,
                    TestReferenceProvider.SemanticKey)));
            context.RegisterAction(new TriggerTypeDescriptor(
                TriggerNodeKind.Action,
                "test_reference_list_action",
                "测试配置引用列表行为",
                "Action/Test",
                0,
                0,
                true,
                new TriggerParameterDescriptor(
                    "config_ids",
                    TriggerValueType.IntegerList,
                    TestReferenceProvider.SemanticKey)));
            context.RegisterValueSource(new TriggerAuthoringValueSourceDescriptor(
                "gameplay:1001",
                TriggerValueType.Number,
                "测试玩法变量",
                expressionName: "gameplay.1001"));
            context.RegisterEvent(new TriggerEventDefinitionData
            {
                Id = "test.event",
                DisplayName = "测试事件",
                Category = "测试"
            });
            context.RegisterSubscriptionEvent(new TriggerEventDefinitionData
            {
                Id = "test.bound.",
                MatchMode = TriggerEventMatchMode.Prefix,
                PayloadType = typeof(int).FullName,
                PayloadFields = new List<TriggerPayloadFieldData>
                {
                    new TriggerPayloadFieldData { Path = "bound", Type = TriggerValueType.Integer }
                }
            }, typeof(int));
            context.RegisterSubscriptionEvent(new TriggerEventDefinitionData
            {
                Id = "test.bound.exact",
                PayloadType = typeof(string).FullName,
                PayloadFields = new List<TriggerPayloadFieldData>
                {
                    new TriggerPayloadFieldData { Path = "text", Type = TriggerValueType.String }
                }
            }, typeof(string));
            context.RegisterReferenceProvider(new TestReferenceProvider());
        }

        private sealed class TestReferenceProvider :
            ITriggerAuthoringReferenceProvider,
            ITriggerAuthoringReferenceLocator
        {
            public const string SemanticKey = "test.config-id";

            public string SemanticId => SemanticKey;
            public TriggerValueType StorageType => TriggerValueType.Integer;

            public IReadOnlyList<TriggerAuthoringReferenceOption> GetOptions(
                TriggerAuthoringReferenceContext context)
            {
                return new[] { new TriggerAuthoringReferenceOption(1001, "测试配置", "测试") };
            }

            public bool TryGet(
                long value,
                TriggerAuthoringReferenceContext context,
                out TriggerAuthoringReferenceOption option)
            {
                option = value == 1001
                    ? new TriggerAuthoringReferenceOption(1001, "测试配置", "测试")
                    : null;
                return option != null;
            }

            public bool TryGetTarget(
                long value,
                TriggerAuthoringReferenceContext context,
                out Object target)
            {
                target = value == 1001 ? context.Project : null;
                return target != null;
            }
        }

        private sealed class TestConditionCompiler : ITriggerAuthoringConditionCompiler
        {
            public void Compile(TriggerAuthoringConditionCompilerContext context)
            {
                context.EmitConstant(true);
            }
        }
    }

    public sealed class ThrowingTriggerAuthoringTestExtension : ITriggerAuthoringExtension
    {
        public const string ExtensionId = "abilitykit.tests.trigger-extension-throws";
        public string Id => ExtensionId;

        public void Register(TriggerAuthoringExtensionContext context)
        {
            if (context.AcceptsNodes) throw new System.InvalidOperationException("test node registration failure");
        }
    }

    public sealed class TriggerAuthoringExtensionTests
    {
        [TestCase("abilitykit.tests.trigger-extension-not-installed", false)]
        [TestCase(ThrowingTriggerAuthoringTestExtension.ExtensionId, true)]
        public void RequestedUnusableExtension_BlocksProjectValidationAndPrevalidatedExport(string id, bool throws)
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            try
            {
                project.SetExtensionIds(new[] { id });
                ExpectRegistrationLog();
                var validation = TriggerAuthoringProjectValidator.Validate(project);
                Assert.That(validation.Success, Is.False);
                AssertExtensionDiagnostic(validation.Diagnostics);

                ExpectRegistrationLog();
                var context = new TriggerAuthoringValidationContext { Types = TriggerTypeDescriptorCatalog.CreateForProject(project) };
                var module = TriggerAuthoringGoldenExamples.BuildSkillModule();
                AssertExtensionDiagnostic(TriggerAuthoringValidator.Validate(module, context));
                var export = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, System.Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(export.Success, Is.False);
                Assert.That(export.Database, Is.Null);
                AssertExtensionDiagnostic(export.Diagnostics);
            }
            finally
            {
                Object.DestroyImmediate(project);
            }

            void ExpectRegistrationLog()
            {
                if (throws)
                    LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("test node registration failure"));
            }

            void AssertExtensionDiagnostic(IReadOnlyList<TriggerAuthoringDiagnostic> diagnostics)
            {
                Assert.That(diagnostics, Has.Count.EqualTo(1));
                Assert.That(diagnostics[0].Code, Is.EqualTo("TRG3004"));
                Assert.That(diagnostics[0].Path, Is.EqualTo("project.extensionIds"));
                Assert.That(diagnostics[0].Message, Does.Contain(id));
            }
        }

        [Test]
        public void MobaEventOverrides_PreserveStageDescriptionsWithoutDirectPayloads()
        {
            var events = new TriggerEventDescriptorCatalog(TriggerAuthoringProjectDefaults.CreateMobaEventOverrides());

            foreach (var eventName in new[] { "damage.calc.begin", "damage.apply.after", "heal.apply.before", "heal.apply.after",
                         "projectile.hit", "projectile.spawn", "projectile.tick", "projectile.exit", "skill.cast.start", "buff.apply", "presentation.play" })
            {
                Assert.That(events.TryResolve(eventName, out var definition), Is.True);
                Assert.That(definition.PayloadType, Is.Empty);
                Assert.That(definition.PayloadFields, Is.Empty);
                Assert.That(definition.DisplayName, Is.Not.Empty);
            }
            Assert.That(events.TryResolve("projectile.unknown", out _), Is.False);
        }

        [Test]
        public void ProjectCatalog_SubscriptionPayloadsRejectConflictingOverrides()
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            var asset = ScriptableObject.CreateInstance<TriggerEventCatalogAsset>();
            try
            {
                var exact = new TriggerEventDefinitionData
                {
                    Id = "test.bound.exact",
                    PayloadType = typeof(int).Name,
                    DisplayName = "自定义名称",
                    AllowExternal = true,
                    PayloadFields = new List<TriggerPayloadFieldData>
                    {
                        new TriggerPayloadFieldData { Path = "direct_only", Type = TriggerValueType.Integer }
                    }
                };
                var narrower = new TriggerEventDefinitionData
                {
                    Id = "test.bound.narrow.",
                    MatchMode = TriggerEventMatchMode.Prefix,
                    PayloadType = typeof(string).FullName
                };
                var matching = new TriggerEventDefinitionData
                {
                    Id = "test.bound.custom",
                    PayloadType = typeof(int).Name,
                    PayloadFields = new List<TriggerPayloadFieldData>
                    {
                        new TriggerPayloadFieldData { Path = "custom", Type = TriggerValueType.Integer }
                    }
                };
                var exactUnderPrefix = new TriggerEventDefinitionData
                {
                    Id = "test.bound.custom_conflict",
                    PayloadType = typeof(string).FullName
                };
                var metadataOnly = new TriggerEventDefinitionData
                {
                    Id = "test.bound.metadata",
                    DisplayName = "作者名称",
                    Description = "作者说明"
                };
                var unbound = new TriggerEventDefinitionData { Id = "test.event", PayloadType = "CustomPayload" };
                asset.Events.AddRange(new[] { exact, narrower, matching, exactUnderPrefix, metadataOnly, unbound });
                project.SetCatalogs(asset, null);
                project.SetExtensionIds(new[] { TriggerAuthoringTestExtension.ExtensionId });

                var catalog = TriggerEventDescriptorCatalog.FromProject(project);
                Assert.That(catalog.TryResolve(exact.Id, out var resolved), Is.True);
                Assert.That(resolved.PayloadType, Is.EqualTo(typeof(string).FullName));
                Assert.That(HasPayloadField(resolved, "text"), Is.True);
                Assert.That(HasPayloadField(resolved, "direct_only"), Is.False);
                Assert.That(resolved.DisplayName, Is.EqualTo(exact.DisplayName));
                Assert.That(resolved.AllowExternal, Is.True);
                Assert.That(exact.PayloadType, Is.EqualTo(typeof(int).Name));
                Assert.That(HasPayloadField(exact, "direct_only"), Is.True);

                Assert.That(catalog.TryResolve(narrower.Id + "child", out resolved), Is.True);
                Assert.That(resolved.PayloadType, Is.EqualTo(typeof(int).FullName));
                Assert.That(HasPayloadField(resolved, "bound"), Is.True);
                Assert.That(catalog.TryResolve(matching.Id, out resolved), Is.True);
                Assert.That(resolved, Is.SameAs(matching));
                Assert.That(catalog.TryResolve(exactUnderPrefix.Id, out resolved), Is.True);
                Assert.That(resolved.PayloadType, Is.EqualTo(typeof(int).FullName));
                Assert.That(HasPayloadField(resolved, "bound"), Is.True);
                Assert.That(catalog.TryResolve(metadataOnly.Id, out resolved), Is.True);
                Assert.That(resolved.PayloadType, Is.EqualTo(typeof(int).FullName));
                Assert.That(HasPayloadField(resolved, "bound"), Is.True);
                Assert.That(resolved.Description, Is.EqualTo(metadataOnly.Description));
                Assert.That(metadataOnly.PayloadFields, Is.Empty);
                Assert.That(catalog.TryResolve(unbound.Id, out resolved), Is.True);
                Assert.That(resolved, Is.SameAs(unbound));

                project.SetExtensionIds(null);
                Assert.That(TriggerEventDescriptorCatalog.FromProject(project).TryResolve(exact.Id, out resolved), Is.True);
                Assert.That(resolved, Is.SameAs(exact));
            }
            finally
            {
                Object.DestroyImmediate(project);
                Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void ProjectCatalog_OnlyAppliesExplicitlyEnabledExtensions()
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            try
            {
                var coreOnly = TriggerTypeDescriptorCatalog.CreateForProject(project);
                Assert.That(coreOnly.TryGet(
                    TriggerNodeKind.Action,
                    "test_action",
                    out _), Is.False);
                Assert.That(coreOnly.TryGet(
                    TriggerNodeKind.Action,
                    "give_damage",
                    out _), Is.False);

                project.SetExtensionIds(new[] { TriggerAuthoringTestExtension.ExtensionId });
                var extended = TriggerTypeDescriptorCatalog.CreateForProject(project);
                Assert.That(extended.TryGet(
                    TriggerNodeKind.Action,
                    "test_action",
                    out var action), Is.True);
                Assert.That(action.Parameters, Has.Count.EqualTo(1));
                Assert.That(extended.TryGet(
                    TriggerNodeKind.Condition,
                    "test_condition",
                    out _), Is.True);
                Assert.That(extended.TryGetConditionCompiler(
                    "test_condition",
                    out _), Is.True);

                var events = TriggerEventDescriptorCatalog.FromProject(project);
                Assert.That(events.TryResolve("test.event", out var eventDefinition), Is.True);
                Assert.That(eventDefinition.DisplayName, Is.EqualTo("测试事件"));
            }
            finally
            {
                Object.DestroyImmediate(project);
            }
        }

        [Test]
        public void ProjectExtensionIds_AreNormalizedDeduplicatedAndSorted()
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            try
            {
                project.SetExtensionIds(new[] { " z.extension ", "a.extension", "a.extension", "" });
                Assert.That(project.ExtensionIds, Is.EqualTo(new[] { "a.extension", "z.extension" }));
            }
            finally
            {
                Object.DestroyImmediate(project);
            }
        }

        [Test]
        public void ProjectValueSources_AreIsolatedAndAvailableToParametersAndExpressions()
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            try
            {
                var coreOnly = TriggerAuthoringValueSourceCatalog.CreateForProject(project);
                Assert.That(coreOnly.TryGet("gameplay:1001", out _), Is.False);

                project.SetExtensionIds(new[] { TriggerAuthoringTestExtension.ExtensionId });
                var extended = TriggerAuthoringValueSourceCatalog.CreateForProject(project);
                Assert.That(extended.TryGet("gameplay:1001", out var descriptor), Is.True);
                Assert.That(descriptor.Type, Is.EqualTo(TriggerValueType.Number));

                var editorContext = new TriggerAuthoringValueRefEditorContext { ValueSources = extended };
                var options = TriggerAuthoringValueRefEditor.CollectPathOptions(
                    TriggerValueSource.Context,
                    TriggerValueType.Number,
                    TriggerParameterAccess.Read,
                    editorContext);
                Assert.That(options.Exists(option => option.Path == "gameplay:1001"), Is.True);

                var references = TriggerAuthoringValueRefEditor.CollectExpressionReferences(editorContext);
                Assert.That(references.Exists(reference => reference.Expression == "gameplay.1001"), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(project);
            }
        }

        [Test]
        public void ProjectReferenceProviders_AreOptionalAndProjectScoped()
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            try
            {
                var coreOnly = TriggerAuthoringReferenceCatalog.CreateForProject(project);
                Assert.That(coreOnly.TryGetProvider(
                    "test.config-id",
                    TriggerValueType.Integer,
                    out _), Is.False);

                project.SetExtensionIds(new[] { TriggerAuthoringTestExtension.ExtensionId });
                var extended = TriggerAuthoringReferenceCatalog.CreateForProject(project);
                Assert.That(extended.TryGetProvider(
                    "test.config-id",
                    TriggerValueType.Integer,
                    out _), Is.True);
                Assert.That(extended.TryGetProvider(
                    "test.config-id",
                    TriggerValueType.IntegerList,
                    out _), Is.True);
                Assert.That(extended.GetOptions(
                    "test.config-id",
                    TriggerValueType.Integer), Has.Count.EqualTo(1));
                Assert.That(extended.TryResolve(
                    "test.config-id",
                    TriggerValueType.Integer,
                    1001,
                    out var option), Is.True);
                Assert.That(option.DisplayName, Is.EqualTo("测试配置"));
                Assert.That(extended.CanLocate(
                    "test.config-id",
                    TriggerValueType.Integer), Is.True);
                Assert.That(extended.TryGetTarget(
                    "test.config-id",
                    TriggerValueType.Integer,
                    1001,
                    out var target), Is.True);
                Assert.That(target, Is.SameAs(project));
                Assert.That(extended.TryResolve(
                    "test.config-id",
                    TriggerValueType.Integer,
                    9999,
                    out _), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(project);
            }
        }

        [Test]
        public void RuleOverview_UsesResolvedReferenceNamesAndFallsBackToIds()
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            try
            {
                project.SetExtensionIds(new[] { TriggerAuthoringTestExtension.ExtensionId });
                var module = new TriggerAuthoringModuleData
                {
                    ModuleId = "test.reference-summary",
                    Triggers =
                    {
                        new TriggerDefinitionData
                        {
                            Id = 1,
                            Event = "test.event",
                            Actions = new TriggerNodeData
                            {
                                Kind = TriggerNodeKind.Action,
                                Type = "test_reference_action",
                                Arguments =
                                {
                                    new TriggerArgumentData
                                    {
                                        Name = "config_id",
                                        Value = new TriggerValueRefData
                                        {
                                            Source = TriggerValueSource.Constant,
                                            Type = TriggerValueType.Integer,
                                            IntegerValue = 1001
                                        }
                                    }
                                }
                            }
                        }
                    }
                };
                var types = TriggerTypeDescriptorCatalog.CreateForProject(project);
                var references = TriggerAuthoringReferenceCatalog.CreateForProject(project);

                var resolved = TriggerAuthoringRuleOverviewBuilder.Build(
                    module,
                    "test.event",
                    types,
                    null,
                    references);
                Assert.That(resolved, Has.Count.EqualTo(1));
                Assert.That(resolved[0].ActionSummary, Does.Contain("测试配置 [1001]"));

                var fallback = TriggerAuthoringRuleOverviewBuilder.Build(
                    module,
                    "test.event",
                    types,
                    null);
                Assert.That(fallback[0].ActionSummary, Does.Contain("1001"));
                Assert.That(fallback[0].ActionSummary, Does.Not.Contain("测试配置"));
            }
            finally
            {
                Object.DestroyImmediate(project);
            }
        }

        [Test]
        public void SemanticReferenceValidation_ChecksConstantsAndDegradesWithoutProvider()
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            try
            {
                project.SetExtensionIds(new[] { TriggerAuthoringTestExtension.ExtensionId });
                var value = new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.Integer,
                    IntegerValue = 1001
                };
                var module = new TriggerAuthoringModuleData
                {
                    ModuleId = "test.references",
                    Triggers =
                    {
                        new TriggerDefinitionData
                        {
                            Id = 1,
                            Event = "test.event",
                            Actions = new TriggerNodeData
                            {
                                Kind = TriggerNodeKind.Action,
                                Type = "test_reference_action",
                                Arguments =
                                {
                                    new TriggerArgumentData { Name = "config_id", Value = value }
                                }
                            }
                        }
                    }
                };
                var context = new TriggerAuthoringValidationContext
                {
                    Types = TriggerTypeDescriptorCatalog.CreateForProject(project),
                    Events = TriggerEventDescriptorCatalog.FromProject(project),
                    References = TriggerAuthoringReferenceCatalog.CreateForProject(project)
                };

                var valid = TriggerAuthoringValidator.Validate(module, context);
                Assert.That(valid.Exists(item => item.Code == "TRG1326"), Is.False);

                value.IntegerValue = 9999;
                var invalid = TriggerAuthoringValidator.Validate(module, context);
                Assert.That(invalid.Exists(item => item.Code == "TRG1326"), Is.True);

                context.References = null;
                var fallback = TriggerAuthoringValidator.Validate(module, context);
                Assert.That(fallback.Exists(item => item.Code == "TRG1326"), Is.False);

                context.References = TriggerAuthoringReferenceCatalog.CreateForProject(project);
                value.Source = TriggerValueSource.Context;
                value.Path = "runtime.config_id";
                var dynamicValue = TriggerAuthoringValidator.Validate(module, context);
                Assert.That(dynamicValue.Exists(item => item.Code == "TRG1326"), Is.False);

                module.Triggers[0].Actions.Type = "test_reference_list_action";
                module.Triggers[0].Actions.Arguments[0].Name = "config_ids";
                module.Triggers[0].Actions.Arguments[0].Value = new TriggerValueRefData
                {
                    Source = TriggerValueSource.Constant,
                    Type = TriggerValueType.IntegerList,
                    IntegerListValue = new List<long> { 1001, 9999 }
                };
                var invalidList = TriggerAuthoringValidator.Validate(module, context);
                Assert.That(invalidList.FindAll(item => item.Code == "TRG1326"), Has.Count.EqualTo(1));
                Assert.That(
                    invalidList.Exists(item => item.Code == "TRG1326" &&
                                               item.Path.EndsWith("integerListValue[1]")),
                    Is.True);

                module.Triggers[0].Actions.Arguments[0].Value.IntegerListValue.RemoveAt(1);
                var validList = TriggerAuthoringValidator.Validate(module, context);
                Assert.That(validList.Exists(item => item.Code == "TRG1326"), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(project);
            }
        }

        [Test]
        public void FormulaValidation_ChecksSyntaxFunctionsAndArgumentCounts()
        {
            Assert.That(TriggerAuthoringValueRefEditor.TryValidateExpression(
                "max(payload.damage, gameplay.1001) * 2", out var validError), Is.True, validError);
            Assert.That(TriggerAuthoringValueRefEditor.TryValidateExpression(
                "unknown(payload.damage)", out _), Is.False);
            Assert.That(TriggerAuthoringValueRefEditor.TryValidateExpression(
                "clamp(payload.damage, 0)", out _), Is.False);
            Assert.That(TriggerAuthoringValueRefEditor.TryValidateExpression(
                "payload.damage +", out _), Is.False);
        }

        [Test]
        public void OutputParameter_OnlyOffersWritableBlackboards()
        {
            var descriptor = new TriggerParameterDescriptor(
                "result",
                TriggerValueType.Number,
                false,
                TriggerValueSourceMask.All,
                TriggerParameterAccess.Output);
            Assert.That(descriptor.AllowedSources, Is.EqualTo(
                TriggerValueSourceMask.LocalBlackboard | TriggerValueSourceMask.GlobalBlackboard));

            var context = new TriggerAuthoringValueRefEditorContext
            {
                Trigger = new TriggerDefinitionData
                {
                    Blackboard =
                    {
                        new TriggerBlackboardVariableData
                        {
                            Key = "writable",
                            Type = TriggerValueType.Number,
                            ReadOnly = false
                        },
                        new TriggerBlackboardVariableData
                        {
                            Key = "readOnly",
                            Type = TriggerValueType.Number,
                            ReadOnly = true
                        }
                    }
                }
            };
            var options = TriggerAuthoringValueRefEditor.CollectValueReferenceOptions(
                descriptor.Type,
                descriptor.Access,
                descriptor.AllowedSources,
                context);

            Assert.That(options.Exists(option => option.UnscopedPath == "writable"), Is.True);
            Assert.That(options.Exists(option => option.UnscopedPath == "readOnly"), Is.False);
            Assert.That(options.TrueForAll(option =>
                option.Source == TriggerValueSource.LocalBlackboard ||
                option.Source == TriggerValueSource.GlobalBlackboard), Is.True);
        }

        [Test]
        public void OutputParameter_ExportsAsBlackboardTarget()
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            try
            {
                project.SetExtensionIds(new[] { TriggerAuthoringTestExtension.ExtensionId });
                var module = new TriggerAuthoringModuleData
                {
                    ModuleId = "test.output",
                    Blackboard =
                    {
                        new TriggerBlackboardVariableData
                        {
                            Key = "actualDamage",
                            Type = TriggerValueType.Number,
                            DefaultValue = new TriggerValueRefData
                            {
                                Source = TriggerValueSource.Constant,
                                Type = TriggerValueType.Number
                            }
                        }
                    },
                    Triggers =
                    {
                        new TriggerDefinitionData
                        {
                            Id = 1,
                            Event = "test.event",
                            Scope = "owner",
                            Actions = new TriggerNodeData
                            {
                                Kind = TriggerNodeKind.Action,
                                Type = "test_output_action",
                                Arguments =
                                {
                                    new TriggerArgumentData
                                    {
                                        Name = "result",
                                        Value = new TriggerValueRefData
                                        {
                                            Source = TriggerValueSource.LocalBlackboard,
                                            Type = TriggerValueType.Number,
                                            Path = TriggerAuthoringLocalBlackboardPath.Format(
                                                TriggerAuthoringLocalBlackboardScope.Module,
                                                "actualDamage")
                                        }
                                    }
                                }
                            }
                        }
                    }
                };
                var result = TriggerAuthoringRuntimeExporter.Build(
                    module,
                    new TriggerAuthoringValidationContext
                    {
                        Types = TriggerTypeDescriptorCatalog.CreateForProject(project),
                        Events = TriggerEventDescriptorCatalog.FromProject(project),
                        ValueSources = TriggerAuthoringValueSourceCatalog.CreateForProject(project)
                    });

                Assert.That(result.Success, Is.True, result.BuildMessage());
                var output = result.Database.Triggers[0].Actions[0].Args["result"];
                Assert.That(output.Kind, Is.EqualTo("BlackboardTarget"));
                Assert.That(output.KeyType, Is.EqualTo(AbilityKit.Triggering.Blackboard.BlackboardKeyType.Double));
            }
            finally
            {
                Object.DestroyImmediate(project);
            }
        }

        [Test]
        public void ExtensionConditionCompiler_ProducesRuntimePredicate()
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            try
            {
                project.SetExtensionIds(new[] { TriggerAuthoringTestExtension.ExtensionId });
                var module = new TriggerAuthoringModuleData
                {
                    ModuleId = "test.extension",
                    Triggers =
                    {
                        new TriggerDefinitionData
                        {
                            Id = 1,
                            Name = "Extension condition",
                            Event = "test.event",
                            Condition = new TriggerNodeData
                            {
                                Kind = TriggerNodeKind.Condition,
                                Type = "test_condition"
                            },
                            Actions = new TriggerNodeData
                            {
                                Kind = TriggerNodeKind.Action,
                                Type = "debug_log",
                                Arguments =
                                {
                                    new TriggerArgumentData
                                    {
                                        Name = "message",
                                        Value = new TriggerValueRefData
                                        {
                                            Source = TriggerValueSource.Constant,
                                            Type = TriggerValueType.String,
                                            StringValue = "extension"
                                        }
                                    }
                                }
                            }
                        }
                    }
                };
                var result = TriggerAuthoringRuntimeExporter.Build(
                    module,
                    new TriggerAuthoringValidationContext
                    {
                        Types = TriggerTypeDescriptorCatalog.CreateForProject(project),
                        Events = TriggerEventDescriptorCatalog.FromProject(project)
                    });

                Assert.That(result.Success, Is.True, result.BuildMessage());
                Assert.That(result.Database.Triggers, Has.Count.EqualTo(1));
                Assert.That(result.Database.Triggers[0].Predicate.Nodes, Has.Count.EqualTo(1));
                Assert.That(result.Database.Triggers[0].Predicate.Nodes[0].Kind, Is.EqualTo("Const"));
                Assert.That(result.Database.Triggers[0].Predicate.Nodes[0].ConstValue, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(project);
            }
        }

        private static bool HasPayloadField(TriggerEventDefinitionData definition, string path)
        {
            return definition?.PayloadFields != null &&
                   definition.PayloadFields.Exists(field => field != null && field.Path == path);
        }
    }
}
#endif
