# Ability-Kit Analyzer 静态约束分析模块开发设计文档

## 一、文档定位

本文是 `com.abilitykit.analyzer` 的 package canonical 设计文档。Analyzer 用于在 Unity 工程和独立 .NET 编译链中检查包依赖、命名空间和程序集引用约束。

当前包同时包含三条运行面：

1. Unity Runtime 配置读取和约束查询；
2. Unity Editor 构建前检查与 Asset/PostProcessor 相关检查；
3. 独立 Roslyn Analyzer。

三条运行面共享约束概念，但不是同一个 Loader、同一个执行时机或同一种失败语义。文档必须按运行面解释结果，不能把一处诊断外推为全工程覆盖。

## 二、模块边界

Analyzer 负责：

- 读取 `PackageConstraints.json`；
- 将包或 asmdef 的约束合并为有效规则；
- 检查禁止命名空间和程序集引用；
- 在 Unity 构建前发现违规并阻断构建；
- 在 Roslyn 编译期间报告 AK1001、AK1002、AK1003 等诊断。

Analyzer 不负责：

- 修复源码、自动重写 using 或 asmdef；
- 证明运行时依赖一定符合架构意图；
- 对未加载、未配置或被跳过的文件提供完整覆盖；
- 替代代码评审、包所有权设计和发布审批；
- 自动保证根目录插件 DLL 与 Roslyn 构建产物一致。

## 三、配置模型与读取路径

### 3.1 约束来源

`ConstraintLoader.ResolveConfigPath()` 按顺序查找：

1. `Assets/Config/PackageConstraints.json`；
2. `Packages/com.abilitykit.analyzer/Config/PackageConstraints.json`；
3. `Packages/com.abilitykit.core/Config/PackageConstraints.json`。

Runtime Loader 找不到文件、读取失败或解析失败时回退到空配置；解析失败记录 Warning，不阻断。asmdef JSON 中的内嵌约束还可以参与合并，实际优先级和字段覆盖应以 Loader 实现为准。

Unity Editor 构建检查器和 Roslyn Analyzer 各自实现配置读取，不应假定它们自动共享 Runtime Loader 的缓存或回退结果。

### 3.2 配置缺失的含义

空配置表示当前运行面没有可执行规则，不表示工程已通过架构约束。为避免“静默通过”误导：

- CI 应单独验证配置文件存在且可解析；
- 发布前应记录实际使用的配置路径和版本；
- Roslyn 工程必须显式注入 `AdditionalFiles`；
- Unity 构建日志应区分“无违规”和“未加载规则”。

## 四、Unity Runtime 运行面

`ConstraintLoader` 面向运行时或共享代码查询约束，提供按包获取约束、判断规则是否启用、判断命名空间是否禁止等 API，并缓存解析后的配置。

它适合为运行时策略或工具查询当前配置，不是编译期完整静态检查器。读取失败回退空配置的设计使运行时不会因配置缺失而崩溃，但也形成 fail-open 边界。

`ConstraintValidator` 可以验证配置模型内部的一致性。它不能证明源码中的所有引用都被扫描，也不能替代 Editor 或 Roslyn 运行面。

## 五、Unity Editor 构建检查面

`NamespaceConstraintBuildChecker` 实现 `IPreprocessBuildWithReport`，在 Unity 构建前扫描程序集源码，并在发现违规时抛出 `BuildFailedException`，从而阻断构建。

### 5.1 当前检查方式

- 逐行识别 `using ` 并提取命名空间；
- 按程序集名称匹配约束；
- 跳过 Editor、Example 和 Test 目录；
- 对每个 asmdef 的处理异常捕获后写日志，可能导致单个程序集静默漏检；
- 精确规则优先于通配符规则；未列程序集仅在 `GlobalDefaults.Enabled=true` 且 `ApplyToUnlistedPackages=true` 时使用全局默认约束。

这是一种轻量文本扫描，不是 C# 语义分析，无法完整处理别名、条件编译、全限定名、生成代码或复杂语法。

### 5.2 构建阻断和日志风险

发现违规时构建失败是当前最强的门禁行为。检查日志统一写入 Unity 工程的 `Logs/AbilityKit.Analyzer/`：

- `build-check.log` 和 `build-errors.txt`：构建前检查与违规报告；
- `compile-check.log`：编译检查；
- `editor-check.log`：Editor 手动检查。

日志不再依赖 Windows 根目录写权限，但工程目录只读时仍可能丢失诊断。每个程序集异常只记录日志而不重新抛出，也可能让构建通过但实际漏检。

## 六、Roslyn Analyzer 运行面

