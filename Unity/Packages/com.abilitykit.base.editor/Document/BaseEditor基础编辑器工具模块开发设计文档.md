# Ability-Kit BaseEditor 基础编辑器工具模块开发设计文档

## 一、文档定位

本文是 `com.abilitykit.base.editor` 的 package canonical 文档。该包现在包含两条必须区分的编辑器基础设施路线：

1. `Editor/Platform`：行为树、HFSM、Trigger Workspace、BattleScenario 和协议编辑器使用的共享基础设施；
2. `AbilityKit.Base.Editor`：保留 `Editor/PoolExtension` 的监视器；旧 `Editor/Framework` 与 `Editor/GamplayTag` 均已退役。

Platform 统一的是编辑器工程能力，不统一领域模型、运行时语义或画布技术。行为树可继续使用 GraphView，HFSM 可继续使用既有分层画布，Pipeline Runtime Debugger 保持只读观察，Trigger authoring model 仍由 Ability 包拥有。

## 二、程序集与依赖边界

`AbilityKit.Editor.Platform.asmdef` 是独立 Editor-only 程序集。它可以依赖 Unity Editor/UI 基础能力，但不得引用 BehaviorTree、HFSM、Pipeline、Trigger 或 Ability 的领域程序集。

依赖方向固定为：

```text
领域 Editor 程序集 -> AbilityKit.Editor.Platform
AbilityKit.Editor.Platform -X-> 任一领域 Editor/Runtime 程序集
```

领域诊断路径、节点类型、运行时快照和资产结构必须由消费方通过 adapter、callback 或贡献对象接入。Platform 不解析 `project.modules[i]`、BT NodeId、HFSM transition path 或 Pipeline PhaseKey 等领域协议。

包级唯一直接依赖是 `com.abilitykit.core`，用于对象池监视器；`AbilityKit.Editor.Platform` 本身无自有程序集引用。安装本包不再引入 ActionEditor、World ECS 或 GameplayTags。

## 三、Editor Platform 能力

### 3.1 Core 与模块注册

Platform 提供服务注册表、模块描述符、模块注册表和显式贡献模型。模块可以注册服务、命令、菜单或面板贡献，并通过 `IDisposable` registration handle 对称注销。

模块、菜单和面板登记默认不进入 `Window/AbilityKit/工具中心`。需要在正式导航中出现时，使用构造参数 `showInHub: true` 显式声明；可打开的目标不得在打开时写资产。此选项不改变注册生命周期、实际 Unity 菜单或其他调用路径。Hub 的“迁移清单（只读）”默认折叠，只显示未准入的发现路径，不能从这里执行。

生命周期约束：

- 重复注册必须显式失败或由调用方先注销；
- Domain Reload、窗口关闭和模块禁用时必须释放 registration handle；
- Platform 只编排贡献，不反向了解领域对象；
- 消费方负责 Unity 事件、运行时 registry 和窗口资源的完整退订。

### 3.2 Localization

Localization 使用稳定文本 key 和模块化资源源，支持：

- 用户语言覆盖；
- 项目默认语言；
- 英文 fallback；
- key fallback；
- 参数格式化；
- `LanguageChanged` 即时刷新通知；
- registration handle 注销资源源。

语言偏好属于用户态或项目设置，不能写入运行时定义资产。消费窗口订阅 `LanguageChanged` 后必须在销毁时退订。

### 3.3 Diagnostics

通用诊断模型包含：

- stable code；
- severity；
- message；
- domain path；
- 可选 Unity target；
- 可选 locate/fix action；
- collection 计数、过滤和搜索。

Platform 提供 IMGUI/UI Toolkit 的诊断呈现基础能力。领域 validator 仍是诊断真相来源，领域 Editor 负责把 validator 结果适配成 Platform diagnostics，并决定路径如何定位到节点、资产或 Inspector。

### 3.4 UserState 与 ProjectSettings

状态分为两层：

- 用户态：使用命名空间化 `EditorPrefs`，保存窗口选择、折叠、筛选、布局等个人偏好；
- 项目态：使用 `ProjectSettings` 资产保存团队应共享和版本控制的默认值，例如默认语言或 catalog 选择。

运行时定义、authoring 内容和导出目标不能偷渡进用户态存储。

### 3.5 Commands

