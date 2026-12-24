# MOBA 性能分析与汇总规范

> 文档类型：Canonical 设计（MOBA 示例策略）  
> 事实基线：2026-12-23
> 核校状态：部分核校。Console Release 技能脚本与 Diagnostics 已核对；Unity、服务器和真实双链性能未核校。

## 1. 先区分成本发生在哪一段

适用于玩法、宿主和表现维护者。沿用[跨模块性能与热路径治理](../../10-EngineeringQuality/05-CrossModulePerformanceAndHotPathGovernance.md)，一份结论只回答一个工作负载、一个窗口、一个环境的问题。先证明工作量相同，再判断是调用变多、单次变慢还是分配增加。

| 成本 | 计量单位和边界 | 归因入口 |
| --- | --- | --- |
| 离线构建 | 每次导表、代码生成、编译、资源发布分别计时，冷构建和增量分组 | 构建日志、输入清单与输出哈希；不要计入对局 |
| 单局构建 | 每次 `configure`（模块、容器、解析配置、创建运行世界）、`start`（会话与 Flow）、`setup`（阶段切换到 InMatch、初次 HUD） | 先看三段各自的 ms/局、B/局；再用调用树或独立加载测试拆解。会话从 Initialize 中开始，不覆盖进程启动、宿主构造和之前的 BattleStartConfig 读取 |
| 首次使用 | 首次获准推进的 Tick 单列；第一次施法、命中、生成实体可能更晚 | 按帧号与事件对照时间线，重复同一动作验证懒加载，不能只丢首帧就称为稳态 |
| 持续运行 | 每次 Tick 尝试、每次系统/动作、每实体或每候选对象 | 分开看 `flow`、`simulation`、`output`；对照 world、技能、Trigger、伤害与 Buff 的实际调用路径 |
| 峰值与恢复 | 每波集中施法、每次导入、每段重演独立窗口 | 记录峰值帧、持续帧数、积压与恢复成本，不混入常态平均 |
| 退出与重入 | `stop` 仅含停止流程；另看多局释放后对象、池容量和保留内存趋势 | Dispose 后的导出不算玩法；没有独立 Dispose 耗时，也不能用累计分配证明泄漏 |

## 2. 框架能力与责任

| 入口 | 已有职责 | 不负责 |
| --- | --- | --- |
| [Diagnostics](../../../../Unity/Packages/com.abilitykit.diagnostics/README.md) | `ProfilerHub`、`EditorProfiler`、作用域、计数器、调用树与跨度导出。`FlushPending` 合并线程缓冲 | 不识别英雄、场景、稳态或预算 |
| [MOBA 探针](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Diagnostics/MobaPerformanceProfiling.cs) 与 [诊断指标](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Diagnostics/MobaBattleDiagnosticsService.cs) | 共享业务探针还受诊断通道控制；优先使用已有标记 | 指标常量不证明本局执行；缺失不作零值 |
| [Console 宿主](../../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/ConsoleBattleBootstrapper.cs)、[会话](../../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/MobaConsoleProfiling.cs)、[阶段汇总](../../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/MobaConsoleProfileStages.cs) | 项目持有场景、窗口、采集期和报告；默认关闭。只在开启时记录阶段，结束后聚合 | 不改变同步时钟、业务分支或资源选择，不给每个业务节点自动推算分配 |
| [BenchmarkRunner](../../../../src/AbilityKit.Benchmarking/BenchmarkRunner.cs) | 定位后用隔离的 Execute 和明确操作数复测，独立预热、耗时分位数、当前线程 B/op | 不用微基准替代整局。通用用例放 Runtime.Benchmarks，专属矩阵按治理规范独立归属 |

```mermaid
flowchart LR
    A[功能预检与输入指纹] --> B[独立进程装配]
    B --> C[首 Tick 与预热]
    C --> D[采集 Tick 与子阶段]
    D --> E[停止与释放后导出]
    E --> F{结果与覆盖完整?}
    F -->|否| G[保留原件并标记 invalid]
    F -->|是| H[同组跨轮比较与专项复验]
```

进程内只允许一个分析会话，宿主串行推进，退出先停止推进线程再释放。Tick 前合并上批计数器与跨度，避免每帧深复制；单帧过载仍会丢失。单局阶段样本最多 65,536 条，超限丢弃后续样本并计数。中断、异常、导出失败时保留日志，不能仅凭进程返回码或已有文件判定成功。

## 3. 本地复跑与配置矩阵

在仓库根目录的独立 PowerShell 窗口运行，要求 .NET 10、依赖已还原及当前发布配置。先用 `./tools/run_test_gate.ps1 -Gate moba-console-smoke -Configuration Release -ResultsDirectory local/Logs/test-gates` 做正确性预检。下例只使用本地 Lockstep 技能脚本；不依赖默认同步模式。回车通过管道提供，不把交互等待计入 Tick。

```powershell
$root = Join-Path $PWD ("local/Logs/moba-console-profile/" + (Get-Date -Format yyyyMMdd-HHmmss-fff))
New-Item -ItemType Directory -Path $root -ErrorAction Stop | Out-Null
$project = 'src/AbilityKit.Demo.Moba.Console'
dotnet build "$project/AbilityKit.Demo.Moba.Console.csproj" -c Release --no-restore *> "$root/build.log"
if ($LASTEXITCODE) { throw "build failed: $root" }
$env:SYNC_MODE = 'Lockstep'
$env:ABILITYKIT_MOBA_PROFILE = '1'
$env:ABILITYKIT_MOBA_PROFILE_WARMUP = '10'
$rows = foreach ($run in 1..4) {
    $env:ABILITYKIT_MOBA_PROFILE_DETAIL = if ($run -eq 4) { '1' } else { '0' }
    $dir = (New-Item -ItemType Directory -Path "$root/$run" -ErrorAction Stop).FullName
    $env:ABILITYKIT_MOBA_PROFILE_DIR = $dir
    '' | dotnet "$project/bin/Release/net10.0/AbilityKit.Demo.Moba.Console.dll" --skill *> "$dir/run.log"
    if ($LASTEXITCODE) { throw "process failed: $dir" }
    $log = Get-Content "$dir/run.log" -Raw
    $files = @(Get-ChildItem $dir -Filter '*.stages.json')
    if ($files.Count -ne 1 -or $log -notmatch 'ALL TESTS PASSED!' -or $log -notmatch 'SyncMode set to: Lockstep' -or
        $log -match 'Fatal error|Connection error|Failed to export') { throw "invalid scenario: $dir" }
    $report = Get-Content $files[0].FullName -Raw | ConvertFrom-Json
    $ticks = @($report.summary | Where-Object { $_.stage -eq 'moba.host.tick' -and $_.window -eq 'measured' })
    if ($report.schemaVersion -ne 1 -or $report.samplesDropped -ne 0 -or $report.spansDropped -ne 0 -or
        $report.metricOperationsDropped -ne 0 -or $report.attempts -ne 155 -or $ticks.Count -ne 1 -or
        $ticks[0].hits -ne 144) { throw "invalid coverage: $dir" }
    $report.summary | Select-Object @{n='run';e={$run}},@{n='detail';e={$report.detail}},*
}
$rows | Export-Csv "$root/summary.csv" -NoTypeInformation -Encoding UTF8
$rows | Where-Object { -not $_.detail -and $_.window -eq 'measured' } |
    Format-Table run,stage,hits,meanMs,p95Ms,p99Ms,maxMs,bytesPerCall
```

155 是本次 `--skill`（槽位 1、重复 5 次）的预期 Tick 尝试数，脚本变更先复核预期并换 workload 版本，不要放宽检查凑通过。环境变量作用于当前进程，完成后关闭该窗口。全局 `ProfilerHub` 不适合并行用例混采。

| 对照组 | 固定项与唯一变量 | 可回答的问题 |
| --- | --- | --- |
| 关闭 / 标准 / 明细 | 固定脚本、配置与日志，`PROFILE=0`、`PROFILE=1`、再开 `PROFILE_DETAIL=1`（均带 `ABILITYKIT_MOBA_` 前缀） | 关闭时只用外部计时或独立基准估算采集扰动；标准定位阶段；明细按配置或动作归因，不混排 |
| 进程冷启动 / 同进程重建 | 固定内容与构建，改变进程或世界复用范围 | 区分首次 JIT、缓存、世界重复装配；上述脚本只跑新进程，不保证 OS 文件缓存冷 |
| 空载 / 常规 / 峰值 | 固定输入序列和时长，每次只改实体数、技能密度、候选规模或命中率之一 | 判断固定成本、线性增长、扇出及峰值；需要对应脚本或 fixture，并非已有 CLI 开关 |
| 本地 / Unity / 服务端 | 相同玩法输入，分别记录宿主、渲染、日志、构建后端与网络条件 | 分别立基线。状态同步按快照重建与导入，帧同步按输入帧、检查点和重演度量；不能混用确认游标或以本地脚本替代联机回归 |

