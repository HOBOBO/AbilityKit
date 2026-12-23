# AbilityKit.Entitas.CodeGen

Entitas 组件代码生成器（设计时 CLI），取代已失管的 Jenny 链路。与 `tools/AbilityKit.Protocol.CatalogCompiler` 同级同模式：**产物 checked-in，由本工具生成/校验**，不进任何 Unity 包；使用 Roslyn 进行语义扫描及共用纯数据语法检查，依赖已还原时可离线运行。

## 设计裁定

- **生成器定义规范形态，不迁就历史手改**（2026-10-12 裁定）：不做对现有生成目录的字节级兼容；手改不符合生成规则的，接入替换时修改对应逻辑迁移。
- 手改史的三类漂移仍在 pin 文件里显式化（这是项目侧事实，与模板形态无关）：
  1. **索引顺序漂移**：lookup 0-38 字母序 + 39-42 手工追加 → pin 锁定顺序；
  2. **未生成组件**：`ShieldContainer`/`SharedShieldPools` 定义了但从未生成 → pin 标 `generate: false`；
  3. **手写生成物**：`CharacterHfsm`/`ActorStateMachine` 的 API 文件含 Dispose 生命周期逻辑 → pin 标 `custom: true`（生成器跳过、存在性校验；接入时迁到手写 partial 后可摘掉）。

Roslyn 的依赖发现从组件目录向上找最近的 `Packages` 或 `.git` 边界，找不到时只查组件目录。文本预筛仅减少解析量；是否加入编译由 Roslyn 语法树中的声明名、命名空间和泛型参数个数决定，不再递归纳入命中目录。字段的最终绑定仍由编译器完成。候选文件只用于绑定，不作为组件或可序列化普通类型的来源；此扫描不等同于完整 Unity 工程编译。

依赖读取和文本预筛按每批最多 256 个文件、最多 4 路并行处理，单核或不足 32 个文件的批次串行执行。按原遍历顺序收集结果、解析候选和报告读取错误，不跨扫描缓存文件。

`RoslynVsRegex_IdenticalGeneratedOutput` 的详细测试输出中，`[scan]` 记录组件文件数、依赖读取数、候选解析数和最终纳入数。`prefilterMs` 是依赖读取与文本预筛的实际耗时；`readWorkMs`（含组件读取）和 `filterWorkMs`（含声明匹配）是各线程累计耗时，不能相加推算总耗时。`parseMs` 含组件和依赖解析；`bindExtractMs` 含创建编译、绑定和数据提取。`totalMs` 仅计扫描，不同于含生成管线的 `[parity]`。统计由 `ReportMetrics` 按需开启，普通 CLI 不采集；耗时只供诊断，不设测试阈值。

Roslyn 扫描器与 `AKSG9201` 均按绑定后的特性类型短名识别 `EntitasBlob` / `EntitasBlobAttribute`。限定名和指向该类型的别名有效；指向其他已解析特性的同名别名无效。扫描闭包无法绑定特性时，工具保留原有的裸短名兼容。生成托管字典要求标记在组件上；字段或字段类型的标记仅用于 Analyzer 豁免，不改变 pin 覆盖范围。

Roslyn 扫描器要求直接声明 `Entitas.IComponent` 的组件类是顶层、非泛型、非 `partial` 的单一声明。嵌套类和泛型类无法用当前生成模板的类型名安全引用；分部声明可能遗漏其他文件中的字段。工具在生成前按类名位置报告源校验错误（退出码 3），不自动合并分部。`AKSG9203` 只检查字段存储，不负责判断声明能否生成。

Roslyn 扫描器在生成前检查组件字段的类型绑定，包括数组元素、泛型实参和外围类型。无法解析或存在歧义时，工具报告文件、行号、字段和声明类型，返回源校验错误（退出码 3）。同名冲突可用限定名或类型别名消除。扫描器不将依赖闭包内无关的编译错误视为组件错误。

生成的 `Add` 和 `Replace` 是公开的非 `unsafe` 方法。Roslyn 扫描器拒绝指针、函数指针、不能存入组件类的 `ref struct`，以及未公开的字段类型、数组元素、泛型实参或外层类型。即使未选择序列化，也要满足这些要求。通过类型检查不代表该字段可以序列化。

