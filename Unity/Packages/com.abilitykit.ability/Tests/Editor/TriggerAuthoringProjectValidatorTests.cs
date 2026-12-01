#if UNITY_EDITOR
using System.IO;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Ability.Editor.Inspectors;
using AbilityKit.Ability.Editor.Packages;
using AbilityKit.Ability.Editor.Utilities;
using NUnit.Framework;
using UnityEngine;

namespace AbilityKit.Ability.Editor.Tests
{
    public sealed class TriggerAuthoringProjectValidatorTests
    {
        /// <summary>
        /// 预览列出新建和覆盖目标，但只有确认后的导出会修改目标文件。
        /// </summary>
        [Test]
        public void ExportPreview_ReportsNewAndExistingFiles_WithoutWritingUntilExport()
        {
            var fixture = CreateFixture();
            var second = CreateSecondModule(fixture, "skill.second");
            var root = NewOutputRoot();
            try
            {
                fixture.Project.SetRuntimeOutputRoot(root);
                var firstPreview = TriggerAuthoringProjectExport.Preview(fixture.Project);
                Assert.That(firstPreview.CanConfirm, Is.True);
                Assert.That(firstPreview.OutputRoot, Is.EqualTo(root));
                Assert.That(firstPreview.Targets.Count, Is.EqualTo(2));
                Assert.That(Directory.Exists(root), Is.False);

                Directory.CreateDirectory(root);
                var existing = Path.Combine(root, "skill.first.runtime.json");
                var newFile = Path.Combine(root, "skill.second.runtime.json");
                File.WriteAllText(existing, "local fixture sentinel");
                var preview = TriggerAuthoringProjectExport.Preview(fixture.Project);
                Assert.That(preview.CanConfirm, Is.True);
                Assert.That(preview.Targets[0].Path, Is.EqualTo(existing));
                Assert.That(preview.Targets[0].OverwritesFile, Is.True);
                Assert.That(preview.Targets[1].Path, Is.EqualTo(newFile));
                Assert.That(preview.Targets[1].OverwritesFile, Is.False);
                Assert.That(File.ReadAllText(existing), Is.EqualTo("local fixture sentinel"));
                Assert.That(File.Exists(newFile), Is.False);

                var result = TriggerAuthoringProjectExport.Export(preview);
                Assert.That(result.Success, Is.True, result.BuildMessage());
                Assert.That(result.ExportedFiles, Is.EqualTo(new[] { existing, newFile }));
                Assert.That(File.ReadAllText(existing), Is.Not.EqualTo("local fixture sentinel"));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Object.DestroyImmediate(second);
                fixture.Dispose();
            }
        }

        /// <summary>
        /// 路径可预览不代表项目内容有效，确认后的业务校验失败时不得写入。
        /// </summary>
        [Test]
        public void ExportPreview_InvalidProjectStillListsTargetsButCannotWrite()
        {
            var fixture = CreateFixture();
            var second = CreateSecondModule(fixture, "skill.second");
            var root = NewOutputRoot();
            try
            {
                fixture.Project.SetRuntimeOutputRoot(root);
                second.Module.Triggers[0].Id = fixture.Module.Module.Triggers[0].Id;

                var preview = TriggerAuthoringProjectExport.Preview(fixture.Project);
                Assert.That(preview.CanConfirm, Is.True);
                Assert.That(preview.Diagnostics, Is.Empty);
                Assert.That(preview.Targets.Count, Is.EqualTo(2));

                var result = TriggerAuthoringProjectExport.Export(preview);
                Assert.That(result.Success, Is.False);
                var diagnostic = result.Diagnostics.Find(item => item.Code == "TRG3045");
                Assert.That(diagnostic, Is.Not.Null, result.BuildMessage());
                var location = TriggerAuthoringProjectDiagnosticLocation.Resolve(fixture.Project, diagnostic.Path);
                Assert.That(location.Asset, Is.SameAs(second));
                Assert.That(location.DetailPath, Is.EqualTo("module.triggers[0].id"));
                using var drawer = new TriggerAuthoringModuleDrawer(second);
                Assert.That(drawer.FocusDiagnostic(location.DetailPath), Is.True);
                Assert.That(result.ExportedFiles, Is.Empty);
                Assert.That(Directory.Exists(root), Is.False);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Object.DestroyImmediate(second);
                fixture.Dispose();
            }
        }