先单因素筛查，再组合最敏感的两项，例如实体数 × 每帧施法数；保留两项各自的单因素对照。生产配置只经正式发布链变更，不为测量编辑生成物。禁止按英雄或资源 ID 增加执行特例。

## 4. 读数与热点台账

1. 看同名前缀的 `*.stages.json`。`lifecycle` 每局单列；`first` 是首次尝试；`warmup` 是其后 N 次（默认 0，非法值回退 0）；`measured` 是余下尝试，不自动证明稳态。`samples` 含阶段、尝试序号、逻辑帧、线程、毫秒、分配字节。`CanAdvance` 拒绝不采，`CanCommit` 拒绝仍有耗时但不走输出；重试可能重用帧号。按尝试序号配对，缺输出先查失败，不能称提交吞吐。
2. `summary` 按阶段与窗口汇总 `hits`、`totalMs`、`meanMs`、`p50Ms/p95Ms/p99Ms/maxMs`、`allocatedBytes`、`bytesPerCall`。分位按升序第 `ceil(p × n)` 项，少样本同时报 n 和最大值。调用频次为窗口 hits / 同窗 Tick 尝试数；业务每秒次数需明确使用模拟时长还是墙钟。`flow` 包含 Flow 与 Features，`simulation` 合并 HostNetwork/Client/Runtime，`output` 含表现、同步适配、时间线、绑定及可选录像。父 Tick 已包含子阶段，禁止相加。
3. `Stopwatch` 为经过时间，不等于 CPU 时间；分配取当前托管线程差值，跨线程不可用为 null。嵌套探针、日志、列表增长等也可能产生分配。不是进程存量、原生内存、GPU 或 GC 停顿。精确归因用分离开关和隔离微基准；泄漏另做多局静置后快照对照。
4. 读同名前缀普通 JSON 的 `flame`，保留完整父路径，以 `selfMs` 找自身热点，`totalMs` 找昂贵子树，`hits` 区分多次调用与单次昂贵。火焰树跨整局，不能当作 `measured` 子集；帧尖峰用 Chrome 时间线按线程和帧查，SVG、folded、speedscope 辅助浏览。未埋点子调用会计入自身；采样栈比例不等于调用次数。
5. 每轮分别排总耗时、自耗时、频次、分配总量、单次分配和尾延迟。对应 `world.system.*` 看执行次数和实体规模；技能看 `moba.skill.pipeline.step`、runner、活跃数量；Trigger 看 dispatch → evaluate → execute 数量和通过率；效果看 action 调用、失败和 `moba.effect.action.allocatedBytes` 的通道可用性；Buff 看 drain 与 pending。先确认分子分母同窗口、同覆盖，计数器不是作用域。若缺细分证据，登记待补，不拿父级分配按耗时摊派。

每次交付保留下列记录，原件留在 `local/Logs/`。阶段 JSON 只是测量原件，不能代替完整基线：

| 记录 | 必填内容 |
| --- | --- |
| run | 日期、runId/sessionId、提交及 dirty 差异指纹、构建与配置哈希、机器/CPU/内存、OS、运行时、后端、开关、复跑命令、日志与原件路径 |
| workload | 脚本版本、输入/seed 或明确未控制、Tick 步长、实体与事件数、冷暖条件、预热与轮数、断言结果、实际尝试/提交数、丢样与无效原因 |
| hotspot | 阶段 / 窗口 / 完整路径 / owner / 触发条件 / hits 与分母 / self 与 inclusive / P95、最大帧 / B、B/op / 证据 / 下一步和复验状态 |
| comparison | 基线与候选逐轮值、各组中位数与范围、绝对差、相对差、噪声区间、预算来源、结论与复核人；基线为零只报绝对差 |

同配置至少三次独立进程初筛，候选与基线交错执行。对各轮 P95 取中位数须标为“轮 P95 中位数”，不能称合并 P95。环境漂移、工作量变化、异常、丢样或证据不齐标 `invalid` 并保留原件；方向不一致或差异落在重复波动内标“待复验”。优化按累计影响、帧预算风险和复现率排序，复跑原场景并检查成本是否移到首帧或释放。无批准预算只作观察，禁止自动覆盖基线。

### 4.1 构建与运行时分段复验

`samples` 和 `summary` 增加 `parentStage`，表示当前串行宿主探针的直接父级，顶层为 null。汇总键为 `(stage, parentStage, window)`；读取旧报告时缺字段表示父级未知，不能反推层级。所有阶段均为包含子级的计量。比较同一轮、同一窗口的互斥路径；父级减直接子级只表示未细分部分，含探针和日志成本，不等于业务自身开销。

| 父级 | 直接子阶段 | 计量边界 |
| --- | --- | --- |
| `moba.host.configure` | `moba.build.register`、`container`、`resolveConfig`、`runtimeWorld`（后三项同前缀） | 注册、初始容器 Build、配置解析、世界装配；外部已提供配置时不会执行 resolveConfig |
| `moba.build.resolveConfig` | `moba.config.database` | 配置工厂及加载策略，不是纯文件读取或纯反序列化 |
| `moba.build.runtimeWorld` | `moba.build.bootstrapFlow`、`serviceAttributes`、`createWorld`、`connectClient`（后三项同前缀） | 初始化引导、按特性构建服务、Host 创建世界、进程内客户端打开；未分段部分包括启动参数和宿主装配 |
| 本次 `moba.build.createWorld` | `moba.config.triggerPlans` | [Console 配置工厂](../../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/ConsoleConfigModule.cs) 的聚合与规则加载；按实际解析处归属，不在注册时预加载。`moba.config.lubanGroup` 仅在单独的组工厂被调用时出现 |
| `moba.host.simulation` | `moba.simulation.network`、`client`、`runtime`（后两项同前缀） | 三个宿主调用位置；可空调用的阶段次数不代表真实消息数量或系统执行次数 |

2026-12-22 本地 .NET 10 Release 按 §3 复验，三轮标准和一轮明细均 155 次尝试，三项丢样均为 0。以下取标准轮各自均值的中位数，MB 按 10⁶ B。`configure` 约 1,792 ms、136.31 MB。其中 `database` 约 648 ms、54.31 MB，`triggerPlans` 约 333 ms、65.35 MB，两者在不同分支，合占约 88% 的分配。前者耗时更高，后者分配更多。不能把 `createWorld` 的 76.54 MB 再与 `triggerPlans` 相加。正式窗口 `runtime` 约 14,990 B/次，`simulation` 约 15,190 B/次。优先复查配置解码、规则构建和世界系统执行，不据此直接引入缓存。这是带采集的本地观察，既不是跨版本提速证据，也不是硬预算。

### 4.2 从加载工厂到逐系统归因

沿用 §3 的同一入口。.NET 10 Console 在数据库、规则加载和 `moba.simulation.runtime` 三个同步窗口绑定 [ThreadStage](../../../../src/AbilityKit.Diagnostics/ThreadStage.cs)。接收器按线程、栈顺序嵌套，测量秒表耗时和当前线程托管分配。细分记录写入阶段报告，不为每条规则或每行引用另生成火焰图跨度。相关 .NET 工程引用 Diagnostics，共享源码的新增测点仅在 `NET10_0_OR_GREATER` 启用，不改变 Unity 包依赖。

| 父窗口 | 阶段与口径 |
| --- | --- |
| `moba.config.triggerPlans` | `trigger.read` 读取聚合文件，`parse` 解析到 DTO，`expand` 展开模块，`build` 创建记录、Cue 和执行树，`revision` 取内容版本或计算版本，`directory` 加载规则目录，`merge` 合并目录结果。`trigger.appendIndex` 是 `build` 的子项，包含追加与索引维护，不能再累加到父级。加载目录不代表有独立规则。 |
| `moba.config.database` | `config.read` 分组读取，`binary` / `text` 分别为二进制与文本反序列化；`dtoTable` 建 DTO 表，`entryTable` 转换并填充运行表，`publish` 提交与发布通知。 |
| `config.binary` | `config.describe` 包含生成表解码 `lubanDecode`、逐行引用恢复 `restoreReferences`、描述序列化 `renderDescription` 以及行归一化等未细分工作；同级 `config.createRows` 从描述生成 DTO。引用恢复次数是调用次数，不是实际解析成功的引用数量。 |
| `moba.simulation.runtime` | `world.system.*` 沿用已启用且通过 `CanExecute` 的 `WorldSystemBase.Execute` 标记，测量 `OnExecute`，不含检查、初始化、清理及没有经过该基类的执行路径。同名系统按阶段名与父级聚合，不区分实例。 |

