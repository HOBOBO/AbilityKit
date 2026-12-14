using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AbilityKit.ProtocolEditor.Schema;
using AbilityKit.Editor.Platform.Diagnostics;
using AbilityKit.Editor.Platform.UI;
using UnityEditor;
using UnityEngine;

#pragma warning disable CS0618 // ProtocolDefinition 已冻结为一次性迁移读取专用。

namespace AbilityKit.ProtocolEditor.UI
{
    /// <summary>
    /// 旧 ScriptableObject 协议定义（ProtocolDefinition）与代码生成双轨入口已于 2026-08 冻结。
    /// 本窗口是唯一保留的入口：只读取既有 ProtocolDefinition 资产，
    /// 通过官方 CatalogCompiler 写入 YAML catalog，完成一次性迁移后即可删除旧资产。
    /// 日常协议定义、校验与导出使用正式的「协议工作台」。
    /// </summary>
    public sealed class LegacyProtocolDefinitionMigrationWindow : EditorWindow
    {
        internal const string MigrationMenuPath = "Tools/AbilityKit/框架/协议/迁移旧协议定义（一次性）";

        private ProtocolDefinition _definition;
        private string _projectId = "migrated";
        private string _catalogId = "";
        private string _domain = "";
        private string _status = string.Empty;
        private MessageType _statusType = MessageType.Info;
        private Vector2 _statusScroll;

        [MenuItem(MigrationMenuPath)]
        private static void Open()
        {
            var window = GetWindow<LegacyProtocolDefinitionMigrationWindow>("旧版 ProtocolDefinition 迁移");
            window.minSize = new Vector2(520f, 420f);
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "旧版 ScriptableObject 协议定义及代码生成器已冻结，由 YAML 协议工作区替代。" +
                "此一次性迁移窗口仅读取既有 ProtocolDefinition 资产，通过正式编译器写入 YAML 协议目录。" +
                "此入口不生成 C# 代码，MemoryPack DTO 与操作码生成功能已移除。",
                MessageType.Warning);

            _definition = (ProtocolDefinition)EditorGUILayout.ObjectField(
                "旧版定义", _definition, typeof(ProtocolDefinition), false);

            if (_definition == null)
            {
                if (GUILayout.Button("打开协议工作区（正式入口）")) OpenWorkspace();
                return;
            }