        /// <summary>
        /// 两种模块命名冲突都在任何模块写入之前拒绝。
        /// </summary>
        [TestCase("skill.first", "Skill.First")]
        [TestCase("skill/first", "skill_first")]
        public void ExportPreview_RejectsCollidingOutputNames(string firstId, string secondId)
        {
            var fixture = CreateFixture();
            var second = CreateSecondModule(fixture, secondId);
            var root = NewOutputRoot();
            try
            {
                fixture.Module.Module.ModuleId = firstId;
                fixture.Project.SetRuntimeOutputRoot(root);
                var preview = TriggerAuthoringProjectExport.Preview(fixture.Project);
                var result = TriggerAuthoringProjectExport.Export(preview);
                Assert.That(preview.CanConfirm, Is.False);
                var diagnostic = preview.Diagnostics[0];
                Assert.That(diagnostic.Code, Is.EqualTo("TRG3103"), result.BuildMessage());
                Assert.That(TriggerAuthoringProjectDiagnosticLocation.Resolve(fixture.Project, diagnostic.Path).Asset,
                    Is.SameAs(second));
                Assert.That(result.ExportedFiles, Is.Empty);
                Assert.That(Directory.Exists(root), Is.False);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Object.DestroyImmediate(second);
                fixture.Dispose();
            }
        }

        /// <summary>
        /// 后续目标的占用状态变化时，不应先写入前面的模块。
        /// </summary>
        [Test]
        public void ExportPreview_ChangedTargetAbortsBeforeAnyWrite()
        {
            var fixture = CreateFixture();
            var second = CreateSecondModule(fixture, "skill.second");
            var root = NewOutputRoot();
            try
            {
                fixture.Project.SetRuntimeOutputRoot(root);
                var preview = TriggerAuthoringProjectExport.Preview(fixture.Project);
                Assert.That(preview.CanConfirm, Is.True);
                Directory.CreateDirectory(root);
                var lateFile = preview.Targets[1].Path;
                File.WriteAllText(lateFile, "added after preview");

                var result = TriggerAuthoringProjectExport.Export(preview);
                Assert.That(result.Success, Is.False);
                Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG3105"), Is.True, result.BuildMessage());
                Assert.That(result.ExportedFiles, Is.Empty);
                Assert.That(File.Exists(preview.Targets[0].Path), Is.False);
                Assert.That(File.ReadAllText(lateFile), Is.EqualTo("added after preview"));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Object.DestroyImmediate(second);
                fixture.Dispose();
            }
        }

        /// <summary>
        /// 确认后不得按已变化的目标写入，也不能沿用已过期的路径。
        /// </summary>
        [TestCase("output-root")]
        [TestCase("module-id")]
        [TestCase("module-order")]
        public void ExportPreview_ProjectTargetChangesRequireNewPreview(string change)
        {
            var fixture = CreateFixture();
            var second = CreateSecondModule(fixture, "skill.second");
            var root = NewOutputRoot();
            var changedRoot = Path.Combine(root, "other");
            try
            {
                fixture.Project.SetRuntimeOutputRoot(root);
                var preview = TriggerAuthoringProjectExport.Preview(fixture.Project);
                Assert.That(preview.CanConfirm, Is.True);
                switch (change)
                {
                    case "output-root": fixture.Project.SetRuntimeOutputRoot(changedRoot); break;
                    case "module-id": second.Module.ModuleId = "skill.renamed"; break;
                    case "module-order": fixture.Project.SetModules(new[] { second, fixture.Module }); break;
                    default: Assert.Fail($"未知的测试场景：{change}"); break;
                }

                var result = TriggerAuthoringProjectExport.Export(preview);
                Assert.That(result.Success, Is.False);
                Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG3105"), Is.True, result.BuildMessage());
                Assert.That(result.ExportedFiles, Is.Empty);
                Assert.That(Directory.Exists(root), Is.False);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Object.DestroyImmediate(second);
                fixture.Dispose();
            }
        }

        /// <summary>
        /// 同名目录是冲突，不能被误报为可覆盖的文件。
        /// </summary>
        [Test]
        public void ExportPreview_RejectsDirectoryAtFileTarget()
        {
            var fixture = CreateFixture();
            var root = NewOutputRoot();
            try
            {
                fixture.Project.SetRuntimeOutputRoot(root);
                Directory.CreateDirectory(Path.Combine(root, "skill.first.runtime.json"));
                var preview = TriggerAuthoringProjectExport.Preview(fixture.Project);
                var result = TriggerAuthoringProjectExport.Export(preview);
                Assert.That(preview.CanConfirm, Is.False);
                Assert.That(preview.Targets[0].OverwritesFile, Is.False);
                Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG3104"), Is.True, result.BuildMessage());
                Assert.That(result.ExportedFiles, Is.Empty);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                fixture.Dispose();
            }
        }

