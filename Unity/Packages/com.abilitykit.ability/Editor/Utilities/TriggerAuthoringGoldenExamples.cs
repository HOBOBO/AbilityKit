#if UNITY_EDITOR
using System.Collections.Generic;
using AbilityKit.Ability.Config.Authoring;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Editor.Utilities
{
    /// <summary>
    /// Golden example 模块（一个技能 / 一个 Buff / 一个被动），设计文档 §12 P0 验收样例。
    /// 使用框架节点演示复合条件、数值比较、全局/局部黑板和 Payload 引用，
    /// 以及顺序动作和可复用条件组，不依赖玩法扩展或项目资源 ID。
    /// </summary>
    internal static class TriggerAuthoringGoldenExamples
    {
        public static List<TriggerAuthoringModuleData> BuildAll()
        {
            return new List<TriggerAuthoringModuleData>
            {
                BuildSkillModule(),
                BuildBuffModule(),
                BuildPassiveModule()
            };
        }

        /// <summary>技能：用局部和全局黑板控制施放完成后的记录；施法失败时记录原因。</summary>
        public static TriggerAuthoringModuleData BuildSkillModule()
        {
            return new TriggerAuthoringModuleData
            {
                ModuleId = "module.golden_skill",
                DisplayName = "标准技能示例",
                Kind = TriggerModuleKind.Ability,
                Blackboard =
                {
                    new TriggerBlackboardVariableData
                    {
                        Key = "damageBoost",
                        Type = TriggerValueType.Number,
                        Description = "本次施放的额外伤害系数",
                        DefaultValue = ConstNumber(0)
                    }
                },
                Triggers =
                {
                    new TriggerDefinitionData
                    {
                        Id = 101,
                        Name = "施放完成后记录黑板条件结果",
                        Event = "skill.cast.complete",
                        Priority = 50,
                        Condition = new TriggerNodeData
                        {
                            Kind = TriggerNodeKind.Condition,
                            Type = "all",
                            Children =
                            {
                                Node(TriggerNodeKind.Condition, "num_var_gt", Arg("variable",
                                    LocalRef("damageBoost", TriggerValueType.Number)), Arg("value", ConstNumber(0.5))),
                                Node(TriggerNodeKind.Condition, "num_var_gt", Arg("variable",
                                    GlobalRef("skill.decayFactor", TriggerValueType.Number)), Arg("value", ConstNumber(0)))
                            }
                        },
                        Actions = new TriggerNodeData
                        {
                            Kind = TriggerNodeKind.Action,
                            Type = "seq",
                            Children =
                            {
                                Node(TriggerNodeKind.Action, "debug_log", Arg("message", ConstString("标准技能已施放")))
                            }
                        }
                    },
                    new TriggerDefinitionData
                    {
                        Id = 102,
                        Name = "预施法失败日志",
                        Event = "skill.precast.fail",
                        Actions = Node(TriggerNodeKind.Action, "debug_log",
                            Arg("message", ConstString("标准技能预施法失败")))
                    }
                }
            };
        }

        /// <summary>Buff：叠层变化时用载荷字段演示数值比较。</summary>
        public static TriggerAuthoringModuleData BuildBuffModule()
        {
            return new TriggerAuthoringModuleData
            {
                ModuleId = "module.golden_buff",
                DisplayName = "标准增益效果示例",
                Kind = TriggerModuleKind.Buff,
                Triggers =
                {
                    new TriggerDefinitionData
                    {
                        Id = 201,
                        Name = "记录载荷中的增益效果变化",
                        Event = "buff.stack_changed",
                        Condition = Node(TriggerNodeKind.Condition, "arg_gt",
                            Arg("left", PayloadRef("buff_id", TriggerValueType.Integer)),
                            Arg("right", ConstNumber(0))),
                        Actions = Node(TriggerNodeKind.Action, "debug_log",
                            Arg("message", ConstString("载荷包含有效的增益效果 ID。")))
                    }
                }
            };
        }

        /// <summary>被动：受击后血量低于阈值时记录日志，演示可复用条件组。</summary>
        public static TriggerAuthoringModuleData BuildPassiveModule()
        {
            return new TriggerAuthoringModuleData
            {
                ModuleId = "module.golden_passive",
                DisplayName = "标准被动效果示例",
                Kind = TriggerModuleKind.Passive,
                ConditionGroups =
                {
                    new TriggerNodeGroupData
                    {
                        Id = "condition_group_low_health",
                        DisplayName = "低生命值",
                        Description = "事件目标生命值低于 100",
                        Root = Node(TriggerNodeKind.Condition, "arg_lt",
                            Arg("left", PayloadRef("target_hp", TriggerValueType.Number)),
                            Arg("right", ConstNumber(100)))
                    }
                },
                Triggers =
                {
                    new TriggerDefinitionData
                    {
                        Id = 301,
                        Name = "受伤后记录低生命值",
                        Event = "damage.apply.after",
                        Condition = new TriggerNodeData
                        {
                            Kind = TriggerNodeKind.Condition,
                            GroupReference = "condition_group_low_health"
                        },
                        Actions = new TriggerNodeData
                        {
                            Kind = TriggerNodeKind.Action,
                            Type = "seq",
                            Children =
                            {
                                Node(TriggerNodeKind.Action, "debug_log",
                                    Arg("message", ConstString("事件目标生命值低于阈值。")))
                            }
                        }
                    }
                }
            };
        }

        /// <summary>把 golden 模块落成资产并登记到所选 Project（创建在 Project 资产同目录）。</summary>
        [MenuItem("Assets/AbilityKit/触发器编辑/创建标准示例模块")]
        private static void CreateGoldenAssets()
        {
            var project = Selection.activeObject as TriggerAuthoringProjectAsset;
            if (project == null) return;
            var projectPath = AssetDatabase.GetAssetPath(project);
            var directory = string.IsNullOrEmpty(projectPath)
                ? "Assets"
                : System.IO.Path.GetDirectoryName(projectPath)?.Replace('\\', '/') ?? "Assets";

            var created = new List<UnityEngine.Object>();
            var examples = BuildAll();
            for (var i = 0; i < examples.Count; i++)
            {
                var data = examples[i];
                var asset = ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
                asset.name = data.ModuleId;
                asset.Module = data;
                var assetPath = AssetDatabase.GenerateUniqueAssetPath(directory + "/" + data.ModuleId + ".asset");
                AssetDatabase.CreateAsset(asset, assetPath);
                if (project != null) TriggerAuthoringProjectMembership.Assign(asset, project);
                created.Add(asset);
            }

            AssetDatabase.SaveAssets();
            if (created.Count > 0)
            {
                Selection.activeObject = created[0];
                EditorGUIUtility.PingObject(created[0]);
            }
            Debug.Log($"[TriggerAuthoring] Created {created.Count} golden example module(s) in '{directory}'.");
        }

        [MenuItem("Assets/AbilityKit/触发器编辑/创建标准示例模块", true)]
        private static bool CanCreateGoldenAssets()
        {
            return Selection.activeObject is TriggerAuthoringProjectAsset;
        }

        private static TriggerNodeData Node(TriggerNodeKind kind, string type, params TriggerArgumentData[] arguments)
        {
            return new TriggerNodeData
            {
                Kind = kind,
                Type = type,
                Arguments = new List<TriggerArgumentData>(arguments)
            };
        }

        private static TriggerArgumentData Arg(string name, TriggerValueRefData value)
        {
            return new TriggerArgumentData { Name = name, Value = value };
        }

        private static TriggerValueRefData ConstNumber(double value)
        {
            return new TriggerValueRefData { Source = TriggerValueSource.Constant, Type = TriggerValueType.Number, NumberValue = value };
        }

        private static TriggerValueRefData ConstString(string value)
        {
            return new TriggerValueRefData { Source = TriggerValueSource.Constant, Type = TriggerValueType.String, StringValue = value };
        }

        private static TriggerValueRefData PayloadRef(string path, TriggerValueType type)
        {
            return new TriggerValueRefData { Source = TriggerValueSource.Payload, Type = type, Path = path };
        }

        private static TriggerValueRefData LocalRef(string key, TriggerValueType type)
        {
            return new TriggerValueRefData { Source = TriggerValueSource.LocalBlackboard, Type = type, Path = key };
        }

        private static TriggerValueRefData GlobalRef(string key, TriggerValueType type)
        {
            return new TriggerValueRefData { Source = TriggerValueSource.GlobalBlackboard, Type = type, Path = key };
        }
    }
}
#endif
