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

## 5. 事实状态与验证

- E2：Console `Initialize → Start → SetupBattle → Tick → Stop → Dispose` 使用现有诊断包，`--skill` 退出释放后导出；新增阶段报告不改变普通无阶段会话的五种导出。
- E3：[跨度测试](../../../../src/AbilityKit.Diagnostics.Tests/SpanLogTests.cs) 验证合并不关闭外层作用域；[阶段测试](../../../../src/AbilityKit.Demo.Moba.Tests/Smoke/MobaConsoleProfilingTests.cs) 验证跨 300 次 Tick 的分窗、分配和丢样。复验入口为 `foundation-units` 的 `Diagnostics profiler tests` 步骤和 `moba-console-smoke`，不是性能阈值门禁。
- 限制：尚无自动跨宿主矩阵、逐模块分配全覆盖、保留内存分析或已批准的 E5 预算。新增共享世界优化须分别验证两条真实调用链；本规范不授权新增玩法机制。

文档类型：Canonical 设计 | 事实基线：2026-12-23 | 证据等级：Console E2、定向契约 E3

*文档版本：v1.5 | 最后更新：2026-12-23*