两种扫描器在 pin 对账后都按 context 检查生成成员。组件短名必须能唯一定位启用生成的定义；同一个 Entity、Matcher 或 ComponentsLookup 内的成员不能与其他生成成员、模板保留成员或包含类型同名。例如字段组件 `Baseline` 与 `HasBaseline` 都会生成 `hasBaseline`。冲突返回退出码 3，报告目标成员和来源。`custom: true` 只检查 Lookup 常量，不推断手写 API；`generate: false` 不占用生成名称。`--update-pin` 在候选模型校验通过后才写入索引。

`contexts` 的名称按模板转换为首字母小写的属性名，区分大小写，不得重复或占用 `Contexts.sharedInstance`、`Contexts._sharedInstance`、`Contexts.allContexts`。输出目录和组件 API 相对路径则统一按 `OrdinalIgnoreCase` 比较，不依赖运行门禁的操作系统。上下文配置冲突返回 2；同一上下文中 `Baseline` 与 `BaseLine` 这样的组件文件路径冲突返回 3。`custom: true` 手写文件也占用路径，`generate: false` 不占用。`--validate` 即可检查，不必写盘。

## 基线与示例包差异

- **主校验 = 生成基线清单**（`tools/entitas-codegen.moba.baseline.json`，path → LF 归一内容 SHA-256）：绿 = 生成器自洽；模板/模型有意的变更用 `-UpdateBaseline` 固化，无意的变化（回归）会红。
- **接入替换已完成（2026-10-12）**：示例包 `Generated/` 目录已由生成器接管（`cleanStale: true`，custom 手写文件受保护），交换后 `--diff-generated-dir` 报告 **65 一致 / 0 差异**；交换前后 `src/AbilityKit.Demo.Moba.Core` 均为 0 错误。**Unity 编辑器内编译是权威验证，尚未跑**（生成物只引用 Entitas 类型、API 签名未变，风险面极小）。
- 已做的归一化（历史怪癖 → 规范形态）：
  - Matcher 三处 10 空格缩进 → 8 空格；
  - `Entitas.IContext []` → `Entitas.IContext[]`；
  - 空 lookup 的三连空行怪癖 → 与有内容时同构；
  - 数组末项无逗号特例 → 统一尾逗号；
  - Context 构造里 AERC 行缩进对齐相邻实参；
  - `catch(` → `catch (`
  - 头部署名默认 `abilitykit`（本工具真实出处；`entitas-parity` 保留为可配选项）。
- **gate 已挂**：`tools/test-gates.json` 的 `entitas-codegen`（P1）= `tools/check_entitas_codegen.ps1`（全部项目基线校验）+ 生成器单测（2026-11-18 为 72 项）；`tools/run_test_gate.ps1 -Gate entitas-codegen`。

### 组件序列化策略（业务选项，2026-10-12 起）

组件序列化是**项目级选项而非工具强制**——不是每个 Entitas 项目都需要 ECS 回滚序列化。配置 `serialization.mode` 三档：

| 模式 | 语义 | pin 字段 |
|---|---|---|
| `off`（默认，通用中立） | 不生成序列化、无覆盖要求 | serialize/coverage 出现即报错（未启用的选项不悄悄生效） |
| `opt-in` | pin 里 `serialize:true` 主动加入 | serialize 有效；无 coverage 概念 |
| `auto`（MOBA 采用） | **默认全量 + 豁免制**：凡通过可序列化判定的组件自动入集；不入集必须在 pin 用 `coverage` 声明豁免理由 | serialize 字段无效（报错）；coverage = 豁免注册表 |

`auto` 的 fail-closed 语义：没有 `coverage` 豁免的组件按生成器支持的形状自动入集；有 `coverage` 的组件不进入生成字段集。新组件必须显式决定是由生成链恢复，还是声明 `provider:<名>`（服务侧真相源）、`immutable`（出生赋值，实体重建覆盖）、`projection`（每帧重投影）或 `transient`（帧间不保留）。生成器按 pin coverage 决定入集，`[EntitasBlob]` 标记托管风险并允许有限字典形状校验，不会自动建立 Provider 注册或绕过字段校验。

设计裁定（2026-10-12，对照 UnityLockstep/ET 帧同步分析）：全量备份哲学以业务选项落地，工具保持通用；运行时引用仍需 Provider 或生命周期绑定；值字段与明确支持的有限托管纯数据使用生成逐字段二进制（深拷贝语义，外层 MemoryPack payload 包装）。

