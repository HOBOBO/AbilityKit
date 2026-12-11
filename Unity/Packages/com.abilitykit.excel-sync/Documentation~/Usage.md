# Excel Sync 使用指南

> 文档类型：使用指南
>
> 适用范围：`com.abilitykit.excel-sync` 0.1.0；最低 Unity 版本见 [package.json](../package.json)
>
> 核校状态：部分核校。2026-11-28 复核生成、命名与绑定、工作簿初始化、codec、自定义后端、逐资产接口、校验、旧版入口、建表向导、模板扫描与批量范围；单资产写入、批量结果及 Data Browser 的编辑行为沿用 2026-11-27 核校，Unity 隔离验证沿用 2026-11-25 证据。
>
> 事实基线：生成、命名与绑定、初始化、字段映射、codec、后端调用、逐资产入口、校验、旧版入口、建表向导、模板扫描与批量范围 2026-11-28；codec 有局部 .NET 探针，本批命名与绑定仅按源码核对，未运行 Unity 生成、重绑或基线切换。

## 环境与前置条件

该包主要功能位于 Unity Editor 程序集中。Unity 工程还须能解析 Odin Inspector 与 Newtonsoft.Json；EPPlus 4 实现在包内。`package.json` 未声明这些外部程序集版本，因此需按项目现有依赖核对。包没有独立 .NET 镜像工程，不能作为 Server 或 Player 表加载器使用。

## 首次接入