读取 `*.stages.json` 的 `systemRanking`：`byTotalMs`、`byAllocatedBytes`、`byHits` 分别按正式窗口累计耗时、分配和调用数降序排列。三份列表是同一组样本的不同排序，不相加。频次为 `hits / measuredTicks`，每次成本用 `meanMs` 和 `bytesPerCall`，每 Tick 摊销用对应总量除以 `measuredTicks`。窗口为空、样本丢失或缺少预期系统时不出回归结论。按 §3 的三轮标准组逐轮统计，再对同名同父级同窗口取中位数，明细组只作解释。嵌套探针和记录样本的成本会出现在父级，系统之和不等于世界成本。异步工作、其他线程、Unity 和真实联机链不在本次覆盖内。

### 4.3 多负载复跑与基线差异

先按 §3 构建并验证 Release Console，随后在仓库根目录执行 `python -X utf8 tools/profile_moba_matrix.py`。记录打印的目录，以 `python -X utf8 tools/profile_moba_matrix.py --baseline <上次目录>/matrix.json` 独立复跑。该入口消费现有阶段报告，不安装或替代 `dotnet-trace`。工具自测：`python -B -X utf8 -m unittest discover -s tools/tests -p test_profile_moba_matrix.py`，输出重定向到 `local/Logs/`。

- 默认 `--repeats 2 5 8 --rounds 3 --warmup 10`，按轮交替启动独立进程。`--detail` 单独成组。仅在采集开启的 `--skill` 中读取 `ABILITYKIT_MOBA_PROFILE_SKILL_REPEATS`（1–10，默认 5）。槽位 1 施法 1 Tick 后等待 30 Tick，三档预期 62/155/248 次尝试，正式窗口 51/144/237 Tick。改变的是脚本长度，不是并发数、角色数或施法密度，不能据此推算吞吐上限。
- `local/Logs/moba-console-profile/matrix-*` 下保留逐轮日志、原始报告与 `summary.csv`。检查成功标志、脚本、30 Hz Lockstep、分窗、三个系统与关键子阶段、三类丢样。`matrix.json` 记录执行环境、Release DLL 集合指纹、Configs 目录指纹和原始文件位置；`medians.csv` 按次数、窗口、父阶段、阶段取逐轮指标中位数，只有正式窗口给出每 Tick 摊销。缺轮留空，不将逐轮 P95 的中位数当合并分位数。
- `diff.csv` 给出本次减基线的绝对差和百分比。缺项不计算差，零基线不算百分比。机器、运行时、配置、脚本口径、负载列表、轮数、预热、明细等不一致拒绝对比。构建指纹允许不同，需另行核对代码变更。脚本节奏改变须同步更新 workload 版本和验证条件。进程冷启动不等于 OS 冷缓存；随机身份、后台负载和 JIT 状态未锁定。

| 入口 | 分段及读数边界 |
|---|---|
| `config.describe` | `config.rowObject` 将生成行转为 JObject；`normalizeFields` 遍历属性并解析嵌套值；`restoreReferences` 恢复引用；`finalizeRow` 校正特殊字段、遗漏和空值并追加。遗漏和空值集合的创建仍计入父级。 |
| `config.createRows` | `config.modifierRewrite` 覆盖修饰器重写和重新输出文本；`dtoParse`、`dtoConvert` 对应通用解析和逐项转换，`dtoGroup` 是专用路径，需区分 `config.text` 等不同父级。 |
| 技能、角色与 Trigger | `moba.skill.rules/step/reevaluate` 按角色记录；`moba.hfsm.actor` 包含 `selectCast/create/tick`；`moba.trigger.tick/reconcile/history` 分别记录推进、整批重评、权威帧检查及可能的裁剪。子步骤继承运行窗口，不参与系统排名。重评点的执行时序不同，不因分配相近就删除任一调用。 |

2026-12-23 本地同构建 A/A：两组各 3 档 × 3 轮，无丢样。首组 5 次档中位数中，890 次 `rowObject` 分配约 13.24 MB，2 次 `modifierRewrite` 约 10.20 MB。正式窗口两组 `skill.reevaluate` 和 `trigger.reconcile` 各约 2,981 / 2,816 B/Tick，`hfsm.tick` 约 3,509 / 2,936 B/Tick。`moba.simulation.runtime` 分配差 −8.31%，平均耗时差 −14.23%，说明同构建也存在波动；这些数值只用于定位，不作为优化收益或门禁预算。

### 4.4 路径复用与跨轮稳定性

沿用 §4.3 的命令。矩阵契约升级到 schema 2，原始阶段报告仍为 schema 1。新旧矩阵不能直接对比，优化前后应使用相同探针。每轮 `activity` 记录正式窗口各次尝试的 `moba.hfsm.actor`、`moba.skill.step`、`moba.hfsm.pass`、`moba.hfsm.tick` 调用次数直方图和有序序列指纹，保留零次帧。`actor` 是经过技能装配筛选的角色访问数，不是全世界实体数。`diff.csv` 的 `activityMatch` 仅在两组内及组间四种序列均一致时为真，不证明角色身份、事件内容或状态完全相同。为假时只能查看描述性差异，不直接归因。

`stability.csv` 对同键每项指标给出 `(最大值 − 最小值) / 中位数 × 100%`。全零记 0，中位数为零但有波动或极差比例超过 10% 标记 `noisy`；缺项、少于三轮或分母不适用标记 `insufficient`。差异表并列两组状态。该标记用于筛选需复跑的指标，不是统计显著性或性能门禁。

`moba.hfsm.advance` 记录常规机器推进；`pass` 是一次同帧重评，包含 `transitions`、路径读取 `path` 和动作投影 `project` 等。按父级区分常规 Tick 与重评的 `path`，不与父级重复累加。`GetActivePathText` 逐段验证传入的上次路径，内容相同才复用；切换和恢复后以当前机器为准，不跳过状态机调用。`config.rowFlags` 计量遗漏与空值集合，空字段不再建立集合。`config.modifierRewrite` 下的 `modifierParse/Definitions/Bind/Render` 分别对应文本解析、定义加载、绑定和输出，不据此跨会话复用可变 DTO。

### 4.5 隔离复跑、角色规模与排名

矩阵 schema 3 在 §4.4 基础上加入场景，原始阶段报告仍为 schema 1。`python -B -X utf8 tools/profile_moba_matrix.py --scenarios skill move stress --repeats 5` 按轮交替跑三种负载。`skill` 仍按次数执行；`move` 为两轮移动施法加收尾，共 194 Tick；`stress` 使用现有脚本，种子 1337、生成参数 300，每步预算扣 3 但可能只执行 1 Tick，含收尾实为 158 Tick。后两者的 repeats=0 表示不应用施法次数。三种脚本均经本地 Lockstep 输入路径，校验实际尝试数和完成标志。

默认使用已构建的 Release 输出，可用 `--release-dir` 指定同类目录。每次复制到本轮 `release/`，复制前后检查源和副本，启动副本中的 DLL，结束后再次核对副本。`--team-size 1`、`2`、`3` 只在副本按原顺序选择两队前 N 名，保留本地玩家，默认不裁剪；对比不同规模时分别建组，不混用基线。检查 `activity` 中的角色访问分布，不能把名册人数当作同时施法人数。目录包含配置和二进制，仅作本地复验。

相同参数追加 `--baseline <上次目录>/matrix.json`。`diff.csv` 保留全部差异；`ranked.csv` 按场景、次数、窗口和指标分别对非零绝对变化降序排名，保留符号，仅收两组都稳定的项。生命周期看总分配和总耗时，正式窗口看每 Tick 分配和耗时且须通过活动序列核对。无合格项只写表头，不代表没有变化。动作投影 `moba.hfsm.project` 和瞄准 `moba.hfsm.aim` 分开记录；配置 `flattenDefinitions`、`expandTemplates` 按直接父级区分，`cloneDefinition` 是后者的子项，可能跨更外层路径聚合。

### 4.6 跨阵容趋势与分配预算草案