`ForbiddenNamespaceAnalyzer` 是独立 Roslyn Analyzer，通过 `AdditionalFiles` 查找 `PackageConstraints.json`。在 Compilation Start 阶段加载配置，并注册以下类别的分析：

- 禁止命名空间引用；
- 禁止程序集引用；
- 未匹配约束项。

上述约束规则包含 AK1001、AK1002、AK1003。Analyzer 开启并发分析并忽略生成代码，诊断路径独立于 Unity Editor 构建检查器。

`ConfigTableDefinitionAnalyzer`（AK1004）与 `TriggerPlanUsageAnalyzer`（AK1005、AK1006）依据编译中的类型和成员符号检查调用点，不依赖命名空间约束配置，也不生成代码。后者保护 Triggering 的正式装配契约：

| 诊断 | 触发条件与修复 |
| --- | --- |
| AK1005（错误） | 构造同一泛型类型的 `ExecCtx`，从同一个局部变量或参数复制控制和其余已显式传入的非作用域字段，且仅替换业务上下文、黑板和集合解析器。改用 `WithBlackboards` 或 `WithExecutionScope`，避免漏传可选执行服务。首次装配、新控制、显式替换其他服务以及跨类型转换不在此规则内。 |
| AK1006（错误） | 将普通 `PlannedTrigger`（单参数或显式空执行根）直接传给 `TriggerRunner.Register`，或在同一块内相邻两条语句中创建并仅使用一次该局部执行器完成注册，且阶段、优先级明确来自构造时的同一个计划局部变量或参数。必须改用 `RegisterPlan` 以获得统一装配检查。底层注册仍可用于自定义触发器、不同排序或非空执行委托；计划直接执行也不受限制。 |

规则仅在相应正式 API 可解析时启用，对其他程序集中的消费者同样生效；不按类型短名猜测，不分析生成代码、动态调用或配置内容。AK1006 对局部执行器只跟踪相邻声明及完整注册语句，利用操作树核对局部符号及引用次数，不推断别名、分支、跨方法流转或复用实例。局部注册的接收者和事件 Key 限于无显式调用的简单读取（不含静态字段读取）；直接构造注册允许在所有计划读取之前求值接收者和事件 Key，不对可能改变计划读取顺序的复杂表达式报错。未诊断不代表装配规范已满足。诊断定位于错误的构造或注册表达式，每处由一个 Analyzer 报告。回归使用现有 `src/AbilityKit.Analyzer.Configuration.Tests` 中的语义测试及 `moba-codegen` gate，Release 构建同步包根 DLL，实际宿主编译另行验证。

### 6.1 注入责任

如果 `.csproj` 或宿主编译器没有把配置作为 `AdditionalFiles` 注入，Analyzer 会找不到配置并静默不执行规则。当前 `src/AbilityKit.Demo.Moba.Core/AbilityKit.Demo.Moba.Core.csproj` 已显式包含约束文件，可作为真实 .NET 消费证据。

仅存在源码或 DLL 不等于规则已接入。消费方应同时验证：

1. Analyzer DLL 被编译器加载；
2. `AdditionalFiles` 指向预期配置；
3. 诊断编号和严重级别符合工程策略；
4. 生成代码、排除目录和增量编译行为符合预期。

## 七、产物与同步责任

包内同时存在：

- 根目录 `AbilityKit.Analyzer.Plugin.dll`；
- `DotNet~/AbilityKit.Analyzer/bin/Debug` 本地调试产物；
- `DotNet~/AbilityKit.Analyzer/bin/Release` 发布产物；
- Roslyn 及其依赖 DLL。

仅正常的 Release 构建（包含项目引用触发的构建）将 `AbilityKit.Analyzer.Plugin.dll` 复制到包根并核对 SHA256。Debug、设计时和跳过编译器执行的构建不发布。复制不涉及依赖 DLL 或 Unity 的 `.meta` 文件。

在包根运行以下命令，把 `<运行目录>` 替换为仓库 `local/Logs/` 下已创建的本次运行目录。检查现有包时先单独执行第一条命令，它不构建也不复制；若任一 DLL 缺失或两者内容不同，检查失败。确认要更新包根时再执行第二条。

```powershell
dotnet msbuild 'DotNet~/AbilityKit.Analyzer/AbilityKit.Analyzer.csproj' -t:VerifyUnityAnalyzer -p:Configuration=Release *> '<运行目录>/verify.log'
dotnet build 'DotNet~/AbilityKit.Analyzer/AbilityKit.Analyzer.csproj' -c Release *> '<运行目录>/release.log'
```

