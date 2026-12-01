# Excel 与 ScriptableObject 编辑器同步

> 文档类型：Canonical 设计与 Editor 工作流
>
> 事实基线：代码生成、命名与资产绑定、工作簿初始化、codec、后端调用、逐资产接口、校验范围、旧版入口、建表向导、模板扫描与批量范围 2026-11-28；单资产同步写入、批量结果与 Data Browser 编辑行为 2026-11-27；其余接入、消费者与历史验证沿用 2026-11-25 核校。
>
> 核校状态：部分核校；生成、命名与绑定、初始化、同步交接、后端调用、逐资产接口、校验范围、旧版入口、建表向导、模板扫描与批量范围以源码为准；字段映射与 codec 有局部 .NET 探针，不覆盖工作簿合并。

> 本文描述 `com.abilitykit.excel-sync` 的 Unity Editor authoring 工具链：它负责 Excel 表与 ScriptableObject DataList 的导入、基线记录和安全导出，不是运行时配置数据库，也不属于 Luban 的候选晋升与发布链。

## 1. 能力定位

Excel Sync 面向“策划维护 Excel、Unity 编辑器维护 ScriptableObject”的双向编辑场景，提供模板定位、反射转换、可扩展 codec、导入基线、Base/Local/Remote 三方导出，以及 Editor Row/Table 代码生成。

它不负责运行时加载、热重载、Luban schema 与发布、跨文件事务或业务引用校验。核心 asmdef 仅包含 Editor 平台，并依赖 UnityEditor、Odin、Newtonsoft.Json 和包内 EPPlus DLL；Runtime asmdef 当前为空壳，不能把该包声明为 Player、Server 或纯 `.NET` 配置能力。

| 层级 | 应负责 | 不应由该层统一规定 |
|------|--------|--------------------|
| Excel Sync 包 | Editor 模板、反射映射、codec、baseline 与三方合并机制 | 运行时数据库、线上发布、业务外键和项目表目录 |
| Unity Editor 接入 | 编译等待、资产创建/绑定、批处理入口和人工冲突处理 | 假设一次批处理跨文件事务成功 |
| 项目应用层 | schema、主键规则、文件锁、业务校验、权威源与下游转换 | 把 Table Asset 自动视为线上配置 |
| Luban / ConfigDatabase | 独立的导表发布与运行时加载阶段 | 反向承担 Excel 双向 authoring 语义 |

这类工具的复用点是同步与冲突机制，项目专用部分是表结构、codec、业务校验和发布链。将后者保留在项目层，能避免 Editor 工具被误用为统一战斗配置应用层。

## 2. 源码入口

| 内容 | 路径 |
|------|------|
| 表模板与默认参数 | `Unity/Packages/com.abilitykit.excel-sync/Editor/Core/ExcelSyncTableTemplate.cs` |
| 单资产同步与逐资产读写 | [ScriptableObjectExcelSync](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Core/ScriptableObjectExcelSync.cs) |
| Baseline Asset | [ExcelSoSyncBaselineAsset](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Core/ExcelSoSyncBaselineAsset.cs) |
| 模板与批处理服务 | [ExcelSyncTemplateService](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Core/ExcelSyncTemplateService.cs) |
| Codec registry | `Unity/Packages/com.abilitykit.excel-sync/Editor/Codecs/ExcelCodecRegistry.cs` |
| EPPlus backend | `Unity/Packages/com.abilitykit.excel-sync/Editor/Backends/EpplusTableReaderWriter.cs` |
| 类型命名（带类型表头） | `Unity/Packages/com.abilitykit.excel-sync/Editor/Core/IExcelTypeNameProvider.cs`、`DefaultExcelTypeNameProvider.cs` |
| 批量菜单 | `Unity/Packages/com.abilitykit.excel-sync/Editor/Menus/ExcelSyncBatchMenu.cs` |
| Editor asmdef | `Unity/Packages/com.abilitykit.excel-sync/Editor/com.abilitykit.excel-sync.editor.asmdef` |