先按 §4.5 跑完整阵容，再以该轮 `release/` 为 `--release-dir`，保持场景、次数、轮数、预热和明细开关一致，分别追加 `--team-size 1` 和 `--team-size 2`。保留每组 `matrix.json` 旁的 `release/`，执行 `python -B -X utf8 tools/profile_moba_matrix.py --scale <1v1>/matrix.json <2v2>/matrix.json <3v3>/matrix.json`。输出在 `local/Logs/moba-console-profile/scale-*/`，`sources.json` 记录输入，`scale.csv` 按场景、次数、窗口、直接父级、阶段、指标和队伍规模列出中位数与稳定性。

`--scale` 不启动战斗，也不放宽 `--baseline`。核对副本签名、同构建、同环境和非阵容配置；小阵容必须按最大阵容原序截取，除 Players 外的开局字段一致。每档各轮活动序列须一致，正式窗口每个 Tick 的 `moba.hfsm.actor` 次数必须等于双队人数；召唤等导致计数不恒定时拒绝用此分母。相邻输入档均稳定才计算 `deltaPerActor = (本档中位数 − 上档中位数) / 双队人数差`，缺行、缺轮或波动过大不填增量，不按零补齐。该值包含新增角色组合带来的交互变化，不是单个英雄的独立成本。

构建看 `moba.host.configure` 的 `allocatedBytes`，正式窗口看 `moba.simulation.runtime` 的 `bytesPerTick`，规模敏感度看后者的 `deltaPerActor`。三项按场景分组，先用同构建重复采集确认噪声，再用独立候选构建复核。预算仅作排查提示，未批准为门禁；计时、分配和保留内存不能互相替代。

二进制描述在还原引用后直接构造独占 DTO，外部原始 JSON 仍走 `modifierRewrite`。§4.5 的 `flattenDefinitions` 和 `cloneDefinition` 是旧探针；现用 `decodeDefinitions` 记录定义表读取，`expandTemplates` 下的 `materializeTemplate` 记录逐模板创建对象。新旧阶段不做同名差值，比较共同父级 `config.binary` 和 `moba.config.database`。

### 4.7 技能推进、同构建噪声与预算提示

`moba.skill.step` 是每个候选角色进入协调器的次数，不等于在跑技能数。`active` 只记录有运行项的执行器，`target`、`permission`、`advanceContext`、`pipelineTick`、`syncHfsm` 和 `finishPhase` 分别观察目标、执行资格检查（含短路）、上下文推进、管线执行、状态机同步和阶段收尾。`targetContext`、`preCastContext`、`castContext` 只包创建与初始化，可能归在不同父级。`diagnostics` 是系统末尾的采样与耗时上报。无效步长告警、死亡保留判定只在对应分支构建回调。

实体同步分 `moba.entity.group` 和逐实体 `register`；持续效果分 `moba.continuous.collect`、逐活动项 `item` 及其 `managed`、`process`。用 §4.6 对照每 Tick 次数和分配，不把活动项当作角色。`trigger.revision` 下的 `revisionToken`、`revisionRender`、`revisionUtf8`、`revisionDigest` 对应对象树、规范文本、编码与摘要；命中已有版本缓存时可能没有这些子项，不能补成零。不同版本采样点变化时，耗时只用于定位。

1. 按 §4.5 独立运行两次，第二次用第一轮的 `--release-dir <首轮>/release`，不复用原始报告。执行 `python -B -X utf8 tools/profile_moba_matrix.py --aa <首轮>/matrix.json <复跑>/matrix.json`。要求构建指纹和契约相同、每组至少三轮。`aa-*/noise.csv` 保留差值，只有双侧稳定且正式窗口活动匹配才填 `absoluteNoise` 和 `noisePercent`，基线为零不算百分比。单对 A/A 是观察差，不是统计置信区间；候选变化未超出观察差时优先复测。
2. 在 §4.6 的 `--scale` 命令后按需追加 `--build-budget 125000000 --tick-budget 8000 --actor-budget 250`，单位依次为 B/构建、B/Tick、B/Tick/新增角色。数值仅为示例，分别按场景、规模检查，输出 `budgets.csv`。等于上限为 `within`，严格超过为 `over`，缺值或不稳定为 `unavailable`；首档没有增量。超限不改变退出码，不能作为上线门禁。

### 4.8 收尾、重复注册与版本排序的归因

`moba.skill.finishPhase` 按直接子级区分 `publishPreCastComplete`、`publishCastComplete`、`publishFailure`、`endPhase`、`endExecution`、`cleanups`、`endedSnapshot` 和 `startCast`。这些阶段可能由其他入口调用，按父级筛选再看调用次数和每次分配；收尾后同步衔接的施法算在 `startCast` 内，不能再加上其内部的上下文创建。提前返回的结束尝试不代表成功写入快照。`moba.continuous.item` 新增执行许可 `permission`、衰减重投影 `reproject` 和托管状态回写 `sync`，仅实际进入相应路径才有样本。

`moba.entity.register` 仍计每次注册尝试。只有主索引与字典一致、实体引用相同、四种分类键均存在且相同时才跳过写入。用相同阵容的每 Tick 次数核对工作量，换队、缺键、注销重建与回滚另做功能回归。`trigger.revisionRender` 按 Ordinal 排序当前对象的属性引用，保留数组顺序；对比该阶段及共同父级，不将规范文本排序的收益归给 `revisionToken`。版本值、原始对象和发布资源不得因采样改变。

### 4.9 发布分发、持续效果与跨批次趋势

技能事件复用已有 `SkillCastContext`。在 `moba.skill.publishCastComplete` 下检查 `eventLog`、`eventDiagnostics`（含按需创建诊断草稿）和 `eventDispatch`。后者保持 `moba.event.typed → objectCheck → object` 的顺序，类型化回调可能改变订阅，只有检查命中才发 object。`moba.trigger.run` 包含条件与执行，`moba.trigger.actions` 仅覆盖进入动作的路径。共享分发及执行阶段按直接父级聚合；要归因到某一次收尾，回到原始样本核对调用链，不能把所有事件的总量都算给它。低频事件同时报告正式 Tick 数、调用次数、B/次和 B/Tick。

`moba.continuous.process` 可下钻到 `hasHandler`、`context`、`intervalDispatch` 及其 `intervalHandler`，计时未到、无处理器、上下文缺失均可能提前退出，追赶时一次处理可多次派发。`moba.continuous.managed` 下按 `buff`、`trigger`、`pipeline`、`motion`、`projectile` 区分实际实现。所有这些分段均为包含子调用的值，不能父子相加。

从本批起，Trigger DTO 直接写出规范 JSON；`trigger.revisionSerialize` 取代该路径的 `revisionToken` 和 `revisionRender`。对象和字典按最终属性名 Ordinal 排序，保留数组顺序、默认值、空值和原有编码与摘要算法。合并版本等已有 JToken 路径仍使用 `revisionRender`。跨版本只比较共同父级 `trigger.revision` 和 `moba.host.configure`，以完整发布表的规范文本和 `ContentRevision` 对照测试约束兼容性。

按时间顺序传入至少两份同契约矩阵，最后一份可另配同构建独立复跑：

```powershell
python -B -X utf8 tools/profile_moba_matrix.py --trend <旧>/matrix.json <中>/matrix.json <新>/matrix.json --trend-repeat <新复跑>/matrix.json --build-budget 125000000 --tick-budget 8000
```

`local/Logs/moba-console-profile/trend-*/sources.json` 记录顺序；`trend.csv` 从第 2 批开始逐对列出前后构建、中位数、差值与 §4.5 排名。不稳定、缺项和工作量变化仍保留原始行，不参与排名。`headroom` 是本批稳定值距提示上限的余量，负值表示超出；不跨阵容换算。仅末对附带 §4.7 的 `absoluteNoise`；`exceedsNoise` 仅对有排名且有有效 A/A 的项判断绝对变化是否严格大于观察差。空白不表示零或通过。

### 4.10 订阅回调、间隔执行与 Motion 结束

`trigger.subscription.evaluate`、`trigger.subscription.execute` 记录 TriggerRunner 实际进入的条件和执行回调。带所有者的订阅进一步观察 `moba.subscription.evaluate` 下的 `predicate` 和 `moba.subscription.execute` 下的 `actions`。不经过该装饰器的订阅没有对应子项。若回调未覆盖分发分配，先检查其他监听器与分发准备，不把差额自动算作总线开销。

