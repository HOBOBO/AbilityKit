#if UNITY_EDITOR
#nullable enable annotations
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    public sealed partial class BattleScenarioWindow
    {
        internal static IReadOnlyList<(string Label, LocalStateSyncReplay.SkillReplayCase Recipe, string? Hint)> StateSyncShowcases { get; } = Array.AsReadOnly(new[]
        {
            ("01 拉克丝 Q · 取消前摇，继续转向", LocalStateSyncReplay.SkillReplayCase.BattleCastMoveRejectBeforeRelease,
                "右轨先抬手，权威还没确认。纠偏时右轨直接取消 Q、保留待确认的转向；可点「纠偏前后」对比。"),
            ("02A 安妮火球 · 预测吻合，连续飞行", LocalStateSyncReplay.SkillReplayCase.BattleFlightMatch,
                "看右轨先飞、左轨后出现。同 Tick 交付前后，右轨火球不跳位置、不重新起飞。"),
            ("02B 安妮火球 · 位置偏差，追平后接续", LocalStateSyncReplay.SkillReplayCase.BattleFlightRestore,
                "右轨先飞但位置有偏差；权威截面到达时直接切到同 Tick 的正确位置，再继续飞行。"),
            ("02C 安妮火球 · 误发射，追平后撤销", LocalStateSyncReplay.SkillReplayCase.BattleFlightReject,
                "右轨先飞，左轨没有火球；权威确认该次发射无效后，右轨撤销火球并继续推进。"),
            ("02D 安妮火球 · 提前退场，追平后恢复", LocalStateSyncReplay.SkillReplayCase.BattleFlightRestoreAfterExpiry,
                "右轨火球先到期消失；权威截面仍有同一枚火球，右轨直接在追平后的位置恢复飞行。"),
            ("03 金克丝 W · 第一次被否决，补按在重演中起手", LocalStateSyncReplay.SkillReplayCase.BattleCastRetryWindup,
                "右轨先看到首次 W 前摇；纠偏后直接显示补按 W 已追平的前摇。恢复和补按时机可在「逐 Tick 检查」查看。"),
            ("04A 酒桶 E · 预测吻合，继续冲刺", LocalStateSyncReplay.SkillReplayCase.BattleSkillMotionMatch,
                "右轨先冲刺，暗轨只显示已提交快照。Tick 14 收到施法前截面，右轨无跳变续跑；Tick 15 确认在途状态，Tick 434 确认终点。"),
            ("04B 酒桶 E · 首次否决，改向追平", LocalStateSyncReplay.SkillReplayCase.BattleSkillMotionReject,
                "右轨先向前冲。Tick 17 否决首次 E，右轨直接切到追平后的横向冲刺；Tick 18 无跳变确认在途状态，Tick 434 确认终点。"),
            ("05 安妮 W × 酒桶 E · 起手被权威拦截", LocalStateSyncReplay.SkillReplayCase.BattleCastDeniedByOpponent,
                "右轨先预测安妮抬手；权威侧酒桶 E 已命中并拦截 W。迟到截面到达时，右轨直接切换到追平后的姿态，不补放 W。"),
            ("06A 远端移动 · 方向吻合", LocalStateSyncReplay.SkillReplayCase.RemoteDirectionMatch,
                "右轨沿已知方向继续走。迟到截面到达后，同 Tick 的预测不跳位，再继续一步。"),
            ("06B 远端移动 · 迟到反向", LocalStateSyncReplay.SkillReplayCase.RemoteDirectionReverse,
                "左轨已反向，右轨暂沿旧方向。交付后右轨直接切到追平的位置、继续反向移动；观测超期后只看权威。"),
            ("07A 远端角色换员 · 追平发布", LocalStateSyncReplay.SkillReplayCase.RosterReplacement,
                "Tick 14 收到 Tick 12 的新名单：暗轨和预测轨都显示新成员，预测轨直接从追平位置继续。"),
            ("07B 远端角色换员 · 预测暂停", LocalStateSyncReplay.SkillReplayCase.RosterReplacementMissingProof,
                "缺少输入终结证明时只保留暗轨；下一次有效交付恢复预测。旧成员不会继续出现在预测轨。"),
            ("08 固定名单与安妮火球 · 追平后恢复", LocalStateSyncReplay.SkillReplayCase.FixedRosterFlight,
                "预测火球提前退场。Tick 14 收到 Tick 12 的固定名单与在途火球，右轨直接从追平后的位置继续飞行。"),
            ("09A 安妮火球 · 命中吻合，等待伤害确认", LocalStateSyncReplay.SkillReplayCase.FirstHitMatch,
                "预测火球先命中退场，但目标生命值仍取暗轨。收到已结算的权威快照后才确认伤害。"),
            ("09B 安妮火球 · 误判命中，恢复飞行", LocalStateSyncReplay.SkillReplayCase.FirstHitCorrection,
                "权威目标偏离弹道。交付后预测轨直接恢复当前 Tick 的火球，而不是从权威锚点重新播放。"),
            ("诊断配方/权威确认 · 保留 W 冷却，重演 E", LocalStateSyncReplay.SkillReplayCase.BattleCastConfirmed, null),
            ("诊断配方/权威拒绝 · 撤销 W，重演 E", LocalStateSyncReplay.SkillReplayCase.BattleCastRejected, null),
            ("诊断配方/安妮火球（本地配方）/重演未确认输入并生成", LocalStateSyncReplay.SkillReplayCase.BattleFlightReplay, null),
        });

        private void DrawStateSyncSamplesToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("状态同步复现样例", EditorStyles.miniBoldLabel);
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button(new GUIContent("选样例", "选择后自动预览；需要时可切换逐 Tick 检查"), EditorStyles.toolbarDropDown))
                        DrawStateSyncSampleMenu(GUILayoutUtility.GetLastRect());
                    GUILayout.Space(12);
                    if (GUILayout.Button(new GUIContent("导入验收…", "只读打开本项目测试导出的回放，不执行当前草稿"), EditorStyles.toolbarButton))
                        ImportStateSyncReplay();
                }
                GUILayout.FlexibleSpace();
                GUILayout.Label("本地运行 · 不修改草稿", EditorStyles.miniLabel);
            }
        }

        private void DrawStateSyncSampleMenu(Rect anchor)
        {
            var menu = new GenericMenu();
            var canCapture = BattleScenarioEditorIntegration.PrepareStateSyncSkillReplay != null ||
                BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay != null;
            for (var index = 0; index < StateSyncShowcases.Count; index++)
            {
                var selection = index;
                var item = new GUIContent(StateSyncShowcases[index].Label);
                if (canCapture)
                    menu.AddItem(item, false, () => OpenStateSyncShowcase(selection));
                else
                    menu.AddDisabledItem(item);
            }
            menu.DropDown(anchor);
        }

        internal BattleScenarioLocalReplayWindow? OpenStateSyncShowcase(int selection)
        {
            var prepare = BattleScenarioEditorIntegration.PrepareStateSyncSkillReplay;
            var capture = BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay;
            if (prepare == null && capture == null) return null;
            var sample = StateSyncShowcases[selection];
            var window = BattleScenarioLocalReplayWindow.OpenShowcasePreparation(Record(), sample.Label, sample.Hint);
            _result = "已打开本地样例预览，录制状态见预览窗口；未修改草稿。";
            return window;

            IEnumerable<LocalStateSyncReplay?> Record()
            {
                if (prepare != null)
                {
                    foreach (var step in prepare(sample.Recipe)) yield return step;
                }
                else yield return capture!(sample.Recipe);
            }
        }

        private void DrawDraftReplayMenu()
        {
            if (!GUILayout.Button(new GUIContent("纠偏演练", "使用当前草稿生成离线演练，或载入一份可编辑样例"),
                    EditorStyles.toolbarDropDown, GUILayout.Width(84)))
                return;

            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("从当前草稿回放"), false, PreviewCorrectionDraft);
            menu.AddItem(new GUIContent("载入纠偏样例…"), false, LoadCorrectionRecipe);
            menu.DropDown(GUILayoutUtility.GetLastRect());
        }

        private void LoadCorrectionRecipe()
        {
            if (IsDraftDirty() && !EditorUtility.DisplayDialog("载入纠偏样例",
                "当前修改尚未保存。要放弃修改并载入一份样例草稿吗？", "放弃并载入", "取消"))
                return;

            LoadDocument(LocalCorrectionPreview.CreateRecipe(), string.Empty, string.Empty, null);
            _savedCaseSource = null;
            _savedScenePath = string.Empty;
            _savedSceneSource = null;
            _undoStack.Clear();
            ClearWorkspaceReport();
            _result = "已载入本地纠偏草稿。修改移动量、交付时间或权威位置后，选择「纠偏演练 → 从当前草稿回放」。";
        }

        private void PreviewCorrectionDraft()
        {
            try
            {
                var scenario = CompileCurrent();
                var frames = LocalCorrectionPreview.Compile(scenario);
                BattleScenarioLocalReplayWindow.Open(scenario.CaseId, frames);
                _result = $"已从当前草稿生成 {frames.Count} 个回放步骤，不改写资产。";
            }
            catch (Exception error)
            {
                _result = "草稿演练未启动：" + error.Message + " 可从「纠偏演练」载入可编辑样例。";
            }
        }

        private void ImportStateSyncReplay()
        {
            var replay = BattleScenarioLocalReplayWindow.SelectAcceptance(out var source, out var error);
            if (replay != null)
            {
                BattleScenarioLocalReplayWindow.OpenAcceptance(replay, source);
                _result = $"已加载 {replay.CaseId} / {replay.Variant} 的 {replay.Checkpoints.Length} 个检查点，未运行场景或改写草稿。";
            }
            else if (error != null)
                _result = error;
        }

        private static void DrawCorrectionCommand(CommandBlock command)
        {
            command.AtMs = EditorGUILayout.IntField("虚拟时间 (ms)", command.AtMs);
            if (command.Name == LocalCorrectionPreview.Move)
            {
                DrawPreviewParameter(command, LocalCorrectionPreview.Delta, "移动量");
                return;
            }
            DrawPreviewParameter(command, LocalCorrectionPreview.AnchorTick, "权威锚点 Tick");
            DrawPreviewParameter(command, LocalCorrectionPreview.Position, "权威位置");
        }

        private static void DrawPreviewParameter(CommandBlock command, string key, string label)
        {
            command.Parameters.TryGetValue(key, out var previous);
            EditorGUI.BeginChangeCheck();
            var value = EditorGUILayout.TextField(label, previous ?? string.Empty);
            if (EditorGUI.EndChangeCheck())
                command.Parameters = new Dictionary<string, string>(command.Parameters, StringComparer.Ordinal) { [key] = value };
        }
    }
}
#endif