        [Test]
        public void ExportDiagnostics_InvalidArgumentTargetsTheModuleDrawer()
        {
            var fixture = CreateFixture();
            var second = CreateSecondModule(fixture, "skill.second");
            var root = NewOutputRoot();
            try
            {
                fixture.Project.SetRuntimeOutputRoot(root);
                second.Module.Triggers[0].Actions.Arguments[0].Value.Type = TriggerValueType.Integer;
                var result = TriggerAuthoringProjectExport.ExportAll(fixture.Project);

                Assert.That(result.Success, Is.False);
                var diagnostic = result.Diagnostics.Find(item => item.Code == "TRG1301");
                Assert.That(diagnostic, Is.Not.Null, result.BuildMessage());
                var location = TriggerAuthoringProjectDiagnosticLocation.Resolve(fixture.Project, diagnostic.Path);
                Assert.That(location.Asset, Is.SameAs(second));
                Assert.That(TriggerAuthoringProjectDiagnosticLocation.MatchesArgument(
                    location.DetailPath, "module.triggers[0].actions", 0, "message"), Is.True, diagnostic.Path);
                using var drawer = new TriggerAuthoringModuleDrawer(second);
                Assert.That(drawer.FocusDiagnostic(location.DetailPath), Is.True);
                Assert.That(Directory.Exists(root), Is.False);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Object.DestroyImmediate(second);
                fixture.Dispose();
            }
        }