持续效果按 `moba.continuous.intervalGate` 和 `intervalExecute` 区分许可检查与每个有效触发请求。`moba.trigger.context` 为执行上下文创建，`moba.trigger.run` 下的 `predicate` 和 `actions` 为条件与动作。直接父级相同的动作可能跨入口合并；单次间隔归因需核对原始样本。Motion 的 `advance` 记录日常推进，`landing` 为落地尝试，`landingExecute` 才是服务调用，`end` 和 `stopSource` 分别观察完成及运动源清理。按父级区分托管更新和状态回写，不能把完成次数视为每 Tick 工作量。

§4.9 的 `--trend` 同时生成 `summary.md`，只展示最后一对。生命周期和正式窗口分别按负载、指标列出当前稳定中位数前五，即使没有变化也保留热点；变化另按是否超过同构建 A/A 观察差分组。预算区只列已指定上限且余量为负或无法判定的行，未提供预算时不能据空表判定通过。完整变化、稳定性和工作量匹配仍查 `trend.csv`。

### 4.11 样本审计与实施成熟度

在 §4.9 命令追加 `--audit-samples`，保留每份矩阵同目录的原始 `*.stages.json`。离线检查轮数、报告路径、运行环境、丢样、正式窗口汇总次数和四项活动签名；缺档或冲突时停止，不生成看似通过的报告。普通 `--trend` 仍可只用矩阵。`summary.md` 列首差，`activity-diff.csv` 保留每轮每处差异：`within` 对本组同负载首轮，`adjacent` 对上组同负载同序号，`repeat` 对最后一组同序号；复跑编号在最后一组之后。`attempt` 从首次 Tick 起算，`measuredTick` 从预热后起算，均从 1 开始，不是权威帧号。

第十、十一批及十一批同构建复跑共 27 份报告：移动 attempt 16、62（正式 5、51），压力 33、57（正式 22、46），三轮都是 `moba.hfsm.pass` 从 13 到 14；其他三项活动序列一致。该点记录当前帧重新求值循环，不等于角色数变化。样本不含请求方和状态迁移原因，不能据此断言具体机制回归，也不应忽略这些 Tick 重新排名。

`exclusive.csv` 仅覆盖正式窗口，按组、负载、轮次和阶段汇总。同一次尝试、同线程、同名阶段的包含成本之和减直接子调用成本之和，分别除以正式 Tick 数或调用次数；递归同名也按直接边扣一次。缺父级或负残差拒绝统计（耗时允许浮点舍入误差）。这是已采样边界内的剩余成本，含未打点逻辑和探针开销，不代表函数体净成本；不区分同名阶段的不同祖先。输入、宿主与模拟不可混用预算。本批不增业务探针，不根据独占排名改执行链。

| 归属与证据 | 成熟度 / 风险分类 | 当前处置与重评条件 |
|---|---|---|
| HFSM / 跨批活动漂移 | 工作量异常待查 | 保留不可比标记；先核对重新求值来源，场景稳定后重建对照 |
| Trigger 订阅 / 低频高分配 | 实现成熟度待核，尚未证明为临时实现 | 核对订阅、上下文所有权和替换计划，稳定复现后再评估缓存 |
| 持续效果与 Motion / 落地低频 | 共享机制，样本不足 | 分开报告日常与结束，增加有效事件数，不为单次峰值引入池化 |
| Trigger 版本生成 / 已有一致性测试 | 已验证契约，保留现状 | DTO、序列化或发布表变化后复验完整版本值 |
| Console 采集 / 探针自身成本 | §4.17 已量化固定技能脚本的当前线程分配差异；耗时排序不稳定 | 不把探针增量算成玩法成本，不从单个模块机械扣除整帧差值 |
| 战斗诊断采集 | §4.18 关闭 Console 探针后独立对照四档；Full 每帧写入状态快照 | 对比玩法前先对齐采集模式、通道、采样间隔和实际写入量 |
| 快照采样间隔与阵容 | §4.19 对照 1v1、3v3 的四种采样间隔 | 分开看全窗均值、采样帧和非采样帧峰值；降频不保证削峰 |

对临时路径须记录替换依据和责任模块；未核实则标待核。架构复杂度或框架能力缺口先记录规模证据与复评条件；资源泄漏、无界增长和错误重复执行优先按正确性排查。预算仍仅提示。

### 4.12 架构成熟度与探针保留清单

本节只判断具体路径，不给整个模块贴“临时”标签。显式弃用且有替代接口的路径列为迁移候选；仍有调用契约、旧数据恢复或失败隔离责任的路径保留；同名或相邻操作只能作为重复职责的核查线索。下表为源码核对，测试名指向复评入口，不表示本次已执行战斗回归。

| 责任边界与源码入口 | 本次判断 | 复评条件与验证入口 |
|---|---|---|
| 技能管线：[SkillPipelineRunner](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Skills/Pipeline/SkillPipelineRunner.cs) 的 `StartCast`、阶段收尾与 `SkillTargetLostPolicy.Legacy` | 多处可发布 `Bound.CastComplete`，但命名探针 `publishCastComplete` 只包其中一处。不能用它代表所有完成事件，也不能据多个发布点判定重复执行。旧目标丢失策略属于显式分支。 | 先按同一次施法核对完成、结束及失败顺序，列出仍选旧策略的配置；覆盖即时与跨 Tick 收尾后再讨论收敛。定义预热由 `MobaSkillPipelinePrewarmTests` 覆盖，不能替代收尾断言。 |
| Trigger：[订阅装饰器](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/MobaTriggerPlanSubscriptionService.cs) 与 [执行器](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/Execution/MobaTriggerPlanExecutorRuntime.cs) | 所有者门控、来源及黑板绑定与执行器的条件求值、停止传播、动作结果不是同一职责。类型化回调能改变 object 订阅，双通道不是无用重复。 | 保留订阅时序；用 `MobaBoundTriggerEventTests` 的回调增删订阅、`MobaTriggerPlanSubscriptionServiceTests` 的所有者匹配及 `MobaTriggerPlanExecutionRunnerTests` 的执行结果分别验证。不要从两层 `evaluate` 推断同一条件执行两次。 |
| 上下文：[构造](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Context/Execution/MobaCombatExecutionContextFactory.cs)、[运行时身份](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Context/Runtime/MobaRuntimeContextService.cs) 与 [管线数据袋](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Context/Runtime/AbilityContextExtensions.PartialGuidelines.cs) | 强类型载荷优先；数据袋是管线兼容入口。来源消失后从快照构造执行上下文，与给缺身份的旧快照补造身份是两回事。不能合并成一个长期缓存。 | 新增字段先说明查询目的和身份所有者；替换数据袋前逐个核对读写方，用 `MobaContinuousExecutionContextTests` 的来源失效和句柄保留用例、`MobaRuntimeContextIdentityTests` 复查。 |
| 持续效果：[间隔推进](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/MobaContinuousTickProcessor.cs) 与 [修饰查询](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Modifiers/MobaContinuousModifierQueryService.cs) | `TickLegacyFloat` 是兼容分支；标记 `Obsolete` 的合并查询契约才是明确迁移候选。投影查询与解释服务已有独立接口，不能把诊断辅助入口当作正式战斗取值路径。 | 先盘点旧接口引用及注册，分别转向 `IMobaContinuousModifierProjectionQuery` 和 `IMobaContinuousModifierExplainService`；正式数值走属性上下文或领域参数解析。退役前核对周期计时、恢复与数值精度，参见 `MobaContinuousLifecycleTests`、`MobaModifierPrecisionPolicyTests`。 |
| HFSM：[MobaCharacterHfsmRuntime](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/StateMachine/MobaCharacterHfsmRuntime.cs) 的 `ReevaluateCurrentFrame` 与 `CreateLegacyNormalModeSnapshot` | 重入请求设置 `_reevaluateRequested`，单次外层调用最多推进 8 轮；同 Tick 跨角色、跨入口计数不是这个上限。缺 Mode 的旧快照有独立恢复分支。 | 不通过删轮次或删恢复分支压低读数。先区分外部调用与重入请求，再用 `MobaCharacterHfsmTests`、`MobaCharacterHfsmRollbackPreflightTests` 核对迁移和恢复。 |

**跨批归因。** 已按直接父级逐轮复核，父级是当前采样栈的边界，不一定是实际发起重新求值的调用方。 第十批到第十一批，三轮一致且同构建复跑一致的直接父级变化如下（次数为该父级下的 `pass` 次数，不是整帧总次数）：move attempt 16 的 `moba.skill.castSyncHfsm` 0 → 1；move attempt 62 的 `moba.skill.castSyncHfsm` 0 → 1；stress attempt 33 的 `moba.skill.castSyncHfsm` 0 → 1；stress attempt 57 的 `moba.skill.castSyncHfsm` 0 → 1。 这里没有角色、施法实例或重入请求标识，不能证明具体状态迁移的因果关系。沿用 §4.11 的不可比标记。