命令系统使用稳定 command id、label key、执行回调和 `CanExecute`。Toolbar、菜单和快捷键应复用同一命令，而不是各自复制业务逻辑。

命令 id 必须跨同一 registry 唯一；窗口销毁时释放所有 command registrations。命令层只表达用户意图，实际保存、导出、定位和运行时操作仍由领域服务完成。

### 3.6 UI 基元

Platform 提供可组合而非强制统一的 UI Toolkit/IMGUI 基元，包括 Toolbar、Search、Splitter、Tabs、EmptyState、StatusBadge、DiagnosticsList 和 Source Sync Card model。

这些控件不规定画布技术，也不要求领域窗口继承统一基类。窗口可以逐步接入，而无需重写现有 GraphView、IMGUI 或 UI Toolkit 交互层。

### 3.7 DocumentSession

通用 DocumentSession 管理：

- 当前文档与 serializer；
- dirty 生命周期；
- 只读保护；
- 有界 undo/redo；
- replace/load/save 后的 baseline；
- 文档切换前的状态判断。

领域层负责定义文档复制、序列化和持久化语义。运行时观察会话必须设为只读，不能因为复用 DocumentSession 而获得 authoring 写权限。

### 3.8 Source Sync

Source Sync 提供规范化状态分类和操作策略，包括 InSync、LocalChanged、SourceChanged、Conflict、Untracked、SourceMissing、InvalidSource，以及 import/export 的 force 判定。

Platform 不读取领域 JSON，也不写 Unity 资产。消费方负责 hash、codec、Undo、dirty、资产 baseline 和刷新；Coordinator/Policy 只统一冲突决策，避免 BT、Trigger 等编辑器各自发明状态机。

### 3.9 Export、Report 与原子写盘

Export 基础设施提供 job/result/report 状态，用于统一 Exported、Unchanged、Skipped/Error 等结果表达。`EditorAtomicFileWriter` 是 canonical Editor-only 文件写入原语，提供：

- UTF-8 no BOM 默认编码；
- 内容一致时不改写并返回 `Unchanged`；
- 临时文件写入；
- `File.Replace`；
- 不支持 replace 或发生 IO 异常时的 move + backup fallback；
- finally 清理 `.abilitykit.tmp.*` 和 `.abilitykit.bak.*`。

领域 exporter 负责 schema、路径、校验和产物语义。Legacy Json/Csv Exporter 不会自动获得上述 export pipeline 能力。

## 四、Legacy 可插拔窗口框架

旧 `PlugableWindow`、`WindowBuilder`、旧 Json/Csv 导出器及对应兼容测试均已退役。领域窗口自行持有编辑模型；新导出流程复用 Platform 的报告和原子写入能力，领域校验与编解码仍由消费方负责。

## 五、其他历史工具边界

### 5.1 Pool Monitor

`PoolMonitorWindow` 从 `Pools.GetDebugSnapshots()` 拉取只读快照，在 Play Mode 展示池状态。它具备对称的 Editor update 订阅/退订和节流刷新，但不改变 Pool 所有权，也不负责释放池内对象。

### 5.2 ActionEditor 示例

Clip 预览和采样器已迁入 `com.abilitykit.actioneditor.impl` 的 `AbilityKit.ActionEditorImpl.Editor`。原命名空间和脚本 GUID 保持不变；引用这些类型的 Editor asmdef 应改为引用新程序集。旧初始化器硬编码的 `Assets/Scenes/SampleScene.unity` 不在仓库中，其自动场景切换和空回调不再安装。

### 5.3 GameplayTags 旧工具退役

标签管理器、标签库资产类型及导出器统一由 `com.abilitykit.gameplaytags` 提供。仓库原绑定旧脚本的 MOBA 示例标签库已迁到正式类型，保留资产 GUID、本地文件 ID、5 条标签和备注。

仓库未发现 `Editor/GamplayTag/` 的其他源码调用或 Unity GUID 引用，旧副本及其 `.meta` 一并移除。若包外项目还持有旧资产，先备份并迁移副本，再用正式窗口打开；仅含旧 `tags` 字段的资产还需显式映射到 `legacyTags`。需要用旧工具读取或导出时，可从 Git 修订 `2410039973d844c5a2c55adc8b7f776f909a5930` 取回旧目录及其 `.meta`，在独立工程中处理。新 C# 输出为 `AbilityKit.GameplayTags.Generated.ProjectGameplayTags`，不保留旧生成类型的兼容别名。