### 有限托管 codec（2026-11-18）

显式 `[EntitasBlob]` 组件可包含最多四层的有限纯字段数据图、数组及 `Dictionary<int/枚举, T>`。普通 class 必须 sealed、非 partial、无继承/泛型且仅含 public 可写字段；拒绝构造、方法、属性、隐藏字段、initializer、循环引用及交错数组。运行时句柄、服务、委托和任意多态对象图仍不支持。两种扫描器使用相同 Roslyn 语法护栏。

class 与 string 写显式存在标记；数组/字典 count=-1 表示 null，0 表示 empty，元素 null 另写存在标记，不占用业务哨兵值。字典按键排序；键仅 int 或 int 底层枚举，拒绝未知枚举、重复键、派生字典和非默认 comparer。恢复检查长度/存在标记，集合读取要求底层流可 seek 且剩余长度可读；Provider 使用 MemoryStream 全量临时预检后才写 live 实体，生成 Restore 自身不承诺跨组件事务。

新增已知叶类型 `AttributeId` 使用 RawId/FromRaw，`Fixed64` 保留精确 raw。MOBA 生成覆盖增加 ResourceContainer 至 15 项，组件载荷 v4、checkpoint schema3，HP v3 仅保存属性 BaseValue，旧资源 Provider 10013 删除。正常网络状态 hash 字段顺序不变；资源派生上下文按另行批准的 D2.1 静默读取实时上限，范围和验收见 `local/docs/Moba资源组件统一回滚验收.2026-11-18.md`。

### 序列化已知类型与运行时修复（2026-10-12）

- 序列化器支持 `Fixed64`、`Vec3`、`Quat`、`Transform3` 固定值形状；Transform3 完整保存位置、旋转和缩放。
- MOBA 的 Transform/MoveInput 由生成组件载荷 v3 统一恢复；key 10001 的 `MobaActorMotionRollbackProvider` v5 只恢复 Motion 速度、时间和碰撞资格。

### 接入后待办

1. ~~CharacterHfsm 迁生成~~ 已完成（2026-10-12）：Dispose 语义迁至 `Runtime/Domain/Components/EntityApiExtensions.cs` 的 `RemoveAndDisposeCharacterHfsm` 扩展，三处调用点已更新；生成目录只剩 `ActorStateMachine` 一个 custom 手写文件；
2. ~~护盾双组件处置~~ 已完成（2026-10-12）：两个 `[Actor]` 死定义已删除（领域模型保留，护盾 ECS 化待重新规划）；
3. Unity 编辑器权威编译：batchmode 尝试因 Unity 版本不匹配失败（gate 默认 2022.3.62f1，项目 Library 为用户编辑器 f3 所建；日志 0 条 error CS，API-updater 节点失败属环境问题）——下次用 f3 编辑器打开即闭环；
4. ~~序列化生成~~ 已落地（2026-10-12）：`ActorComponentSerialization.cs`（10 个平值组件）+ 覆盖归类审计 + Transform provider v3 运动学补全；
5. 已知覆盖交叠：`SkillLoadout` 已全量序列化，与 `MobaSkillCooldownRollbackProvider` 存在交叠。不能仅凭写入同值认定长期无害；冷却由独立工作流管理，调整所有权、载荷或已有预期需独立核实并确认，本批不改。
6. ~~context 收敛~~ 已完成（2026-10-14）：配置从 `Actor/Game/Input/Service` 收敛为 **`Actor` + `Game`**。`Input`/`Service` 两个空壳（0 组件、0 消费者）删除——输入经 `MobaSkillInputCommandHandler` 直达 `SkillCastCoordinator`，服务经 `[WorldService]` 进 DI，两者与 ECS 职责重复。`Game` 保留为"战斗内全局"的显式容器（当前 0 组件），等真有全局实体事实时再标 `[Game]`；判断准则：**服务事实进 DI，实体事实进 `[Game]`**，不要把单例塞进 entity 重蹈"状态权威分裂"。`MobaEntitasContextsExtensions` 只保留 `Actor()`/`Game()`。

## 目录划分（与命名空间一致）