**探针取舍。** 对照第十一批及其同构建 A/A 复跑（`00f53925e4a0`，标准模式，3 个负载 × 3 轮 × 2 组）。在 MOBA `Runtime/Application` 与 Triggering `Runner/TriggerRunner.Dispatch.cs` 中，仅枚举字面量 `ThreadStage.Begin` 的 `moba.skill/hfsm/event/trigger/subscription/continuous/motion` 七个前缀及 `trigger.subscription`。将当前源码名称与 18 份历史报告的正式窗口按名关联，83 个名称中 71 个有记录，13 个出现多个直接父级。不是全仓覆盖率，也不证明当前工作区与历史二进制一致。

| 建议级别 | 范围与理由 | 处理规则 |
|---|---|---|
| 基线保留 | [矩阵工具](../../../../tools/profile_moba_matrix.py) 用 `moba.hfsm.actor`、`moba.skill.step`、`moba.hfsm.pass`、`moba.hfsm.tick` 构造活动签名；`moba.trigger.reconcile` 另有必需父级校验。 | 不随清理改名、移动或关停。要改先更新校验、版本及对照基线；构建与系统级必需点同理。 |
| 保留归因边界 | `moba.trigger.run` 出现 5 个直接父级，`moba.hfsm.pass` 出现 4 个。 | 继续按父级拆读；跨入口聚合的独占成本不能反推出具体施法。 |
| 专项明细候选 | `moba.hfsm.path`、`project`、`aim` 在 18 份正式窗口各出现 51,978 次；`moba.motion.landingExecute` 仅 12 次。 | 前者先测开关扰动，后者先补有效场景；频次高不等于开销高。这里只提出分层建议，未改变 `PROFILE_DETAIL` 或采集行为。 |
| 未命中待验证 | 12 个名称在上述正式窗口无样本，包括 `moba.event.object`、`moba.skill.publishFailure`、`moba.hfsm.create`。 | 先查首次与预热窗口，再用有订阅、失败或创建场景核验。无样本不等于无调用方或零成本。 |

优先复用现有 `ThreadStage`、阶段报告和 `--audit-samples`；尚缺的是同名阶段的实例关联、重入请求来源和采集扰动对照，不是另一套计时器。先验证现有报告和测试能否回答问题，再决定是否需要扩展框架。本文不批准新增机制、退役接口或更改采样默认值。

### 4.13 兼容路径的消费者与退役条件

本次以 `Unity/Packages` 和 `src` 中可检索的 C# 源码为准，区分声明、服务注册、调用和测试替身。下列“未找到”不覆盖外部程序集、反射、未展开的生成代码或动态写入的字符串键。这里记录迁移前提，不改变运行契约。

**上下文数据袋：保留读边界，按字段核对写方。**

| 路径 | 调用证据与替代边界 | 复评条件 |
|---|---|---|
| 动作输入 | [MobaPlanActionInputAssembler](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/PlanActions/Core/MobaPlanActionInputAssembler.cs) 先尝试 `triggerArgs`，未解析到瞄准输入才尝试 `executionContext.Payload`。除技能载荷外，数据袋分支读取 `AimPos`、`AimDir`，位置不可用时还读 `AreaCenter`。 | 新链路优先使用已有强类型输入。迁移前验证显式原点、缺位置但有方向、区域中心回退及两个来源同时存在的优先级，不能把字段逐项拼成一次输入。 |
| 效果上下文 | [EffectContextWrapper](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Effect/EffectContextWrapper.cs) 读取 `ContextKind`，并从内层上下文读取 `TriggerId`、`SourceConfigId`、`OwnerKey`、`Frame`；这是适配层读取证据，不等于每条技能路径都会创建包装器。 | 按字段列出写入者、读取时点及缺值语义；不能以模板 ID 代替实例身份，也不能用现在的状态重建当时的事件。 |
| 扩展方法 | [AbilityContextExtensions](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Context/Runtime/AbilityContextExtensions.cs) 定义数据袋读写辅助方法。声明了 setter 不证明存在写入，按键直接读取也不依赖同名 getter。 | 未核实接收者类型、实际写方和外部管线前，不按同名检索次数删除公开成员。优先核对上述直接读取的 8 个键，而不是一次替换整个数据袋。 |

**修饰查询：先迁移诊断消费者，最后才考虑旧注册。**

1. **正式保留**：[查询实现](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Modifiers/MobaContinuousModifierQueryService.cs) 同时声明投影、解释和已弃用合并接口的 `WorldService` 注册。[持续效果视图](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/Views/MobaContinuousRuntimeViewBuilder.cs) 已依赖 `IMobaContinuousModifierExplainService`。分开的能力已有实现，无需另建一套查询缓存。
2. **已迁移**：[诊断采样器](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Diagnostics/MobaBattleDiagnosticStateSampler.cs) 可选注入 `IMobaContinuousModifierExplainService`，按角色和属性类别查询解释。[编辑器测试](../../../../Unity/Packages/com.abilitykit.demo.moba.editor/Tests/MobaBattleDiagnosticStateSamplerTests.cs) 和 .NET 快照测试只替换解释接口，不再要求替身提供投影查询或数值计算。采样边界见 §4.15。
3. **有条件退役**：旧合并接口和对应注册必须晚于消费者、测试替身及外部接入核对。仅退役旧契约，不删除承载新接口的实现。带 `Obsolete` 的诊断数值辅助方法另行核对，不作为正式战斗的数值来源；投影和解释均不替代属性上下文或领域参数解析。

**周期计时：保留定点推进与浮点视图，旧算法单独评估。**

- 本次找到的四个显式生产实现（`BuffContinuousRuntime`、`MobaMotionContinuousRuntime`、`MobaProjectileLaunchContinuous`、`MobaTriggerIntervalContinuousRuntime`）都继承 `MobaContinuousRuntimeBase`。满足周期配置、有效间隔、处理器等前置条件后，[Tick 处理器](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/MobaContinuousTickProcessor.cs) 走 `IntervalRemainingRaw` 定点路径。实现 `IMobaContinuousIntervalState` 本身不证明实际发生了周期派发。
- `TickLegacyFloat` 只对非该基类的间隔状态实现可达；它处理非有限余量、扣时和归一化，不调用 `DispatchInterval`。在上述实现中未找到进入该分支的类型。`IntervalRemainingSeconds` 仍是视图和诊断读取的接口，不能随旧算法一并移除。
- [生命周期测试](../../../../src/AbilityKit.Demo.Moba.Tests/Continuous/MobaContinuousLifecycleTests.cs) 的 `TestPeriodicContinuous` 同样继承运行时基类。追赶、上限与无效间隔用例不能证明旧分支等价。待核对外部实现和扩展契约，并以非基类夹具记录到期余量及回调次数后再决定退役。把旧分支改成派发效果属于行为变化，不纳入清理。

上下文写入证据见 §4.16。后续仍须核对外部接入与非基类计时契约。仅凭仓库内引用减少，不删除兼容入口，也不推断耗时或内存收益。

### 4.14 迁移前的兼容行为测试

以下用例固定当前实现的可观察结果，不授权改变玩法，也不表示旧接口可以直接移除。复验时在现有 `AbilityKit.Demo.Moba.Tests` 工程按类名筛选，报告落在 `local/Logs/` 下独立的时间戳目录。

| 入口 | 断言与限制 |
|---|---|
| [TraceScopeLifecycleTests](../../../../src/AbilityKit.Demo.Moba.Tests/Trace/TraceScopeLifecycleTests.cs) | 在效果作用域内调用真实动作输入组装器：空数据袋退回执行载荷；只有方向时不从另一载荷拼位置；零位置可回退区域中心，有效瞄准位置优先；投射物命中明确提供的原点仍有效。退出作用域后拒绝组装。 |
| [MobaCastModifierContextTests](../../../../src/AbilityKit.Demo.Moba.Tests/Continuous/MobaCastModifierContextTests.cs) | 用同一查询实例对照旧合并接口与独立解释接口，按采样器使用的角色、属性类别查询已激活修饰，核对来源、值和捕获信息，另查空结果、过滤及暂停。验证的是查询契约，不是 Unity 采样器注入、服务缺失或编辑器装配。 |
| [MobaContinuousLifecycleTests](../../../../src/AbilityKit.Demo.Moba.Tests/Continuous/MobaContinuousLifecycleTests.cs) | 非基类夹具有可用上下文和匹配处理器。覆盖未到期、恰好到期、跨多周期、NaN 和正无穷余量；旧分支更新浮点余量，不请求上下文、不派发。与已有定点追赶用例并列，不能把两条路径视为等价。 |