        [Test]
        public void ExportDiagnostics_OutputRootErrorTargetsProject()
        {
            var fixture = CreateFixture();
            try
            {
                var preview = TriggerAuthoringProjectExport.Preview(fixture.Project);
                Assert.That(preview.CanConfirm, Is.False);
                Assert.That(preview.Diagnostics[0].Path, Is.EqualTo("project.runtimeOutputRoot"));
                Assert.That(TriggerAuthoringProjectDiagnosticLocation.Resolve(fixture.Project, preview.Diagnostics[0].Path).Asset,
                    Is.SameAs(fixture.Project));
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void ExportDiagnostics_WriteFailureTargetsModuleAndReportsEarlierWrites()
        {
            var fixture = CreateFixture();
            var second = CreateSecondModule(fixture, new string('x', 300));
            var root = NewOutputRoot();
            try
            {
                fixture.Project.SetRuntimeOutputRoot(root);
                var preview = TriggerAuthoringProjectExport.Preview(fixture.Project);
                Assert.That(preview.CanConfirm, Is.True);
                var result = TriggerAuthoringProjectExport.Export(preview);

                Assert.That(result.Success, Is.False);
                var diagnostic = result.Diagnostics.Find(item => item.Code == "TRG3106");
                Assert.That(diagnostic, Is.Not.Null, result.BuildMessage());
                Assert.That(diagnostic.Message, Does.Contain(preview.Targets[1].Path));
                Assert.That(TriggerAuthoringProjectDiagnosticLocation.Resolve(fixture.Project, diagnostic.Path).Asset,
                    Is.SameAs(second));
                Assert.That(result.ExportedFiles, Is.EqualTo(new[] { preview.Targets[0].Path }));
                Assert.That(File.Exists(preview.Targets[0].Path), Is.True);
                Assert.That(result.BuildWrittenFilesMessage(), Does.Contain(preview.Targets[0].Path));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Object.DestroyImmediate(second);
                fixture.Dispose();
            }
        }

        private static TriggerAuthoringModuleAsset CreateSecondModule(Fixture fixture, string moduleId)
        {
            var second = ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            second.name = "SecondModule";
            second.SetProject(fixture.Project);
            second.Module = CreateModule(moduleId, 1002);
            fixture.Project.SetModules(new[] { fixture.Module, second });
            return second;
        }

        private static string NewOutputRoot() => Path.Combine(Path.GetTempPath(), "trigger-export-" + System.Guid.NewGuid().ToString("N"));

        /// <summary>
        /// 验证本地目录错误能定位到条目，修复后重新校验不会保留旧错误。
        /// </summary>
        [Test]
        public void Validate_AfterFixingLocatedCatalogEntries_RefreshesDiagnostics()
        {
            var fixture = CreateFixture();
            try
            {
                var key = new TriggerGlobalBlackboardKeyData
                {
                    Key = "fixture.badType",
                    Type = TriggerValueType.IntegerList,
                    DefaultValue = new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Constant,
                        Type = TriggerValueType.IntegerList
                    }
                };
                fixture.Blackboards.Keys.Add(key);
                fixture.Templates.Templates.Add(null);

                var failed = TriggerAuthoringProjectValidator.Validate(fixture.Project);
                Assert.That(failed.Success, Is.False);
                var blackboardError = failed.Diagnostics.Find(item => item.Code == "TRG3026");
                var templateError = failed.Diagnostics.Find(item => item.Code == "TRG3030");
                Assert.That(blackboardError, Is.Not.Null, failed.BuildMessage());
                Assert.That(templateError, Is.Not.Null, failed.BuildMessage());

                var blackboard = TriggerAuthoringProjectDiagnosticLocation.Resolve(fixture.Project, blackboardError.Path);
                Assert.That(blackboard.Asset, Is.SameAs(fixture.Blackboards));
                Assert.That(blackboard.ItemIndex, Is.Zero);
                Assert.That(blackboard.DetailPath, Is.EqualTo("project.globalBlackboardCatalog.keys[0].type"));
                var template = TriggerAuthoringProjectDiagnosticLocation.Resolve(fixture.Project, templateError.Path);
                Assert.That(template.Asset, Is.SameAs(fixture.Templates));
                Assert.That(template.ItemIndex, Is.Zero);

                key.Type = TriggerValueType.Integer;
                key.DefaultValue.Type = TriggerValueType.Integer;
                fixture.Templates.Templates.Clear();
                var refreshed = TriggerAuthoringProjectValidator.Validate(fixture.Project);
                Assert.That(refreshed.Success, Is.True, refreshed.BuildMessage());
            }
            finally
            {
                fixture.Dispose();
            }
        }

        /// <summary>
        /// 验证模块内字段路径可交给模块画布，失效索引回退到项目资产。
        /// </summary>
        [Test]
        public void Locate_ModuleArgument_PreservesModuleRelativePathAndRejectsStaleIndex()
        {
            var fixture = CreateFixture();
            try
            {
                const string nodePath = "module.triggers[0].actions.children[1]";
                var suffix = nodePath + ".arguments.parameter_id.integerValue";
                var location = TriggerAuthoringProjectDiagnosticLocation.Resolve(fixture.Project, "project.modules[0]." + suffix);
                Assert.That(location.Asset, Is.SameAs(fixture.Module));
                Assert.That(location.DetailPath, Is.EqualTo(suffix));
                Assert.That(TriggerAuthoringProjectDiagnosticLocation.MatchesArgument(suffix, nodePath, 0, "parameter_id"), Is.True);
                Assert.That(TriggerAuthoringProjectDiagnosticLocation.MatchesArgument(suffix, nodePath, 0, "parameter"), Is.False);
                Assert.That(TriggerAuthoringProjectDiagnosticLocation.MatchesArgument(nodePath + ".arguments[1].name", nodePath, 1, "parameter_id"), Is.True);

                var stale = TriggerAuthoringProjectDiagnosticLocation.Resolve(fixture.Project, "project.modules[2]." + suffix);
                Assert.That(stale.Asset, Is.SameAs(fixture.Project));
                Assert.That(stale.DetailPath, Is.Null);
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void Locate_BoundProjectDiagnosticRejectsModuleReordering()
        {
            var fixture = CreateFixture();
            var second = CreateSecondModule(fixture, "skill.second");
            try
            {
                const string path = "project.modules[1].triggers[0].id";
                var lookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project, path);
                Assert.That(lookup()?.Asset, Is.SameAs(second));

                fixture.Project.SetModules(new[] { second, fixture.Module });

                Assert.That(lookup(), Is.Null);
                Assert.That(TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project, "project.modules[0].triggers[0].id")()?.Asset,
                    Is.SameAs(second));
            }
            finally
            {
                Object.DestroyImmediate(second);
                fixture.Dispose();
            }
        }

        [TestCase("reorder")]
        [TestCase("remove")]
        [TestCase("same-id-replacement")]
        public void Locate_BoundDiagnosticsRejectRuleSlotChanges(string change)
        {
            var fixture = CreateFixture();
            try
            {
                var rules = fixture.Module.Module.Triggers;
                var original = rules[0];
                rules.Add(new TriggerDefinitionData { Id = original.Id });
                const string path = "module.triggers[0].actions.arguments.message";
                var projectLookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project, "project.modules[0]." + path);
                var moduleMatches = TriggerAuthoringProjectDiagnosticLocation.BindModuleRule(fixture.Module, path);
                Assert.That(projectLookup()?.DetailPath, Is.EqualTo(path));
                Assert.That(moduleMatches(), Is.True);

                original.Note = "同一规则的非结构编辑";
                Assert.That(moduleMatches(), Is.True);

                switch (change)
                {
                    case "reorder": rules.Reverse(); break;
                    case "remove": rules.RemoveAt(0); break;
                    case "same-id-replacement": rules[0] = new TriggerDefinitionData { Id = original.Id }; break;
                }

                Assert.That(projectLookup(), Is.Null);
                Assert.That(moduleMatches(), Is.False);
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void Locate_BoundNodeDiagnosticRejectsReorderedChildrenButIgnoresOtherBranches()
        {
            var fixture = CreateFixture();
            try
            {
                var root = fixture.Module.Module.Triggers[0].Actions;
                root.Children.Add(new TriggerNodeData());
                root.Children.Add(new TriggerNodeData());
                const string path = "module.triggers[0].actions.children[0].type";
                var projectLookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project, "project.modules[0]." + path);
                var moduleMatches = TriggerAuthoringProjectDiagnosticLocation.BindModuleRule(fixture.Module, path);

                root.Children[1] = new TriggerNodeData();
                root.ElseChildren.Add(new TriggerNodeData());
                Assert.That(projectLookup()?.DetailPath, Is.EqualTo(path));
                Assert.That(moduleMatches(), Is.True);

                root.Children.Reverse();
                Assert.That(projectLookup(), Is.Null);
                Assert.That(moduleMatches(), Is.False);
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [TestCase("actions")]
        [TestCase("actions.elseChildren[0]")]
        [TestCase("actions.condition")]
        [TestCase("condition")]
        public void Locate_BoundNodeDiagnosticRejectsSameIdReplacement(string section)
        {
            var fixture = CreateFixture();
            try
            {
                var rule = fixture.Module.Module.Triggers[0];
                var node = new TriggerNodeData { NodeId = TriggerAuthoringNodeIdentity.Create() };
                switch (section)
                {
                    case "actions": rule.Actions = node; break;
                    case "actions.elseChildren[0]": rule.Actions.ElseChildren.Add(node); break;
                    case "actions.condition": rule.Actions.Condition = node; break;
                    case "condition": rule.Condition = node; break;
                }
                var matches = TriggerAuthoringProjectDiagnosticLocation.BindModuleRule(fixture.Module, "module.triggers[0]." + section);
                Assert.That(matches(), Is.True);

                var replacement = new TriggerNodeData { NodeId = node.NodeId };
                switch (section)
                {
                    case "actions": rule.Actions = replacement; break;
                    case "actions.elseChildren[0]": rule.Actions.ElseChildren[0] = replacement; break;
                    case "actions.condition": rule.Actions.Condition = replacement; break;
                    case "condition": rule.Condition = replacement; break;
                }

                Assert.That(matches(), Is.False);
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void Locate_IndexedArgumentsRejectReorderButNamedArgumentsKeepOriginalTarget()
        {
            var fixture = CreateFixture();
            try
            {
                const string root = "module.triggers[0].actions";
                var arguments = fixture.Module.Module.Triggers[0].Actions.Arguments;
                arguments.Add(new TriggerArgumentData { Name = "other" });
                var indexed = TriggerAuthoringProjectDiagnosticLocation.BindModuleRule(fixture.Module, root + ".arguments[0].name");
                var named = TriggerAuthoringProjectDiagnosticLocation.BindModuleRule(fixture.Module, root + ".arguments.message.type");
                Assert.That(indexed(), Is.True);
                Assert.That(named(), Is.True);

                arguments.Reverse();
                Assert.That(indexed(), Is.False);
                Assert.That(named(), Is.True);

                arguments.Insert(0, new TriggerArgumentData { Name = "message" });
                Assert.That(named(), Is.False);
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void Locate_NestedArgumentDetectsFieldsAndValueReplacement()
        {
            var fixture = CreateFixture();
            try
            {
                const string valuePath = "module.triggers[0].actions.arguments.message";
                var argument = fixture.Module.Module.Triggers[0].Actions.Arguments[0];
                argument.Value.Type = TriggerValueType.Object;
                argument.Value.Fields.Add(new TriggerArgumentData { Name = "target" });
                argument.Value.Fields.Add(new TriggerArgumentData { Name = "other" });
                var indexed = TriggerAuthoringProjectDiagnosticLocation.BindModuleRule(fixture.Module, valuePath + ".fields[0].value.type");
                var named = TriggerAuthoringProjectDiagnosticLocation.BindModuleRule(fixture.Module, valuePath + ".fields.target.type");
                Assert.That(indexed(), Is.True);
                Assert.That(named(), Is.True);

                argument.Value.Fields.Reverse();
                Assert.That(indexed(), Is.False);
                Assert.That(named(), Is.True);

                argument.Value.Fields[1].Value = new TriggerValueRefData();
                Assert.That(named(), Is.False);
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void Locate_TemplateBindingDiagnosticRejectsReusedSlot()
        {
            var fixture = CreateFixture();
            try
            {
                var rule = fixture.Module.Module.Triggers[0];
                rule.Template = new TriggerTemplateReferenceData();
                var bindings = rule.Template.Bindings;
                bindings.Add(new TriggerArgumentData { Name = "first" });
                bindings.Add(new TriggerArgumentData { Name = "second" });
                var matches = TriggerAuthoringProjectDiagnosticLocation.BindModuleRule(fixture.Module,
                    "module.triggers[0].template.bindings[0].value.type");
                Assert.That(matches(), Is.True);

                bindings.RemoveAt(0);
                Assert.That(matches(), Is.False);
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void Locate_ExpandedGroupDiagnosticsOpenDefinitionButShapeErrorsStayAtReference()
        {
            var fixture = CreateFixture();
            try
            {
                var module = fixture.Module.Module;
                module.Triggers[0].Actions.GroupReference = "outer";
                module.ActionGroups.Add(new TriggerNodeGroupData
                {
                    Id = "outer",
                    Root = new TriggerNodeData { Kind = TriggerNodeKind.Action, GroupReference = "inner" }
                });
                var source = new TriggerNodeGroupData
                {
                    Id = "inner",
                    Root = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "unknown_fixture_action" }
                };
                module.ActionGroups.Add(source);

                var result = TriggerAuthoringProjectValidator.Validate(fixture.Project);
                const string path = "project.modules[0].module.triggers[0].actions";
                var expanded = result.Diagnostics.Find(item => item.Code == "TRG1203" && item.Path == path + ".type");
                var shape = result.Diagnostics.Find(item => item.Code == "TRG1507" && item.Path == path);
                Assert.That(expanded, Is.Not.Null, result.BuildMessage());
                Assert.That(shape, Is.Not.Null, result.BuildMessage());
                var sourceLookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project, expanded.Path, expanded.ExpandedNodePath);
                var referenceLookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project, shape.Path, shape.ExpandedNodePath);
                Assert.That(sourceLookup()?.Asset, Is.SameAs(fixture.Module));
                Assert.That(sourceLookup()?.DetailPath, Is.EqualTo("module.actionGroups[1].root.type"));
                Assert.That(referenceLookup()?.DetailPath, Is.EqualTo("module.triggers[0].actions"));
                using var drawer = new TriggerAuthoringModuleDrawer(fixture.Module);
                Assert.That(drawer.FocusDiagnostic(sourceLookup().Value.DetailPath), Is.True);

                module.ActionGroups.Reverse();
                Assert.That(sourceLookup(), Is.Null);
                Assert.That(referenceLookup(), Is.Not.Null);
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void Locate_TemplateCompileDiagnosticOpensPrototypeAndRejectsSourceReplacement()
        {
            var fixture = CreateFixture();
            var template = ScriptableObject.CreateInstance<TriggerAuthoringTemplateAsset>();
            try
            {
                const string templateId = "fixture.template";
                template.SetProject(fixture.Project);
                template.Template.TemplateId = templateId;
                template.Template.Definition.Event = "skill.cast";
                template.Template.Definition.Actions = new TriggerNodeData
                {
                    Kind = TriggerNodeKind.Action,
                    Type = "debug_log",
                    Enabled = false
                };
                fixture.Templates.Templates.Add(template);
                var rule = fixture.Module.Module.Triggers[0];
                rule.Actions = null;
                rule.Template = new TriggerTemplateReferenceData
                {
                    TemplateId = templateId,
                    Version = template.Template.TemplateVersion
                };

                var result = TriggerAuthoringProjectValidator.Validate(fixture.Project);
                var diagnostic = result.Diagnostics.Find(item => item.Code == "TRG2005" &&
                    item.Path == "project.modules[0].module.triggers[0].actions");
                Assert.That(diagnostic, Is.Not.Null, result.BuildMessage());
                var lookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project, diagnostic.Path, diagnostic.ExpandedNodePath);
                Assert.That(lookup()?.Asset, Is.SameAs(template));
                Assert.That(lookup()?.DetailPath, Is.EqualTo("actions"));

                template.Template.Definition.Actions = new TriggerNodeData();
                Assert.That(lookup(), Is.Null);

                template.Template.Definition.Actions = null;
                var invalidAsset = TriggerAuthoringProjectValidator.Validate(fixture.Project);
                var assetDiagnostic = invalidAsset.Diagnostics.Find(item => item.Code == "TRG1616" &&
                    item.Path == "project.modules[0].module.triggers[0].template.asset.definition.actions");
                Assert.That(assetDiagnostic, Is.Not.Null, invalidAsset.BuildMessage());
                var assetLookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project,
                    assetDiagnostic.Path, assetDiagnostic.ExpandedNodePath);
                Assert.That(assetLookup()?.Asset, Is.SameAs(template));
                Assert.That(assetLookup()?.DetailPath, Is.EqualTo("actions"));
            }
            finally
            {
                Object.DestroyImmediate(template);
                fixture.Dispose();
            }
        }

        [Test]
        public void Locate_TemplateCatalogDiagnosticKeepsIndexedParameterPathAndRejectsReorder()
        {
            var fixture = CreateFixture();
            var template = ScriptableObject.CreateInstance<TriggerAuthoringTemplateAsset>();
            try
            {
                template.SetProject(fixture.Project);
                template.Template.TemplateId = "fixture.template";
                fixture.Templates.Templates.Add(template);
                var parameters = template.Template.Parameters;
                parameters.Add(new TriggerAuthoringTemplateParameterData());
                parameters.Add(new TriggerAuthoringTemplateParameterData { Name = "second" });

                var result = TriggerAuthoringProjectValidator.Validate(fixture.Project);
                var diagnostic = result.Diagnostics.Find(item => item.Code == "TRG1613" &&
                    item.Path == "project.templates[0].template.parameters[0].name");
                Assert.That(diagnostic, Is.Not.Null, result.BuildMessage());
                var lookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project, diagnostic.Path);
                Assert.That(lookup()?.Asset, Is.SameAs(template));
                Assert.That(lookup()?.DetailPath, Is.EqualTo("parameters[0].name"));

                var namedLookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project,
                    "project.templates[0].template.parameters.second.localVariableKey");
                Assert.That(namedLookup()?.DetailPath, Is.EqualTo("parameters.second.localVariableKey"));
                var first = parameters[0];
                parameters.RemoveAt(0);
                parameters.Add(first);
                Assert.That(lookup(), Is.Null);
                Assert.That(namedLookup()?.Asset, Is.SameAs(template));
                parameters[0].Name = "renamed";
                Assert.That(namedLookup(), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(template);
                fixture.Dispose();
            }
        }

        [Test]
        public void Locate_TemplateNestedArgumentRetainsSourcePathAndRejectsReusedSlot()
        {
            var fixture = CreateFixture();
            var template = ScriptableObject.CreateInstance<TriggerAuthoringTemplateAsset>();
            try
            {
                template.SetProject(fixture.Project);
                fixture.Templates.Templates.Add(template);
                var root = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "conditional" };
                var branch = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "conditional" };
                var fallback = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "debug_log" };
                var argument = new TriggerArgumentData { Name = "message" };
                fallback.Arguments.Add(argument);
                branch.ElseChildren.Add(fallback);
                root.ElseChildren.Add(branch);
                template.Template.Definition.Actions = root;

                const string path = "actions.elseChildren[0].elseChildren[0].arguments[0].value.type";
                var lookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project,
                    "project.templates[0].template.definition." + path);
                Assert.That(lookup()?.DetailPath, Is.EqualTo(path));
                Assert.That(TriggerAuthoringProjectDiagnosticLocation.IsDetailAt(path,
                    "actions.elseChildren[0].elseChildren[0].arguments[0]"), Is.True);
                Assert.That(TriggerAuthoringProjectDiagnosticLocation.IsDetailAt(path,
                    "actions.elseChildren[0].children[0]"), Is.False);

                fallback.Arguments[0] = new TriggerArgumentData { Name = "message" };
                Assert.That(lookup(), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(template);
                fixture.Dispose();
            }
        }

        [TestCase("template.definition.condition.children[0].type", "condition.children[0].type", "condition", "conditioner")]
        [TestCase("template.definition.actions.condition.type", "actions.condition.type", "actions.condition", "actions.children")]
        [TestCase("template.definition.event", "definition.event", "definition", "actions")]
        [TestCase("template.parameters[10].name", "parameters[10].name", "parameters", "parameters[1]")]
        [TestCase("actions.children[0].arguments.message.type", "actions.children[0].arguments.message.type",
            "actions.children[0]", "actions.children[0].arguments.mess")]
        public void Locate_TemplatePathSupportsNearestSectionWithoutMatchingSibling(
            string path, string relativePath, string sectionFallback, string sibling)
        {
            var normalized = TriggerAuthoringProjectDiagnosticLocation.NormalizeTemplatePath(path);
            Assert.That(normalized, Is.EqualTo(relativePath));
            Assert.That(TriggerAuthoringProjectDiagnosticLocation.IsDetailAt(normalized, sectionFallback), Is.True);
            Assert.That(TriggerAuthoringProjectDiagnosticLocation.IsDetailAt(normalized, sibling), Is.False);
        }

        [Test]
        public void Locate_BoundCatalogDiagnosticDoesNotFollowReusedIndex()
        {
            var fixture = CreateFixture();
            try
            {
                var keys = fixture.Blackboards.Keys;
                keys.Add(new TriggerGlobalBlackboardKeyData { Key = "first" });
                keys.Add(new TriggerGlobalBlackboardKeyData { Key = "second" });
                var lookup = TriggerAuthoringProjectDiagnosticLocation.Bind(fixture.Project, "project.globalBlackboardCatalog.keys[0].key");
                Assert.That(lookup()?.ItemIndex, Is.EqualTo(0));

                keys[0].Key = "fixed";
                Assert.That(lookup()?.ItemIndex, Is.EqualTo(0));
                keys.Reverse();
                Assert.That(lookup(), Is.Null);
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void Validate_AcceptsExplicitModuleCatalogAndRuntimeAggregate()
        {
            var fixture = CreateFixture();
            try
            {
                var result = TriggerAuthoringProjectValidator.Validate(fixture.Project);

                Assert.That(result.Success, Is.True, result.BuildMessage());
                Assert.That(result.ModuleCount, Is.EqualTo(1));
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void Validate_RejectsCrossModuleTriggerIdCollision()
        {
            var fixture = CreateFixture();
            var second = ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                second.name = "SecondModule";
                second.SetProject(fixture.Project);
                second.Module = CreateModule("skill.second", 1001);
                fixture.Project.SetModules(new[] { fixture.Module, second });

                var result = TriggerAuthoringProjectValidator.Validate(fixture.Project);

                Assert.That(result.Success, Is.False);
                Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG3045"), Is.True, result.BuildMessage());
            }
            finally
            {
                Object.DestroyImmediate(second);
                fixture.Dispose();
            }
        }

        [Test]
        public void Validate_RejectsDuplicateContentIdentityInsideDomain()
        {
            var fixture = CreateFixture();
            var second = ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                fixture.Module.PackageMetadata.SetIdentity("ability", "hero.zhaoyun");
                second.name = "SecondModule";
                second.SetProject(fixture.Project);
                second.Module = CreateModule("skill.second", 1002);
                second.PackageMetadata.SetIdentity("ability", "hero.zhaoyun");
                fixture.Project.SetModules(new[] { fixture.Module, second });

                var result = TriggerAuthoringProjectValidator.Validate(fixture.Project);

                Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG3046"), Is.True, result.BuildMessage());
            }
            finally
            {
                Object.DestroyImmediate(second);
                fixture.Dispose();
            }
        }

        [Test]
        public void Validate_RejectsMissingExecuteTriggerReference()
        {
            var fixture = CreateFixture();
            try
            {
                fixture.Module.Module.Triggers[0].Actions = CreateExecuteTriggerNode(999999);

                var result = TriggerAuthoringProjectValidator.Validate(fixture.Project);

                Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG3060"), Is.True, result.BuildMessage());
            }
            finally
            {
                fixture.Dispose();
            }
        }

        [Test]
        public void Validate_RejectsExecuteTriggerCycleAcrossDefinitions()
        {
            var fixture = CreateFixture();
            try
            {
                fixture.Module.Module.Triggers[0].Actions = CreateExecuteTriggerNode(1002);
                fixture.Module.Module.Triggers.Add(new TriggerDefinitionData
                {
                    Id = 1002,
                    Event = "skill.cast",
                    Actions = CreateExecuteTriggerNode(1001),
                });

                var result = TriggerAuthoringProjectValidator.Validate(fixture.Project);

                Assert.That(result.Diagnostics.Exists(item => item.Code == "TRG3061"), Is.True, result.BuildMessage());
            }
            finally
            {
                fixture.Dispose();
            }
        }

        private static Fixture CreateFixture()
        {
            var project = ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            project.name = "TestProject";
            var events = ScriptableObject.CreateInstance<TriggerEventCatalogAsset>();
            events.Events.Add(new TriggerEventDefinitionData
            {
                Id = "skill.cast",
                MatchMode = TriggerEventMatchMode.Exact,
                DisplayName = "Skill Cast"
            });
            var blackboards = ScriptableObject.CreateInstance<TriggerGlobalBlackboardCatalogAsset>();
            var templates = ScriptableObject.CreateInstance<TriggerAuthoringTemplateCatalogAsset>();
            project.SetCatalogs(events, blackboards, templates);

            var module = ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            module.name = "FirstModule";
            module.SetProject(project);
            module.Module = CreateModule("skill.first", 1001);
            project.SetModules(new[] { module });
            return new Fixture(project, events, blackboards, templates, module);
        }

        private static TriggerAuthoringModuleData CreateModule(string moduleId, int triggerId)
        {
            return new TriggerAuthoringModuleData
            {
                ModuleId = moduleId,
                Triggers =
                {
                    new TriggerDefinitionData
                    {
                        Id = triggerId,
                        Event = "skill.cast",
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
                                        StringValue = moduleId
                                    }
                                }
                            }
                        }
                    }
                }
            };
        }

        private static TriggerNodeData CreateExecuteTriggerNode(int triggerId)
        {
            return new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action,
                Type = "execute_trigger",
                Arguments =
                {
                    new TriggerArgumentData
                    {
                        Name = "trigger_id",
                        Value = new TriggerValueRefData
                        {
                            Source = TriggerValueSource.Constant,
                            Type = TriggerValueType.Integer,
                            IntegerValue = triggerId,
                        },
                    },
                },
            };
        }

        private sealed class Fixture
        {
            public Fixture(
                TriggerAuthoringProjectAsset project,
                TriggerEventCatalogAsset events,
                TriggerGlobalBlackboardCatalogAsset blackboards,
                TriggerAuthoringTemplateCatalogAsset templates,
                TriggerAuthoringModuleAsset module)
            {
                Project = project;
                Events = events;
                Blackboards = blackboards;
                Templates = templates;
                Module = module;
            }

            public TriggerAuthoringProjectAsset Project { get; }
            public TriggerEventCatalogAsset Events { get; }
            public TriggerGlobalBlackboardCatalogAsset Blackboards { get; }
            public TriggerAuthoringTemplateCatalogAsset Templates { get; }
            public TriggerAuthoringModuleAsset Module { get; }

            public void Dispose()
            {
                Object.DestroyImmediate(Module);
                Object.DestroyImmediate(Templates);
                Object.DestroyImmediate(Blackboards);
                Object.DestroyImmediate(Events);
                Object.DestroyImmediate(Project);
            }
        }
    }
}
#endif