```
AbilityKit.Entitas.CodeGen/
  Program.cs                    CLI 参数解析（瘦壳）
  Runner/                       CodeGenRunner 编排（CLI 与测试共用入口）
  Configuration/                CodeGenConfig(schema 2) + PinFile + ConfigStore(读取抽象/发现/有效配置导出)
  Model/                        管线数据契约(CodeGenModel/ComponentInfo) + ModelBuilder(数据提供者)
  Scanning/                     IComponentSourceScanner + 正则实现 + TypeIndex + TypeResolver
  Pipeline/                     三段式管线(FileSet/IGenerator/IPostProcessor)
    Generators/                 四个生成器（Context / ComponentApi / Contexts / Feature）
    PostProcessors/             行尾规范化（扩展位：manifest/meta）
  Templates/                    模板（Feature.cs 为内嵌资源，不参与编译）
  Output/                       写盘器（EOL/BOM 按配置、cleanStale）
  Compare/                      CompareReport + BaselineStore(基线清单)
  Diagnostics/                  退出码约定 + 结构化错误 + 控制台门面
```

扩展方式：

| 要加什么 | 动哪里 |
|---|---|
| 新输出物（archetype matcher / entity index / manifest） | `Pipeline/Generators/` 新增 `IGenerator` + `Pipeline.CreateDefault()` 注册一行 |
| 扩大序列化覆盖 | `auto` 模式下移除该组件的 `coverage` 豁免；`opt-in` 模式才使用 `"serialize": true` |
| 新后处理（如生成 .meta、hash manifest） | `Pipeline/PostProcessors/` 新增 `IPostProcessor` |
| ~~编译器级源解析~~ | MOBA 显式使用 `scanner: "roslyn"`，未配置的项目仍默认 `regex`。每次构建时 Roslyn 用同一份编译结果提取组件和普通类型，不跨构建缓存；`typeIndex.roots` 仍做配置校验，只有需要解析短名的扫描器才构建索引。现有 MOBA 源集通过双扫描器生成物比对；两者支持的声明语法并不完全相同。 |
| ~~analyzer 护栏~~ | **已落地**：`EntitasComponentGuardAnalyzer`（AKSG9201 托管字段标记 / AKSG9202 非 public 字段 / AKSG9203 MOBA 组件不可写字段）。组件赋值要求公共可写实例字段，两种扫描器即使关闭序列化也拒绝 `const`、`static`、`readonly`。标记不代替 pin coverage 和运行时 Provider 注册。 |
| 新配置格式（YAML 等） | 实现 `Configuration/IConfigReader` |

## 配置体系（schema 2）

- **存放与发现**：约定 `tools/entitas-codegen.<project>.json`；`--project moba` 按约定解析（repoRoot 从 CWD 向上找 `.git`），`--config` 显式指定任意路径，两者互斥；都不传时若只有一个项目配置则自动选中。
- **格式**：JSON（`IConfigReader` 抽象，将来可加 YAML 实现）。严格模式：未知键、schema 版本、枚举值、路径存在性全部校验，exit 2。
- **路径**：相对仓库根（配置文件位置向上找 `.git`）。
- **有效配置导出**：`--export-config <path>` 输出默认值填满、路径归一为仓库相对的最终生效配置——评审/CI 固化用，看到的即运行时所用。

```jsonc
{
  "schema": 2,
  "project": "moba",
  "sources":   { "components": ["<组件定义目录>"] },            // 可多目录
  "typeIndex": { "roots": ["<类型索引扫描根>"], "skipDirs": [...] },
  "output": {
    "generatedDir": "<对比基准与正式产物目录>",
    "encoding": "utf8-bom",           // utf8-bom | utf8
    "lineEndings": "crlf",            // crlf | lf
    "attribution": "abilitykit",      // abilitykit | entitas-parity
    "cleanStale": false               // 写盘删陈旧生成文件（含 .meta），接入替换时才开
  },
  "editor": {                         // 缺省 = 复刻现状；纯服务端/无 Editor 目标按需改
    "emitContextObserver": true,      // Contexts.cs 的 UnityEngine observer partial
    "emitFeatureClass": true,         // Feature.cs 可视化调试基类
    "defineSymbols": ["UNITY_EDITOR"] // #if 守卫宏，多宏 && 连接
  },
  "contexts": ["Actor", "Game", "Input", "Service"],
  "pin": "tools/entitas-codegen.moba.pin.json",
  "baseline": "tools/entitas-codegen.moba.baseline.json"  // 主校验目标；未配置则退回对比 generatedDir
}
```