### 4.15 诊断采样的可选解释依赖

- [快照测试](../../../../src/AbilityKit.Demo.Moba.Tests/Diagnostics/MobaBattleDiagnosticSnapshotCaptureTests.cs) 的 `Sample_MissingOrEmptyExplanation_PreservesRawModifier` 通过 `WorldTestInjector` 执行成员注入，不扫描自动注册。分别省略解释服务、提供只返回空列表的解释服务；后者须按角色和 `Attribute` 类别调用一次。两种情况均通过 `Sample()` 写入同一帧的属性和修饰，物攻基础值 20、最终值 25，保留来源 77，`HasExplanation` 为假。
- 采用 `AttributeWorldServicesModule` 的夹具会自动注册真实查询实现，省略替身不等于缺少服务。快照与编辑器装配测试显式覆盖解释接口，避免为验证诊断读数而初始化持续效果与战斗执行服务。非空解释的属性映射及同源解释只消费一次，由编辑器 `TrySampleActorAttributes_ExplainMatchesMappedAttributeAndIsConsumedOnce` 单独验证。
- 本次在 `Unity/Packages` 与 `src` 的 C# 源码中，旧合并接口只见声明、注册、实现和 §4.14 的兼容对照测试。保留旧注册；以上验证不覆盖外部宿主，也不构成性能对比。

### 4.16 上下文数据袋：写入方、读优先级与缺值

沿 §4.13 的两个读取入口，按 [键名转换](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Context/Runtime/AbilityContextKeys.cs)、扩展方法调用和字符串键核对 `Unity/Packages`、`src` 中的 C# 源码。下表区分写入数据袋与仅设置同名强类型字段。未找到直接写方不排除外部调用、动态键或配置回调。

| 键与类型 | 已核对的写入方 | 读取时点与缺值 |
|---|---|---|
| `aim.pos`、`aim.dir`（`Vec3`） | [技能管线](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Skills/Pipeline/SkillPipelineContext.cs) 初始化及 `UpdateInput` 经 `SetAim` 同步；[效果管线](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Effect/EffectPipelineContext.cs) 初始化显式写入零位置和前向。 | 动作组装优先读技能管线或效果的技能视图；数据袋分支使用 `TryGetData`，方向缺失不会套用 `GetAimDir` 的前向默认值。效果管线已写入的前向则算有效方向，阻止回退到另一载荷。 |
| `area.center`（`Vec3`） | `SetAreaInfo` 有写入实现，本次仅找到测试调用，未确认生产写方。 | 仅在数据袋位置缺失、类型不符或为零时尝试；中心也须非零。显式命中原点另走命中载荷语义。 |
| `context.kind`（`int`） | 技能管线初始化写 `Skill`；效果管线写入调用方传入的种类。[效果调用器](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Effect/MobaEffectInvokerService.cs) 先初始化，再执行可选配置回调。 | `Wrap` 对已有 `IEffectContext` 原样返回；新包装器在创建时确定种类。无匹配整数时，技能管线取 `Skill`，其他取 `Unknown`。后续改键不更新包装器种类。 |
| `trigger.id`、`source.config.id`、`frame`（`int`），`owner.key`（`long`） | 未确认这四个键的直接生产写方。强类型执行快照中的同名值不算写袋。 | 包装器每次请求执行快照时先询问内层提供者。成功则整份返回，不用袋中值填零；否则读这四键，缺失或装箱类型不匹配时为零，来源及根均用 `SourceContextId`。 |

[回归入口](../../../../src/AbilityKit.Demo.Moba.Tests/Trace/TraceScopeLifecycleTests.cs)：`Action_input_resolves_one_aim_source_and_preserves_explicit_origin` 对照空袋、真实效果初始化和区域回退；`Effect_wrapper_` 两例验证提供者优先、种类固定、回退字段重读和类型不匹配。[执行快照](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Context/Snapshots/MobaTriggerExecutionSnapshot.cs) 仅有非零帧也能通过 `IsValid`，但不满足 `HasExecutionSource`。统计时不能把快照有效计为执行来源完整，也不能把测试写入当作生产调用频次。

### 4.17 Console 性能探针的三档对照

[对照测试](../../../../src/AbilityKit.Demo.Moba.Tests/Smoke/MobaConsoleProfilingTests.cs) 使用同一 Release 构建、同一进程，逐局新建本地 Lockstep 宿主。槽位 1 重复 5 次，固定脚本而非默认联网入口。三轮顺序分别为 `off/basic/detail`、`basic/detail/off`、`detail/off/basic`。这里比较的是 Console 性能探针，不切换战斗事件、状态快照的 `BattleDiagnosticCaptureMode`，也不表示关闭全部诊断。

| 档位 | `PROFILE` / `PROFILE_DETAIL`（均以 `ABILITYKIT_MOBA_` 为前缀） | 本机三轮 B/Tick 范围 | 各轮平均耗时范围（ms/Tick） |
|---|---|---:|---:|
| off：无 Console 分析会话 | 0 / 0 | 3,161–3,221 | 0.246–0.885 |
| basic：阶段、跨度及计数器 | 1 / 0 | 7,237–7,251 | 0.497–0.663 |
| detail：另启用带业务标识的明细标记 | 1 / 1 | 8,137–8,242 | 0.369–0.543 |

计量包住 `ConsoleBattleTestScriptDriver.Tick()`，等待间隔为零；含帧准入、上一批探针合并及当前帧记录，不含脚本 `Apply`、初始化、结束导出与报告写盘。不能用内部 `moba.host.tick` 直接替换这个窗口：它在 `FlushPending` 之后才开始，关闭时根本不存在。每局校验 155 帧连续推进，首帧和后续 10 帧只保留原始样本，正式 144 帧。开启时另核对实际模式、尝试数及三项丢弃计数；任一检查失败不产出整组汇总。

2026-12-23 本机首组同轮相减，basic 比 off 多约 4.0–4.1 KB/Tick，detail 比 basic 再多约 0.89–0.99 KB/Tick（十进制）。这是当前线程托管分配差，不是保留内存，也不是某个探针函数的净成本。三轮耗时排序发生反转，不能据此给出固定减速比例。相同脚本与帧数不证明每次施法都命中；跨版本还要核对业务负载。此用例不设性能阈值，不加入常规冒烟门禁。

复跑：先按 §3 完成正确性预检，再在仓库根目录单独运行以下测试。`overhead-*/summary.json` 保存每轮顺序、正式帧数、平均耗时、P95 与 B/Tick，子目录 `outer.json` 保存逐帧原件，开启组另有标准分析导出。

```powershell
$root = (New-Item -ItemType Directory -Path ("local/Logs/moba-console-profile/overhead-" + (Get-Date -Format yyyyMMdd-HHmmss-fff)) -ErrorAction Stop).FullName
$env:SYNC_MODE = 'Lockstep'
$env:ABILITYKIT_MOBA_PROFILE = '0'
$env:ABILITYKIT_MOBA_PROFILE_DIR = $root
dotnet test src/AbilityKit.Demo.Moba.Tests/AbilityKit.Demo.Moba.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~Compare_profiler_overhead_on_identical_skill_ticks' --results-directory "$root/tests" --logger 'trx;LogFileName=overhead.trx' *> "$root/test.log"
if ($LASTEXITCODE -or @(Get-ChildItem "$root/overhead-*/summary.json").Count -ne 1) { throw "invalid comparison: $root" }
```

### 4.18 战斗诊断采集的四档对照

沿用 §4.17 的脚本、外层 Tick 和 11 + 144 帧分窗，固定关闭 Console 基础和明细探针。每局 `SetupBattle` 后从当前世界解析真实采集器与采样器，设置 `EnabledChannels=All`、`StateSampleIntervalFrames=1`，只切换 `BattleDiagnosticCaptureMode`。首轮按下表顺序，随后每轮左移一档，共 16 局。不计初始化、切档回填、计数读取和导出，不手工补事件或调用采样器。

2026-12-23 本机 Release、Console Lockstep 独立运行。分配为当前线程每局正式窗口平均值的四轮范围，非保留内存；事件和快照均为每局正式窗口增量。

