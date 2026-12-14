#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 原用例工作区内的两种空间编辑模式，共用稿件、相机和各自的选择状态。
    /// </summary>
    internal sealed partial class SpatialWorkspace : IDisposable
    {
        private static readonly string[] Modes = { "空间编辑", "步骤列表" };
        private static readonly string[] Snaps = { "关闭", "0.25", "0.5", "1" };
        private static readonly float[] SnapValues = { 0, .25f, .5f, 1f };
        private readonly SpatialViewport _viewport = new SpatialViewport();
        private readonly SpatialTimeline _timeline = new SpatialTimeline();
        private BattleBlock? _objectSelection, _inputSelection;
        private int _projectedInput = -1;
        private (string Key, string Scope, bool IsActor)? _objectIdentity;
        private bool _showSteps, _compactInspector, _showNearby = true;
        private Vector2 _objectsScroll, _inspectorScroll;
        private int _snap = 2, _shortInputPane;
        private SpatialTool _placeTool = SpatialTool.Move, _aimTool = SpatialTool.Point;
        private IReadOnlyList<BattleScenarioEditorIntegration.HeroChoice>? _heroes;

        internal bool DrawSwitcher(bool input, bool canUndo, Action undo)
        {
            using var row = new EditorGUILayout.HorizontalScope(EditorStyles.toolbar);
            var next = GUILayout.Toolbar(_showSteps ? 1 : 0, Modes, EditorStyles.toolbarButton, GUILayout.Width(155));
            GUILayout.FlexibleSpace();
            GUILayout.Label(input ? "瞄准模式 · 不移动环境对象" : "环境模式 · 不改施法输入", EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(!canUndo))
                if (GUILayout.Button("撤销", EditorStyles.toolbarButton, GUILayout.Width(45))) undo();
            if ((next == 1) != _showSteps)
            {
                _showSteps = next == 1;
                CancelGestures();
                GUIUtility.ExitGUI();
            }
            return !_showSteps;
        }

        internal void Draw(float width, float availableHeight, SpatialDraft draft, bool inputMode, Action repaint)
        {
            var item = SelectedItem(draft);
            var input = SelectedInput(draft);
            if (input != null && !input.Supports(_aimTool))
                _aimTool = input.Supports(SpatialTool.Point) ? SpatialTool.Point : input.Supports(SpatialTool.Direction) ? SpatialTool.Direction : SpatialTool.Target;

            var shortInput = inputMode && availableHeight < 380;
            var timelineHeight = shortInput ? Mathf.Max(160, availableHeight - 52) : Mathf.Clamp(availableHeight * .4f, 180, 300);
            if (shortInput)
            {
                using var compact = new EditorGUILayout.HorizontalScope(EditorStyles.toolbar);
                var next = GUILayout.Toolbar(_shortInputPane, new[] { "时间轴", "3D 瞄准", "输入属性" }, EditorStyles.toolbarButton);
                if (next != _shortInputPane)
                {
                    _shortInputPane = next;
                    CancelGestures();
                    GUIUtility.ExitGUI();
                }
            }
            if (shortInput)
            {
                var paneHeight = Mathf.Max(136, availableHeight - 55);
                if (_shortInputPane == 1) DrawViewport(width - 14, paneHeight, draft, inputMode, item, input, repaint);
                else if (_shortInputPane == 2) DrawInspector(width - 14, paneHeight, draft, inputMode, item, input, repaint, includePicker: false);
                else DrawTimeline();
                return;
            }

            var wide = width >= 730;
            var height = Mathf.Clamp(availableHeight - (inputMode ? timelineHeight + 27 : 32), 138, 660);
            var listWidth = wide ? Mathf.Clamp(width * .205f, 148, 222) : 0;
            var detailsWidth = wide ? Mathf.Clamp(width * .252f, 202, 290) : 0;
            var centerWidth = width - listWidth - detailsWidth - (wide ? 20 : 8);
            if (!wide)
            {
                using var compact = new EditorGUILayout.HorizontalScope(EditorStyles.toolbar);
                var next = GUILayout.Toolbar(_compactInspector ? 1 : 0, new[] { "3D 视口", "属性与对象" }, EditorStyles.toolbarButton);
                if ((next == 1) != _compactInspector)
                {
                    _compactInspector = next == 1;
                    CancelGestures();
                    GUIUtility.ExitGUI();
                }
            }

            using (new EditorGUILayout.HorizontalScope(GUILayout.Height(height)))
            {
                if (wide) DrawObjects(listWidth, height, draft, inputMode, item);
                if (wide || !_compactInspector) DrawViewport(centerWidth, height, draft, inputMode, item, input, repaint);
                if (wide || _compactInspector) DrawInspector(wide ? detailsWidth : width - 8, height, draft, inputMode, item, input, repaint, includePicker: !wide);
            }
            if (inputMode) DrawTimeline();

            void DrawTimeline() => _timeline.Draw(timelineHeight, draft, input, ObjectName,
                value => SelectInput(draft, value), (time, actor) => AddInputMenu(draft, time, actor, repaint),
                (value, time) => SelectCreatedInput(draft.DuplicateInput(value, time), time, repaint), repaint);
        }

        private void DrawObjects(float width, float height, SpatialDraft draft, bool inputMode, SpatialDraft.Item? selected)
        {
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(width), GUILayout.Height(height));
            EditorGUILayout.LabelField("环境对象", EditorStyles.boldLabel);
            if (!inputMode) DrawAddObjects(draft);
            else EditorGUILayout.LabelField("摆位已锁定", EditorStyles.miniLabel);

            using var scroll = new EditorGUILayout.ScrollViewScope(_objectsScroll, GUILayout.MinHeight(35));
            _objectsScroll = scroll.scrollPosition;
            foreach (var item in draft.Items)
            {
                var active = ReferenceEquals(item.Block, selected?.Block);
                var label = ObjectName(item);
                var suffix = item.Position.HasValue ? item.Scope : item.Scope + " · 未提供坐标";
                if (GUILayout.Button(new GUIContent(label, suffix), active ? EditorStyles.miniButtonMid : EditorStyles.miniButton, GUILayout.Height(23)))
                {
                    if (!inputMode) SelectItem(item);
                    if (inputMode) _viewport.Frame(draft, item.Block);
                }
            }
            if (draft.Items.Length == 0) EditorGUILayout.LabelField("还没有空间对象。", EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawViewport(float width, float height, SpatialDraft draft, bool inputMode,
            SpatialDraft.Item? item, SpatialInput? input, Action repaint)
        {
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(width), GUILayout.Height(height));
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (inputMode)
                {
                    AimButton("落点", SpatialTool.Point);
                    AimButton("方向", SpatialTool.Direction);
                    AimButton("目标", SpatialTool.Target);
                }
                else
                {
                    ToolButton("移动", SpatialTool.Move, ref _placeTool);
                    ToolButton("尺寸", SpatialTool.Size, ref _placeTool);
                }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent("全景", "缩放到整个用例"), EditorStyles.toolbarButton, GUILayout.Width(42))) _viewport.Frame(draft);
                if (GUILayout.Button(new GUIContent("定位", "缩放到选中对象或施动者"), EditorStyles.toolbarButton, GUILayout.Width(42)))
                    _viewport.Frame(draft, inputMode ? draft.Actor(input?.Actor)?.Block : item?.Block);
                _snap = EditorGUILayout.Popup(_snap, Snaps, EditorStyles.toolbarPopup, GUILayout.Width(49));
            }

            var region = GUILayoutUtility.GetRect(50, Mathf.Max(82, height - 53), GUILayout.ExpandWidth(true));
            _viewport.Draw(region, draft, inputMode, inputMode ? _aimTool : _placeTool,
                inputMode ? draft.Actor(input?.Actor)?.Block : item?.Block, inputMode ? input : null, SnapValues[_snap],
                block =>
                {
                    var candidate = draft.Items.FirstOrDefault(value => ReferenceEquals(value.Block, block));
                    if (candidate != null) SelectItem(candidate);
                }, repaint, _timeline.PreviewCursor, _timeline.PreviewTime, _showNearby, value =>
                {
                    SelectInput(draft, value);
                    _timeline.RevealInput(value);
                });
            if (inputMode)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                GUILayout.Label(new GUIContent($"配置预览 · {_timeline.PreviewCursor} ms", "以编辑站位为参考，不模拟实际位置、命中或生效帧"), EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                var nearby = GUILayout.Toggle(_showNearby, new GUIContent("叠显邻近输入", $"游标前后 {SpatialPlanPreview.RadiusMs} ms；点击标签定位输入，点场地继续瞄准"),
                    EditorStyles.miniButton, GUILayout.Width(88));
                if (nearby != _showNearby) { _showNearby = nearby; repaint(); }
            }
            else GUILayout.Label(new GUIContent("选中英雄后拖 X/Z 手柄 · Y 在右侧输入", "右键旋转 · 中键平移 · 滚轮缩放 · Esc 取消未提交的拖动"), EditorStyles.miniLabel);

            void AimButton(string label, SpatialTool tool)
            {
                using var disabled = new EditorGUI.DisabledScope(input?.Supports(tool) != true || !input.Editable);
                ToolButton(label, tool, ref _aimTool);
            }
        }

        private static void ToolButton(string label, SpatialTool value, ref SpatialTool selected)
        {
            if (GUILayout.Toggle(selected == value, label, EditorStyles.toolbarButton, GUILayout.Width(42))) selected = value;
        }

        private void DrawInspector(float width, float height, SpatialDraft draft, bool inputMode,
            SpatialDraft.Item? item, SpatialInput? input, Action repaint, bool includePicker)
        {
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(width), GUILayout.Height(height));
            EditorGUILayout.LabelField(inputMode ? "输入检查器" : "对象检查器", EditorStyles.boldLabel);
            using var scroll = new EditorGUILayout.ScrollViewScope(_inspectorScroll, GUILayout.MinHeight(45));
            _inspectorScroll = scroll.scrollPosition;
            var previous = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 67;
            try
            {
                if (inputMode) DrawInput(draft, input);
                else
                {
                    if (includePicker)
                    {
                        DrawAddObjects(draft);
                        var index = Array.IndexOf(draft.Items, item);
                        var names = new[] { "选择对象…" }.Concat(draft.Items.Select(ObjectName)).ToArray();
                        var next = EditorGUILayout.Popup(index + 1, names) - 1;
                        if (next >= 0 && next != index) SelectItem(draft.Items[next]);
                    }
                    DrawItem(draft, item, repaint);
                }
            }
            finally { EditorGUIUtility.labelWidth = previous; }
        }

        private void DrawItem(SpatialDraft draft, SpatialDraft.Item? item, Action repaint)
        {
            if (item == null)
            {
                EditorGUILayout.HelpBox(draft.CanAddSetup ? "选择或添加对象，拖动摆位或输入精确数值。" : "此用例的环境来自共享场景或模板。", MessageType.None);
                return;
            }
            EditorGUILayout.LabelField(ObjectName(item), item.Scope, EditorStyles.miniBoldLabel);
            if (!item.Editable) EditorGUILayout.HelpBox("仅供参考。空间编辑不会写入引用场景或派生积木。", MessageType.Info);
            using var disabled = new EditorGUI.DisabledScope(!item.Editable);
            if (item.Position is { } position)
            {
                var moving = _viewport.TryPreviewMove(item, out var preview);
                using (new EditorGUI.DisabledScope(moving))
                {
                    var value = VectorFields(moving ? "位置 XYZ · 拖动预览" : "位置 XYZ", moving ? preview : position);
                    if (!moving && position != value && draft.Position(item, value)) repaint();
                }
            }
            else if (GUILayout.Button("设置位置（视口中心）", EditorStyles.miniButton)) draft.Position(item, _viewport.NewObjectPosition);

            if (item.Block is SpawnActorBlock actor)
                DrawActor(draft, item, actor, repaint);
            else if (item.Block is PlaceObstacleBlock obstacle)
            {
                var options = new[] { "箱体", "球体", "其他 / " + obstacle.Shape };
                var shape = obstacle.Shape == "box" ? 0 : obstacle.Shape == "sphere" ? 1 : 2;
                var next = EditorGUILayout.Popup("障碍形状", shape, options);
                if (next != shape && next < 2) draft.Edit(item, () => obstacle.Shape = next == 0 ? "box" : "sphere");
                var size = item.Size;
                var edited = VectorFields("尺寸 XYZ", size);
                if (edited != size) draft.Size(item, edited);
            }
        }

        private void DrawInput(SpatialDraft draft, SpatialInput? input)
        {
            if (input == null)
            {
                EditorGUILayout.HelpBox("从下方角色轨道选中一条输入，再在视口中设置落点、方向或目标。", MessageType.None);
                return;
            }
            var actor = draft.Actor(input.Actor);
            var name = actor != null ? ObjectName(actor) : input.Actor ?? "全局";
            EditorGUILayout.LabelField($"{input.Time} ms · {SpatialTimeline.Label(input)}", EditorStyles.miniBoldLabel);
            EditorGUILayout.LabelField(name, EditorStyles.miniLabel);
            if (!input.Editable) EditorGUILayout.HelpBox("模板展开结果只读，请回步骤列表编辑源积木。", MessageType.Info);
            using var disabled = new EditorGUI.DisabledScope(!input.Editable);
            var old = input.Time.GetValueOrDefault();
            var time = EditorGUILayout.DelayedIntField("时间 ms", old);
            if (time != old && draft.Time(input, Mathf.Max(0, time))) _timeline.SetCursor(time);
            if (input.Slot is int slot)
            {
                var next = EditorGUILayout.DelayedIntField("技能槽位", slot);
                if (next >= 0 && next != slot) draft.Edit(input, () => input.SetSlot(next));
            }

            if (input.Supports(SpatialTool.Target))
            {
                var aliases = new[] { input.Block is CastSkillBlock ? "选择目标…" : "（未指定）" }
                    .Concat(draft.Items.Where(item => item.IsActor).Select(item => item.Key).Distinct()).ToArray();
                if (input.Target is { Length: > 0 } target && !aliases.Contains(target)) aliases = aliases.Append(target).ToArray();
                var index = Mathf.Max(0, Array.IndexOf(aliases, input.Target));
                var next = EditorGUILayout.Popup("目标角色", index, aliases);
                if (next != index && (next > 0 || input.Block is not CastSkillBlock))
                    draft.Aim(input, SpatialTool.Target, Vector3.zero, next > 0 ? aliases[next] : null);
            }
            DrawOptional("落点 XYZ", SpatialTool.Point, input.Point);
            DrawOptional("方向 XYZ", SpatialTool.Direction, input.Direction);
            EditorGUILayout.LabelField("实际生效帧以运行结果为准。", EditorStyles.wordWrappedMiniLabel);

            void DrawOptional(string label, SpatialTool tool, Vector3? value)
            {
                if (!input.Supports(tool)) return;
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(label, EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    var enabled = EditorGUILayout.ToggleLeft("指定", value.HasValue, GUILayout.Width(48));
                    if (enabled != value.HasValue)
                    {
                        Vector3? edited = enabled ? tool == SpatialTool.Point ? draft.Actor(input.Actor)?.Position ?? Vector3.zero : Vector3.forward : null;
                        draft.Edit(input, () => { if (tool == SpatialTool.Point) input.SetPoint(edited); else input.SetDirection(edited); });
                    }
                }
                if (!value.HasValue) return;
                var vector = VectorFields(null, value.Value);
                if (vector != value.Value) draft.Aim(input, tool, vector);
            }
        }

        private static Vector3 VectorFields(string? label, Vector3 vector)
        {
            if (label != null) EditorGUILayout.LabelField(label, EditorStyles.miniLabel);
            using var row = new EditorGUILayout.HorizontalScope();
            return new Vector3(Field("X", vector.x), Field("Y", vector.y), Field("Z", vector.z));

            float Field(string axis, float value)
            {
                GUILayout.Label(axis, EditorStyles.miniLabel, GUILayout.Width(10));
                return EditorGUILayout.DelayedFloatField(value, GUILayout.MinWidth(24));
            }
        }

        private void DrawAddObjects(SpatialDraft draft)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            using var disabled = new EditorGUI.DisabledScope(!draft.CanAddSetup);
            if (GUILayout.Button(new GUIContent("＋ 英雄", "添加到本用例，不修改共享场景"), EditorStyles.miniButton))
            {
                var menu = new GenericMenu();
                foreach (var hero in Heroes())
                    menu.AddItem(new GUIContent($"{hero.Name.Replace('/', '／')}  #{hero.Id}"), false,
                        () => SelectCreatedObject(draft.AddActor(_viewport.NewObjectPosition, hero.Id, hero.Attributes)));
                if (menu.GetItemCount() > 0) menu.AddSeparator("");
                menu.AddItem(new GUIContent("手动填写英雄 ID"), false, () => SelectCreatedObject(draft.AddActor(_viewport.NewObjectPosition)));
                menu.ShowAsContext();
            }
            if (GUILayout.Button("＋ 障碍", EditorStyles.miniButton))
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("墙体（箱体）"), false, () => SelectCreatedObject(draft.AddObstacle(_viewport.NewObjectPosition + Vector3.up, "box")));
                menu.AddItem(new GUIContent("球体"), false, () => SelectCreatedObject(draft.AddObstacle(_viewport.NewObjectPosition + Vector3.up, "sphere")));
                menu.ShowAsContext();
            }
        }

        private void AddInputMenu(SpatialDraft draft, int time, string? lane, Action repaint)
        {
            var menu = new GenericMenu();
            menu.AddDisabledItem(new GUIContent($"{time} ms · {(lane == null ? "添加计划输入" : "轨道 " + lane)}"));
            menu.AddSeparator("");
            foreach (var actor in draft.Items.Where(item => item.IsActor && !string.IsNullOrEmpty(item.Key) && (lane == null || item.Key == lane))
                .GroupBy(item => item.Key).Select(group => group.First()))
            {
                var prefix = lane == null ? ObjectName(actor).Replace('/', '／') + "/" : "";
                menu.AddItem(new GUIContent(prefix + "施放技能"), false, () => Add(actor.Key, "cast_skill"));
                menu.AddItem(new GUIContent(prefix + "移动到"), false, () => Add(actor.Key, "move_to"));
                menu.AddItem(new GUIContent(prefix + "方向移动"), false, () => Add(actor.Key, "move_direction"));
            }
            menu.ShowAsContext();

            void Add(string alias, string action) => SelectCreatedInput(draft.AddInput(alias, action, time), time, repaint);
        }

        private void SelectCreatedInput(BattleBlock? block, int time, Action repaint)
        {
            if (block == null) return;
            _projectedInput = -1;
            _inputSelection = block;
            _timeline.SetCursor(time);
            repaint();
        }

        private IReadOnlyList<BattleScenarioEditorIntegration.HeroChoice> Heroes()
        {
            if (_heroes != null) return _heroes;
            try { return _heroes = BattleScenarioEditorIntegration.SpatialHeroCatalog?.Invoke() ?? Array.Empty<BattleScenarioEditorIntegration.HeroChoice>(); }
            catch (Exception error)
            {
                Debug.LogWarning($"战斗用例无法载入空间编辑英雄目录，可手动输入英雄 ID：{error.Message}");
                return _heroes = Array.Empty<BattleScenarioEditorIntegration.HeroChoice>();
            }
        }

        private string ObjectName(SpatialDraft.Item item)
        {
            if (item.Block is not SpawnActorBlock actor) return string.IsNullOrEmpty(item.Key) ? "未命名障碍" : item.Key;
            var hero = Heroes().FirstOrDefault(value => value.Id == actor.HeroId);
            return string.IsNullOrEmpty(hero.Name) ? $"{item.Key}  #{actor.HeroId}" : $"{hero.Name} · {item.Key}";
        }

        private SpatialDraft.Item? SelectedItem(SpatialDraft draft)
        {
            var item = draft.Items.FirstOrDefault(value => ReferenceEquals(value.Block, _objectSelection)) ??
                draft.Items.FirstOrDefault(value => _objectIdentity == (value.Key, value.Scope, value.IsActor));
            if (item != null) SelectItem(item);
            return item;
        }

        private void SelectItem(SpatialDraft.Item item)
        {
            _objectSelection = item.Block;
            _objectIdentity = (item.Key, item.Scope, item.IsActor);
        }

        private void SelectCreatedObject(BattleBlock? block)
        {
            if (block == null) return;
            _objectSelection = block;
            _objectIdentity = null;
        }

        private SpatialInput? SelectedInput(SpatialDraft draft) => draft.Inputs.FirstOrDefault(input => ReferenceEquals(input.Block, _inputSelection)) ??
            (_projectedInput >= 0 && _projectedInput < draft.Inputs.Length && !draft.Inputs[_projectedInput].Editable ? draft.Inputs[_projectedInput] : null);

        private void SelectInput(SpatialDraft draft, SpatialInput input)
        {
            _inputSelection = input.Block;
            _projectedInput = input.Editable ? -1 : Array.IndexOf(draft.Inputs, input);
        }

        internal void CancelGestures()
        {
            _timeline.Cancel();
            _viewport.Cancel();
        }

        internal void ShowSteps()
        {
            CancelGestures();
            _showSteps = true;
        }

        /// <summary>
        /// 切换用例或关闭编辑器时释放独立预览。
        /// </summary>
        public void Dispose()
        {
            CancelGestures();
            _viewport.Dispose();
        }
    }
}
#endif