### 特定环境（生产/纯服务端）不需要 Unity Editor 宏

生成物里仅两处依赖 `UNITY_EDITOR` 守卫：Contexts observer partial（引用 `UnityEngine`）与 Feature.cs。两条路：

1. **整个不要**：`editor.emitContextObserver=false` + `editor.emitFeatureClass=false` → 产物零 UnityEngine 引用、无编辑器代码；
2. **要但换宏**：`editor.defineSymbols=["AK_SERVER"]` 之类 → 守卫换成项目自定义宏，产物在自定义条件下才带调试代码。

## 用法

```powershell
./tools/generate-entitas.ps1 -Project moba                     # 基线校验（退出码非零 = 生成行为漂移）
./tools/generate-entitas.ps1 -Project moba -Write              # 生成到 local/Logs/entitas-codegen/out（草稿，不动示例包）
./tools/generate-entitas.ps1 -Project moba -UpdatePin          # 新增组件后追加 pin（索引尾部追加，稳定）
./tools/generate-entitas.ps1 -Project moba -Validate           # 只校验配置/源/pin（doctor）
./tools/generate-entitas.ps1 -Project moba -UpdateBaseline     # 模板/模型有意的变更后固化新基线
./tools/generate-entitas.ps1 -Project moba -DiffGeneratedDir   # 报告与示例包目录的差异（预期增量，不影响退出码）
./tools/generate-entitas.ps1 -Project moba -ExportConfig local/Logs/effective.json
```

**退出码**：0 一致 / 1 漂移或差异 / 2 用法或配置错误 / 3 源码校验失败 / 4 内部错误（gate 与 CI 依赖此约定）。

**安全约束**：默认只校验不写盘。`--write` 写到 `local/Logs/entitas-codegen/out`；写回示例包必须同时 `--out <GeneratedDir>` + `--force-generated-dir`（接入替换时才用）。

## 测试

```powershell
dotnet test tools/AbilityKit.Entitas.CodeGen.Tests/AbilityKit.Entitas.CodeGen.Tests.csproj
```

截至 2026-11-18 共 72 项，覆盖：**Golden 基线**（全管线对照 checked-in 基线清单）、**示例包差异仅信息性**（`--diff-generated-dir` 不影响退出码）、**模板归一化**（Matcher 统一缩进/`IContext[]`/空 lookup 同构/署名默认 abilitykit）、**基线防篡改**（固化→绿、篡改→红）、项目发现、漂移与 pin（未知组件/过期条目/update-pin 恢复/generate:false）、源校验（属性/方法/非 public 字段/缺 context 属性）、配置严格性（未知键/schema 互斥/导出有效配置）、编辑器开关与守卫宏、类型解析（基元/数组/泛型/BCL/歧义）、flag 组件 API、管线确定性，以及有限托管形状拒绝和实际编译执行的字典/数组深复制、null/empty 与规范字节编码。

## 已知边界

- `regex` 按 using 顺序和类型索引解析字段类型。`roslyn` 按 `Entitas.IComponent` 的接口符号识别组件。扫描源码缺少该接口时，工具只在内存编译中补入接口声明，不把它作为组件源或生成物。短名需要有效的 `using Entitas;` 或等价作用域；限定名、全局导入和可解析别名均可使用。未解析的同名接口不视为组件。
- MOBA 组件类须在当前声明直接列出组件接口，可换行或置于其他接口之后。该声明只允许公共可写实例字段；属性、方法、构造函数、事件等非字段成员会触发源校验错误，不再被忽略。
- 不支持 `[Unique]`/`[Event]`/`[Cleanup]`（当前 45 个组件均未使用）；
- 组件类声明 `: IComponent` 之外的接口列表被忽略（当前无此写法）；
- 已接入 `tools/test-gates.json` 的 `entitas-codegen`；`moba-ecs-rollback` 复用该门禁并增加真实组件恢复验收，随 `regression` 执行；CI 是否实际强制仍需核对工作流；
- `[PrimaryEntityIndex]` 被解析但无对应生成器（全仓 `GetEntityWith` 零命中——历史从未生成过索引代码）；补 entity index 时新增 `IGenerator`。