新建配置与模板字段的初始表头为第 6 行、数据从第 8 行开始、主键列为 `code`；默认 EPPlus reader 对空 sheet 名使用首表。扫描的字段复制与后续生效规则见[模板扫描与默认项的生效时点](#76-模板扫描与默认项的生效时点)。

## 3. 数据所有权

```mermaid
flowchart LR
    Config[Project Config] --> Template[Table Template]
    Template --> Excel[Excel File]
    Template --> Asset[Table Asset]
    Excel --> Map[Reader Mapper Codecs]
    Map --> Asset
    Map --> Base[Baseline Asset]
    Asset --> Merge[Three-way Export]
    Base --> Merge
    Excel --> Merge
    Merge --> Excel
    Merge --> Report[Conflict Report]
```

Project Config 持有启用模板和默认路径；Template 持有单表参数及 Table Asset 引用；Table Asset 持有本地 DataList；Baseline Asset 保存最近一次成功导入或成功导出刷新时的 Excel 路径、sheet、headers 和按主键索引的字符串行。

Baseline 是导出比较依据，不是运行时配置或完整文件快照。它不带源文件 hash、mtime、schema version 或提交 ID。`BaselineStatus.Exists` 检查伴随文件是否存在；合并本身要求 `AssetDatabase` 能加载它，但不验证元数据与当前 Excel、sheet、主键或布局对齐。行按主键查找，Base 单元格按当前导出绑定的列索引读取，不按 baseline 表头重新映射。重排列即使仍通过表头校验，也可能使三方比较取错基准。

### 3.1 Data Browser 的编辑与同步交接

[`ScriptableObjectDataBrowserWindow`](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/DataBrowser/ScriptableObjectDataBrowserWindow.cs) 持有当前目标、同步参数及行级比较视图。`DefaultListAdapter` 按字段名绑定 Unity `SerializedProperty`，不复用模板绑定或同步服务的反射成员查找；浏览成功不代表能导出。实际操作见 [Data Browser 指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#data-browser-操作)。

| 边界 | 当前行为 |
| --- | --- |
| 目标与参数 | 重绑清除当前详情选中行并请求重读设置，不清空批量选中键。能读取 baseline 时恢复其中的路径、sheet、行号和主键；否则旧设置可能残留。`Reload From Baseline` 重新读取设置，不生成或更新 baseline。 |
| 显示与判定 | `Refresh Compare` 请求重建 Base/Local/Remote 行视图，不提交三侧数据。窗口比较整行，两侧分别改不同列也可能显示 `Conflict`，而导出按单元格合并。Remote 读取失败时，窗口仍可根据缺失或部分行数据生成状态，不能把该状态当作真实删除。 |
| 本地修改与磁盘 | 窗口通过 `SerializedObject` 编辑集合，在 `OnGUI` 末尾应用改动；详情和批量操作记录 Undo，并在相应分支标记 dirty。窗口编辑本身不调用 `SaveAssets`。批量删除在帧尾应用之前重绑，批量字段日志也可能计入解析失败的项；不以这些界面信号证明修改已应用或已保存。 |
| 同步与失败 | 按钮用当前窗口参数直接调用 `ExcelSyncService`，不走 `ExcelSyncTemplateService` 的结果包装。仅在同步正常返回后重绑；异常不代表没有副作用。导入替换及保存顺序见第 5 节，导出写入及 baseline 刷新见第 6 节。Unity 资产 Undo 不撤销工作簿写入。 |

## 4. Schema 与 Codec

区分三类检查：已加载的 Editor/Runtime Row 类型比较、当前工作表的严格表头校验、项目层数据校验。通过前两类检查不代表主键唯一、外键存在、枚举或值域合法；也不能替代实际列绑定与转换。

### 4.1 值转换与比较不共享同一语义

| 阶段 | 数据与配置边界 |
| --- | --- |
| 成员绑定 | [`ExcelReflectionMapper`](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Core/ExcelReflectionMapper.cs) 将字段或属性映射到当前表头位置；`ExcelColumn` 的名称、顺序和忽略标记影响绑定或生成，已有表头决定实际列位置。若代码使用列别名，仍须分别核对主键成员解析：导出另按主键配置查找 CLR 成员名，不会仅靠表头别名完成主键绑定。 |
| 导入 | 按绑定成员类型解码并赋值；空单元格或空字符串可直接返回目标类型默认值。导入构建的上下文包含绑定携带的 `CustomParameters`；默认列表 codec 在拆分支路中若收到 `sep` 参数，使用其首字符。这不改变写出设置：格式化路径不传该成员参数。 |
| 编码选择 | `Default` 按 primitive、宽松 JObject、List、宽松 JSON object 顺序注册。注册追加、首个匹配者生效，无匹配则进入 mapper 的兼容回退；追加 codec 不会抢占已有匹配项。`Default` 是进程共享实例，批量与窗口不会自动切换到调用方的独立 registry。 |
| Base 与三方比较 | Base 记录的是对 Excel 原始值调用格式化所得的字符串；导出分别格式化 Local 成员值和 Remote 单元格值，再按字符串作 `Ordinal` 比较。不会把 Remote 和 Base 按成员类型解码后比较。比如 Excel 文本 `1;2` 与读入后的列表 `[1,2]` 在默认 codec 下可能得到不同文本，即便业务数据没有改变。 |

因此 codec 和分隔符属于表的长期读写契约。改变配置不会重写旧 baseline，也不提供历史编码迁移；应先在副本上核对两侧数据和基线，再按项目流程决定如何对齐，不能据比较结果自动覆盖。读写配置、宽松解析和使用限制见 [包内字段绑定与 Codec 指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#字段绑定与自定义-codec)。

集合成员的解析已泛化为大小写不敏感 + 支持 `List<T>`/`T[]`，候选字段名 `DataList`/`Items`/`Rows`（不再硬编码 `DataList` 且不限 `List<>`），写回时自动把 `List<T>` 转成目标数组类型。

### 4.2 类型、表头与生成预检的边界

| 检查 | 输入与规则 | 生效入口 |
| --- | --- | --- |
| `ValidateSchemaConsistency` | 由目标资产集合取 Editor Row，按全限定名解析已加载的 Runtime Row；按归一化列名比较两边缺列、多列和类型差异，不比较列顺序或读 Excel。空白类型名跳过比较。 | 模板 `Import` 在 `ValidateSchema` 开启且类型名非空时调用；模板 `Export` 不调用。Data Browser 的导入、导出均以面板上的非空白类型名为条件。底层 `ExcelSyncService.Import/Export` 不隐式执行类型比较。 |
| `ValidateHeadersStrict` | 对当前表头去两端空白，移除空格、`_`、`-` 后按不区分大小写比较；丢弃空名，拒绝归一化重复列、缺少已配置的非空主键列、缺少目标行的必需列。允许额外列。 | 单资产 Import、读取到工作表有效范围的 Safe Export、Raw 生成。Bootstrap 仅在回读 Import 时进入此检查；逐资产接口及保存后的基线重读不走它。 |
| Raw 生成预检 | 要求本地 Excel、可解析且能收集到列定义的 Runtime Row；用 EPPlus 读取表头及下一行（作为显示标签，不解析为类型），按已加载的 Editor Row 检查表头。生成字段来自归一化表头与 Runtime Row 列定义的交集。 | 已绑定模板的 `GenerateCode` 无论 `ValidateSchema` 开关都执行；Raw 本身不运行完整的类型比较，也不要求工作表覆盖 Runtime Row 的每个列。 |

类型与表头检查从 public 实例字段及可读写属性提取列名，使用 `[ExcelColumn]` 别名并排除 `Ignore` 成员，未标注的成员也可参与。类型比较的列名冲突取先出现的成员，不当作重复表头报错；类型相同即兼容，另允许 Editor `string` 对 Runtime `JObject` 或代码识别的 `HotUpdate.Config` 自定义类型，并递归比较 `List<T>` 的元素类型。数组没有这种递归放宽规则；`T[]` 容器支持不表示不同数组类型或 `List<T>` 与 `T[]` 可互换。

归一化只用于预检和相应列定义比较，不会改写输入表头。实际导入绑定、导出绑定和主键定位不消去分隔符。比如 `co-de` 能通过对 `code` 的严格校验，却不能被后续主键定位识别：单资产导入将告警、处理 reader 返回的非空行，但不按主键构建基线行；Safe Export 不会完成合并。排查步骤见[包内校验指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#校验入口与排查)。

## 5. 导入与提交边界

```mermaid
flowchart TD
    Start[Import] --> Validate[Validate headers and schema]
    Validate --> Read[Read rows]
    Read --> Key{Located key column and invalid key?}
    Key -->|yes| Skip[Skip row]
    Key -->|no| Convert[Convert complete row]
    Convert --> Build[Append to new List]
    Build --> More{More rows?}
    More -->|yes| Read
    More -->|no| Assign[Assign DataList]
    Assign --> Base[Update baseline]
    Base --> Save[SaveAssets and Refresh]
```

导入先构造完整的新 `List<T>`，转换异常发生在赋值前时，旧 DataList 保持不变。行对象若实现 `ISerializationCallbackReceiver`，会调用 `OnAfterDeserialize()`。

定位到主键列时，空主键、空白字符串主键和整数零主键会跳过。重复主键不会阻断：DataList 可包含多条相同 key，而 baseline map 只保留第一次出现的行，后续三方比较因此失去一一对应关系。生产表必须增加唯一性 gate。

单资产导入不是事务。它在完成整表构造之后替换 DataList、标记目标资产 dirty，再取得或创建 baseline、设置基准内容、调用 `SaveAssets` 和 `Refresh`。出错时，根据阶段区分尚未赋值、内存已更新但未保存，以及保存后刷新失败；异常不会还原此前的写入。`ImportAll` 是逐模板调用此单资产入口，不是按行创建 ScriptableObject 的另一条导入链。

### 5.1 逐资产读写的身份与提交边界

`ImportToAssets` / `ExportFromAssets` 按条目类型读写资产目录，不以 DataList 为容器，也不建立或读取单资产 baseline。两者是可显式调用的 Editor API；当前仓库源码未找到包外或 UI 调用点，不能把这条路径当作模板批处理或 Data Browser 的实现。操作步骤见[包内逐资产指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#逐资产导入与导出)。

| 决策点 | `ImportToAssets` | `ExportFromAssets` |
| --- | --- | --- |
| 范围 | 检查源 Excel 存在；目录参数只校验 `Assets/` 前缀，随后创建输出目录。以 `<类型名>_<long 主键>.asset` 定位目标，按指定类型加载，未加载到就走 `CreateAsset`，没有独立的路径碰撞保护。 | 校验 `Assets/` 前缀，按目录及类型调用 `AssetDatabase.FindAssets`，再按指定类型加载；未限定为直属目录或按导入命名规则筛选。 |
| 主键与映射 | `FindCodeMember` 按配置名精确查找 public 实例成员，主键列取首个不区分大小写的同名表头，二者不经过列别名互推。使用默认 codec 转为成员值，再取 `long`；缺列、缺值或结果为零时跳过，转换抛错时中断。无单资产严格表头校验；同键行复用同一路径，后续行只更新自身映射且可读取的列。 | 从成员值计算排序键；找不到成员、值为空或不能转成 `long` 时以零参与排序，仍输出该资产。同键不去重，也未规定同键稳定的业务次序。表头由反射生成，单元格用默认 codec 格式化，不从旧表头反查映射。 |
| 遗留数据 | 只更新出现过的键，不同步删除旧资产；未映射字段和超出该行长度的列不覆盖。 | 写指定表头行与连续数据行，未调用清理接口；默认 EPPlus writer 只写入指定单元格，不会清掉新输出范围之外的旧行或旧列，也不写类型行。 |
| 持久化 | 每行先加载或创建资产，再逐成员赋值、标记 dirty，最后才 `SaveAssets` / `Refresh`。中途异常可能留下新资产或已修改的内存对象，无回滚。 | 写完所有行后显式调用 writer 的 `Save`，再 `Refresh`；没有冲突检查、原子替换或失败回滚。自定义 writer 的副作用由其实现决定。 |

## 6. Safe Export

导出要求 Table Asset 已绑定、Excel 文件已存在，并且 baseline 已由导入建立。每个单元格执行：

| 条件 | 行为 |
|------|------|
| Local 等于 Base | 本地未改，不写 Remote |
| Local 已改，Remote 等于 Base | 写入 Local |
| Local 已改，Remote 等于 Local | 无冲突，按当前序列化结果写入 |
| Local 与 Remote 都偏离 Base 且彼此不同 | 记录冲突 |

```mermaid
flowchart TD
    Load[Load Excel and baseline] --> Local[Scan local rows]
    Local --> Existing{Remote row exists?}
    Existing -->|no| Insert[Insert new row]
    Existing -->|yes| Compare[Compare each cell]
    Compare --> Conflict{Any conflicts?}
    Conflict -->|yes| Report[Write conflict JSON]
    Report --> Abort[Throw without package Save]
    Conflict -->|no| Save[Save Excel package]
    Save --> Release[Dispose workbook and refresh Unity assets]
    Release --> Read[Read Excel again]
    Read --> Base[Update and save baseline only]
```

冲突检测期间 workbook 修改只在内存中；有冲突时先写 `.conflicts.json` 再抛异常，不调用 `package.Save()`，所以该次 Excel 不会提交部分单元格修改。报告写入、资产操作和外部并发写不在同一事务中，不能扩大为全链路原子保证。

当前导出还具有这些语义：

- 新 Local 行会插入 Excel。
- 删除传播：Excel 与 baseline 都存在、但 Local 已缺失的行——有基准且参与比较的绑定列未变时删除该行；比较到修改时记录删除冲突。它不验证整行所有未绑定列均未变化。
- Excel 里存在、但 baseline 没有且 Local 也没有的行（导入后在 Excel 新增）→ 记录“远端新增”冲突，不静默保留也不误删。
- 对两侧都存在的行，没有对应 Base 行或该列超出 Base 记录长度时，跳过该单元格，不把它视为已协调。存在基准时，只有 Local 相对 Base 改变的单元格参与写入。

删除传播在主循环之后自底向上 `DeleteRow`，有冲突时不调用 `package.Save()`。无冲突时先保存并释放工作簿，再调用 `AssetDatabase.Refresh` 和 `RefreshBaselineFromExcel`。后者经 reader factory 重读工作簿并保存 baseline，不在 SO 上重放合并结果。若保存后的刷新、重读或资产保存抛错，调用方可能收到失败，但 Excel 已提交；若重读时文件不存在、找不到主键列或无法定位目标 baseline 资产路径，刷新入口还可能直接返回而未更新。不能用返回值代替对三份数据的核对。

导出不会把 Remote 的单边变更导入 SO：`Local == Base` 时保留 Remote，但随后 baseline 已按 Remote 刷新，Local 仍保留旧值。未重新导入便再次导出时，旧 Local 可能被当成相对新 Base 的修改而写回，覆盖先前保留的 Remote 值。因此成功导出后须比较 Local/Remote，保留本地待合并内容，再按项目工作流重新导入以对齐两侧；不能把“自动刷新 baseline”理解为自动同步 SO。Remote 行已删除而 Local 仍持有时，当前导出会重新插入该行，不把 Remote 删除自动应用到 SO。

## 7. 生成与批处理

### 7.1 生成、编译与绑定的职责

| 阶段 | 当前契约 |
| --- | --- |
| 壳类生成 | `ExcelSyncTemplateService.GenerateCode` 先检查源 Excel 文件存在，再创建目录、在缺失时生成空 Row partial、直接覆盖 Table 壳。Table 壳只定义该 Row 的 `DataList`，未绑定时不会按工作簿推导完整字段。 |
| Raw 生成 | 仅在模板已绑定资产时调用 `GenerateEditorPartialRawFromExcel`。它解析 `RuntimeRowTypeName`，按已有运行时类型的列定义取类型、按绑定资产的行类型校验表头并确定输出名称，再写 `<EditorRow>.Raw.g.cs`。前序壳文件与 Raw 不是原子写入，失败时可能保留新壳和旧 Raw，也可能留下写入不完整的目标。 |
| Unity 编译 | 写入后调用 `AssetDatabase.Refresh`，但不等待编译及程序集重载结束。文件是否写出与类型能否解析是两个状态；可解析的类型来自已加载程序集，不代表一定是本轮生成的版本。 |
| Table Asset 与模板绑定 | `CreateOrBindTableAsset` 查找全限定类型名，再按配置路径加载同类型资产或创建新资产。创建支路先创建并保存资产，再给模板赋引用；该服务未在赋值后标记或保存所属配置。资产存在、内存绑定和配置已保存要分开验收。 |

首次接入的分步操作及失败检查见 [Excel Sync 使用指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#后续生成与失败重跑)。

### 7.2 两种一键入口的失败范围

| 入口 | 失败范围 |
| --- | --- |
| 全部启用模板：`GenerateAndImportAll` | 先批量生成；只要生成结果含失败就不进入创建或导入阶段，已写文件保留。生成阶段全过后尝试为未绑定模板创建资产；资产创建失败会汇总，但不会阻止后续 `ImportAll`，同一模板可能再报告未绑定。 |
| 模板管理器：「一键生成+导入」 | 对所选模板逐个生成、创建/绑定、导入；当前模板生成或绑定失败时跳过其余步骤，继续下一个。不会因此回滚已写代码、已有资产或上一个模板的导入。 |

这两种现行入口都不会在生成与绑定之间等待编译，不用于首次引入新类型。首次应拆成生成、等待编译、绑定并保存配置、导入四步。旧模板 Inspector 的续跑机制见[旧版入口的兼容边界](#74-旧版入口的兼容边界)。

`GenerateAllCode`、`ImportAll` 和 `ExportAll` 逐个处理启用模板。单表服务将同步异常转成失败结果，批量入口按模板汇总并继续处理；`ExportAll` 对 baseline 缺失的模板记录失败但不调用导出。结果是操作回报，不是副作用清单：成功项不会回滚，失败项也可能已保存 Excel 或改变内存资产。多个模板指向同一工作簿时，后一个操作读取的是前一个操作完成后的磁盘状态，不具备共享工作簿级事务。

### 7.3 工作簿初始化与带类型表头

`BootstrapExcelFromSo` 是无既有 Excel、无既有 baseline 时的创建入口，不走 Safe Export 合并。它以 SO 成员生成表头，用 writer factory 写新工作簿，保存并释放 writer 后刷新资源数据库，再使用 reader factory 调用普通 Import。**工作簿创建和基线建立不是同一次提交**：后续失败不撤销已保存的文件，也可能留下已替换但未保存的 SO 集合。重新导入前须先核对三侧状态；普通 `Export` 不能在缺 baseline 时替代对齐。选项与恢复步骤见[包内使用指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#从-so-初始化带类型工作簿)。

类型行是给下游读取的标注。provider 决定名称，codec 决定值的格式；`LubanMarkers` 决定新文件的标记列与主键布局，不等于选择某个 provider。Bootstrap 仅按配置行号写出，调用方必须避开表头、类型行和标记行。读取与三方导出不依赖此开关，不会据标注重新推导 SO 字段或转换既有工作簿。

仓库的 [`MobaConfigHeadlessSync`](../../../Unity/Packages/com.abilitykit.demo.moba.editor/Editor/Moba/ConfigSync/MobaConfigHeadlessSync.cs) 是项目迁移入口，不是包内默认工具。`export-typed` 遇已有 Excel 直接跳过，不补类型行或 baseline；`seed-from-json` 在检查 Excel 前已经执行 JSON 拆分和 SO 整表重建，跳过 Excel 不代表整个命令无写入。两者在初始化分支都显式传入 `DefaultExcelTypeNameProvider`，配合 [`MobaExcelSync.DefaultOptions`](../../../Unity/Packages/com.abilitykit.demo.moba.editor/Editor/Moba/ConfigSync/MobaExcelSync.cs) 的第 1 行表头、第 2 行类型、第 3 行标记和第 4 行起数据；不会改用默认 Luban provider，也不是旧注释中的第 6/7/8 行。生产数据选择、候选校验和发布仍由 [MOBA CodeGen 与 Luban 生产链](07-CodeGenAndLubanProductionPipeline.md)负责。

### 7.4 旧版入口的兼容边界

[`ExcelSoSyncWindow`](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Deprecated/ExcelSoSyncWindow.cs) 标记了 `[Obsolete]`，但仍声明菜单；[`ExcelSoSyncTemplate`](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Deprecated/ExcelSoSyncTemplate.cs) 是独立的 ScriptableObject，仍声明创建菜单和 Inspector 按钮。现行项目配置维护自己的 `ExcelSyncTableTemplate` 条目，不扫描或自动转换旧模板。当前仓库的已检索文本资产中未发现旧模板脚本 GUID 的引用，不能据此判断外部项目已无依赖。

| 边界 | 旧入口行为 | 与现行入口的关系 |
| --- | --- | --- |
| 配置与选择 | 窗口从所选目录扫描旧模板，按勾选项执行；模板目录和 Excel 根目录是本机 EditorPrefs。已是绝对路径的 Excel 不拼根目录。 | 模板管理器和批量服务使用项目配置；生成目录、命名空间、资产引用与启用范围需分别核对。旧模板生成使用固定命名空间 `AbilityKit.ExcelSync.Generated`。 |
| 校验与导出 | 旧窗口对导入、导出均调用类型校验，不读模板的 `ValidateSchema` 开关；空白运行时类型名仍由底层跳过。旧 Inspector 的导入和已绑定 Raw 生成才按该开关执行类型比较，导出按钮不调用。 | 两边复用单资产同步核心和按目标资产路径定位的 baseline。旧窗口缺基线提示不是另一种导出，也不改变 Safe Export 前置条件。 |
| 一键续跑 | 旧 Inspector 按资产 GUID 在 `SessionState` 登记待办并请求编译；`InitializeOnLoad` 注册的延迟回调在 Editor 不再编译或更新时尝试绑定、再次生成、导入，尝试后清理待办。识别为批处理测试进程时清理而不执行。 | 续跑不证明编译成功，也不保证各步成功或回滚。现行两种一键入口没有这一会话续跑机制；保留旧入口不等于推荐用旧流程接入。 |

旧文档中的菜单与历史设计应按这一兼容边界阅读。操作与切换检查见[包内指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#旧版入口与切换检查)。

### 7.5 建表向导的生成与导入边界

[`ExcelSoTableWizardWindow`](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Wizard/ExcelSoTableWizardWindow.cs) 是单工作簿的建表入口，不调用模板管理器的生成或绑定服务，也不维护项目模板。它与旧模板 Inspector 不同，没有编译完成后的会话续跑机制。实际操作见[包内建表向导](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#从-excel-试用建表向导)。

| 阶段 | 当前实现与验收边界 |
| --- | --- |
| 读取与推导 | 用 EPPlus 直接读取指定 sheet（找不到时回退首表）的 `Cells.Value`，表头后第 1 行作类型提示、第 2 行作显示标签；略过空列和 `#` 开头的标记列。Runtime Row 类型名可省略，填写但不可解析会导致生成失败。字段类型优先取 Runtime Row 匹配列，未匹配时使用向导的有限类型解析，不能把它当作完整 Luban schema 解析器。 |
| 写文件与编译 | 以配置的 sheet 名命名 Row/Table，固定生成到 `AbilityKit.ExcelSync.Generated` 命名空间。依次补缺失 Row 壳、覆盖 Raw、覆盖 Table，最后 `AssetDatabase.Refresh`；不保证原子写入、可编译或类型已加载。向导自身的生成不调用模板 Raw 预检或完整类型比较。 |
| `Create/Import` 的分支 | 从已加载的程序集按精确短名找首个 Table 类型，不按命名空间或文件路径限定。未解析时触发生成并返回；生成函数自行捕获异常，因此外层的生成提示不等于成功。有可用类型时直接建表或加载资产，不会先重生成。 |
| 资产、同步与基线 | 用指定输出目录和类型名定位 `.asset`；创建分支在导入前保存资产。随后走普通单资产 Import 的严格表头校验、DataList 赋值及基线保存；失败不回滚前面的建表和文件写入。不写项目配置，导入成功也不会将新资产纳入模板批处理。 |

向导和模板管理器都可能生成 Row/Table/Raw 文件，但输入、命名及覆盖条件不同；切换时先核对已加载类型、生成目录、现有资产和同步基线，不用另一入口直接覆盖同名文件。

### 7.6 模板扫描与默认项的生效时点

模板管理器与批量菜单都调用 `ExcelSyncTemplateService.ScanAndCreateTemplates`。它在 [`ExcelSyncProjectConfig`](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Core/ExcelSyncProjectConfig.cs) 的 Excel 根目录下递归枚举 `*.xlsx`；相对根目录以 Unity 工程根为基准，不附加临时文件或业务目录过滤。空根目录得到空列表，不存在的根目录得到空列表并记警告。扫描阶段仅登记模板并保存配置，不做表头、数据或 schema 校验。

发现身份是 **工作簿路径字符串**，不是 `(工作簿, sheet)`。扫描候选被换算为根目录下的相对路径，再与已存 `ExcelRelativePath` 作不区分大小写的字符串比较；不同写法不会再规范化为同一身份。命中任一旧条目（包含禁用项）时跳过该工作簿；未命中时用 EPPlus 枚举 sheet，每项创建一个启用模板。不补扫新增 sheet，不删除已移除文件或 sheet 的模板。`CreatedCount` 数模板，`ExistingCount` 数被跳过的工作簿，二者统计单位不同。

| 字段或行为 | 优先级与时点 |
| --- | --- |
| `HeaderRowIndex`、`DataStartRowIndex`、`PrimaryKeyColumnName` | 仅新扫描条目复制项目对应默认字段；`ExcelSyncTableTemplate.CreateOptions` 后续直接取模板字段，不回查项目默认项。 |
| `SheetName` | 由实际枚举的名称赋值，不用 `DefaultSheetName`。成功读取但无 sheet 时不建模板；枚举异常时记录警告并添加空 sheet 候选，不计入 `ScanResult.HasErrors`。空名按后端默认读取首表，不代表读表成功。 |
| Excel 路径、命名空间和输出目录 | 相对 Excel 路径在操作时按当前 `ExcelRootPath` 解析，绝对路径直接使用。命名空间、代码目录和资产目录在模板值为空时于生成或绑定时回退到项目当前值，不在扫描时复制。 |

扫描中的目录枚举和配置保存没有逐文件错误封装，不能用完成弹窗、结果计数或未报错误推断所有模板可生成和导入。操作和复核顺序见[包内扫描指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#扫描-excel-与项目默认项)。

### 7.7 批量操作的目标范围与配置写入

[`ExcelSyncTemplateManagerWindow`](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Windows/ExcelSyncTemplateManagerWindow.cs) 维护当前配置和窗口内的 `_selectedIndices`；[`ExcelSyncBatchMenu`](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Menus/ExcelSyncBatchMenu.cs) 独立读取 `ExcelSyncProjectConfig.Instance`。窗口支持显式传入配置；标题栏「刷新」重新取单例并清空选择，并非重载磁盘或重建同步基线。

| 入口 | 筛选与数据边界 |
| --- | --- |
| 窗口显示与选择 | 按名称/路径、启用、绑定和基线状态筛选列表。「全选」追加当前过滤索引，「反转」只切换这些索引，「取消」清空所有索引。列表行处于禁用区域；选择不写项目资产，也不是按 GUID 保存，列表重排后旧索引可能指向另一条模板。 |
| 窗口工具栏的所选操作 | 按当前列表的有效索引调用单模板服务，不重新应用过滤条件，也不检查 `Enabled`。所选导出直接调用单表导出，不走 `ExportAll` 的缺基线预检，依然不能绕过 Safe Export。 |
| 全局执行菜单 | 生成、导入、导出、一键及创建绑定使用单例的 `EnabledTemplates`。创建绑定跳过已有引用；这条菜单未在最后统一标记或保存配置，建出的资产已保存不等于引用已持久化。各同步入口的失败范围见[一键与批处理](#72-两种一键入口的失败范围)。 |
| 全局启停与状态刷新 | 启停对 `TableTemplates` 中全部非空条目赋值并标记、保存配置；状态刷新也调用 `SetDirty` / `SaveAssets`，但不遍历重建基线。`BaselineStatus` 动态判断绑定、资产路径与基线文件是否存在，不存储检查结果、不读基线内容或检查工作簿。 |

运行前的选择与确认步骤见[包内批量操作指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#模板选择与批量操作范围)。

### 7.8 类型、文件与基线的定位规则

模板的工作簿路径、生成的类型名、输出路径、`TableAsset` 引用不是同一个标识；修改配置不等于迁移现有资产或同步基线。

| 对象 | 定位规则与冲突边界 |
| --- | --- |
| Row/Table 名称 | `GetRowTypeName` / `GetTableTypeName` 在工作簿路径非空时以配置的 sheet（空则取 `Sheet1`）为名干；若它与工作簿文件名主干忽略大小写相同，则使用文件名的写法。再分别加 `Row`、`Table` 后缀。不拼路径或模板显示名，也不清洗 sheet 名为合法标识符。 |
| 生成文件 | 行壳和表壳由当前代码目录、派生类型短名决定文件名，由当前命名空间写入源码；文件名不含命名空间。已有行壳仅按文件存在跳过，不检查命名空间。已绑定 Raw 在当前代码目录写入，但 short name 和命名空间取已加载的实际 Editor Row（无命名空间时回退），可能与本次壳类型不同。 |
| 创建或绑定 | 服务按当前命名空间与 Table 短名解析已加载类型，再按资产目录和短名组成 `.asset` 路径。用预期类型加载；返回空就尝试创建，不做单独的异类型占位预检。直接调用或窗口所选一键不因已有引用跳过，成功会设置新引用；全局创建菜单与全局一键仅为未绑定的启用项调用绑定。 |
| 同步与基线 | Import/Export 使用现有 `TableAsset` 引用而非重新推导资产路径；基线取实际资产路径加 `.excelBaseline.asset`。换引用或移动资产时基线查找位置可能变化，绑定服务不迁移数据；保留同路径资产但改源表时仍可能读到旧基线，Safe Export 不以记录的源路径或 sheet 验证基线身份。 |

例如两份工作簿都用 `Sheet1` 时，即使命名空间不同，共用代码目录仍会写到同名壳文件，共用资产目录仍会尝试相同 `.asset` 路径。配置变更前分别核对这三类目标及其消费者，确认旧资产和基线的保留方式。操作检查见[包内指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#类型命名输出与绑定)。

## 8. Backend 与并发边界

[`ITableReaderWriterFactory`](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Backends/ITableReaderWriterFactory.cs) 是调用方显式传入的读写扩展点，不是全局后端开关。模板服务的 `DefaultBackend` 只读且固定为 EPPlus；Data Browser 自建 EPPlus 工厂；Raw 生成直接打开 EPPlus 工作簿，不经过 factory。

| 核心入口 | 读取 | 写入及提交后动作 |
| --- | --- | --- |
| `ImportToSingleAssetDataList` | 本地文件存在后，调用 `CreateReader`。 | 由同步核心写入 DataList 和 baseline，不调用表格 writer。 |
| `BootstrapExcelFromSo` | writer 保存并释放后，用同一 factory 走单资产 Import。 | 用 `CreateWriter` 写新文件并显式 `Save`；回读不是写入事务的一部分。 |
| `ExportFromSingleAssetDataList` | 合并输入由 EPPlus 直接读取，不调用 factory reader；保存并释放工作簿后才由 `RefreshBaselineFromExcel` 调用 `CreateReader`。 | 由 EPPlus 直接合并并保存，要求已有工作簿和 baseline，不调用 factory writer。 |
| `ImportToAssets` / `ExportFromAssets` | 逐条目导入调用 `CreateReader`；导出读取资产目录。 | 逐条目导出调用 `CreateWriter` 并显式 `Save`，不参与单资产三方合并。 |

同步核心负责释放工厂返回的 reader / writer；实现方应由 `Dispose` 释放工作簿与文件句柄，不把写入提交推迟到资源释放时。Bootstrap 需要 reader 能按同一套 options 回读 writer 保存的本地文件。

同一工作簿有两条读取路径。[EPPlus reader](../../../Unity/Packages/com.abilitykit.excel-sync/Editor/Backends/EpplusTableReaderWriter.cs) 在 sheet 名为空或指定 sheet 不存在时回退首表；没有工作表或没有单元格范围时返回空表头、无数据行，后续是否失败取决于调用入口的校验。合并单元格先读自身值，空值才补读合并区域左上角。Safe Export 则直接读 `Cells.Value`，不会补读合并单元格。EPPlus writer 可创建缺失的指定 sheet；Safe Export 只在工作簿没有任何 sheet 时尝试建表，已有其他 sheet 但名称不匹配时回退首表，仍须满足合并所需的表头和基线条件。

基线按列位置记录。自定义 reader 如选了不同 sheet、删掉空列、调换列序、改写主键或用不同规则解释单元格，后续 Safe Export 比较的 Base 和 Remote 就可能不再对应。同一张表需要三方导出时，需以实际合并路径所见的列和值验证 reader，而不能只验证自定义 reader / writer 彼此能够往返。

Safe Export 只保证冲突时不调用 `package.Save()`。一旦 Excel 保存成功，后续 baseline 重读抛错不会撤销写入；刷新也可能因未找到主键列或无法取得 baseline 资产而直接返回。Excel、SO、baseline 与冲突报告不构成整体事务。工具没有文件锁协议、并发写检测或原子 replace；应避免 Excel 客户端、版本控制合并工具和 Unity 同时写同一文件。

单表模板服务捕获异常、记录 `Debug.LogException` 并返回失败结果；批处理通过 `BatchResult` 继续汇总。底层同步 API 多数直接抛异常。批量成功只表示步骤返回成功，不证明代码已编译、业务引用有效或运行时发布完成。

## 9. 测试与验证

### 9.1 既有证据与门禁范围

| 证据 | 已记录的范围 | 不能据此认定 |
| --- | --- | --- |
| 2026-08-21 历史 MOBA 记录 | Unity EditMode 曾报告 Buff 切片 5/5；另有 headless 数组 JSON 27 条 → 逐条目文件夹 → SO → 带类型 Excel 与基线的历史往返。 | 当前检出的代码已重跑、包级 GUI 或正式发布已验收。 |
| 2026-11-25 Unity 隔离探针（局部 E3） | Windows / Unity 2022.3.62f1；核对 33 个包内 C# 文件的 SHA-256 后以副本运行，使用现有 Odin、Newtonsoft.Json 与包内 EPPlus。通过 11 项检查，包括单资产导入、数组列、连续导出、冲突报告及哈希、删除、注入重读失败后的部分提交、Remote 单边变更与重复键限制。详见[原始核校记录](../../../plans/2026-11-24-DocumentationSystemInventory.md#17-d4-excel-sync-核校记录2026-11-25)。 | 本轮重跑、干净 UPM 安装、实际项目窗口交互；复现限制不等于解决限制。 |
| 2026-11-28 mapper / codec 探针（局部 E3） | Windows / .NET 10 Debug 直接编译复用 mapper、属性和 codec 源码，6 项通过：列别名和顺序、注册优先级、数组/列表与宽松解析、复杂集合 JSON 往返、读写分隔符独立、等值不同文本。 | Unity/EPPlus 工作簿合并或独立 .NET 包。 |
| 当前 `moba-config-sync` 门禁配置（E0） | [`tools/test-gates.json`](../../../tools/test-gates.json) 中声明为 P1，运行主工程 EditMode，过滤到 [`BuffExcelRoundTripTests`](../../../Unity/Packages/com.abilitykit.demo.moba.editor/Tests/ConfigSync/BuffExcelRoundTripTests.cs)。当前测试源码有骨架表头、含数组列的导入/导出与冲突、删除传播、删除/修改冲突及文件夹替换场景。 | 门禁已运行、当前工作区已通过、实际 CI artifact 或整包验收；配置本身不是 E4/E5 实测证据。 |

如需复跑 Buff 切片，使用仓库统一入口 `./tools/run_test_gate.ps1 -Gate moba-config-sync`，其默认报告落在 `local/Logs/test-gates/`。仅在可控的测试工作区运行，并保留运行日期、源码基线、环境与 gate summary；不用一次运行覆盖其他验证层。

### 9.2 人工验收与缺口

以[包内最小试用](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#最小试用与预期结果)的临时工作簿和资产为起点。各行是待执行的验收口径，不是本批成功记录：

| 场景 | 应记录的观察点 | 已有证据与缺口 |
| --- | --- | --- |
| 首次生成、编译、绑定 | 分别记录实际文件、编译结果、已加载类型、已保存的模板引用，不用生成弹窗代替后续检查。 | 模板、Raw、向导、旧入口的生成和续跑仅静态核校，未运行窗口和编译交接。 |
| 导入、连续导出、冲突 | 核对 DataList 和基线；连续导出检查基线刷新；冲突检查报告、Excel 哈希及基线不变。补验单边变更、新增/删除行、重复键和保存后重读失败。 | 核心行为有隔离探针，Buff 门禁另覆盖项目切片；本批未重跑，也不外推至所有 schema、任意后端或并发写入。 |
| 源表或资产切换、批量和窗口操作 | 核对实际源路径和工作表、已绑定资产路径、基线元数据；刷新状态不能代替重建基线。另验隐藏选中项、失败项和配置重开，分别检查磁盘与内存副作用。 | 模板扫描、同名资产、重绑、批量范围及 Data Browser 编辑仅静态核校，未运行 UI、路径碰撞或重开验证。 |
| 其他入口与发布 | 分别验证 Bootstrap、逐资产读写、自定义后端往返、干净 UPM 安装和项目业务发布链；不拿单资产往返代替。 | 本轮未运行这些验证，不新增 E4/E5 结论。 |

2026-11-27 至 2026-11-28 各静态核校批次的范围与日期见[治理路线图](../11-DocumentationCompletionPlan.md#101-后续优先级设计正文与包内使用文档)。本批仅整理操作步骤、已有证据与缺口，不改变事实基线或证据等级。

## 10. 生产工作流

推荐顺序是：锁定目标 Excel 和生成目录；首次接入生成壳代码并补齐字段，等待编译；创建或绑定资产；导入并运行唯一主键及业务校验；编辑 Local；safe export；处理 conflict report；审查 Excel/资产 diff 与自动刷新后的 baseline；确认保留本地待合并改动后重新导入以对齐 SO；最后再进入 ConfigDatabase、Luban 或项目打包链。

Excel Sync 输出只是 authoring 资产。若运行时使用 ConfigDatabase 或 Luban，必须建立明确的下一阶段转换和门禁，不能让 Editor Table Asset 自动成为未经验证的线上权威源。

## 11. 采用结论

Excel Sync 已具备模板、反射映射、codec（含 `T[]` 数组）、baseline、三方冲突检测与删除传播的编辑器工具面。冲突时不保存当前 EPPlus workbook；成功导出后刷新 baseline，但保存与刷新之间仍有失败窗口。demo.moba 项目层还提供 headless CLI（push-json / pull-excel / bootstrap / export-typed / seed-from-json）与带类型标注导出（`IExcelTypeNameProvider`，供下游解析列类型）。重复主键、非事务导入、baseline 元数据缺少源版本校验、首次生成不等待编译及批处理不回滚仍限制成熟度。

包内接入步骤见 [`com.abilitykit.excel-sync` 使用指南](../../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md)；旧包文档保留为历史材料。

生产声明应限定为“受版本控制和人工审查保护的 Unity Editor 双向同步工具”，不能称为无人值守配置发布系统或跨端运行时配置方案。

## 12. 关联文档

- [配置系统](04-ConfigurationSystem.md)：ConfigDatabase、运行时加载和原子换表。
- [CodeGen 与 Luban 生产链路](07-CodeGenAndLubanProductionPipeline.md)：生成资产权威源、候选晋升和发布门禁。
- [ActionTimeline 数据协议与播放边界](08-ActionTimelineDataAndPlayback.md)：另一条独立的编辑器导出与运行时消费协议。
- [公司级采用与模块治理规范](../10-EngineeringQuality/04-CompanyAdoptionAndModuleGovernance.md)：成熟度、owner、回滚和准入证据。

---

文档类型：Canonical 设计与 Editor 工作流 | 事实基线：2026-11-28 生成、命名与绑定、初始化、codec、后端调用、逐资产接口、校验范围、旧版入口、建表向导、模板扫描与批量范围 | 证据等级：E0 源码与配置；E1–E2 MOBA authoring 消费路径；局部 E3 为 2026-11-25 Unity 隔离探针及 2026-11-28 mapper/codec 探针，未新增 E4/E5 结论

*文档版本：v3.17 | 最后更新：2026-11-28*