| 模式 | B/Tick | 平均 ms/Tick | 事件 | 状态快照 | 指标历史 |
|---|---:|---:|---:|---:|---:|
| Off | 2,884–2,952 | 0.192–0.944 | 0 | 0 | 0 |
| Metrics | 3,106–3,160 | 0.134–0.584 | 0 | 0 | 0 |
| Events | 3,037–3,114 | 0.212–0.394 | 98 | 0 | 0 |
| Full | 35,590–35,843 | 0.262–0.435 | 99–100 | 144 | 0 |

同轮 Full 比 Events 多约 32.55–32.73 KB/Tick（十进制）。两档事件数不同，不能将全部增量归给单个采样函数。耗时排序有反转，不据此定预算。`MobaBattleDiagnosticEventCollector` 仅在 Full 开启指标历史写口，本脚本四档均未观察到历史写入；不能用 Metrics 与 Off 之差估算单条指标成本。`MobaDiagnosticStateSampleSystem` 在状态门控前仍尝试追踪属性，Off 不代表移除所有诊断代码。结果不外推到 Unity 或状态同步。

按 §3 预检后单独复跑。`capture-overhead-*/summary.json` 的 `capture.start/warm/end` 分别记录切档后、第 11 帧后和脚本结束时的累计值；`events/metricHistory/snapshots` 为后两次之差，末帧另记快照帧号与角色数。各局 `outer.json` 保留逐帧样本。检查模式、冻结、采集及采样失败计数、环存储序号与条数一致性，并验证事件开关和 Full 正式窗口逐帧快照修订数；失败不发布整组汇总。不加入常规冒烟门禁。

```powershell
$root = (New-Item -ItemType Directory -Path ("local/Logs/moba-console-profile/diagnostics-" + (Get-Date -Format yyyyMMdd-HHmmss-fff)) -ErrorAction Stop).FullName
$env:ABILITYKIT_MOBA_PROFILE_DIR = $root
dotnet test src/AbilityKit.Demo.Moba.Tests/AbilityKit.Demo.Moba.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~Compare_capture_overhead_on_identical_skill_ticks' --results-directory "$root/tests" --logger 'trx;LogFileName=capture.trx' *> "$root/test.log"
if ($LASTEXITCODE -or @(Get-ChildItem "$root/capture-overhead-*/summary.json").Count -ne 1) { throw "invalid comparison: $root" }
```

### 4.19 Full 快照采样间隔与阵容对照

沿用 §4.18 的本地 Lockstep 技能脚本、全通道和关闭 Console 探针的设置。固定 Full，从默认阵容每队按原顺序取前 1 或 3 名，保留本地玩家。每轮轮换间隔起点，同一间隔下两种阵容相邻运行，逐轮交换先后，共 4 轮、32 局。每局 155 帧，正式窗口为第 12–155 帧。**以实际状态修订变化标记采样帧**，在 Tick 计量结束后校验修订增量、快照帧、采样器成功帧及角色数；不按配置推算后直接分组。窗口内快照数应为 `floor(155 / 间隔) - floor(11 / 间隔)`。

2026-12-23 本机 Release 独立运行。表中为四轮范围，分配单位为当前线程托管 KB（十进制），平均值和单帧峰值均基于正式窗口全部 144 帧。

| 每隔几帧采样 | 快照数/局 | 1v1 平均 KB/Tick | 1v1 峰值 KB | 3v3 平均 KB/Tick | 3v3 峰值 KB |
|---:|---:|---:|---:|---:|---:|
| 1 | 144 | 20.99–21.03 | 111.26–113.29 | 35.28–35.68 | 121.38–122.47 |
| 5 | 29 | 6.34–6.63 | 110.84–116.54 | 9.33–9.90 | 121.76–123.74 |
| 10 | 14 | 4.36–4.77 | 110.02–112.28 | 5.83–6.50 | 120.91–123.17 |
| 30 | 5 | 3.77–3.89 | 92.01–97.62 | 4.79–4.98 | 94.85–95.26 |

3v3 每 10 帧采样时，采样帧平均 39.62–40.54 KB，而非采样帧平均 2.19–2.83 KB；全窗平均下降不代表单帧峰值等比例下降。1v1 每 30 帧采样时，四轮最大分配都出现在非采样帧。此档只有 5 个采样点，采样帧 P95 即最大值。固定采样帧可能与脚本动作重合，采样与非采样的差值不是单次快照净成本；两档阵容也不支持按角色数线性外推。3v3 每 5 帧采样的全窗平均耗时跨轮为 0.240–1.238 ms/Tick，不据此设置耗时门槛或更改生产默认值。

按 §3 预检后单独复跑。`snapshot-intervals-*/summary.json` 每局记录 `teamSize`、`interval`、实际采集计数及 `all/sampled/unsampled` 三组帧数、平均耗时、P95、耗时峰值、平均分配与分配峰值。每帧采样时 `unsampled` 为 `null`，不是零成本。各局 `outer.json` 包含预热帧和逐帧 `Sampled` 标记。

```powershell
$root = (New-Item -ItemType Directory -Path ("local/Logs/moba-console-profile/intervals-" + (Get-Date -Format yyyyMMdd-HHmmss-fff)) -ErrorAction Stop).FullName
$env:ABILITYKIT_MOBA_PROFILE_DIR = $root
dotnet test src/AbilityKit.Demo.Moba.Tests/AbilityKit.Demo.Moba.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~Compare_snapshot_intervals_on_identical_skill_ticks' --results-directory "$root/tests" --logger 'trx;LogFileName=intervals.trx' *> "$root/test.log"
if ($LASTEXITCODE -or @(Get-ChildItem "$root/snapshot-intervals-*/summary.json").Count -ne 1) { throw "invalid comparison: $root" }
```

### 4.20 峰值帧与输入、事件、快照的关联

按 §4.18 和 §4.19 原命令复跑，无需开启 Console 探针。每局 `outer.json` 增加 `Action`（本次 `Apply` 提交的脚本动作）、`EventWrites`（仅包围本次 Tick 的采集器事件序号差）及 `Sampled`（实际状态修订是否增长）。动作提交、计数读取及报告生成均在计时和分配窗口外。用脚本步骤展开序列核对动作，逐帧核对快照，正式窗口事件增量之和须与预热结束至脚本结束的序号差一致。`Wait` 不是世界空闲，`Skill` 不等于技能已生效，零写入不证明没有业务事件。

各局 `peaks.json` 仅看第 12–155 帧。`byAllocation` 和 `byElapsed` 分别取当前线程托管分配、耗时最高的 5 帧，并列时帧号较小者优先。`groups` 按动作、是否采样、是否写事件交叉汇总，保留事件写入总数和 §4.19 的统计项。局内榜单必须结合整组 `summary.json` 使用，不把中断运行的部分文件算作完整矩阵。

2026-12-23 本机 Release、Console Lockstep：四档诊断 16 局与间隔矩阵 32 局中，44 局正式窗口最大分配落在第 20 帧（`Wait`）。四档对照中 Off 的该帧为 82,064–82,416 B，没有事件写入和快照；Events 为 86,160–86,512 B、写 11 条事件；Full 为 120,096–120,504 B、写 11–12 条事件且有快照。其余 4 局为 3v3 每 30 帧采样，峰值在第 30 帧，有快照但无事件写入。耗时峰值也出现在第 32、63、125 帧等输入帧，不能用分配榜替代耗时榜。

因此第 20 帧在关闭诊断采集后仍值得独立排查。先对照等长无技能输入和错开首次输入的脚本，区分固定帧工作与输入后延迟工作；没有阶段证据前，不把差值归给某个技能、事件或快照函数，也不将帧号固化为性能门槛。

## 5. 事实状态与验证

- E2：Console `Initialize → Start → SetupBattle → Tick → Stop → Dispose` 使用现有诊断包，`--skill` 退出释放后导出；新增阶段报告不改变普通无阶段会话的五种导出。
- E3：[跨度测试](../../../../src/AbilityKit.Diagnostics.Tests/SpanLogTests.cs) 验证合并不关闭外层作用域；[阶段测试](../../../../src/AbilityKit.Demo.Moba.Tests/Smoke/MobaConsoleProfilingTests.cs) 验证跨 300 次 Tick 的分窗、分配和丢样。复验入口为 `foundation-units` 的 `Diagnostics profiler tests` 步骤和 `moba-console-smoke`，不是性能阈值门禁。
- 限制：尚无自动跨宿主矩阵、逐模块分配全覆盖、保留内存分析或已批准的 E5 预算。新增共享世界优化须分别验证两条真实调用链；本规范不授权新增玩法机制。

文档类型：Canonical 设计 | 事实基线：2026-12-23 | 证据等级：Console E2、定向契约 E3

*文档版本：v1.20 | 最后更新：2026-12-23*