            EditorGUILayout.LabelField("RegistryId", _definition.RegistryId);
            if (string.IsNullOrEmpty(_domain)) _domain = string.IsNullOrWhiteSpace(_definition.Domain) ? "legacy" : _definition.Domain.Trim();
            _projectId = EditorGUILayout.TextField("项目 ID", _projectId);
            _domain = EditorGUILayout.TextField("业务域", _domain);
            if (string.IsNullOrWhiteSpace(_catalogId))
            {
                _catalogId = string.IsNullOrWhiteSpace(_definition.RegistryId)
                    ? _projectId.Trim() + "." + _domain
                    : _definition.RegistryId.Trim();
            }
            _catalogId = EditorGUILayout.TextField("协议目录 ID", _catalogId);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"资产消息数：{SafeCount(_definition)}", EditorStyles.miniLabel);

            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_projectId) || string.IsNullOrWhiteSpace(_domain)))
            {
                if (GUILayout.Button("迁移到 YAML 协议目录……", GUILayout.Height(28f))) Migrate();
            }

            EditorGUILayout.Space(4f);
            if (GUILayout.Button("打开协议工作区（正式入口）")) OpenWorkspace();

            if (!string.IsNullOrEmpty(_status))
            {
                EditorGUILayout.Space(4f);
                _statusScroll = EditorGUILayout.BeginScrollView(_statusScroll, GUILayout.Height(90f));
                EditorGUILayout.HelpBox(_status, _statusType);
                EditorGUILayout.EndScrollView();
            }
        }

        private static int SafeCount(ProtocolDefinition definition) =>
            definition?.Messages?.Count ?? 0;

        private void Migrate()
        {
            var path = EditorUtility.SaveFilePanel(
                "迁移到 YAML 协议目录",
                Path.Combine(ProtocolCompilerBridge.RepositoryRoot, "Protocols", "Catalogs"),
                (_projectId.Trim() + "." + _domain).Replace(' ', '_') + ".protocol",
                "yaml");
            if (string.IsNullOrEmpty(path)) return;
            // 工作台按 *.protocol.yaml 扫描 Catalogs，归一化保存路径避免 SaveFilePanel 丢掉后缀。
            if (path.EndsWith(".protocol.yaml", StringComparison.OrdinalIgnoreCase)) { }
            else if (path.EndsWith(".protocol", StringComparison.OrdinalIgnoreCase)) path += ".yaml";
            else path += ".protocol.yaml";

            var (catalog, skipped) = BuildCatalog(path);
            if (catalog.messages.Length == 0 && skipped.Count > 0)
            {
                _status = "没有可迁移消息（全部已跳过）：\n" + string.Join("\n", skipped);
                _statusType = MessageType.Error;
                return;
            }

            if (ProtocolCompilerBridge.WriteCatalog(catalog, out var status))
            {
                AssetDatabase.Refresh();
                _status = (string.IsNullOrWhiteSpace(status) ? "协议目录已写入。" : status.Trim()) +
                          "\n目标：" + path +
                          (skipped.Count > 0 ? "\n跳过的消息：\n" + string.Join("\n", skipped) : string.Empty) +
                          "\n下一步：打开协议工作区检查，然后删除旧资产。";
                _statusType = MessageType.Info;
            }
            else
            {
                _status = (string.IsNullOrWhiteSpace(status) ? "迁移失败。" : status.Trim()) +
                          (skipped.Count > 0 ? "\n跳过的消息：\n" + string.Join("\n", skipped) : string.Empty);
                _statusType = MessageType.Error;
            }
        }

        private (ProtocolCatalogDto catalog, List<string> skipped) BuildCatalog(string targetPath)
        {
            var messages = new List<ProtocolMessageDto>();
            var skipped = new List<string>();
            var usedIds = new HashSet<string>(StringComparer.Ordinal);

            if (_definition.Messages != null)
            {
                foreach (var message in _definition.Messages)
                {
                    if (message == null) continue;

                    if (string.IsNullOrWhiteSpace(message.Name) ||
                        string.IsNullOrWhiteSpace(message.PayloadTypeName) ||
                        message.OpCode <= 0)
                    {
                        skipped.Add($"'{message?.Name ?? "<null>"}' (opCode={message?.OpCode ?? 0}) — needs a name, a payload type and a positive opCode.");
                        continue;
                    }

                    var id = message.Name.Trim();
                    var suffix = 2;
                    while (!usedIds.Add(id)) id = message.Name.Trim() + "_" + suffix++;

                    messages.Add(new ProtocolMessageDto
                    {
                        id = id,
                        opCode = (uint)message.OpCode,
                        direction = MapDirection(message.Channel),
                        kind = MapKind(message.Channel),
                        payloadType = message.PayloadTypeName.Trim(),
                        codec = MapCodec(message.Backend),
                        reliability = "reliable",
                        response = string.Empty,
                        minimumSchemaVersion = 1,
                        maximumSchemaVersion = 1,
                        maximumPayloadBytes = 1048576,
                        captureSampleRate = 1d,
                        sensitiveFields = Array.Empty<string>()
                    });
                }
            }

            var catalog = new ProtocolCatalogDto
            {
                // ProtocolCompilerBridge.WriteCatalog 以 sourcePath 作为 YAML 输出路径。
                sourcePath = targetPath,
                schemaVersion = 1,
                catalogId = _catalogId.Trim(),
                projectId = _projectId.Trim(),
                domain = _domain.Trim(),
                revision = 1,
                defaultCodec = "memorypack",
                messages = messages.ToArray()
            };
            return (catalog, skipped);
        }

        private static string MapDirection(ProtocolDefinition.ChannelKind channel) => channel switch
        {
            ProtocolDefinition.ChannelKind.SnapshotDecoder => "s2c",
            ProtocolDefinition.ChannelKind.SnapshotCmdHandler => "c2s",
            _ => "bidirectional"
        };

        private static string MapKind(ProtocolDefinition.ChannelKind channel) => channel switch
        {
            ProtocolDefinition.ChannelKind.SnapshotDecoder => "push",
            ProtocolDefinition.ChannelKind.SnapshotCmdHandler => "request",
            _ => "event"
        };

        private static string MapCodec(ProtocolDefinition.CodecBackend backend) => backend switch
        {
            ProtocolDefinition.CodecBackend.CustomBinary => "custom-binary",
            ProtocolDefinition.CodecBackend.Protobuf => "protobuf",
            // 旧 Json backend 在 YAML 工作台没有对应 codec，落到默认 memorypack，迁移后需人工复核。
            _ => "memorypack"
        };

        private static void OpenWorkspace() =>
            EditorApplication.ExecuteMenuItem(ProtocolWorkspaceWindow.MenuPath);
    }

    public sealed class ProtocolWorkspaceWindow : EditorWindow
    {
        internal const string MenuPath = "Tools/AbilityKit/框架/协议/协议工作台";
        private static readonly string[] Tabs = { "协议目录", "线协议结构", "生成代码" };
        private static readonly string[] YamlViews = { "待保存 YAML", "加载时原文" };
        private static readonly string[] Directions = { "c2s", "s2c", "bidirectional" };
        private static readonly string[] DirectionLabels = { "客户端 → 服务端", "服务端 → 客户端", "双向" };
        private static readonly string[] Kinds = { "request", "response", "push", "event" };
        private static readonly string[] KindLabels = { "请求", "响应", "推送", "事件" };
        private static readonly string[] MessageDirectionFilters = { "全部方向", "客户端发送（C→S）", "客户端接收（S→C）", "双向" };
        private static readonly string[] MessageKindFilters = { "全部类型", "请求", "响应", "推送", "事件" };
        private static readonly string[] Reliabilities = { "reliable", "realtime" };
        private static readonly string[] ReliabilityLabels = { "可靠", "实时" };
        private static readonly string[] ScalarTypes =
        {
            "bool", "uint8", "int32", "int64", "uint32", "uint64", "float", "double", "string", "bytes"
        };
        private static readonly string[] MemoryPackModes = { "version-tolerant", "sequential" };
        private static readonly string[] DeclarationKinds = { "class", "struct" };
        private static readonly string[] MemberStyles = { "property", "field" };

        private ProtocolWorkspaceDto _workspace;
        private Vector2 _leftScroll;
        private Vector2 _contentScroll;
        private Vector2 _messageDetailScroll;
        private Vector2 _wireNavigationScroll;
        private readonly HashSet<string> _collapsedNavigation = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _customMessageGroups = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _wireGroupsByType = new Dictionary<string, string>(StringComparer.Ordinal);
        private int _tab;
        private int _catalogIndex;
        private int _messageIndex;
        private int _wireSchemaIndex;
        private int _wireFieldIndex;
        private int _exportProjectIndex;
        private string _exportFolder = "";
        private string _exportNamespace = "AbilityKit.Protocol.Generated";
        private bool _includeUnreferenced;
        private bool _strictExport;
        private bool _dirty;
        private string _messageSearch = string.Empty;
        private int _messageDirectionFilter;
        private int _messageKindFilter;
        private bool _showCatalogSettings;
        private bool _showAdvancedMessageSettings;
        private bool _revealSelectedMessage = true;
        private string _typeSearch = string.Empty;
        private ProtocolYamlPreview _yamlPreview;
        private Dictionary<string, string> _sourceSnapshots = new Dictionary<string, string>(StringComparer.Ordinal);
        private Vector2 _yamlScroll;
        private int _yamlView;
        private string _status = "工作区尚未加载。";
        private MessageType _statusType = MessageType.Info;

        [MenuItem(MenuPath)]
        private static void OpenWorkspace()
        {
            var window = GetWindow<ProtocolWorkspaceWindow>("协议工作区");
            window.minSize = new Vector2(980f, 620f);
            window.Show();
        }

        private void OnEnable()
        {
            if (string.IsNullOrEmpty(_exportFolder))
                _exportFolder = Path.Combine(ProtocolCompilerBridge.RepositoryRoot, "local", "ProtocolExports");
            Reload();
        }

        private void OnGUI()
        {
            if (_yamlPreview != null)
            {
                DrawYamlPreview();
                return;
            }
            DrawToolbar();
            if (_workspace == null)
            {
                EditorGUILayout.HelpBox(_status, _statusType);
                return;
            }

            var nextTab = GUILayout.Toolbar(_tab, Tabs, GUILayout.Height(24f));
            if (nextTab != _tab && CanSwitchDocument())
            {
                _tab = nextTab;
                _contentScroll = Vector2.zero;
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.Space(4f);
            switch (_tab)
            {
                case 0: DrawCatalogs(); break;
                case 1: DrawWireSchemas(); break;
                default: DrawExport(); break;
            }

            EditorGUILayout.Space(4f);
            EditorGUILayout.HelpBox(_status, _statusType);
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("重新加载", EditorStyles.toolbarButton, GUILayout.Width(68f)))
                    Reload();
                using (new EditorGUI.DisabledScope(_workspace == null || _tab > 1 ||
                    (_tab == 0 ? SelectedCatalog() == null : SelectedWireSchema() == null)))
                {
                    if (GUILayout.Button("预览 YAML", EditorStyles.toolbarButton, GUILayout.Width(76f)))
                        PreviewSelected();
                    using (new EditorGUI.DisabledScope(!_dirty))
                        if (GUILayout.Button("保存 YAML", EditorStyles.toolbarButton, GUILayout.Width(76f)))
                        {
                            SaveSelected();
                            GUIUtility.ExitGUI();
                        }
                }
                if (GUILayout.Button("编译协议目录", EditorStyles.toolbarButton, GUILayout.Width(112f)))
                    CompileCatalogs();
                GUILayout.Space(8f);
                using (new EditorGUI.DisabledScope(_workspace == null || _workspace.diagnostics.Length == 0))
                {
                    var diagnosticCount = _workspace == null ? 0 : _workspace.diagnostics.Length;
                    if (GUILayout.Button("诊断 (" + diagnosticCount + ")", EditorStyles.toolbarButton, GUILayout.Width(110f)))
                        ShowDiagnostics();
                }
                GUILayout.Space(8f);
                GUILayout.Label(WorkspaceSummary(), EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (_dirty) GUILayout.Label("已修改", EditorStyles.miniBoldLabel);
            }
        }

        private void DrawCatalogs()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawCatalogList();
                GUILayout.Space(8f);
                using (new EditorGUILayout.VerticalScope()) DrawCatalogInspector();
            }
        }

        private void DrawCatalogList()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(208f)))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("项目 / 协议目录", EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("+", GUILayout.Width(28f)) && CanSwitchDocument()) CreateCatalog();
                }
                _leftScroll = EditorGUILayout.BeginScrollView(_leftScroll);
                var projects = _workspace.catalogs.Select((catalog, index) => (Catalog: catalog, Index: index))
                    .GroupBy(entry => entry.Catalog.projectId).OrderBy(group => group.Key, StringComparer.Ordinal);
                foreach (var project in projects)
                {
                    if (!NavigationFoldout("catalog/project/" + project.Key, project.Key, project.Count())) continue;
                    foreach (var entry in project)
                    {
                        var selected = entry.Index == _catalogIndex;
                        var item = entry.Catalog;
                        var label = $"{item.catalogId}\n{item.domain} · 修订 {item.revision} · {item.messages.Length} 条消息";
                        if (NavigationRow(selected, label, item.sourcePath, 1) && !selected)
                            SelectCatalogFromNavigation(item.sourcePath);
                    }
                }
                EditorGUILayout.EndScrollView();
            }
        }

        private void DrawCatalogInspector()
        {
            var catalog = SelectedCatalog();
            if (catalog == null)
            {
                GUILayout.Label("尚未选择协议目录。");
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _showCatalogSettings = EditorGUILayout.Foldout(_showCatalogSettings,
                    new GUIContent(catalog.catalogId, "展开协议目录配置"), true, EditorStyles.foldout);
                GUILayout.Label($"{catalog.domain}  ·  修订 {catalog.revision}  ·  {catalog.defaultCodec}", EditorStyles.miniLabel);
                if (GUILayout.Button("打开 YAML", GUILayout.Width(90f))) OpenSource(catalog.sourcePath);
            }
            if (_showCatalogSettings) DrawCatalogSettings(catalog);
            EditorGUILayout.Space(4f);

            _messageIndex = Mathf.Clamp(_messageIndex, 0, Mathf.Max(0, catalog.messages.Length - 1));
            var selected = catalog.messages.Length == 0 ? null : catalog.messages[_messageIndex];
            using (new EditorGUILayout.HorizontalScope())
            {
                var listWidth = Mathf.Clamp((position.width - 224f) * 0.43f, 292f, 510f);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(listWidth))) DrawMessageList(catalog);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox)) DrawMessageInspector(catalog, selected);
            }
        }

        private void DrawCatalogSettings(ProtocolCatalogDto catalog)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.SelectableLabel(catalog.sourcePath, EditorStyles.miniLabel, GUILayout.Height(17f));
                EditorGUI.BeginChangeCheck();
                catalog.catalogId = EditorGUILayout.TextField("协议目录 ID", catalog.catalogId);
                catalog.projectId = EditorGUILayout.TextField("项目 ID", catalog.projectId);
                catalog.domain = EditorGUILayout.TextField("业务域", catalog.domain);
                catalog.revision = Mathf.Max(1, EditorGUILayout.IntField("修订号", catalog.revision));
                catalog.defaultCodec = EditorGUILayout.TextField("默认编解码器", catalog.defaultCodec);
                if (EditorGUI.EndChangeCheck()) _dirty = true;
            }
        }

        private bool HasMessageFilters => !string.IsNullOrWhiteSpace(_messageSearch) ||
            _messageDirectionFilter != 0 || _messageKindFilter != 0;

        private bool MatchesMessage(ProtocolMessageDto message, string group) => ProtocolWorkspaceNavigation.MatchesMessage(
            _messageSearch, _messageDirectionFilter == 0 ? null : Directions[_messageDirectionFilter - 1],
            _messageKindFilter == 0 ? null : Kinds[_messageKindFilter - 1],
            message.id, message.displayName, message.opCode, message.payloadType, group, message.direction, message.kind);

        private void ResetMessageFilters()
        {
            _messageSearch = string.Empty;
            _messageDirectionFilter = _messageKindFilter = 0;
            _contentScroll = Vector2.zero;
            _revealSelectedMessage = false;
        }

        private void DrawMessageList(ProtocolCatalogDto catalog)
        {
            var locateSelected = false;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("消息列表", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(catalog.messages.Length == 0))
                    locateSelected = GUILayout.Button(new GUIContent("定位当前", "展开并滚动到当前选择；需要时清除筛选。"),
                        EditorStyles.miniButton, GUILayout.Width(66f));
                if (GUILayout.Button("新增", EditorStyles.miniButton, GUILayout.Width(46f)))
                {
                    AddMessage(catalog);
                    GUIUtility.ExitGUI();
                }
            }

            EditorGUI.BeginChangeCheck();
            using (new EditorGUILayout.HorizontalScope())
            {
                _messageSearch = GUILayout.TextField(_messageSearch, EditorStyles.toolbarSearchField);
                using (new EditorGUI.DisabledScope(!HasMessageFilters))
                    if (GUILayout.Button("重置", EditorStyles.miniButton, GUILayout.Width(46f)))
                    {
                        ResetMessageFilters();
                        GUI.FocusControl(null);
                        GUIUtility.ExitGUI();
                    }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                _messageDirectionFilter = EditorGUILayout.Popup(_messageDirectionFilter, MessageDirectionFilters);
                _messageKindFilter = EditorGUILayout.Popup(_messageKindFilter, MessageKindFilters);
            }
            if (EditorGUI.EndChangeCheck())
            {
                _contentScroll = Vector2.zero;
                _revealSelectedMessage = false;
            }
            if (locateSelected)
            {
                var selected = catalog.messages[_messageIndex];
                if (!MatchesMessage(selected, MessageBusinessGroup(catalog, selected))) ResetMessageFilters();
                _revealSelectedMessage = true;
                GUIUtility.ExitGUI();
            }

            var entries = catalog.messages.Select((message, index) => (Message: message, Index: index, Group: MessageBusinessGroup(catalog, message)))
                .Where(entry => MatchesMessage(entry.Message, entry.Group))
                .GroupBy(entry => entry.Group).OrderBy(group => group.Key == ProtocolWorkspaceNavigation.Ungrouped)
                .ThenBy(group => group.Key, StringComparer.Ordinal).ToArray();
            var searching = HasMessageFilters;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent("名称 / 操作码 / 载荷 / 分组",
                    "支持中文显示名和消息 ID；纯数字按操作码精确查找。"), EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                GUILayout.Label($"显示 {entries.Sum(group => group.Count())} / {catalog.messages.Length} 条", EditorStyles.miniLabel);
            }
            if (_revealSelectedMessage && catalog.messages.Length != 0)
                _collapsedNavigation.Remove(MessageGroupKey(catalog, MessageBusinessGroup(catalog, catalog.messages[_messageIndex])));

            float? selectedRowY = null;
            _contentScroll = EditorGUILayout.BeginScrollView(_contentScroll);
            foreach (var group in entries)
            {
                if (!NavigationFoldout(MessageGroupKey(catalog, group.Key), group.Key, group.Count(), searching: searching)) continue;
                foreach (var entry in group)
                {
                    var selected = entry.Index == _messageIndex;
                    var row = GUILayoutUtility.GetRect(0f, 32f, GUILayout.ExpandWidth(true));
                    if (selected && Event.current.type == EventType.Repaint) selectedRowY = row.yMin;
                    if (DrawMessageRow(row, entry.Message, selected) && !selected)
                    {
                        _messageIndex = entry.Index;
                        _messageDetailScroll = Vector2.zero;
                        GUI.FocusControl(null);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            if (entries.Length == 0)
                EditorGUILayout.HelpBox(searching ? "没有符合当前条件的消息。可重置筛选。" : "此目录还没有消息。", MessageType.Info);
            EditorGUILayout.EndScrollView();
            if (_revealSelectedMessage && Event.current.type == EventType.Repaint)
            {
                _revealSelectedMessage = false;
                if (selectedRowY.HasValue)
                {
                    var viewport = GUILayoutUtility.GetLastRect();
                    if (selectedRowY.Value < _contentScroll.y || selectedRowY.Value + 32f > _contentScroll.y + viewport.height)
                        _contentScroll.y = Mathf.Max(0f, selectedRowY.Value - 18f);
                    Repaint();
                }
            }
        }

        private static string MessageTitle(ProtocolMessageDto message) =>
            string.IsNullOrWhiteSpace(message.displayName) ? message.id : message.displayName;

        private static bool DrawMessageRow(Rect row, ProtocolMessageDto message, bool selected)
        {
            var title = MessageTitle(message);
            var direction = OptionLabel(message.direction, Directions, DirectionLabels);
            var kind = OptionLabel(message.kind, Kinds, KindLabels);
            row.xMin += 8f;
            var clicked = GUI.Button(row, new GUIContent(string.Empty,
                $"{title}\n{message.id}\n{message.payloadType}\n{direction} · {kind}"), GUIStyle.none);
            if (Event.current.type == EventType.Repaint && (selected || row.Contains(Event.current.mousePosition)))
            {
                var color = selected ? new Color(0.22f, 0.50f, 0.80f, 0.27f) : new Color(0.5f, 0.5f, 0.5f, 0.13f);
                EditorGUI.DrawRect(row, color);
                if (selected) EditorGUI.DrawRect(new Rect(row.x, row.y, 2f, row.height), new Color(0.24f, 0.55f, 0.86f));
            }
            GUI.Label(new Rect(row.x + 7f, row.y, row.width - 12f, 17f), $"{message.opCode}   {title}",
                selected ? EditorStyles.boldLabel : EditorStyles.label);
            GUI.Label(new Rect(row.x + 7f, row.y + 16f, row.width - 12f, 15f), $"{direction}  ·  {kind}", EditorStyles.miniLabel);
            return clicked;
        }

        private void DrawMessageInspector(ProtocolCatalogDto catalog, ProtocolMessageDto message)
        {
            if (message == null)
            {
                EditorGUILayout.HelpBox("添加消息后，可在这里编辑协议定义。", MessageType.Info);
                return;
            }

            var group = MessageBusinessGroup(catalog, message);
            var hiddenByFilters = !MatchesMessage(message, group);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent(MessageTitle(message), message.id), EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(hiddenByFilters))
                {
                    if (GUILayout.Button("复制", EditorStyles.miniButton, GUILayout.Width(46f)))
                    {
                        DuplicateMessage(catalog);
                        GUIUtility.ExitGUI();
                    }
                    if (GUILayout.Button("删除", EditorStyles.miniButton, GUILayout.Width(46f)) &&
                        EditorUtility.DisplayDialog("删除协议消息", $"从当前草稿删除 {MessageTitle(message)}（{message.id}）？", "删除", "取消"))
                    {
                        DeleteMessage(catalog);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            GUILayout.Label($"{OptionLabel(message.direction, Directions, DirectionLabels)}  ·  " +
                $"{OptionLabel(message.kind, Kinds, KindLabels)}  ·  {group}", EditorStyles.miniLabel);
            if (hiddenByFilters)
                EditorGUILayout.HelpBox("当前选择不在筛选结果中。可点击列表条目切换，或用「定位当前」找回。", MessageType.Info);

            using (var scroll = new EditorGUILayout.ScrollViewScope(_messageDetailScroll))
            {
                _messageDetailScroll = scroll.scrollPosition;
                var previousLabelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 106f;
                try { DrawMessageFields(catalog, message); }
                finally { EditorGUIUtility.labelWidth = previousLabelWidth; }
            }
        }

        private void DrawMessageFields(ProtocolCatalogDto catalog, ProtocolMessageDto message)
        {
            EditorGUI.BeginChangeCheck();
            message.displayName = EditorGUILayout.TextField("显示名（可选）", message.displayName ?? string.Empty);
            message.id = EditorGUILayout.TextField(new GUIContent("消息标识", message.id), message.id);
            message.opCode = (uint)Math.Min(
                uint.MaxValue,
                Math.Max(1L, EditorGUILayout.LongField("操作码", message.opCode)));
            message.direction = Popup("方向", message.direction, Directions, DirectionLabels);
            message.kind = Popup("消息类型", message.kind, Kinds, KindLabels);
            message.payloadType = EditorGUILayout.TextField(new GUIContent("载荷类型", message.payloadType), message.payloadType);
            var hasSchema = HasWireSchema(message.payloadType);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(hasSchema ? "已登记线协议结构" : "未登记可跳转的线协议结构", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(message.payloadType)))
                    if (GUILayout.Button(new GUIContent("复制类型", message.payloadType), EditorStyles.miniButton))
                        EditorGUIUtility.systemCopyBuffer = message.payloadType;
                using (new EditorGUI.DisabledScope(!hasSchema))
                    if (GUILayout.Button("定位载荷结构", EditorStyles.miniButton)) RevealPayloadStructure(message.payloadType);
            }
            if (EditorGUI.EndChangeCheck()) _dirty = true;

            EditorGUILayout.Space(4f);
            _showAdvancedMessageSettings = EditorGUILayout.Foldout(_showAdvancedMessageSettings, "高级配置", true);
            if (!_showAdvancedMessageSettings) return;
            DrawMessageGroupEditor(catalog, message);
            EditorGUI.BeginChangeCheck();
            message.codec = EditorGUILayout.TextField("编解码器", message.codec);
            message.reliability = Popup("可靠性", message.reliability, Reliabilities, ReliabilityLabels);
            message.response = EditorGUILayout.TextField("响应", message.response);
            message.minimumSchemaVersion = Mathf.Max(1,
                EditorGUILayout.IntField("最小结构版本", message.minimumSchemaVersion));
            message.maximumSchemaVersion = Mathf.Max(message.minimumSchemaVersion,
                EditorGUILayout.IntField("最大结构版本", message.maximumSchemaVersion));
            message.maximumPayloadBytes = Mathf.Max(1,
                EditorGUILayout.IntField("载荷字节上限", message.maximumPayloadBytes));
            message.captureSampleRate = EditorGUILayout.Slider(
                "采集采样率", (float)message.captureSampleRate, 0f, 1f);
            var sensitive = string.Join(", ", message.sensitiveFields ?? Array.Empty<string>());
            var updated = EditorGUILayout.TextField("敏感字段", sensitive);
            if (!string.Equals(sensitive, updated, StringComparison.Ordinal))
                message.sensitiveFields = SplitValues(updated);
            if (EditorGUI.EndChangeCheck()) _dirty = true;
        }

        private void DrawWireSchemas()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawWireSchemaList();
                GUILayout.Space(8f);
                using (new EditorGUILayout.VerticalScope()) DrawWireSchemaInspector();
            }
        }

        private void DrawWireSchemaList()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(250f)))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("项目 / 分组 / 类型", EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(SelectedWireSchema() == null))
                    {
                        if (GUILayout.Button("添加类型", GUILayout.Width(72f)) && CanSwitchDocument())
                            AddWireSchemaType();
                    }
                    if (GUILayout.Button("+", GUILayout.Width(28f)) && CanSwitchDocument()) CreateWireSchema();
                }
                _typeSearch = GUILayout.TextField(_typeSearch, EditorStyles.toolbarSearchField);
                GUILayout.Label("按类型、分组或文件名搜索", EditorStyles.miniLabel);
                var searching = !string.IsNullOrWhiteSpace(_typeSearch);
                _wireNavigationScroll = EditorGUILayout.BeginScrollView(_wireNavigationScroll);
                var projects = _workspace.wireSchemas.Select((schema, index) => (Schema: schema, Index: index))
                    .Where(entry => ContainsSearch(entry.Schema.QualifiedType, _typeSearch) || ContainsSearch(entry.Schema.groupId, _typeSearch) ||
                        ContainsSearch(entry.Schema.projectId, _typeSearch) || ContainsSearch(Path.GetFileName(entry.Schema.sourcePath), _typeSearch))
                    .GroupBy(entry => entry.Schema.projectId).OrderBy(group => group.Key, StringComparer.Ordinal).ToArray();
                foreach (var project in projects)
                {
                    if (!NavigationFoldout(WireProjectKey(project.Key), project.Key, project.Count(), searching: searching)) continue;
                    foreach (var group in project.GroupBy(entry => entry.Schema.groupId).OrderBy(group => group.Key, StringComparer.Ordinal))
                    {
                        if (!NavigationFoldout(WireGroupKey(project.Key, group.Key), group.Key, group.Count(), 1, searching)) continue;
                        foreach (var entry in group.OrderBy(item => item.Schema.type, StringComparer.Ordinal))
                        {
                            var schema = entry.Schema;
                            var selected = entry.Index == _wireSchemaIndex;
                            var caption = $"{schema.type}\n{Path.GetFileName(schema.sourcePath)}";
                            if (NavigationRow(selected, caption, schema.QualifiedType, 2) && !selected)
                                SelectWireTypeFromNavigation(schema.sourcePath, schema.QualifiedType);
                        }
                    }
                }
                if (projects.Length == 0) GUILayout.Label("没有匹配的类型。", EditorStyles.miniLabel);
                EditorGUILayout.EndScrollView();
            }
        }

        private bool NavigationFoldout(string key, string label, int count, int depth = 0, bool searching = false)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(14f + depth * 14f);
                var caption = $"{label}（{count}）";
                if (searching)
                {
                    GUILayout.Label(caption, EditorStyles.boldLabel);
                    return true;
                }
                var open = !_collapsedNavigation.Contains(key);
                var next = EditorGUILayout.Foldout(open, caption, true);
                if (next != open)
                {
                    if (next) _collapsedNavigation.Remove(key);
                    else _collapsedNavigation.Add(key);
                    GUIUtility.ExitGUI();
                }
                return open;
            }
        }

        private static bool NavigationRow(bool selected, string label, string tooltip, int depth)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(depth * 14f);
                return GUILayout.Toggle(selected, new GUIContent(label, tooltip), "Button", GUILayout.Height(38f));
            }
        }

        private void SelectCatalogFromNavigation(string path)
        {
            if (!CanSwitchDocument()) return;
            var index = Array.FindIndex(_workspace.catalogs, item => item.sourcePath == path);
            if (index < 0) return;
            _catalogIndex = index;
            _messageIndex = 0;
            ResetMessageFilters();
            _messageDetailScroll = Vector2.zero;
            _revealSelectedMessage = true;
            GUIUtility.ExitGUI();
        }

        private void SelectWireTypeFromNavigation(string path, string typeName)
        {
            if (!CanSwitchDocument()) return;
            var index = Array.FindIndex(_workspace.wireSchemas, item => item.sourcePath == path && item.QualifiedType == typeName);
            if (index < 0) return;
            _wireSchemaIndex = index;
            _wireFieldIndex = 0;
            _contentScroll = Vector2.zero;
            GUIUtility.ExitGUI();
        }

        private void RevealPayloadStructure(string payloadType)
        {
            if (!CanSwitchDocument()) return;
            var index = Array.FindIndex(_workspace.wireSchemas, item => item.QualifiedType == payloadType.Trim());
            if (index < 0)
            {
                SetStatus("重新加载后未找到对应的载荷结构。", MessageType.Warning);
                return;
            }
            var schema = _workspace.wireSchemas[index];
            _tab = 1;
            _typeSearch = schema.QualifiedType;
            _wireSchemaIndex = index;
            _wireFieldIndex = 0;
            _wireNavigationScroll = _contentScroll = Vector2.zero;
            _collapsedNavigation.Remove(WireProjectKey(schema.projectId));
            _collapsedNavigation.Remove(WireGroupKey(schema.projectId, schema.groupId));
            GUIUtility.ExitGUI();
        }

        private static string WireProjectKey(string projectId) => "wire/project/" + projectId;
        private static string WireGroupKey(string projectId, string groupId) => "wire/group/" + projectId + "\n" + groupId;
        private static string MessageGroupKey(ProtocolCatalogDto catalog, string name) =>
            "message/group/" + catalog.sourcePath + "\n" + name;

        private static string MessageGroupPreferenceKey(ProtocolCatalogDto catalog, ProtocolMessageDto message) =>
            "AbilityKit.ProtocolWorkspace.MessageGroup." + Hash128.Compute(Application.dataPath + "\n" + catalog.catalogId + "\n" +
                ProtocolWorkspaceNavigation.MessageFamily(message.id));

        private string ReadCustomMessageGroup(string key)
        {
            if (!_customMessageGroups.TryGetValue(key, out var group))
            {
                group = EditorPrefs.GetString(key, string.Empty);
                _customMessageGroups.Add(key, group);
            }
            return group;
        }

        private string MessageBusinessGroup(ProtocolCatalogDto catalog, ProtocolMessageDto message)
        {
            _wireGroupsByType.TryGetValue((message.payloadType ?? string.Empty).Trim(), out var wireGroup);
            return ProtocolWorkspaceNavigation.MessageGroup(catalog.catalogId, message.id, wireGroup,
                ReadCustomMessageGroup(MessageGroupPreferenceKey(catalog, message)));
        }

        private void DrawMessageGroupEditor(ProtocolCatalogDto catalog, ProtocolMessageDto message)
        {
            EditorGUILayout.LabelField("当前业务分组", MessageBusinessGroup(catalog, message));
            if (string.IsNullOrWhiteSpace(message.id)) return;
            var key = MessageGroupPreferenceKey(catalog, message);
            var previous = ReadCustomMessageGroup(key);
            var next = EditorGUILayout.DelayedTextField(new GUIContent("自定义分组",
                "仅保存在本机工作台，按消息名去除请求、响应等后缀后归组。清空恢复默认，不改 YAML。"), previous).Trim();
            if (next == previous) return;

            if (next.Length == 0) EditorPrefs.DeleteKey(key);
            else EditorPrefs.SetString(key, next);
            _customMessageGroups[key] = next;
            _collapsedNavigation.Remove(MessageGroupKey(catalog, MessageBusinessGroup(catalog, message)));
            GUIUtility.ExitGUI();
        }

        private void DrawWireSchemaInspector()
        {
            var schema = SelectedWireSchema();
            if (schema == null)
            {
                GUILayout.Label("尚未选择线协议结构。");
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(schema.QualifiedType, EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("打开 YAML", GUILayout.Width(90f))) OpenSource(schema.sourcePath);
            }
            EditorGUILayout.LabelField("源文件", schema.sourcePath, EditorStyles.miniLabel);
            EditorGUILayout.HelpBox(
                "此线协议文档中的全部类型共享项目 ID、分组 ID 和命名空间。",
                MessageType.Info);
            EditorGUI.BeginChangeCheck();
            using (new EditorGUI.DisabledScope(File.Exists(schema.sourcePath)))
            {
                schema.projectId = EditorGUILayout.TextField("项目 ID", schema.projectId);
                schema.groupId = EditorGUILayout.TextField("分组 ID", schema.groupId);
                schema.@namespace = EditorGUILayout.TextField("命名空间", schema.@namespace);
            }
            schema.type = EditorGUILayout.TextField("类型", schema.type);
            schema.memoryPackMode = Popup("MemoryPack 模式", schema.memoryPackMode, MemoryPackModes);
            schema.declaration = Popup("声明形式", schema.declaration, DeclarationKinds);
            schema.memberStyle = Popup("成员形式", schema.memberStyle, MemberStyles);
            schema.reservedIdsText = EditorGUILayout.TextField(
                "保留 ID", schema.reservedIdsText ?? JoinIds(schema.reservedIds));
            if (EditorGUI.EndChangeCheck()) _dirty = true;
            EditorGUILayout.Space(6f);

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("字段列表", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("添加", GUILayout.Width(56f))) AddWireField(schema);
                using (new EditorGUI.DisabledScope(schema.fields.Length == 0))
                {
                    if (GUILayout.Button("删除", GUILayout.Width(56f))) DeleteWireField(schema);
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(330f)))
                {
                    _contentScroll = EditorGUILayout.BeginScrollView(_contentScroll);
                    for (var i = 0; i < schema.fields.Length; i++)
                    {
                        var field = schema.fields[i];
                        var label = string.Format("{0,4}  {1}\n{2}{3}{4}", field.id, field.name,
                            string.IsNullOrEmpty(field.typeName) ? field.scalarType : field.typeName,
                            field.array ? "[]" : "", field.optional ? "?" : "");
                        var selected = i == _wireFieldIndex;
                        if (GUILayout.Toggle(selected, label, "Button", GUILayout.Height(38f)) && !selected)
                            _wireFieldIndex = i;
                    }
                    EditorGUILayout.EndScrollView();
                }
                GUILayout.Space(8f);
                using (new EditorGUILayout.VerticalScope()) DrawWireFieldInspector(schema);
            }
        }

        private void DrawWireFieldInspector(ProtocolWireSchemaDto schema)
        {
            if (schema.fields.Length == 0) return;
            _wireFieldIndex = Mathf.Clamp(_wireFieldIndex, 0, schema.fields.Length - 1);
            var field = schema.fields[_wireFieldIndex];
            GUILayout.Label("字段", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            field.id = (uint)Math.Min(
                uint.MaxValue,
                Math.Max(0L, EditorGUILayout.LongField("ID", field.id)));
            field.name = EditorGUILayout.TextField("名称", field.name);
            var customType = !string.IsNullOrWhiteSpace(field.typeName);
            var typeMode = EditorGUILayout.Popup("类型模式", customType ? 1 : 0, new[] { "标量", "自定义" });
            if (typeMode == 0)
            {
                if (customType) field.typeName = string.Empty;
                field.external = false;
                field.scalarType = Popup("标量类型", field.scalarType, ScalarTypes);
            }
            else
            {
                if (!customType) field.typeName = "AbilityKit.Protocol.Generated.NestedPayload";
                field.typeName = EditorGUILayout.TextField("类型引用", field.typeName);
                field.external = EditorGUILayout.Toggle("外部归属", field.external);
            }
            field.array = EditorGUILayout.Toggle("数组", field.array);
            field.optional = EditorGUILayout.Toggle("可选", field.optional);
            if (EditorGUI.EndChangeCheck()) _dirty = true;
        }

        private void DrawExport()
        {
            GUILayout.Label("生成项目 MemoryPack 代码", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("此页从磁盘 YAML 生成代码和清单。要查看或另存 YAML，请返回编辑页，点击「预览 YAML」。", MessageType.Info);
            var projects = _workspace.projects ?? Array.Empty<string>();
            if (projects.Length == 0)
            {
                EditorGUILayout.HelpBox("没有可用的项目 ID。", MessageType.Warning);
                return;
            }
            _exportProjectIndex = Mathf.Clamp(_exportProjectIndex, 0, projects.Length - 1);
            _exportProjectIndex = EditorGUILayout.Popup("项目", _exportProjectIndex, projects);
            using (new EditorGUILayout.HorizontalScope())
            {
                _exportFolder = EditorGUILayout.TextField("输出目录", _exportFolder);
                if (GUILayout.Button("浏览", GUILayout.Width(70f)))
                {
                    var selected = EditorUtility.OpenFolderPanel("协议导出目录", _exportFolder, "");
                    if (!string.IsNullOrEmpty(selected)) _exportFolder = selected;
                }
            }
            _exportNamespace = EditorGUILayout.TextField("协议目录命名空间", _exportNamespace);
            _includeUnreferenced = EditorGUILayout.Toggle("包含未引用结构", _includeUnreferenced);
            _strictExport = EditorGUILayout.Toggle("缺失结构时失败", _strictExport);
            EditorGUILayout.Space(8f);

            var project = projects[_exportProjectIndex];
            var catalogs = _workspace.catalogs.Count(value => value.projectId == project);
            var messages = _workspace.catalogs.Where(value => value.projectId == project)
                .Sum(value => value.messages.Length);
            var schemas = _workspace.wireSchemas.Count(value => value.projectId == project);
            EditorGUILayout.LabelField("协议目录", catalogs.ToString());
            EditorGUILayout.LabelField("消息列表", messages.ToString());
            EditorGUILayout.LabelField("本项目线协议结构数", schemas.ToString());
            EditorGUILayout.Space(8f);
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_exportFolder)))
            {
                if (GUILayout.Button("生成代码和清单", GUILayout.Height(28f))) ExportProject(project);
            }
        }

        private void Reload()
        {
            if (_dirty && _workspace != null && !EditorUtility.DisplayDialog(
                    "重新加载协议工作区", "丢弃工作区中未保存的修改？", "重新加载", "取消"))
                return;
            if (ProtocolCompilerBridge.LoadWorkspace(out var workspace, out var status))
            {
                try
                {
                    _sourceSnapshots = workspace.catalogs.Select(item => item.sourcePath)
                        .Concat(workspace.wireSchemas.Select(item => item.sourcePath))
                        .Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.Ordinal)
                        .ToDictionary(path => path, File.ReadAllText, StringComparer.Ordinal);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    SetStatus("无法读取协议源文件，工作区未重新加载。\n" + exception.Message, MessageType.Error);
                    return;
                }
                _workspace = workspace;
                _wireGroupsByType.Clear();
                foreach (var schema in workspace.wireSchemas)
                {
                    var typeName = schema.QualifiedType;
                    if (string.IsNullOrWhiteSpace(typeName)) continue;
                    if (!_wireGroupsByType.TryGetValue(typeName, out var group)) _wireGroupsByType.Add(typeName, schema.groupId);
                    else if (group != schema.groupId) _wireGroupsByType[typeName] = string.Empty;
                }
                _catalogIndex = Mathf.Clamp(_catalogIndex, 0, Math.Max(0, workspace.catalogs.Length - 1));
                _wireSchemaIndex = Mathf.Clamp(_wireSchemaIndex, 0, Math.Max(0, workspace.wireSchemas.Length - 1));
                _messageDetailScroll = Vector2.zero;
                _revealSelectedMessage = true;
                _dirty = false;
                SetStatus(status, workspace.diagnostics.Length == 0 ? MessageType.Info : MessageType.Warning);
            }
            else
            {
                SetStatus(status, MessageType.Error);
            }
        }

        private void SaveSelected()
        {
            if (_tab == 0) SaveCatalog(SelectedCatalog());
            else if (_tab == 1) SaveWireSchema(SelectedWireSchema());
        }

        private void SaveCatalog(ProtocolCatalogDto catalog)
        {
            if (catalog == null) return;
            if (PreparePreview(catalog.sourcePath, JsonUtility.ToJson(catalog, true), false, catalog.catalogId, out var preview))
                ApplyPreview(preview);
        }

        private void SaveWireSchema(ProtocolWireSchemaDto schema)
        {
            if (schema == null) return;
            if (PrepareWirePreview(schema, out var preview)) ApplyPreview(preview);
        }

        private bool PrepareWirePreview(ProtocolWireSchemaDto schema, out ProtocolYamlPreview preview)
        {
            if (!TryParseIds(schema.reservedIdsText, out schema.reservedIds, out var error))
            {
                preview = null;
                SetStatus(error, MessageType.Error);
                return false;
            }
            return PreparePreview(schema.sourcePath, JsonUtility.ToJson(schema, true), true, schema.QualifiedType, out preview);
        }

        private bool PreparePreview(string path, string json, bool wire, string identity, out ProtocolYamlPreview preview)
        {
            _sourceSnapshots.TryGetValue(path, out var expectedSource);
            if (ProtocolCompilerBridge.PrepareYaml(path, json, wire, identity, expectedSource, out preview, out var status)) return true;
            SetStatus(status, MessageType.Error);
            return false;
        }

        private void PreviewSelected()
        {
            ProtocolYamlPreview preview;
            if (_tab == 0)
            {
                var catalog = SelectedCatalog();
                if (catalog == null || !PreparePreview(catalog.sourcePath, JsonUtility.ToJson(catalog, true), false, catalog.catalogId, out preview))
                    return;
            }
            else
            {
                var schema = SelectedWireSchema();
                if (schema == null || !PrepareWirePreview(schema, out preview)) return;
            }
            _yamlPreview = preview;
            _yamlView = 0;
            _yamlScroll = Vector2.zero;
            GUIUtility.ExitGUI();
        }

        private void DrawYamlPreview()
        {
            var preview = _yamlPreview;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("返回编辑", EditorStyles.toolbarButton, GUILayout.Width(72f)))
                {
                    _yamlPreview = null;
                    GUIUtility.ExitGUI();
                }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("复制预览", EditorStyles.toolbarButton, GUILayout.Width(72f)))
                    EditorGUIUtility.systemCopyBuffer = preview.Proposed;
                if (GUILayout.Button("另存 YAML 副本…", EditorStyles.toolbarButton, GUILayout.Width(124f)))
                    ExportYamlCopy(preview);
                using (new EditorGUI.DisabledScope(!preview.HasChanges || preview.SourceChanged))
                    if (GUILayout.Button("保存到源文件", EditorStyles.toolbarButton, GUILayout.Width(100f)) && ApplyPreview(preview))
                    {
                        _yamlPreview = null;
                        GUIUtility.ExitGUI();
                    }
            }
            EditorGUILayout.LabelField(preview.Identity, EditorStyles.boldLabel);
            EditorGUILayout.SelectableLabel(preview.Path, EditorStyles.miniLabel, GUILayout.Height(18f));
            EditorGUILayout.HelpBox(preview.SourceChanged
                ? "加载后磁盘上的源文件已变化。可以另存此草稿，但不能覆盖源文件。"
                : preview.HasChanges
                ? "预览通过编译器的文档级校验。另存副本不会修改工作区；写回源文件后再进行全量编译或生成代码。"
                : "预览与加载时原文一致，无需写回。仍可复制或另存。", preview.SourceChanged ? MessageType.Warning : MessageType.Info);

            var next = GUILayout.Toolbar(_yamlView, YamlViews, EditorStyles.miniButton);
            if (next != _yamlView) { _yamlView = next; _yamlScroll = Vector2.zero; }
            var text = _yamlView == 0 ? preview.Proposed : preview.Original ?? "（磁盘上还没有此文件）";
            _yamlScroll = EditorGUILayout.BeginScrollView(_yamlScroll);
            var style = EditorStyles.textArea;
            EditorGUILayout.SelectableLabel(text, style, GUILayout.Height(Mathf.Max(200f,
                style.CalcHeight(new GUIContent(text), Mathf.Max(200f, position.width - 35f)))));
            EditorGUILayout.EndScrollView();
            EditorGUILayout.HelpBox(_status, _statusType);
        }

        private void ExportYamlCopy(ProtocolYamlPreview preview)
        {
            var path = EditorUtility.SaveFilePanel("另存 YAML 副本", _exportFolder,
                Path.GetFileNameWithoutExtension(preview.Path), "yaml");
            if (string.IsNullOrEmpty(path)) return;
            if (ProtocolCompilerBridge.WriteYamlCopy(preview, path, out var status))
                SetStatus(status, MessageType.Info);
            else SetStatus(status, MessageType.Error);
        }

        private bool ApplyPreview(ProtocolYamlPreview preview)
        {
            if (!ProtocolCompilerBridge.ApplyYaml(preview, out var status))
            {
                SetStatus(status, MessageType.Error);
                return false;
            }
            ReloadWithoutPrompt();
            if (_statusType != MessageType.Error)
            {
                if (preview.Wire)
                {
                    var index = Array.FindIndex(_workspace.wireSchemas, item => item.sourcePath == preview.Path && item.QualifiedType == preview.Identity);
                    if (index >= 0) _wireSchemaIndex = index;
                }
                else
                {
                    var index = Array.FindIndex(_workspace.catalogs, item => item.sourcePath == preview.Path);
                    if (index >= 0) _catalogIndex = index;
                }
                SetStatus(status + (_workspace.diagnostics.Length > 0 ? $" 工作区另有 {_workspace.diagnostics.Length} 条诊断。" : ""), _statusType);
            }
            return true;
        }

        private void CompileCatalogs()
        {
            if (_dirty)
            {
                SetStatus("请先保存所选 YAML 文档，再编译协议目录。", MessageType.Warning);
                return;
            }
            if (ProtocolCompilerBridge.CompileCatalogs(out var status))
            {
                AssetDatabase.Refresh();
                SetStatus(status, MessageType.Info);
            }
            else SetStatus(status, MessageType.Error);
        }

        private void ExportProject(string project)
        {
            if (ProtocolCompilerBridge.ExportMemoryPack(
                    project, _exportFolder, _exportNamespace, _includeUnreferenced, _strictExport, out var status))
            {
                AssetDatabase.Refresh();
                SetStatus(status, MessageType.Info);
            }
            else SetStatus(status, MessageType.Error);
        }

        private void CreateCatalog()
        {
            var path = EditorUtility.SaveFilePanel(
                "新建协议目录",
                Path.Combine(ProtocolCompilerBridge.RepositoryRoot, "Protocols", "Catalogs"),
                "project.protocol",
                "yaml");
            if (!CanCreateDocument(path, false)) return;
            var projectId = SelectedCatalog()?.projectId ?? _workspace.projects.FirstOrDefault() ?? "project.id";
            var catalog = new ProtocolCatalogDto
            {
                sourcePath = path,
                schemaVersion = 1,
                catalogId = projectId + ".domain",
                projectId = projectId,
                domain = "domain",
                revision = 1,
                defaultCodec = "memorypack",
                messages = Array.Empty<ProtocolMessageDto>()
            };
            SaveCatalog(catalog);
        }

        private void CreateWireSchema()
        {
            var path = EditorUtility.SaveFilePanel(
                "新建线协议结构",
                Path.Combine(ProtocolCompilerBridge.RepositoryRoot, "Protocols", "WireSchemas"),
                "Payload.wire",
                "yaml");
            if (!CanCreateDocument(path, true)) return;
            var projectId = SelectedWireSchema()?.projectId ??
                            SelectedCatalog()?.projectId ??
                            _workspace.projects.FirstOrDefault() ??
                            "project.id";
            var schema = new ProtocolWireSchemaDto
            {
                sourcePath = path,
                schemaVersion = 2,
                sourceType = "Payload",
                projectId = projectId,
                groupId = "domain",
                @namespace = "AbilityKit.Protocol.Generated",
                type = "Payload",
                memoryPackMode = "version-tolerant",
                declaration = "class",
                memberStyle = "property",
                fields = Array.Empty<ProtocolWireFieldDto>(),
                reservedIds = Array.Empty<uint>()
            };
            SaveWireSchema(schema);
        }

        private bool CanCreateDocument(string path, bool wire)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (File.Exists(path))
            {
                SetStatus("所选文件已存在。请在列表中打开现有文档，或选择新的文件名。", MessageType.Warning);
                return false;
            }
            if (ProtocolCompilerBridge.IsWorkspaceSource(path, wire)) return true;
            SetStatus(wire ? "请将分组 YAML 放在 Protocols/WireSchemas 中，文件名以 .wire.yaml 结尾。"
                : "请将目录 YAML 放在 Protocols/Catalogs 中，文件名以 .protocol.yaml 结尾。", MessageType.Warning);
            return false;
        }

        private void AddWireSchemaType()
        {
            var selected = SelectedWireSchema();
            if (selected == null) return;

            var typeName = "New" + selected.type;
            var suffix = 2;
            while (_workspace.wireSchemas.Any(value =>
                       string.Equals(value.sourcePath, selected.sourcePath, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(value.type, typeName, StringComparison.Ordinal)))
            {
                typeName = "New" + selected.type + suffix++;
            }

            var schema = new ProtocolWireSchemaDto
            {
                sourcePath = selected.sourcePath,
                schemaVersion = 2,
                // An empty sourceType tells the compiler to append this type to the existing group document.
                sourceType = string.Empty,
                projectId = selected.projectId,
                groupId = selected.groupId,
                @namespace = selected.@namespace,
                type = typeName,
                memoryPackMode = selected.memoryPackMode,
                declaration = selected.declaration,
                memberStyle = selected.memberStyle,
                fields = Array.Empty<ProtocolWireFieldDto>(),
                reservedIds = Array.Empty<uint>(),
                reservedIdsText = string.Empty
            };

            var schemas = new List<ProtocolWireSchemaDto>(_workspace.wireSchemas)
            {
                schema
            };
            _workspace.wireSchemas = schemas.ToArray();
            _wireSchemaIndex = _workspace.wireSchemas.Length - 1;
            _wireFieldIndex = 0;
            _typeSearch = schema.QualifiedType;
            _wireNavigationScroll = _contentScroll = Vector2.zero;
            _collapsedNavigation.Remove(WireProjectKey(schema.projectId));
            _collapsedNavigation.Remove(WireGroupKey(schema.projectId, schema.groupId));
            _dirty = true;
            SetStatus(
                $"已在分组「{schema.groupId}」暂存类型 {schema.type}，保存 YAML 后追加到 {Path.GetFileName(schema.sourcePath)}。",
                MessageType.Info);
        }

        private void AddMessage(ProtocolCatalogDto catalog)
        {
            var values = new List<ProtocolMessageDto>(catalog.messages)
            {
                new ProtocolMessageDto
                {
                    id = "message.event",
                    opCode = NextOpCode(catalog),
                    direction = "c2s",
                    kind = "event",
                    payloadType = "AbilityKit.Protocol.Generated.Payload",
                    codec = catalog.defaultCodec,
                    reliability = "reliable",
                    minimumSchemaVersion = 1,
                    maximumSchemaVersion = 1,
                    maximumPayloadBytes = 1048576,
                    captureSampleRate = 1d,
                    sensitiveFields = Array.Empty<string>()
                }
            };
            catalog.messages = values.ToArray();
            _messageIndex = catalog.messages.Length - 1;
            RevealNewMessage();
            _dirty = true;
        }

        private void DuplicateMessage(ProtocolCatalogDto catalog)
        {
            if (catalog.messages.Length == 0) return;
            var copy = JsonUtility.FromJson<ProtocolMessageDto>(
                JsonUtility.ToJson(catalog.messages[Mathf.Clamp(_messageIndex, 0, catalog.messages.Length - 1)]));
            copy.id += "-copy";
            copy.opCode = NextOpCode(catalog);
            var values = new List<ProtocolMessageDto>(catalog.messages) { copy };
            catalog.messages = values.ToArray();
            _messageIndex = catalog.messages.Length - 1;
            RevealNewMessage();
            _dirty = true;
        }

        private void RevealNewMessage()
        {
            ResetMessageFilters();
            _messageDetailScroll = Vector2.zero;
            _revealSelectedMessage = true;
        }

        private void DeleteMessage(ProtocolCatalogDto catalog)
        {
            if (catalog.messages.Length == 0) return;
            var values = new List<ProtocolMessageDto>(catalog.messages);
            values.RemoveAt(Mathf.Clamp(_messageIndex, 0, values.Count - 1));
            catalog.messages = values.ToArray();
            _messageIndex = Mathf.Clamp(_messageIndex, 0, Math.Max(0, catalog.messages.Length - 1));
            _messageDetailScroll = Vector2.zero;
            _revealSelectedMessage = true;
            _dirty = true;
        }

        private void AddWireField(ProtocolWireSchemaDto schema)
        {
            var nextId = schema.fields.Length == 0
                ? (string.Equals(schema.memoryPackMode, "sequential", StringComparison.Ordinal) ? 0u : 1u)
                : schema.fields.Max(value => value.id) + 1u;
            var fields = new List<ProtocolWireFieldDto>(schema.fields)
            {
                new ProtocolWireFieldDto { id = nextId, name = "value", scalarType = "int32" }
            };
            schema.fields = fields.ToArray();
            _wireFieldIndex = schema.fields.Length - 1;
            _dirty = true;
        }

        private void DeleteWireField(ProtocolWireSchemaDto schema)
        {
            if (schema.fields.Length == 0) return;
            var fields = new List<ProtocolWireFieldDto>(schema.fields);
            fields.RemoveAt(Mathf.Clamp(_wireFieldIndex, 0, fields.Count - 1));
            schema.fields = fields.ToArray();
            _wireFieldIndex = Mathf.Clamp(_wireFieldIndex, 0, Math.Max(0, schema.fields.Length - 1));
            _dirty = true;
        }

        private ProtocolCatalogDto SelectedCatalog() =>
            _workspace == null || _workspace.catalogs.Length == 0
                ? null
                : _workspace.catalogs[Mathf.Clamp(_catalogIndex, 0, _workspace.catalogs.Length - 1)];

        private ProtocolWireSchemaDto SelectedWireSchema() =>
            _workspace == null || _workspace.wireSchemas.Length == 0
                ? null
                : _workspace.wireSchemas[Mathf.Clamp(_wireSchemaIndex, 0, _workspace.wireSchemas.Length - 1)];

        private bool HasWireSchema(string payloadType)
        {
            var type = payloadType ?? string.Empty;
            while (type.EndsWith("[]", StringComparison.Ordinal)) type = type.Substring(0, type.Length - 2);
            return _workspace.wireSchemas.Any(value => value.QualifiedType == type);
        }

        private string WorkspaceSummary() => _workspace == null
            ? "无工作区"
            : string.Format("{0} 个协议目录  {1} 条消息  {2} 个线协议结构  {3} 项诊断",
                _workspace.catalogs.Length,
                _workspace.catalogs.Sum(value => value.messages.Length),
                _workspace.wireSchemas.Length,
                _workspace.diagnostics.Length);

        private void ShowDiagnostics()
        {
            if (_workspace == null) return;
            var collection = new EditorDiagnosticCollection();
            foreach (var diagnostic in _workspace.diagnostics)
            {
                if (diagnostic == null) continue;
                var code = string.IsNullOrEmpty(diagnostic.code) ? "PROTO000" : diagnostic.code;
                var message = string.IsNullOrWhiteSpace(diagnostic.message) ? code : diagnostic.message;
                collection.Add(new EditorDiagnostic(
                    code,
                    ToSeverity(diagnostic.severity),
                    message,
                    ToDiagnosticPath(diagnostic)));
            }
            EditorDiagnosticsWindow.Show("协议诊断", collection);
        }

        private static EditorDiagnosticSeverity ToSeverity(string severity)
        {
            if (string.IsNullOrEmpty(severity)) return EditorDiagnosticSeverity.Info;
            if (severity.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0) return EditorDiagnosticSeverity.Error;
            if (severity.IndexOf("warn", StringComparison.OrdinalIgnoreCase) >= 0) return EditorDiagnosticSeverity.Warning;
            return EditorDiagnosticSeverity.Info;
        }

        private static string ToDiagnosticPath(ProtocolDiagnosticDto diagnostic)
        {
            var catalog = diagnostic.catalogId ?? string.Empty;
            var messageId = diagnostic.messageId ?? string.Empty;
            if (catalog.Length == 0 && messageId.Length == 0) return string.Empty;
            if (catalog.Length == 0) return messageId;
            if (messageId.Length == 0) return catalog;
            return catalog + "/" + messageId;
        }

        private static string Popup(string label, string value, string[] options, string[] labels = null)
        {
            var index = Math.Max(0, Array.IndexOf(options, value));
            var next = EditorGUILayout.Popup(label, index, labels ?? options);
            return options[next];
        }

        private static string OptionLabel(string value, string[] options, string[] labels)
        {
            var index = Array.IndexOf(options, value);
            return index >= 0 ? labels[index] : value;
        }

        private static bool ContainsSearch(string value, string search) =>
            string.IsNullOrWhiteSpace(search) || (value ?? string.Empty).IndexOf(search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;

        private static string[] SplitValues(string value) => value.Split(',')
            .Select(item => item.Trim())
            .Where(item => item.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        private static string JoinIds(uint[] values) => string.Join(", ", values ?? Array.Empty<uint>());

        private static bool TryParseIds(string value, out uint[] ids, out string error)
        {
            var parsed = new List<uint>();
            foreach (var item in SplitValues(value ?? string.Empty))
            {
                if (!uint.TryParse(item, out var id) || id == 0)
                {
                    ids = Array.Empty<uint>();
                    error = "保留 ID 必须为正的无符号整数。";
                    return false;
                }
                parsed.Add(id);
            }
            ids = parsed.Distinct().OrderBy(item => item).ToArray();
            error = string.Empty;
            return true;
        }

        private static uint NextOpCode(ProtocolCatalogDto catalog) =>
            catalog.messages.Length == 0 ? 1u : catalog.messages.Max(value => value.opCode) + 1u;

        private static void OpenSource(string path)
        {
            if (!string.IsNullOrEmpty(path)) UnityEditorInternal.InternalEditorUtility.OpenFileAtLineExternal(path, 1);
        }

        private bool CanSwitchDocument()
        {
            if (!_dirty) return true;
            var choice = EditorUtility.DisplayDialogComplex(
                "协议修改尚未保存",
                "切换前是否保存当前 YAML 文档？",
                "保存",
                "取消",
                "丢弃");
            if (choice == 0)
            {
                SaveSelected();
                return !_dirty;
            }
            if (choice == 2)
            {
                ReloadWithoutPrompt();
                return true;
            }
            return false;
        }

        private void ReloadWithoutPrompt()
        {
            _dirty = false;
            Reload();
        }

        private void SetStatus(string value, MessageType type)
        {
            _status = string.IsNullOrWhiteSpace(value) ? "已完成。" : value.Trim();
            _statusType = type;
            Repaint();
        }
    }

    internal sealed class ProtocolYamlPreview
    {
        internal ProtocolYamlPreview(string path, string identity, bool wire, string original, string proposed, bool sourceChanged)
        {
            Path = path;
            Identity = identity;
            Wire = wire;
            Original = original;
            Proposed = proposed;
            SourceChanged = sourceChanged;
        }

        internal string Path { get; }
        internal string Identity { get; }
        internal bool Wire { get; }
        internal string Original { get; }
        internal string Proposed { get; }
        internal bool SourceChanged { get; }
        internal bool HasChanges => !string.Equals(Original, Proposed, StringComparison.Ordinal);
    }

    internal static class ProtocolCompilerBridge
    {
        public static string RepositoryRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
        private static string CompilerProject => Path.Combine(
            RepositoryRoot, "tools", "AbilityKit.Protocol.CatalogCompiler", "AbilityKit.Protocol.CatalogCompiler.csproj");
        private static string CatalogRoot => Path.Combine(RepositoryRoot, "Protocols", "Catalogs");
        private static string WireRoot => Path.Combine(RepositoryRoot, "Protocols", "WireSchemas");
        private static string TempRoot => Path.Combine(Application.dataPath, "..", "Library", "AbilityKit", "ProtocolEditor");

        internal static bool IsWorkspaceSource(string path, bool wire) =>
            Path.GetFullPath(path).StartsWith((wire ? WireRoot : CatalogRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith(wire ? ".wire.yaml" : ".protocol.yaml", StringComparison.OrdinalIgnoreCase);

        public static bool LoadWorkspace(out ProtocolWorkspaceDto workspace, out string status)
        {
            Directory.CreateDirectory(TempRoot);
            var output = Path.Combine(TempRoot, "workspace.json");
            var result = RunDotnet(new[]
            {
                "--input", CatalogRoot,
                "--wire-input", WireRoot,
                "--workspace-output", output
            });
            if (!result.Success || !File.Exists(output))
            {
                workspace = null;
                status = result.Message;
                return false;
            }
            workspace = JsonUtility.FromJson<ProtocolWorkspaceDto>(File.ReadAllText(output));
            workspace.Normalize();
            status = result.Message;
            return true;
        }

        public static bool WriteCatalog(ProtocolCatalogDto catalog, out string status)
        {
            Directory.CreateDirectory(TempRoot);
            var input = Path.Combine(TempRoot, "catalog-edit.json");
            File.WriteAllText(input, JsonUtility.ToJson(catalog, true), new UTF8Encoding(false));
            var result = RunDotnet(new[] { "--write-catalog", input, "--output", catalog.sourcePath });
            status = result.Message;
            return result.Success;
        }

        internal static bool PrepareYaml(string path, string json, bool wire, string identity, string expectedSource,
            out ProtocolYamlPreview preview, out string status)
        {
            preview = null;
            var directory = Path.Combine(TempRoot, "yaml-" + Guid.NewGuid().ToString("N"));
            var input = Path.Combine(directory, "edit.json");
            var output = Path.Combine(directory, wire ? "preview.wire.yaml" : "preview.protocol.yaml");
            try
            {
                var sourceChanged = !string.Equals(ReadExisting(path), expectedSource, StringComparison.Ordinal);
                Directory.CreateDirectory(directory);
                File.WriteAllText(input, json, new UTF8Encoding(false));
                if (wire && expectedSource != null) File.WriteAllText(output, expectedSource, new UTF8Encoding(false));

                var result = RunDotnet(new[] { wire ? "--write-wire-schema" : "--write-catalog", input, "--output", output });
                if (!result.Success || !File.Exists(output))
                {
                    status = "未能生成 YAML；源文件没有改动。\n" + result.Message.Replace(output, path);
                    return false;
                }
                preview = new ProtocolYamlPreview(path, identity, wire, expectedSource, File.ReadAllText(output), sourceChanged);
                status = "预览已生成；源文件没有改动。";
                return true;
            }
            catch (Exception exception)
            {
                status = "无法准备 YAML；源文件没有改动。\n" + exception.Message;
                return false;
            }
            finally
            {
                TryDeleteTemporaryFile(input);
                TryDeleteTemporaryFile(output);
                try { if (Directory.Exists(directory)) Directory.Delete(directory); }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { }
            }
        }

        internal static bool ApplyYaml(ProtocolYamlPreview preview, out string status)
        {
            var temporary = string.Empty;
            try
            {
                var fullPath = Path.GetFullPath(preview.Path);
                if (preview.SourceChanged || !string.Equals(ReadExisting(fullPath), preview.Original, StringComparison.Ordinal))
                {
                    status = "预览后源文件已变化，未覆盖。可先另存 YAML 副本，再重新加载工作区。";
                    return false;
                }
                if (!preview.HasChanges)
                {
                    status = "YAML 未变化。";
                    return true;
                }
                var directory = Path.GetDirectoryName(fullPath);
                Directory.CreateDirectory(directory);
                temporary = Path.Combine(directory, ".protocol-draft-" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(temporary, preview.Proposed, new UTF8Encoding(false));
                if (!string.Equals(ReadExisting(fullPath), preview.Original, StringComparison.Ordinal))
                {
                    status = "保存时源文件已变化，未覆盖。请先另存草稿，再重新加载工作区。";
                    return false;
                }
                if (preview.Original == null) File.Move(temporary, fullPath);
                else File.Replace(temporary, fullPath, null);
                status = "已保存 YAML。";
                return true;
            }
            catch (Exception exception)
            {
                status = "无法保存 YAML。\n" + exception.Message;
                return false;
            }
            finally
            {
                TryDeleteTemporaryFile(temporary);
            }
        }

        internal static bool WriteYamlCopy(ProtocolYamlPreview preview, string path, out string status)
        {
            try
            {
                var fullPath = Path.GetFullPath(path);
                var sourceRoot = Path.GetFullPath(Path.Combine(RepositoryRoot, "Protocols")) + Path.DirectorySeparatorChar;
                if (fullPath.StartsWith(sourceRoot, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(fullPath, Path.GetFullPath(preview.Path), StringComparison.OrdinalIgnoreCase))
                {
                    status = "请选择协议源目录之外的位置。要修改正式 YAML，请使用「保存到源文件」。";
                    return false;
                }
                File.WriteAllText(fullPath, preview.Proposed, new UTF8Encoding(false));
                status = "已另存 YAML 副本：" + fullPath;
                return true;
            }
            catch (Exception exception)
            {
                status = "无法另存 YAML 副本。\n" + exception.Message;
                return false;
            }
        }

        private static string ReadExisting(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

        private static void TryDeleteTemporaryFile(string path)
        {
            try { if (!string.IsNullOrEmpty(path)) File.Delete(path); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { }
        }

        public static bool ExportMemoryPack(
            string projectId,
            string outputFolder,
            string targetNamespace,
            bool includeUnreferenced,
            bool strict,
            out string status)
        {
            var arguments = new List<string>
            {
                "--input", CatalogRoot,
                "--wire-input", WireRoot,
                "--export-memorypack", outputFolder,
                "--project", projectId,
                "--namespace", targetNamespace
            };
            if (includeUnreferenced) arguments.Add("--include-unreferenced");
            if (strict) arguments.Add("--strict");
            var result = RunDotnet(arguments);
            status = result.Message;
            return result.Success;
        }

        public static bool CompileCatalogs(out string status)
        {
            var script = Path.Combine(RepositoryRoot, "tools", "compile-protocol-catalogs.ps1");
            var result = RunProcess("powershell.exe", new[]
            {
                "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script
            });
            status = result.Message;
            return result.Success;
        }

        private static ProcessResult RunDotnet(IEnumerable<string> commandArguments)
        {
            var arguments = new List<string>
            {
                "run", "--project", CompilerProject, "--no-restore", "--"
            };
            arguments.AddRange(commandArguments);
            return RunProcess("dotnet", arguments);
        }

        private static ProcessResult RunProcess(string executable, IEnumerable<string> arguments)
        {
            var output = new StringBuilder();
            var error = new StringBuilder();
            try
            {
                var startInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = executable,
                    Arguments = string.Join(" ", arguments.Select(Quote)),
                    WorkingDirectory = RepositoryRoot,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var process = new System.Diagnostics.Process { StartInfo = startInfo })
                {
                    process.OutputDataReceived += (_, eventArgs) =>
                    {
                        if (eventArgs.Data != null) output.AppendLine(eventArgs.Data);
                    };
                    process.ErrorDataReceived += (_, eventArgs) =>
                    {
                        if (eventArgs.Data != null) error.AppendLine(eventArgs.Data);
                    };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit();
                    process.WaitForExit();
                    var message = output.ToString().Trim();
                    var errors = error.ToString().Trim();
                    if (errors.Length > 0) message = message.Length == 0 ? errors : message + "\n" + errors;
                    return new ProcessResult(process.ExitCode == 0, message);
                }
            }
            catch (Exception exception)
            {
                return new ProcessResult(false, exception.Message);
            }
        }

        private static string Quote(string value) =>
            "\"" + (value ?? string.Empty).Replace("\"", "\\\"") + "\"";

        private readonly struct ProcessResult
        {
            public ProcessResult(bool success, string message)
            {
                Success = success;
                Message = message;
            }
            public bool Success { get; }
            public string Message { get; }
        }
    }

    [Serializable]
    internal sealed class ProtocolWorkspaceDto
    {
        public int schemaVersion = 1;
        public string generatorVersion = string.Empty;
        public string[] projects;
        public ProtocolCatalogDto[] catalogs;
        public ProtocolWireSchemaDto[] wireSchemas;
        public ProtocolDiagnosticDto[] diagnostics;

        public void Normalize()
        {
            projects = projects ?? Array.Empty<string>();
            catalogs = catalogs ?? Array.Empty<ProtocolCatalogDto>();
            wireSchemas = wireSchemas ?? Array.Empty<ProtocolWireSchemaDto>();
            diagnostics = diagnostics ?? Array.Empty<ProtocolDiagnosticDto>();
            foreach (var catalog in catalogs) catalog.Normalize();
            foreach (var schema in wireSchemas) schema.Normalize();
        }
    }

    [Serializable]
    internal sealed class ProtocolCatalogDto
    {
        public string sourcePath;
        public int schemaVersion;
        public string catalogId;
        public string projectId;
        public string domain;
        public int revision;
        public string defaultCodec;
        public ProtocolMessageDto[] messages;
        public void Normalize() { messages = messages ?? Array.Empty<ProtocolMessageDto>(); }
    }

    [Serializable]
    internal sealed class ProtocolMessageDto
    {
        public string id;
        public string displayName;
        public uint opCode;
        public string direction;
        public string kind;
        public string payloadType;
        public string codec;
        public string reliability;
        public string response;
        public int minimumSchemaVersion;
        public int maximumSchemaVersion;
        public int maximumPayloadBytes;
        public double captureSampleRate;
        public string[] sensitiveFields;
    }

    [Serializable]
    internal sealed class ProtocolWireSchemaDto
    {
        public string sourcePath;
        public int schemaVersion;
        public string sourceType;
        public string projectId;
        public string groupId;
        public string @namespace;
        public string type;
        public string memoryPackMode;
        public string declaration;
        public string memberStyle;
        public ProtocolWireFieldDto[] fields;
        public uint[] reservedIds;
        [NonSerialized] public string reservedIdsText;
        public string QualifiedType => string.IsNullOrEmpty(@namespace) ? type : @namespace + "." + type;
        public void Normalize()
        {
            sourceType = string.IsNullOrWhiteSpace(sourceType) ? type : sourceType;
            memoryPackMode = string.IsNullOrWhiteSpace(memoryPackMode) ? "version-tolerant" : memoryPackMode;
            declaration = string.IsNullOrWhiteSpace(declaration) ? "class" : declaration;
            memberStyle = string.IsNullOrWhiteSpace(memberStyle) ? "property" : memberStyle;
            fields = fields ?? Array.Empty<ProtocolWireFieldDto>();
            reservedIds = reservedIds ?? Array.Empty<uint>();
            reservedIdsText = string.Join(", ", reservedIds);
        }
    }

    [Serializable]
    internal sealed class ProtocolWireFieldDto
    {
        public uint id;
        public string name;
        public string scalarType;
        public string typeName;
        public bool external;
        public bool array;
        public bool optional;
    }

    [Serializable]
    internal sealed class ProtocolDiagnosticDto
    {
        public string severity = string.Empty;
        public string code = string.Empty;
        public string catalogId = string.Empty;
        public string messageId = string.Empty;
        public string message = string.Empty;
    }
}
