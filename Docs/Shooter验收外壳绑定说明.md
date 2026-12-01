# Shooter 验收外壳绑定说明（Unity 薄层）

> 文档类型：仓库验收与绑定指南
> 核校状态：部分核校（2026-11-27，仅本地矩阵、Editor 入口和批处理边界）；其余代码片段为绑定示意，不代表当前窗口实现或全链路实测。

本页维护仓库批处理、验收层次及自定义外壳的绑定说明。按包使用请读 [Editor 本地验收](../Unity/Packages/com.abilitykit.demo.shooter.editor/Documentation~/README.md)或 [View Runtime 验收 API](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Documentation~/README.md)。目录矩阵复用纯 C# 验收，不代表所有同步逻辑已被测试覆盖。

## 1. 抽象边界

纯 C# 层（`AbilityKit.Demo.Shooter.View` 命名空间，asmdef↔csproj 双投影）暴露以下入口：

- [`ShooterAcceptanceCatalog`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterAcceptanceLab.cs#L1)：可选同步模式 `SyncModes`、正式模板 `SyncTemplates`、验收矩阵 `SyncModeMatrix` 与网络环境 `NetworkEnvironments`，UI 直接绑定。
- [`ShooterAcceptanceCatalog.SyncModeMatrix`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterAcceptanceLab.cs#L1)：每个同步模板对应一个 `NetworkSyncProfile`、承载类型、收敛方式和验收准则，避免 Unity 面板把「帧同步」「纯状态同步」「混合同步」混成同一条临时路径。
- [`ShooterAcceptanceLab.Create(...)`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterAcceptanceLab.cs#L1)：一键装配 runtime + presentation + controller + carrier 并已 `StartGame`，返回可运行的 `ShooterAcceptanceSession`。支持 `enableAuthoritativeWorld` 勾选对比模式。
- [`ShooterAcceptanceSession`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterAcceptanceLab.cs#L1)：暴露 `Runtime`/`Presentation` 供渲染，`Run(...)` 走框架 `DemoHarnessRunner` 返回四态结果与指标；`ApplyNetwork(...)` 运行时改网络；`CompareWorlds()` 计算预测/权威差异。
- [`ShooterSveltoGameplayBenchmarkProfiles`](../Unity/Packages/com.abilitykit.demo.shooter.runtime/Runtime/Domain/Gameplay/Scenario/ShooterSveltoGameplayBenchmark.cs)：高实体批量 ECS/Svelto 基准入口，用于把 Shooter 作为性能范式样例，而不是只作为同步样例。

本地矩阵窗口通过 Editor 自动化入口访问这套纯 C# 验收接口；不应由外壳重新实现同步规则。远程连接、宿主观察和场景表现是其他路径，不由本页的本地矩阵覆盖。

## 2. 下拉菜单绑定

```csharp
// 同步模式下拉：未实现的模式置灰（Implemented == false）。
foreach (var mode in ShooterAcceptanceCatalog.SyncModes)
{
    AddDropdownOption(mode.DisplayName, enabled: mode.Implemented, payload: mode);
}

// 网络环境下拉：从理想基线到压力场景，已按序排列。
foreach (var env in ShooterAcceptanceCatalog.NetworkEnvironments)
{
    AddDropdownOption(env.DisplayName, enabled: true, payload: env);
}
```

## 3. 点击「开始验收」

```csharp
var sync = _selectedSyncOption;       // ShooterAcceptanceSyncOption
var network = _selectedNetworkOption; // ShooterAcceptanceNetworkOption

// enableAuthoritativeWorld: 启动时勾选「对比模式」，会额外启动一个独立权威 World。
_session = ShooterAcceptanceLab.Create(in sync, in network, enableAuthoritativeWorld: _compareToggle.isOn);
```

得到 `_session` 后，Unity 有两种驱动方式：

- 离线一键校验：调用 `_session.Run()`，把返回的 `DemoHarnessRunResult.Status`（Completed/Degraded/Unsupported/Failed）与 `Metrics` 直接打到验收面板。
- 逐帧可视化：每个 Unity 帧调用 `_session.Controller.Tick(dt)`，再从 `_session.Presentation.ViewModel` 读取实体位置驱动渲染；若开了对比模式，同步调用 `_session.TickAuthoritativeWorld(dt)` 保持权威 World 对齐。

## 4. 运行时调节网络环境（无需重建会话）

验收的核心诉求之一是「边跑边调网络」。会话启动后，UI 滑条/下拉可随时改网络：

```csharp
// 方式 A：切到目录里的另一个预设。
_session.ApplyNetwork(ShooterAcceptanceCatalog.NetworkEnvironments[3].Profile, "Cross Region");

// 方式 B：用滑条拼一个自定义网络（延迟/抖动/丢包/乱序/带宽）。
var tuned = new NetworkConditionProfile(
    baseLatencyMs: _latencySlider.Value,
    jitterMs: _jitterSlider.Value,
    packetLossRate: _lossSlider.Value,
    reorderRate: _reorderSlider.Value,
    bandwidthKbps: 0);
_session.ApplyNetwork(tuned, $"Tuned {_latencySlider.Value}ms");

// 下一次 Run() 或逐帧 Step 立即生效。
var result = _session.Run();
```

`NetworkProfile` 是会话上的可变属性，`ApplyNetwork` 只改值、不重建 controller，因此调节过程平滑无中断。

## 5. 多 World 对比模式（可选，启动勾选）

当 `enableAuthoritativeWorld: true` 时，会话额外持有：

- [`Session.AuthoritativeWorld`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterAcceptanceLab.cs#L1)：一个独立 [`ShooterBattleRuntimePort`](../Unity/Packages/com.abilitykit.demo.shooter.runtime/Runtime/Application/Runtime/ShooterBattleRuntimePort.cs#L12)，纯前向模拟、无预测/回滚，作为「地面真相」。
- [`Session.AuthoritativePresentation`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterAcceptanceLab.cs#L1)：独立的 `ShooterPresentationFacade`，权威 World 的快照已投影进去，Unity 可用**同一套** `ShooterViewBinder` 渲染第二个视口。

Unity 渲染两个并排视口：

```csharp
// 左视口：客户端预测 World（带预测/回滚，受网络环境影响）。
_viewBinderLeft.Bind(_session.Presentation);

// 右视口：权威 World（地面真相，不受网络影响）。
if (_session.HasAuthoritativeWorld)
{
    _viewBinderRight.Bind(_session.AuthoritativePresentation);
}
```

### 差异高亮

```csharp
var comparison = _session.CompareWorlds();
// comparison.Divergences: 每个玩家的 (ClientX,ClientY) vs (AuthorityX,AuthorityY) 与 Distance
// comparison.MaxDistance: 当前最大偏差，可驱动顶部偏差条
foreach (var d in comparison.Divergences)
{
    if (d.Distance > _tolerance)
    {
        _overlay.Highlight(d.PlayerId, (float)d.Distance);
    }
}
```

`CompareWorlds()` 返回 [`ShooterWorldComparison`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterAcceptanceLab.cs#L1)，内含每实体 [`ShooterWorldDivergence`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterAcceptanceLab.cs#L1)。预测误差越大、偏差越明显，直观展示回滚/预测在网络劣化下的表现。

> 对比模式默认关闭（`HasAuthoritativeWorld == false`），`CompareWorlds()` 返回空结果，不影响纯客户端演示。

## 6. 全矩阵冒烟

验收面板可提供「跑全部组合」按钮，直接调用：

```csharp
var results = ShooterAcceptanceLab.RunCatalogMatrix();
// results: 每个（可运行模板 × 模拟网络预设）一条结果，包含状态和原因。
```

[`ShooterAcceptanceLabTests`](../src/AbilityKit.Demo.Shooter.Runtime.Tests/Client/ShooterAcceptanceLabTests.cs) 中的 `RunCatalogMatrixReturnsBatchResultWithEveryImplementedModeAndNetwork` 对同一方法执行两步契约检查；Editor 自动化入口使用默认 `DefaultStepCount`，不能以两步检查替代 Unity 批处理实测。

正式矩阵入口用于 UI 展示每个模式的验收边界：

```csharp
foreach (var row in ShooterAcceptanceCatalog.SyncModeMatrix.Rows)
{
    AddMatrixRow(row.TemplateId, row.Profile.CompatibilityModel, row.AcceptanceCriteria);
}
```

模板范围以源码 `SyncModeMatrix.Rows` 的 `IsRunnable` 为准；可运行的实验项会执行，保留项不进入矩阵。同一个同步模型可以有多个模板，不应固定枚举三类模式或按模型去重。

## 7. ECS/Svelto 基准入口

Shooter 的高性能 ECS 展示使用 runtime 层基准入口，Unity 面板可单独提供「跑 ECS 基准」按钮，不与网络同步验收按钮混用：

```csharp
var profile = ShooterSveltoGameplayBenchmarkProfiles.ProjectileStormBaseline;
var result = ShooterSveltoGameplayBenchmark.Run(runner, in profile);
// result.Deterministic / TotalInitialEntityFrames / LastResult.StateHash 可直接显示到诊断面板。
```

该基准复用 [`ShooterSveltoGameplayScenarioRunner`](../Unity/Packages/com.abilitykit.demo.shooter.runtime/Runtime/Domain/Gameplay/Scenario/ShooterSveltoGameplayScenarioRunner.cs) 的 `EntitiesDB.QueryEntities<...>()` 批量查询循环，目标是证明示例的 ECS/Svelto 范式入口已经独立于同步策略存在。

## 8. 诊断与一键脚本

- Unity 诊断面板优先绑定 [`ShooterHostDiagnosticsSnapshot`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Hosting/ShooterHostDiagnostics.cs#L16)，它已经汇总帧号、实体数量、最近事件、预测/权威偏差、载体网络统计、快照应用结果、时间锚和 lag compensation telemetry。
- 本地状态同步服务器重启入口：[`restart_shooter_state_sync.ps1`](../Server/Orleans/tools/restart_shooter_state_sync.ps1#L1) 或 [`restart_shooter_state_sync.bat`](../Server/Orleans/tools/restart_shooter_state_sync.bat#L1)，默认监听 `127.0.0.1:41001`。
- TCP Gateway 冒烟入口：[`run_shooter_smoke.ps1`](../Server/Orleans/tools/run_shooter_smoke.ps1#L1)，用于验证 Orleans ShooterSmoke 项目构建、启动、建房、开始、输入、快照订阅与退出闭环。
- 服务端 World 生命周期现在由 [`ServerBattleWorldManager`](../Server/Orleans/src/AbilityKit.Orleans.Grains/Battle/ServerBattleWorldManager.cs#L1) 管理，MOBA 与 Shooter 都只是注册到同一个中立 battle world manager 中。

### Unity 自动化验收

交互步骤与按钮禁用条件见 [Editor 本地验收](../Unity/Packages/com.abilitykit.demo.shooter.editor/Documentation~/README.md)。目录矩阵不会连接窗口中配置的服务器，也不写场景或资产。

Unity 批处理或 CI 继续使用 [`ShooterAcceptanceAutomation.RunCatalogMatrixOrThrow()`](../Unity/Packages/com.abilitykit.demo.shooter.editor/Editor/Windows/ShooterAcceptanceAutomation.cs)，方法名不变。以下命令从仓库根目录运行：

```powershell
$logDir = Join-Path (Get-Location).Path "local/Logs/shooter-acceptance-$(Get-Date -Format 'yyyyMMdd-HHmmssfff')"
New-Item -ItemType Directory -Path $logDir | Out-Null
Unity.exe -batchmode -quit -projectPath Unity -executeMethod AbilityKit.Demo.Shooter.Editor.Windows.ShooterAcceptanceAutomation.RunCatalogMatrixOrThrow -logFile (Join-Path $logDir 'Editor.log')
```

执行前关闭占用同一 `Unity/` 工程的 Editor；不要在同一工程目录同时启动 GUI 和批处理。检查进程退出码和 `Editor.log` 中的 `Shooter acceptance matrix:`，没有该摘要不能认定入口执行成功。全部组合必须为 `Completed`（`Degraded` 也算未完成）；窗口显示失败，批处理保留失败退出。C# 调用可用参数化重载。真实 Gateway、兼容和多进程验收使用各自的仓库 gate，不用此本地矩阵替代。

## 9. 扩展新同步模式的接入点

新增模式时，先核对纯 C# 控制器、目录与模板，不能仅凭 UI 可见就认定已支持：

1. 在 [`ShooterClientSyncControllerFactory.Create`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterClientSyncControllerFactory.cs#L37) 增加对应 `case`。
2. 在 [`ShooterAcceptanceCatalog.SyncModes`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterAcceptanceLab.cs#L1) 增加一项并置 `implemented: true`。
3. 在 [`ShooterAcceptanceCatalog.SyncTemplates`](../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Synchronization/ShooterAcceptanceLab.cs#L1) 增加模板，并让 `SyncModeMatrix` 产出对应验收准则。

本地目录会纳入可运行模板；远程启动、协议兼容或表现支持须沿各自真实消费路径验证，不由目录注册自动获得。