校验通过只证明包根 DLL 与本地 Release 输出一致，不证明输出已包含最新源码，也不证明 Unity 已加载插件。

构建完成后仍需单独确认 Unity 导入和加载结果。发布或升级 Analyzer 时必须记录：

- 使用的源码提交和构建配置；
- 根目录插件 DLL 的生成来源；
- 包根 DLL 是否与 Release 输出一致，宿主是否加载了预期版本；
- 依赖 DLL 的版本和复制策略；
- Unity 与独立 .NET 消费方分别加载了哪一份产物。

否则可能出现 Unity Editor 与 .NET CI 使用不同规则版本的隐性分叉。

## 八、失败矩阵

| 场景 | Unity Runtime | Unity Build Checker | Roslyn Analyzer |
|---|---|---|---|
| 找不到配置 | 回退空配置 | 使用自身 Loader 行为 | 无 AdditionalFile 时可能静默跳过 |
| JSON 解析失败 | Warning 并回退 | 以自身实现为准 | 以自身实现为准 |
| 发现违规 | 不负责阻断 | 抛 `BuildFailedException` | 报告诊断 |
| 语义复杂 using | 不检查 | 文本扫描可能漏检 | 由 Roslyn 语义模型分析 |
| asmdef 处理异常 | 不适用 | 捕获并可能静默漏检 | 不适用 |
| 未列程序集 | 仅在全局默认启用且允许应用到未列包时返回默认约束 | 与 Runtime 使用相同配置模型语义 | 取决于配置匹配逻辑 |
| 生成代码 | 不适用 | 取决于扫描路径 | 当前忽略生成代码 |
| 日志不可写 | 取决于调用方 | 项目内日志写入失败时当前会吞掉异常 | 由编译器报告 |

## 九、采用证据与成熟度

已确认的采用证据：

- `src/AbilityKit.Demo.Moba.Core/AbilityKit.Demo.Moba.Core.csproj` 显式注入 `PackageConstraints.json`，证明 Roslyn 运行面存在真实 .NET 消费者；
- Unity Editor 构建检查器实现了构建前阻断路径；
- `src/AbilityKit.Analyzer.Configuration.Tests` 覆盖精确规则、通配符、未列包开关、全局关闭和空配置字段。

当前已具备配置语义专项测试，但尚未覆盖 Roslyn 诊断、跨平台构建验证、插件版本一致性校验或 CI 发布门禁。因此成熟度如下：

| 等级 | 状态 | 说明 |
|---|---|---|
| E0 | 已具备 | Runtime、Editor 和 Roslyn 源码存在 |
| E1 | 已具备 | Unity Editor 检查入口和 .NET Analyzer 可加载 |
| E2 | 局部具备 | Moba Core csproj 使用 AdditionalFiles |
| E3 | 局部具备 | 配置语义已有自动测试，Roslyn 诊断和 Unity 构建阻断仍缺专项覆盖 |
| E4 | 未确认 | 未找到跨平台 Smoke 或归档 artifact |
| E5 | 未确认 | 构建阻断存在，但配置完整性、产物同步和 CI 责任未闭合 |

## 十、源码阅读路径

1. [ConstraintLoader.cs](../Runtime/AbilityKit.Analyzer/Configuration/ConstraintLoader.cs)：Runtime 配置路径、回退和合并；
2. [NamespaceConstraintBuildChecker.cs](../Editor/ConstraintSettings/NamespaceConstraintBuildChecker.cs)：Unity 构建前扫描和阻断；
3. [ForbiddenNamespaceAnalyzer.cs](../DotNet~/AbilityKit.Analyzer/Analyzer/ForbiddenNamespaceAnalyzer.cs)：Roslyn 诊断、AdditionalFiles 和排除规则；
4. [PackageConstraints.json](../../../../src/Config/PackageConstraints.json)：仓库当前实际提交的约束数据源；
5. [AbilityKit.Demo.Moba.Core.csproj](../../../../src/AbilityKit.Demo.Moba.Core/AbilityKit.Demo.Moba.Core.csproj)：真实 Roslyn 配置消费者。

## 十一、后续治理顺序

1. 统一三条运行面的配置发现路径和版本记录；
2. 对 asmdef 异常从静默日志升级为可观测失败；
3. 增加 Roslyn 诊断、AdditionalFiles 缺失和 Unity 构建阻断的自动测试；
4. 在宿主侧核对实际加载的插件与已校验的 Release 产物；
5. 把配置完整性和 Analyzer 版本锁定接入 CI 后，再升级 E4-E5。