1. 安装包并在 Unity 等待初次导入完成。创建 `ExcelSyncProjectConfig` 资产；创建菜单为 `Assets > Create > 工具 > Excel > Excel同步项目配置`。工程也可将其放在 `Resources/ExcelSyncProjectConfig.asset` 供单例按名查找；Editor 回退搜索只取第一个匹配资产，因此工程应保持唯一配置资产。
2. 设置 Excel 根目录、代码输出目录、Table Asset 输出目录、默认命名空间和表头参数。根目录可以是绝对路径，也可以相对 Unity 工程目录。为每张表添加模板，配置 Excel 相对路径、sheet、表头行、数据起始行、主键列、命名空间和输出目录。
3. 打开 `Tools > AbilityKit > 框架 > Excel > 模板管理器`，[扫描 Excel](#扫描-excel-与项目默认项)或手动维护模板。首次接入优先在未绑定的模板上执行「生成代码」，它只生成缺失的空 Row partial 壳，并写入 Table 壳。Row 列字段写在同命名空间的手写 partial 中，不放进每次覆盖的 Table 文件。等 Unity 完成编译并解决错误后，再创建资产；生成成功只表示文件写入流程正常返回。
4. 用 `Tools > AbilityKit > 框架 > Excel > 批量操作 > 创建表资产并绑定` 处理启用且尚未绑定的模板。服务按命名空间与名称查找已加载的 Table 类型，在配置的资产输出目录加载同路径、同类型的资产或创建新资产。检查实际 `Table Asset` 引用，确认配置已保存后再导入。调用方直接使用创建服务时，应对配置资产标记 dirty 并保存：服务创建新资产时的 `SaveAssets` 在赋入模板引用之前，不保证绑定已持久化。
5. 导入前检查列名、主键唯一性和项目业务约束。导入成功会建立或刷新与 Table Asset 相邻的 `.excelBaseline.asset`。该 baseline 是 Excel/SO 三方比较数据，不是运行时配置快照。

### 扫描 Excel 与项目默认项

模板管理器的「扫描 Excel」和 `Tools > AbilityKit > 框架 > Excel > 批量操作 > 扫描 Excel 并创建模板` 调用同一服务：递归查找 Excel 根目录下的 `*.xlsx`，对未登记的工作簿按枚举到的 sheet 新建并启用模板。扫描只登记模板，不生成代码、不创建 Table Asset，也不导入数据或建立基线。建议扫描前把根目录限定为实际需要接入的范围。

| 情况 | 当前行为与处理方式 |
| --- | --- |
| 工作簿已有一条模板，后来新增 sheet | 以 `ExcelRelativePath` 字符串忽略大小写去重，不看 sheet 或启用状态。再次扫描会跳过整个工作簿，不更新或补齐已有项；为新 sheet 手动添加模板。不要用绝对路径或不同写法重复登记同一文件。 |
| 修改项目默认表头行、数据起始行或主键 | 三项只在扫描新建模板时复制，后续导入、导出使用模板自己的值。已有模板需要逐项调整；项目 `DefaultSheetName` 不参与扫描，sheet 来自工作簿。 |
| 修改项目代码目录、Asset 目录或命名空间 | 模板相应字段为空时，生成或绑定才使用项目当前默认值；不是扫描时复制。生成前核对[类型命名、输出与绑定](#类型命名输出与绑定)。 |
| 扫描显示完成但未发现或未正确识别工作簿 | 根目录为空或不存在时不创建模板；读取 sheet 异常时写 Console 警告，并可能创建空 sheet 名的模板。检查警告、预期模板数和实际 sheet，不把弹窗当作工作簿验证。 |

扫描后先核对工作簿路径、sheet、行号、主键和待启用范围，再生成或导入。若模板路径为相对路径，改 Excel 根目录会改变后续操作读取的文件，不会重新生成原模板或刷新基线。

### 后续生成与失败重跑

已绑定模板再次执行 `GenerateCode` 会额外尝试写 `<EditorRow>.Raw.g.cs`，不是重复执行首次生成。此分支须提供可解析的 `RuntimeRowTypeName`，由运行时行类型提供列类型，使用已绑定资产的 Editor Row 确定生成的 partial，并校验 Excel 表头，详见[校验入口与排查](#校验入口与排查)。若使用 Raw 生成字段，不要让同一字段同时出现在手写 partial；生成文件有问题时修正输入或生成配置，不手改 Raw 文件。

| 现象 | 重跑前确认 |
| --- | --- |
| 生成失败 | 检查 Row、Table、Raw 实际文件。即使 Raw 校验失败，Row 壳也可能已创建、Table 也可能已覆盖；旧 Raw 文件不会因本次未生成而自动清理。核对输出目录、命名空间、类型与表头后，只重跑需要生成的模板。 |
| 找不到 Table 类型 | 检查全限定名与当前输出，等待 Unity 完成无错误编译后重试绑定，不必先重写已经正确的代码。 |
| 资产创建报错或重开后引用为空 | 分别核对预期路径的 `.asset`、模板当前引用和已保存的配置。资产可能已创建但配置引用尚未保存；确认类型和路径后再绑定，不盲目删除资产。 |
| 一键同步部分失败 | 检查实际执行的阶段，保留已生成代码和已创建资产。首次接入分别执行生成、编译、绑定、导入；两个一键入口都不会等待编译，也不会回滚完成的步骤。 |

### 类型命名、输出与绑定

类型名不来自模板的显示名称。`Items.xlsx` 和 `Rewards.xlsx` 如果都用 `Sheet1`，都会派生 `Sheet1Row` 和 `Sheet1Table`；留空 sheet 时，读取选首表，命名仍使用 `Sheet1`。首次生成前分别检查全限定类型名、代码文件路径和 Table Asset 路径。只改命名空间不能隔离同目录下的同名文件，只改目录也不能避免同一程序集里的同名类型。

| 变更或操作 | 执行前后须核对 |
| --- | --- |
| 改 sheet、代码目录或命名空间 | 核对现有 Row 壳、Raw、Table 文件及手写 partial。重新生成不会移动或清理旧文件；同路径 Row 壳不覆盖，Table 壳会覆盖，绑定模板的 Raw 仍以实际已绑定资产的 Row 类型为准。先确认目标路径没有其他模板的文件。 |
| 改 Asset 目录或生成类型 | 仅修改配置不会替换现有 `Table Asset`。菜单「创建 Table Asset 并绑定」和全局一键会跳过已绑定项，模板管理器的所选「一键生成+导入」则可能重新绑定。确认期望类型和目的路径，再执行绑定并保存配置；不要假定异类型的同名资产会受到保护。 |
| 保留、移动或更换已绑定资产 | 在导入或导出前核对实际引用、资产路径、工作簿、sheet 和列布局，保留未合并的 SO 修改。基线按实际资产路径定位，重绑不会复制旧数据或迁移基线。若仍绑定原资产却改了源表，旧基线仍可能被用到；不能用文件存在来判断是否可安全导出。 |

### 最小试用与预期结果

以下是人工验收步骤及预期结果，不是本批运行记录。请在隔离 Unity 工程中准备临时工作簿 `Sample.xlsx` 和 `Sample` sheet，单独设置项目配置、代码目录和资产目录，只启用该模板。表头行为 1，数据起始行为 2，主键列为 `code`；命名空间可用 `Example.Excel`。用模板管理器而不是建表向导运行这个示例，两者的表头约定不同。

| code | Name | Amount | Tags |
| --- | --- | --- | --- |
| 1 | First | 100 | 1,2 |
| 2 | Second | 50 | 4 |

| 阶段 | 操作与验收 |
| --- | --- |
| 首次生成与绑定 | 生成 `SampleRow` / `SampleTable` 后，在同命名空间的手写 `partial class SampleRow` 中声明 `public int code;`、`public string Name;`、`public int Amount;` 和 `public int[] Tags;`。等待 Unity 无错误编译，再创建/绑定并保存配置；重开配置核对引用指向预期的 `SampleTable.asset`。 |
| 首次导入 | 执行 Import，核对 DataList 有两条，主键 `1` 的 `Amount` 为 `100`、`Tags` 为 `[1, 2]`，且资产旁的 `.excelBaseline.asset` 记录相同工作簿、sheet 和主键。 |
| 连续导出 | 在 SO 把主键 `1` 的 `Amount` 改为 `200` 并保存，再 Export，核对 Excel 和基线都为 `200`。再只改 SO 为 `100` 并 Export，两侧均应回到 `100`，无需中途重新导入。 |
| 冲突不写盘 | 从上一步状态出发，把 Excel 的 `Amount` 改为 `300`、SO 改为 `400`。保存并关闭 Excel 后记录工作簿 SHA-256，再 Export；应报冲突，生成 `<Table.asset>.excelBaseline.asset.conflicts.json`，并且工作簿 SHA-256 不变、基线仍为 `100`。保留两侧修改，不直接 Import 来消除冲突。 |
| 切换配置 | 用独立副本验证：把模板的 Excel 路径指向另一目录下的 `Sample.xlsx`，暂不导入或导出。核对现有 Table Asset 引用不变，原基线仍记录旧路径；即使面板显示「有基线」，也不能用它合并新源。确认差异后还原临时模板设置；实际迁移请按[类型命名、输出与绑定](#类型命名输出与绑定)检查。 |

检查下一项前先确认本项的实际文件和配置状态。若导出已经写盘但随后报错，按[失败后的检查与重跑](#失败后的检查与重跑)核对工作簿、SO 和基线三侧，不只看 Console 的成功或失败消息。

### 从 Excel 试用建表向导

`Tools > AbilityKit > 框架 > Excel > 从 Excel 创建数据列表资产…` 适合从一个已有工作簿试建 Table Asset。长期按模板管理或批量同步，优先走[首次接入](#首次接入)；向导不创建 `ExcelSyncProjectConfig` 或模板条目。

1. 选择本地 Excel，填写 `Sheet`、`Header Row`、`Data Start Row` 和 `Primary Key`。两个输出目录都须以 `Assets/` 开头。选用未被其他表使用的 sheet 名和输出位置；Table 类型按 `{Sheet}Table` 的短名查找，不按输出目录或命名空间隔离。
2. 点 `Generate Code`。向导用表头下一行作类型行、再下一行作显示标签。填了 `Runtime Row Type` 但无法解析时，生成失败；未填或该列未匹配时，按类型行推导，空白或未识别的类型文本退回 `string`。不要把数据行放在这些标注行上。Row 壳只在缺失时生成，Raw 和 Table 可被覆盖；生成后检查实际文件和 Unity 编译结果。
3. 编译无误后点 `Create/Import` 并确认实际绑定的 Table 类型。找到类型时，向导加载或新建对应 `.asset` 后执行普通单资产导入：核对 `DataList` 和资产旁的 `.excelBaseline.asset`。找不到类型时只尝试生成，不会在编译后自动续跑；弹出生成提示也不能证明上一步写入成功。

导入失败可能已留下新建的 `.asset` 或修改中的数据和基线；先查 Console、文件和实际内容，不盲目新建或重生成。若要纳入日常同步，在项目配置中手动新增模板、设置同一工作簿与行列参数，并绑定现有 Table Asset；核对已有基线后再决定是否重导。

## 日常同步

- 策划修改 Excel 后执行 Import，再检查 DataList 和 baseline 的变更。
- 程序修改 Table Asset 后执行 Export。对有 Base 的既有行，Local 相对 Base 有改动且 Remote 未冲突时写回 Excel；Local 和 Remote 改成相同值不报冲突。两侧都偏离 Base 且目标值不同时，写出 `.conflicts.json` 并中止该工作簿保存。
- Excel 导入已有的 Remote-only 行会纳入新 baseline；Local 删除与 Remote 修改冲突时，查看冲突报告并人工协调。
- Export 先保存 Excel 并释放工作簿，再刷新 Unity 资源数据库、重读 Excel、更新和保存 baseline。重读不修改 DataList；它与工作簿保存不是同一提交。
- **成功导出不会把 Excel 单边修改同步回 SO。** 当 Local 没改而 Remote 已改时，本次保留 Remote 并刷新 Base，SO 仍是旧值；直接再次 Export 可能将旧 SO 值写回 Excel。导出后比较两侧、保留本地待合并内容，再按项目流程 Import 对齐 SO；不要仅凭导出成功就继续重复导出。
- 全局 `ImportAll` / `ExportAll` 逐个处理启用的模板。未绑定模板或全局导出中缺 baseline 的模板记为失败；其余按单表结果汇总。模板管理器的所选操作范围不同，见下节。不要用整批结果推断某个文件是否已写，尤其是多模板共用一个工作簿时。

### 模板选择与批量操作范围

**筛选、选中、启用是三回事。** 筛选只改变显示。当前源码将模板列表行放在禁用区域，行内勾选框和快捷「生成」「导入」按钮不作为可用入口。要只处理某一小批，先点「取消」清空当前选择，再筛选出目标并点「全选」，核对「已选」数量后执行。切换筛选不会清掉被隐藏的选中项，「反转」也只反转当前筛选结果。

| 入口 | 作用范围与注意事项 |
| --- | --- |
| 模板管理器工具栏的「生成代码」「导入」「导出」「一键生成+导入」 | 处理当前配置的所有选中项，包括被筛选隐藏或处于禁用状态的模板。改动或重排模板列表后重新选择；选中状态不会随模板身份迁移。 |
| 「批量操作」下的生成、导入、导出、一键操作及「创建 Table Asset 并绑定」 | 使用项目配置单例，只处理已启用模板，不读当前筛选或选择。创建绑定入口还会跳过已绑定项；创建后要检查并保存配置里的引用。 |
| 「启用所有配置」「禁用所有配置」 | 修改并保存项目配置里所有非空模板的启用状态，不限选中项，也不导入或导出。 |
| 「刷新所有基线状态」 | 标记项目配置并调用 `SaveAssets`，不重读 Excel、不创建或修复基线。显示「基线」只表示目标资产旁的基线文件存在，不代表它与当前表参数和数据相符。 |

## 在 Inspector 中查看同步来源

- 选中 `ExcelSyncProjectConfig` 资产，顶部显示模板数、启用数和已绑定数；「打开模板管理器」使用这个配置资产。这里的计数不检查 Excel 内容，也不代表模板已同步。
- 自定义表 Inspector 可以接入 [`ExcelSyncInspectorPanel`](../Editor/Windows/ExcelSyncInspectorPanel.cs)。它显示当前表资产的同步基线、工作簿、工作表、主键、行号和快照大小，可定位文件或基线。缺基线或工作簿时不会猜测绑定，也不会在查看时建立基线。
- 点「查看三方差异（只读）」才读取基线记录的工作簿。窗口固定显示该表的基线、当前 Unity 数据与 Excel 数据，不提供导入、导出或批量编辑。工作表找不到或表头不匹配时停止比较；比较结果用于排查，不代替正式导出的合并检查。保存和同步操作仍走模板管理器或下面的可编辑 Data Browser。

## Data Browser 操作

1. 从 `Tools > AbilityKit > 框架 > Excel > 资产数据浏览器` 打开窗口，在 `Target` 选择 SO。窗口按顺序查找 `DataList`、`Items`、`Rows` 字段；首个命中的字段必须能被 Unity 序列化并解析元素类型。Project 中选中资产不等于已更换窗口的 `Target`。
2. 每次切换 `Target`，先用 `Deselect All` 清掉旧的批量选择，再核对 `Excel Path`、`Sheet`、两项行号和 `Primary Key`。窗口从目标的 baseline 恢复这些设置时**只读不写**；没有 baseline 时可能继续显示上一个目标的设置，不会自动查模板。手动核对 `Runtime Row Type`，它也不会随目标从 baseline 恢复。
3. 在详情中编辑本地行后，先核对 SO，再通过 Unity 保存资产。窗口应用序列化改动、标记资产 dirty，不替你保存或导出；没有本地条目的比较行不能在详情中编辑。批量编辑后逐项确认实际值或删除结果，不以选中数量或日志代替核对。
4. 修改工作簿或窗口参数后，用 `Refresh Compare` 重新读取并比较。它不会刷新 baseline，也不是导出预检；出现读取警告时，不要把 Remote 行缺失当成 Excel 已删除。行级 `Conflict` 只作提示，真正的单元格冲突由 Export 判定。
5. 确认目标和参数后再点 `Import` 或 `Export`：前者可能替换本地集合，后者可能写 Excel 并更新 baseline。按钮使用当前窗口值而非模板批量操作；`Runtime Row Type` 非空时，两者都会先校验类型。成功后窗口重新绑定；报错时按[失败后的检查与重跑](#失败后的检查与重跑)核对实际状态。

## 失败后的检查与重跑

| 现象 | 先检查什么 |
| --- | --- |
| Import 读取或转换失败 | 在新集合赋值前，旧 DataList 未被替换。先修正源数据和模板；若错误发生在赋值之后，先比较内存里的 DataList、磁盘资产及 baseline，避免随后保存尚未核对的变更。 |
| Export 报三方冲突 | 当前调用未保存工作簿；查看冲突报告并保留两侧修改，人工协调后再导出。报告文件可能是之前的，须结合本次错误确认，不以是否有报告判断成功。 |
| Export 在保存或刷新阶段报错 | 保存报错时检查 Excel 实际内容；若保存已完成，后续刷新报错不会撤销它。对照 Excel、DataList、baseline 和模板，确认并保留未合并修改后再决定是否重导入；不要盲目重跑 Export，也不要用 Import 直接覆盖待合并的 SO。 |
| 批量操作部分失败 | 逐个核对失败项及共享同一工作簿的模板。已成功项不回滚，失败项也可能已写入 Excel。修正并核对状态后，优先单表重跑需处理的项。 |

## 数据与失败契约

- 模板默认第 6 行表头、第 8 行数据、主键列 `code`、空 sheet 选择首表；每项可由模板覆盖。指定 sheet 读不到时，当前 EPPlus reader 回退首表。确认实际读取的是预期 sheet。
- 列绑定不区分大小写，但与严格表头校验使用的名称规则不同，见[校验入口与排查](#校验入口与排查)。单资产导入识别到主键列时，跳过缺值、空白或整数零主键；重复主键不阻止导入，baseline map 仅保留首个同 key 行，项目需另设唯一性校验。
- 导入先构造 DataList，再赋值并更新 baseline、保存资产；赋值后的异常可能让资产与 baseline 暂时不一致。批量创建/导入的既有成功项不会因后续失败回滚。
- 导出发生单元格冲突时 workbook 的内存修改不调用 `package.Save()`；冲突报告、资产刷新、文件系统和外部并发编辑不构成整体事务。避免 Unity、Excel 与版本控制合并同时写同一文件。
- baseline 状态只表明路径上有文件；即使能加载，也不证明它和当前 Excel、sheet、主键或列布局一致。合并按当前列索引取旧 Base 值，列改名、增删、重排或更换源文件后，应保留本地修改、确认可信的基准再继续导出。
- Excel 有行而 Local 没有时，只有 Base 中有该行且被比较的列未变化才会删除；否则报告冲突。若两侧都有该行但 Base 没有，已有行的单元格不会按 Local 覆盖。Remote 删除而 Local 保留时会重新插入 Local 行，不自动删除 SO 条目。
- Safe Export 固定用 EPPlus 合并并保存工作簿；传入的 backend 只用于保存后的 baseline 重读，详见[接入自定义后端](#接入自定义后端)。
- 默认 codec registry 是进程级可变单例。自定义 codec 和列表分隔符应在团队统一初始化；注册顺序和列级分隔符影响同一 Editor 进程中的后续转换。

## 代码接口

工具服务入口为 `ExcelSyncTemplateService`，常用操作包括 `GenerateCode`、`CreateOrBindTableAsset`、`Import`、`Export` 及其批量版本。低层 `ExcelSyncService.Import/Export` 需调用方传入 backend；默认 EPPlus 实现通过 `ExcelSyncTemplateService.DefaultBackend` 提供。使用前仍须在 Editor 中准备配置、模板、资产与路径。

### 校验入口与排查

| 入口 | 实际检查 |
| --- | --- |
| 模板导入 / 导出 | `ValidateSchema` 默认开启，但只有导入且 `RuntimeRowTypeName` 非空时才调用；类型名仅含空白时底层跳过。模板导出不调用该类型比较。导入、可进入合并的 Safe Export 各自校验实际读取的表头；关闭模板开关也不会关闭表头校验。 |
| Data Browser | 当前 `Runtime Row Type` 非空白时，在 `Import` 和 `Export` 前都比较类型，不读取模板的 `ValidateSchema` 开关。 |
| 自己调用 [`ExcelSyncService`](../Editor/ExcelSyncService.cs) | `ValidateSchema` 比较已加载的 Editor Row 与 Runtime Row，不读取 Excel；空白类型名不执行比较。直接调用 `Import` / `Export` 不会代为调用 `ValidateSchema`。 |
| 已绑定模板的 Raw 生成 | 即使关闭模板开关，仍需解析 Runtime Row 并通过表头预检。预检要求当前 Editor Row 的列齐全；生成则只使用表头中能匹配 Runtime Row 定义的列，不代表两种类型已完整对齐。生成后还须等待编译。 |

遇到 `Missing in editor model`、`Extra in editor model` 或 `Type mismatch`，先核对已加载类型、`[ExcelColumn]` 与 `Ignore`。遇到 `Duplicated headers` 或 `Missing primary key header`，先核对实际读到的 sheet 和表头行。严格校验会忽略空格、下划线和连字符，实际绑定与主键定位不会：例如配置主键 `code`、Excel 写作 `co-de`，预检可通过，但主键定位会失败。此时导入会警告并处理非空行，不能把这些行当作已建立主键基线；Safe Export 无法完成合并。修正列名后先对照 Excel、SO 与 baseline，再重跑。

上述检查均不能证明主键唯一、外键有效、单元格值符合业务规则或可发布。生产流程须独立检查这些条件，不以一次导入或生成成功代替。

### 接入自定义后端

实现 [`ITableReaderWriterFactory`](../Editor/Backends/ITableReaderWriterFactory.cs)，由自己的 Editor 调用代码显式传入。`ExcelSyncTemplateService.DefaultBackend` 是只读的 EPPlus 默认工厂，Data Browser 也自建 EPPlus 工厂；传入自定义实例不会改变这两处的行为，也不会替换 Raw 生成直接使用的 EPPlus 读取。主键唯一性、外键与业务校验仍由项目负责。

| 调用入口 | 自定义工厂何时生效 |
| --- | --- |
| `ExcelSyncService.Import` | 检查本地文件存在后，用 `CreateReader` 读取表头和数据，构造单资产的 DataList 与 baseline。 |
| `ScriptableObjectExcelSync.BootstrapExcelFromSo` | 用 `CreateWriter` 写新工作簿，调用 `Save` 并释放 writer，再用同一工厂调用 Import 回读。writer 必须实际生成指定路径的文件，reader 必须能读取写出的布局。 |
| `ExcelSyncService.Export`（Safe Export） | 合并读取和写入均固定用 EPPlus。工作簿保存并释放后才调用 `CreateReader` 刷新 baseline，不调用自定义 writer。 |
| `ScriptableObjectExcelSync.ImportToAssets` / `ExportFromAssets` | 分别使用 `CreateReader` / `CreateWriter`，详见[逐资产导入与导出](#逐资产导入与导出)。 |

reader 按 `SheetName`、`HeaderRowIndex` 和传入 `ReadRows` 的数据起始行定位；表头和每行值按原列位置返回，保留空列占位。如果同一表要走 Safe Export，请先用副本确认自定义 reader 与 EPPlus 合并路径看到的是同一 sheet、表头顺序、主键与单元格值。不要重排或压缩列，也不要把经过额外补值或格式化的结果直接当作合并基准。自定义读写不等于 Safe Export 支持其他文件格式。

如果 Bootstrap 或 Safe Export 在回读阶段失败，先保留 SO 中尚未同步的修改，再确认磁盘工作簿和 `.excelBaseline.asset` 的实际状态。保存成功的 Excel 不会因回读异常而回滚；修正 reader 或表参数，核对哪一侧是可信数据后再决定是否重新导入。Import 会重建 DataList，不是只补 baseline，不能用来盲目重试。

### 字段绑定与自定义 Codec

- 行字段用 public 实例字段或可读写的 public 实例属性。`[ExcelColumn("Tags")]` 将成员绑定到 `Tags` 列，`Ignore` 排除成员；`Order` 决定生成表头的相对顺序，不会重排已有工作簿。已有表按列名查找实际列位置，匹配不区分大小写。
- 默认列表 codec 支持 `List<T>` 和 `T[]`：基础元素默认用逗号、分号、竖线或空格拆分，写出默认用逗号；复杂元素优先用 JSON 数组。对简单列表，空单元格可得到 `null`，`[]` 表示空集合；非法元素不一定报错，例如整数列表 `1|bad;3` 可读成 `[1, 0, 3]`。有严格值域要求的列应另做校验。
- 如需 `Tags` 只用竖线往返，在同一 registry 上同时设置 `SetListSeparators("Tags", '|')` 与 `SetListPreferredSeparator("Tags", '|')`。前者仅决定读入时如何拆分，后者仅决定写出时如何拼接；列名匹配不区分大小写。
- `Register` 将 [`IExcelValueCodec`](../Editor/Codecs/IExcelValueCodec.cs) 追加到 registry；首个返回 `true` 的 codec 获胜。追加到 `Default` 不会覆盖先匹配的内置 codec；如果需要改变优先级，可构造独立 registry、按所需顺序注册并显式传给 `ExcelSyncService.Import/Export`。新 registry 不自动带内置 codec，模板与 Data Browser 也不会自动使用它。
- 导出比较的是基线中的字符串和两侧经格式化后的文本，不保证先解码成同一类型再比较。例如 Excel 的 `1;2` 能读成 `[1, 2]`，但默认写出的 `1,2` 与原文本不同。调整 codec 或分隔符前，先用副本验证读写、检查 baseline 和三方比较，不要直接重导生产表。

`TryDecode` / `TryEncode` 返回 `false` 只是让后续 codec 或兼容回退继续处理。最终导入转换或赋值抛错时，检查报告中的行号、列名、成员与目标类型，修正后再导入；不要把部分宽松解析成功当作全表校验通过。

### 从 SO 初始化带类型工作簿

用 [`ScriptableObjectExcelSync.BootstrapExcelFromSo`](../Editor/Core/ScriptableObjectExcelSync.cs) 将已保存的 Table Asset 首次写成 Excel。目标文件和资产旁的 `.excelBaseline.asset` 都应不存在；该入口不覆盖已有工作簿，也不是给旧表补类型行的工具。调用前确认主键列可映射、源数据主键唯一，并传入 Editor reader/writer factory。

| 输出选项 | 实际写入 |
| --- | --- |
| `LubanMarkers = false`，不传 provider | 只写列名行和数据，不写类型行。 |
| `LubanMarkers = false`，传入 `IExcelTypeNameProvider` | 在表头下一行写类型名。例如 [`DefaultExcelTypeNameProvider`](../Editor/Core/DefaultExcelTypeNameProvider.cs) 将 `int[]` 标为 `list,int`。数据须从表头后至少第 2 行开始。 |
| `LubanMarkers = true` | A 列依次写 `##var`、`##type`、`##`，主键移到首个字段列。显式 provider 优先；未传才用 [`LubanExcelTypeNameProvider`](../Editor/Core/LubanExcelTypeNameProvider.cs)（如 `int[]` 标为 `(list#sep=,),int`）。数据须从表头后至少第 3 行开始；若表头在第 1 行，数据从第 4 行开始，不要沿用默认行号。 |

[`IExcelTypeNameProvider`](../Editor/Core/IExcelTypeNameProvider.cs) 只决定类型行的文本，不替换单元格 codec、校验数据或执行发布。导入按列名及配置的数据起始行读取，不用类型行决定成员类型；已有工作簿的三方 `Export` 也不会重建类型行或改变布局。

初始化先保存并释放工作簿，再执行一次 Import，回读会替换 SO 集合并尝试保存 baseline。若回读或资产保存失败，Excel 可能已经存在。先核对工作簿、SO 与 baseline 并保留待合并改动；若文件正确且确认可用它对齐 SO，再执行 Import，不要删除文件或基线来强行重跑初始化。

### 逐资产导入与导出

[`ScriptableObjectExcelSync.ImportToAssets` / `ExportFromAssets`](../Editor/Core/ScriptableObjectExcelSync.cs) 是供 Editor 调用的独立接口，每条记录对应一个 ScriptableObject，而不是 Table Asset 内的一项。以 `Assets/` 开头的 Unity 资产路径传给目录参数，并显式传入条目类型、表选项和 reader/writer factory。两种操作都不写 `.excelBaseline.asset`，没有三方冲突保护，也不是模板服务的 `ImportAll` / `ExportAll`。

| 操作 | 执行前和执行后检查 |
| --- | --- |
| `ImportToAssets` | Excel 文件须已存在。让 `PrimaryKeyColumnName` 与 public 实例字段或属性同名（成员名区分大小写，Excel 表头匹配不区分）；不要把 `[ExcelColumn]` 的别名当成成员名。检查主键可转换成非零 `long` 且唯一：键 `42` 会创建或更新 `<输出目录>/<类型名>_42.asset`，后出现的同键行会继续更新该路径的映射字段。先检查是否有异类型文件占用该路径。Excel 里删掉的行不会自动删除已有资产。 |
| `ExportFromAssets` | 确认输入目录的资产搜索范围是预期范围，不要混放旧资产：入口按类型搜索，不按文件名选取。按数值主键排序，但不会去重或过滤零键。首次试用请导出到新的临时文件；默认 EPPlus writer 不清空旧工作表，若本次少写几行，旧尾行可能仍在。 |

失败时不要认为没有写入。导入在逐行处理时就可能创建资产、修改成员，循环结束才统一保存；先检查磁盘新增的 `.asset` 和 Editor 中的未保存修改。导出失败时检查实际工作表是否已保存及是否有旧行残留，再用备份或新的临时输出验证重跑，不依赖冲突报告判断结果。

## 旧版入口与切换检查

新配置用 `ExcelSyncProjectConfig` 和「模板管理器」，查看或编辑已有 Table Asset 用 `ScriptableObject Data Browser`，自动化调用 [`ExcelSyncService`](../Editor/ExcelSyncService.cs)。以下旧入口仍保留，不作为新项目的接入路径：

| 看到的入口 | 如何辨认 |
| --- | --- |
| `Tools > AbilityKit > 框架 > Excel > Excel 与资产双向同步` | 已标记废弃的 [`ExcelSoSyncWindow`](../Editor/Deprecated/ExcelSoSyncWindow.cs)，扫描所选目录中的旧模板资产，只同步勾选项，不读取项目配置里的启用模板。 |
| `Assets > Create > 工具 > Excel > ExcelSoSyncTemplate` | 创建独立的旧 [`ExcelSoSyncTemplate`](../Editor/Deprecated/ExcelSoSyncTemplate.cs) 资产；Inspector 保留生成、绑定和同步按钮。它不是 `ExcelSyncProjectConfig` 里的模板条目。 |

1. 从旧模板记录实际读写的 Excel 路径、sheet、表头和数据起始行、主键、运行时类型名与 `TargetAsset`。旧窗口的 Excel 根目录保存在本机 `EditorPrefs`，不会进入新项目配置；切换后先确认按项目根目录解析得到的是同一个工作簿。
2. 在项目配置中手动建立模板条目。复用已有表时，先将现有 `TargetAsset` 指定为 `Table Asset`，核对类型、命名空间和输出位置，不用生成新壳或新建资产来代替原绑定。
3. 核对已有基线与工作簿及列布局是否对应，并保留未同步修改。旧窗口缺基线时的「继续」只是尝试调用同一个 Safe Export，不会补基线，也不会退回覆盖写入。若需重新导入来对齐，先确认可以用 Excel 重建 SO 数据。

旧模板 Inspector 的「一键生成+创建+导入」会请求编译并登记后续步骤，不等同于模板管理器的一键入口。切换期间建议[分步接入](#首次接入)，逐项确认生成、编译、绑定和导入，不并行运行新旧入口。

## 发布交接与验证边界

Excel 与 Table Asset 都是编辑输入/中间产物。提交前检查两侧 diff、冲突报告及唯一主键/业务校验；成功导出后复核刷新后的 baseline。进入 ConfigDatabase、Luban 或其他运行时消费链，应显式执行对应转换和发布校验，不能把 Table Asset 自动当成线上权威配置。

已记录的运行证据只覆盖局部能力：2026-11-25 的 Unity 隔离探针检查单资产同步，2026-11-28 的 .NET 探针检查字段映射和 codec。仓库的 `moba-config-sync` 是 MOBA Buff 切片门禁，不是包的安装或 GUI 验收；本批未重跑任何探针或门禁。[最小试用](#最小试用与预期结果)中的首次生成、编译后绑定、重开配置与切换源表仍须人工验证。各项既有证据及未覆盖项见仓库 `Docs/design/05-CommonModules/09-ExcelScriptableObjectSync.md` 的「测试与验证」。

源码入口：[Data Browser](../Editor/DataBrowser/ScriptableObjectDataBrowserWindow.cs)、[模板服务](../Editor/Core/ExcelSyncTemplateService.cs)、[单资产导入/导出](../Editor/Core/ScriptableObjectExcelSync.cs)、[baseline](../Editor/Core/ExcelSoSyncBaselineAsset.cs)、[EPPlus backend](../Editor/Backends/EpplusTableReaderWriter.cs)。