## 六、已接入消费者与治理结论

当前 Platform 的渐进消费者包括：

- BehaviorTree：Localization、Commands、Diagnostics、DocumentSession、Source Sync、Export Report 和 atomic runtime export；
- HFSM：UserState、Commands、Platform Diagnostics adapter、Export Action Registry；
- BattleScenario 与协议编辑器：直接引用共享平台程序集；Pipeline Runtime Debugger 保持独立，不依赖平台；
- Trigger Workspace：Commands、Localization、Diagnostics、Source Sync UI 和 atomic source/runtime export。

统一基础设施不改变领域所有权：

- BT 保持 descriptor-driven GraphView 和 child → parent 边语义；
- HFSM Next Definition/Legacy importer 仍由 HFSM 拥有；
- Pipeline Authoring Graph 在稳定定义和 round-trip 协议出现前不实施；
- Trigger authoring assets、validator、codec 和 runtime exporter 当前仍由 Ability 包拥有，模型下沉前不把完整 UI 强迁到 Triggering Editor。

## 七、测试证据与限制

当前已有：

- `AbilityKit.Editor.Platform.Tests`：覆盖服务/模块注册、Localization fallback、Diagnostics、Commands、State、UI model、DocumentSession、Source Sync、Export/atomic writer 等源码；
- 各领域 Editor 测试仍由领域包维护。

2026-11-29 在 Unity 2022.3.62f1 空白工程分别直装协议编辑器和 ActionEditorImpl：前者仅解析 4 个包，后者不引入 Base Editor，且能发现迁入的粒子预览。仓库 `Unity-Instance2` 的 MOBA 粒子预览定向测试 14/14 通过；平台测试涉及注册、诊断筛选和导出汇总的 3 项计数断言改按声明类型取数，复跑平台测试 29/29 通过，平台实现未改动。

上述结果只覆盖包解析、编译、预览发现和定向测试。完整工作台交互、导出和正式发布未验收。

| 等级 | 状态 | 说明 |
|---|---|---|
| E0 | 已具备 | Platform 与 Legacy 源码、asmdef 和文档存在 |
| E1 | 已具备 | Platform 服务、命令、诊断、状态、UI、会话、同步和导出 API 可被领域编辑器调用 |
| E2 | 已具备 | 采用者见第六节；Pipeline 保持独立 |
| E3 | 部分具备 | 隔离编译及定向 Unity 测试通过，完整编辑器工作流未验收 |
| E4 | 部分具备 | 领域侧存在 golden/export 测试；总体验收矩阵仍待 Unity 执行 |
| E5 | 待建立 | 最终 CI、Unity 批量测试、发布与回滚责任仍需正式门禁 |

## 八、源码阅读路径

1. `Editor/Platform/AbilityKit.Editor.Platform.asmdef`：独立 Platform 程序集边界；
2. `Editor/Platform/Core/`：服务、模块、贡献和平台上下文；
3. `Editor/Platform/Localization/`：本地化服务和资源源；
4. `Editor/Platform/Diagnostics/`：结构化诊断；
5. `Editor/Platform/State/`：用户态与项目态存储；
6. `Editor/Platform/Commands/`：稳定命令注册与执行；
7. `Editor/Platform/UI/`：IMGUI/UI Toolkit 组合基元；
8. `Editor/Platform/Documents/`：DocumentSession；
9. `Editor/Platform/Synchronization/`：Source Sync 分类和策略；
10. `Editor/Platform/Export/`：Export Report/Job 和 atomic writer；
11. `Tests/Editor/EditorPlatformCoreTests.cs`：Platform 测试源码。

## 九、后续治理顺序

1. 由 Unity 正式刷新新增源码、asmdef reference 和 `.meta`，移除临时 csproj validation target；
2. 执行 Platform 与四类编辑器相关 Unity EditMode tests；
3. 建立依赖无环、Domain Reload、语言即时切换、布局恢复、诊断定位、同步冲突和原子导出的总体验收门禁；
4. 完成 `git diff --check`、相关项目定向构建和 `dotnet build Unity.sln --no-restore -m:1`，保持 0 errors；
5. 继续减少硬编码 UI 文本，但不以本地化为由改写领域语义；
6. 按 §5.3 复核旧标签资产、脚本 GUID 和窗口消费者，再决定兼容层的退役条件。
