# MOBA CodeGen 构建与使用指南

> 文档类型：使用指南 / 编译期契约
> 适用范围：本包 0.0.1 当前源码与 importer 设置；版本要求见 [package.json](../package.json)。
> 核校状态：已核校本文源码、构建副作用和局部 compilation tests；未验证 Unity 独立安装及现有发布 DLL 对应关系。
> 事实基线：2026-11-25。

## 1. 使用前确认

本包没有运行时 `Initialize` 或生成菜单。编译器发现 Roslyn 组件后，在消费项目编译中检查符号并添加生成源码。其输入是消费程序集的 MOBA 特性、类型及 partial 壳，输出是该次编译的派生源码；不要编辑 `.g.cs` 来改变行为。

生成不自动补齐消费契约。例如 [配置表契约](../DotNet~/AbilityKit.Demo.Moba.CodeGen/Contracts/MobaConfigTableContract.cs) 按完整元数据名识别 `AbilityKit.Demo.Moba.Config.Core.MobaConfigTableAttribute` 和 `MobaGeneratedConfigTableManifest`；只有消费编译中存在合适的源码壳时才进入配置 manifest 生成。仅引用含这些类型的已编译程序集，不等于为外部程序集重新生成内部清单。

### 动作声明和目录归属

同一次编译内，`GenerateMobaPlanActionSchema` 主动作和 `MobaPlanActionSchemaVariant` 变体按运行时动作名查重（`Ordinal`），包括没有作者化信息的动作。可作者化动作之间还按 `OrdinalIgnoreCase` 查重。例如，仅运行时的 `heal` 和可作者化的 `Heal` 可以共存，但两者都可作者化时不能共存。

跨 Args 重名由生成器报告 `AKSG2101`，同组冲突只报一次，并附其他声明的位置。冲突涉及的 Args 连同其变体都不生成解析器，也不进入目录；不会按文件顺序选一个胜者。手写 `ActionName` 的常量重写与本次编译实际生成的主动作、变体按 `Ordinal` 一起查重。涉及手写声明时，模块 Analyzer 每组报告一次 `AK2006` 并附其他声明的位置；纯生成冲突仍只由生成器报告。动态 getter、实例装配及跨程序集冲突由运行时检查。

`[PlanActionModule]` 和 `MobaPlanActionModuleBase<TArgs, TSelf>` 共同声明模块。Analyzer 和清单生成器共用同一套准入检查（`AK2001`–`AK2005`）：模块必须具体、非泛型、对清单可见，且自类型正确、具备 `public` 无参构造函数以满足 `Add<TModule>` 的 `new()` 约束。仅清单锚点所在程序集生成注册调用，按 `Order`、类型全名的 `Ordinal` 顺序交给 `PlanActionModuleRegistry` 消费。没有有效模块时报 `AKSG2103`，不以反射补齐。

只有定义 Schema 特性的程序集生成目录。参数、载荷引用及追踪目录从有效动作中按各自声明取值；作者化与校验目录只收录可作者化动作。目录按动作名的 `Ordinal` 顺序生成，不调整动作内的参数、别名和校验顺序。

### 动作静态追踪候选

需要让验收草稿识别新增动作的领域追踪时，在 `GenerateMobaPlanActionSchema` 对应的 Args 类型上声明 `MobaPlanActionTraceCandidate`，不修改验收工具的动作名单。例如：

```csharp
[MobaPlanActionTraceCandidate(MobaExecutionKind.BuffApply, "buff_ids")]
[GenerateMobaPlanActionSchema("add_buff")]
```

声明使用真实执行类型 `MobaExecutionKind` 和参数 Schema 的**规范字段名**，而非别名、配置对象引用语义或具体技能 ID。生成器生成 `MobaGeneratedPlanActionTraceCandidateCatalog`，由 `MobaStaticPlanReader` 和生成参数目录共同解析：

- 主 ID 字段支持标准 `Int` / `PositiveIntList`；只有静态确定的正 ID 才进入候选，同字段不重复声明。
- `RequiredIdField` 可指定另一标准 `Int` 字段（例如投射物的发射器），必须同时确定正 ID。
- `NonZeroField` 配合 `NonZeroKind` 指定可静态读取的 `BoolNonZero` 字段及非零时的另一执行类型；缺省值使用现有 Schema，动态值不猜测。
- 构造函数及工厂 Schema 均可声明；参数读取器为 Custom 时不推断其内部值。共享 Args 的动作变体默认不继承追踪声明。只有核对实际执行链确实共用追踪契约，才可在 `MobaPlanActionSchemaVariant` 上显式声明 `ShareTraceCandidates = true`；主动作未声明候选时编译报错。
- 字段缺失、类型不符、非法执行类型、重复主字段或不正确的组合声明会报告 `AKSG2101`。

验收草稿仍为静态 `draft`，没有显式声明的动作也会进入通用动作候选清单。声明不执行动作，不保证条件通过、目标存在、多个分支同时运行或追踪一定产生；正式契约仍须场景执行校验。投射物的结构化验收 DTO 由验收层按候选组装，生成器不依赖验收 DTO、Unity 或 NUnit。

局部核校（2026-12-21）：现有九种动作的等价投影已迁入该目录；`moba-codegen` 门禁通过（175 项生成器合同用例、5 项 Analyzer 配置用例及包归属检查），已由正式构建入口更新生成器 DLL。

### 静态对象引用与动作说明

纯计划分析可通过 `MobaStaticPlanReader.EnumerateConfiguredReferences` 消费生成的作者化目录与参数目录：标准 `Int` / `PositiveIntList` 字段的 `AuthoringSemanticId` 决定其引用域，规范字段及实际配置键、已知 ID / 未知值都保留。同一规范字段的已知 ID 去重。自定义读取器、未获支持的字段、未声明语义的运行时实例 ID 不推断为模板引用。

### 动作常量校验入口

动作读取元数据优先声明在 Args 的显式 public 构造函数参数上，生成 Schema 直接构造 Args；只有类型转换、参数组装或上下文补齐等实际需要才使用 `FactoryMethod`。有多个显式 public 重载时，只能有一个重载声明 `MobaPlanActionArg`，且它的参数都必须标注。生成调用保留参数的类型及 `in` 修饰，不按参数数量或声明顺序猜测。重载路径不能省略 `ConstructorDefault` 参数，以免绑定到其他构造函数；不满足上述规则报告 AKSG2101。

公开构造函数可以保留 C# 可选参数；配置默认值仍由 `MobaPlanActionArg` 决定。`PositiveIntList` 接受 `int[]` 或 `IReadOnlyList<int>`，两者使用同一 `ReadPositiveInts` 结果，不复制、不改变列表顺序、过滤和作者化字段。其他列表元素类型或具体集合类型不自动推断转换（AKSG2101）。构造器、Custom Reader 和附加领域校验仍由原调用链消费，生成器不改变其业务判断。

`Float` 可用于 `Fixed64` 形参。标准路径仍按参数顺序用原数值 Reader 读取单精度（含别名、引用和缺省值），全部读取成功后才调用 `MobaResourceFixedConvert.ToFixed` 构造 Args。配置及作者化仍是浮点字段，生成器不改变非有限值归零、有限溢出或参数校验行为。由标准路径延后转换的参数不能作为另一个 Reader 的 `ReaderInputs`（AKSG2101）；如果后续 Reader 确实要消费已转换的值，应显式提供类型匹配的 Reader。

只有隐式构造函数、没有实例字段／属性／事件的非 ref struct Args 可直接生成无参 `new Args()`，无需转发工厂。该路径与普通构造参数读取共用生成流程；静态成员不影响选择。存在实例成员或其他显式构造函数时，不将隐式构造作为缺省退路，仍按显式构造函数或 `FactoryMethod` 契约处理，否则报告 AKSG2101。显式构造函数自身的初始化逻辑不变。

无配置参数的动作可独立声明 `RequireEmptyArguments = true`。生成器要求没有配置构造参数且未启用 `AdditionalValidation`，否则报告 AKSG2101；不依赖动作名称，也不默认收紧其他零参数动作。完整加载生成空列表检查（额外参数返回 false，error 为 null），不改变 `ParseArgs`。同一声明生成 `ValidatePresenceKeys` 并接入作者化存在性目录，对多余的实际输出键报告 TRG1215，不执行 Reader 或引用求值。构造方式不决定是否拒绝额外参数，已有 Schema 工厂和变体契约保持不变。

`MobaPlanActionArg` 已声明的 `Min`、`Max` 及枚举 `ValidateEnum` 生成实际 Schema 的共享单字段检查方法；完整加载校验保持原参数检查顺序。`MobaGeneratedPlanActionValidationCatalog` 提供 `GetPresenceValidator`、`GetNumericConstantValidator` 和 `GetTextLiteralValidator`，分别索引可作者化动作及其变体的实际 Schema 键、数值常量和文本字面值校验；无对应约束时返回 null。作者化不执行额外领域校验、默认值补齐、读取器或动态引用求值。

`AuthoringOptionEnum` 仅为编辑器提供选项，可用于整数参数及枚举参数。枚举参数可以引用独立的选项枚举：生成器按数值检查每个已声明选项都对应运行时枚举成员（否则报告 AKSG2101），不要求成员同名或覆盖全部运行时成员。解析始终使用构造参数的运行时类型，`ValidateEnum` 是否启用与下拉选项无关，不需要为编辑器选项编写类型转换工厂。

`MobaPlanActionConstantRange` 声明可选 `Int`、`Float`、`Enum` 字段的有限常量闭区间；`Integral` 要求精确整数。默认仅接受常量。若原契约允许动态数值，声明 `AllowNumericReferences = true`：加载期要求数值实参，非 Const 引用不求值，作者化保留动态来源，实际 Reader 或领域消费者仍负责校验求值结果。此选项不能与常量来源策略叠加。`MobaPlanActionNonEmptyString` 声明可选 `String` 字段必须为非空且非纯空白的字符串字面值。两者均支持 Custom Reader 的显式字段投影、失败诊断与 `Match`（默认 `ExactAliases`，亦可用 `OrdinalKeys` 或 `IndexedAliases`）。生成器拒绝未知、必填、重复、类型不匹配的字段和无效区间；不与 `ValidateExactAliases` 常量策略叠加。

两种声明共享生成的常量约束表，除明确允许数值引用的范围声明外均投影为 ConstantOnly。加载期在同一阶段按实际参数顺序检查，默认在存在性规则之后、手写附加校验之前；`PresenceAfterAdditionalValidation` 可将该阶段和附加校验移到存在性规则前。作者化的两个入口分别接收展开后的运行时数值常量和编码前的文本字面值，只执行对应规则。字符串表 ID 保留在数值投影中，不能用作文本输入；文本投影不包含黑板值、表达式或模板绑定。完整加载仍检查实际参数类型和内容；本地 Reader 的 `ArgumentAliases` 不依赖 `AdditionalValidation`。

开启 `AdditionalValidation` 时，partial Schema 必须恰好实现一种入口：跨字段使用 `bool TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)`；需要在一次扫描中保留输入诊断顺序时，使用 `bool TryValidateAdditionalArgument(in KeyValuePair<string, ActionArgValue> pair, out string error)`。逐实参入口只处理本字段的领域约束；生成的完整加载校验对当前实参先查声明规则、再调用该入口，首个失败即返回。它不接入作者化，也不改变字段解析。`PresenceAfterAdditionalValidation` 仍决定整个值校验阶段相对存在性的位置。签名缺失或同时提供两个有效入口由 Schema 生成器在动作声明上报错，避免为同一动作生成两次领域校验。

引用本身不是创建、移除或实际执行的证明。`DeclaredTraceKind` 用于解释字段潜在执行分类（不要求关联 ID 已知），`EnumerateTraceCandidates` 用于较严格的静态追踪候选（关联 ID、选择字段必须可确定）。生成目录同时提供动作显示名称和潜在追踪分类；新增动作复用已有语义时不再维护编辑器动作字段表。编辑器自己的对象表归属、回调关系和专门的机制说明仍由相应领域消费者定义。

## 2. 构建与测试

在**本包根目录**执行；先创建日志目录，并将 `<运行目录>` 替换为已存在的绝对路径。仓库内维护时必须使用 `local/Logs/` 下的运行目录。

```powershell
dotnet build 'DotNet~/AbilityKit.Demo.Moba.CodeGen/AbilityKit.Demo.Moba.CodeGen.csproj' -c Release --verbosity minimal *> '<运行目录>/build.log'

dotnet msbuild 'DotNet~/AbilityKit.Demo.Moba.CodeGen/AbilityKit.Demo.Moba.CodeGen.csproj' -t:VerifyMobaUnityAnalyzer -p:Configuration=Release *> '<运行目录>/verify.log'
if ($LASTEXITCODE -ne 0) { throw 'CodeGen build failed; see build.log' }
dotnet test 'DotNet~/AbilityKit.Demo.Moba.CodeGen.Tests/AbilityKit.Demo.Moba.CodeGen.Tests.csproj' -c Release --logger 'trx;LogFileName=codegen.trx' --results-directory '<运行目录>/test-results' *> '<运行目录>/test.log'
if ($LASTEXITCODE -ne 0) { throw 'CodeGen tests failed; see test.log' }
```

上述是替换路径后的命令模板。测试需 .NET 10 SDK，构建所需 NuGet 版本由工程声明控制。正常的 Release 构建（包括测试或运行时的项目引用构建）会将生成器 DLL 复制到包根并核对 SHA256。仅排查源码时用 `-c Debug`，不会写入包根；设计时构建和跳过编译器执行的构建也不发布。

`VerifyMobaUnityAnalyzer` 只比较本地 Release 输出和包根 DLL，不执行构建或复制。检查现有交付物时先单独运行它；任一文件缺失或内容不一致都会失败。确认工作区归属后可重新构建 Release 更新包根。哈希相同只说明两份文件一致，不能证明本地输出已包含最新源码。

构建成功、Unity 已导入 DLL、消费程序集确实生成预期代码，是三项分别验证的事实。Unity 的 [DLL importer](../AbilityKit.Demo.Moba.CodeGen.dll.meta) 带 `RoslynAnalyzer` 标签，普通平台插件导入被关闭；应保留 `.meta` 及 GUID，不把该 DLL 作为普通游戏运行时程序集加载。消费者使用其他 MSBuild 项目时，必须由其工程正确登记 Analyzer；本包本身不自动改写外部工程。

## 3. 源码与职责

| 使用目标 | 本包入口 | 约束 |
| --- | --- | --- |
| 配置表静态注册与工厂 | [MobaConfigTableManifestGenerator](../DotNet~/AbilityKit.Demo.Moba.CodeGen/Generators/MobaConfigTableManifestGenerator.cs)、[契约](../DotNet~/AbilityKit.Demo.Moba.CodeGen/Contracts/MobaConfigTableContract.cs) | 路径/组非空、DTO/MO 可访问且具体、公开整数键与 DTO 构造函数；按 Order、路径、DTO 名排序并处理重复项 |
| Action、Payload、事件与工厂清单 | [Generators](../DotNet~/AbilityKit.Demo.Moba.CodeGen/Generators)、[Contracts](../DotNet~/AbilityKit.Demo.Moba.CodeGen/Contracts) | 使用对应接口、特性、常量键和构造规则，不能套用配置表的规则替代各域契约 |
| World 与服务注册、回滚 | [MobaWorldManifestGenerator](../DotNet~/AbilityKit.Demo.Moba.CodeGen/Generators/MobaWorldManifestGenerator.cs)、[MobaRegistrationManifestGenerator](../DotNet~/AbilityKit.Demo.Moba.CodeGen/Generators/MobaRegistrationManifestGenerator.cs) | 按项目命名空间、标记与壳发现，运行时生命周期和恢复责任仍归消费者 |
| 编译诊断 | [Analyzers](../DotNet~/AbilityKit.Demo.Moba.CodeGen/Analyzers) | 包含配对声明诊断、Entitas 组件字段与 portable source 约束；以当前 SupportedDiagnostics 与编译位置定位 |
| 回归与预期生成输出 | [契约测试](../DotNet~/AbilityKit.Demo.Moba.CodeGen.Tests) | 包含 Roslyn 内存编译样例；局部测试通过不等于所有生成域均有覆盖 |

配置工厂生成对 `ConfigTableFactory` 的强类型调用及 `new MO(dto)`，ChangedIdCollector 只收集输入 DTO 的键。字段转换归 `MO(DTO)` 或消费项目显式逻辑，生成器不推断伤害规则，也不负责行级差异、缓存刷新或跨表业务引用有效性。

多数成对组件共享声明验证，Analyzer 负责形态/冲突诊断；部分 Generator 自身还报告空清单和生成约束。扩展时按对应现有实现与测试维护所有权，不能以旧文档“诊断只在 Analyzer”的绝对表述删掉当前完整性检查。

### 3.1 生成结果与实际消费者

以下是源码调用入口，不代表 Unity 已加载当前 DLL 或所有注册均通过了完整性测试。表中 Generator 名省略 `Moba` 和 `Generator`。

| 生成域 | 声明 → 派生结果 | 消费入口 |
| --- | --- | --- |
| ConfigTableManifest | 配置表声明 → 表工厂、组与变更键 | `MobaConfigRegistry.Tables`、`MobaConfigGroups` |
| PlanActionManifest | 动作模块 → 描述列表 | `PlanActionModuleRegistry` |
| PlanActionSchema | 参数、选项和规则 → 读取、校验、作者化与追踪目录 | 动作参数读取器与各目录的查询入口；具体生成条件见第 1 节 |
| PayloadFieldIds | 载荷字段 → 访问器及目录 | `WorldModulesStage`、`SkillPipelineContextPayloadAccessor`、`MobaTriggerEventCatalog` |
| EventMappingManifest | 事件特性 → 精确与前缀注册、固定前缀事件确认、全局通道与载荷投影 | `MobaEventSubscriptionRegistry`、`MobaTriggerEventCatalog`、`MobaTriggerAuthoringExtension` |
| TargetQueryFactoryManifest | 目标查询策略 → 工厂 | `MobaTargetQueryFactoryRegistry.CreateDefault` |
| BootstrapStageManifest | 引导阶段 → 注册调用 | `MobaBootstrapStageInitializer` |
| SnapshotEmitterManifest | 快照发射器 → 类型与优先级 | `MobaSnapshotEmitterRegistry` |
| BattleRouteManifest | 路由、输入特性 → 两类注册 | `MobaBattleRouteRegistry`、`MobaInputCommandHandlerRegistry` |
| WorldManifest | 服务、系统特性 → DI 注册及系统安装 | `MobaServicesAutoModule`、`MobaWorldBootstrapModule` |
| RegistrationManifest | 原型工厂、自动解析的回滚 Provider → 注册调用 | `MobaActorArchetypeAssembler.RegisterDefaults`、`MobaRollbackRegistryBuilder` |

**配置表和载荷目录不接受残缺结果。** 配置表注册、分组、DTO/MO 工厂与变更键均来自同一组程序集声明。缺少声明检查 `AKSG1003`，非法或冲突声明分别检查 `AKSG1001`、`AKSG1002`。仅在生成方法未接入且允许开发期回退时才反射扫描；残缺清单不会通过反射补齐。没有工厂的旧 `ConfigTableDefinition` 仍保留原有兼容路径。

载荷访问器和目录共用字段声明及目录的 `FieldId` / `LegacyFieldId`，不另维护 ID 表。访问器声明仅在定义特性的程序集生成和检查。非法声明或同载荷多所有者检查 `AKSG2001`，冲突诊断附首个所有者位置；未加载 Analyzer 时，目录初始化也会拒绝残缺结果，注册和作者化查询不会消费不同的子集。

**世界装配直接消费生成方法。** `MobaServicesAutoModule` 先按实现和生命周期注册具体类型，再按各别名自己的 `WorldServiceProfile` 注册；同一契约的默认别名先于候选别名，`TryRegister` 保留宿主已有绑定。`MobaWorldBootstrapModule` 合并外部系统后仍在安装前校验顺序。服务、系统和回滚解析的分部方法都必须有实现；生成器未加载时检查包根 DLL 和编译错误。`AKSG7001`–`AKSG7005` 定位空服务声明、类型、生命周期、绑定和系统顺序问题。

**回滚注册不生成仅供判空的描述表。** 未标注的条件装配由运行时按实际分支检查，不能把互斥分支的键误判为冲突。显式声明的 `MobaRollbackProvider` 的正键及唯一性由 `AKSG7101`、`AKSG7102` 检查。仅 `autoResolve: true` 生成按键排序的具体类型解析，未绑定时跳过，实例键与声明不一致时拒绝注册。触发执行服务只走生成解析；按 `IWorldRandom` 绑定的随机数、依赖世界上下文的组合构造和战斗必需键检查仍由 `MobaRollbackRegistryBuilder` 负责，不由生成器决定恢复资格。

**事件、目标查询与启动阶段清单必须完整。** 只有声明清单分部类的程序集生成注册。非法声明或重复键由各自的 Analyzer 定位；即使未加载 Analyzer，生成方法也会在首个注册前拒绝残缺清单。空事件表、空启动阶段表分别检查 `AKSG3003`、`AKSG6003`；查询工厂缺少 Source、Filter、Order 或 Select 类别时，`AKSG4003` 列出缺项。

`MobaTriggerEvent` 前缀声明可选填 `KnownEvents`，列出该前缀下已有固定生产者的事件全名。每项必须带有此前缀及后缀，同一声明内不可重复；无效声明报 `AKSG3001`。生成的名称确认仅供作者化使用，不将这些名称加入精确注册，也不确认前缀下的任意后缀、动态实例或外部程序集声明。

需要固定发布绑定时，直接在领域 `static partial class` 上声明前缀映射及 `MobaTriggerPrefixMember`，无需再将同一名称加入 `KnownEvents` 或手写 Bound 字段，例如：

```csharp
[MobaTriggerEvent("gameplay.", typeof(GameplayLifecycleEventArgs), isPrefix: true)]
[MobaTriggerPrefixMember(GameplayTriggerEvents.Started, nameof(GameplayTriggerEvents.Started))]
public static partial class GameplayTriggerEvents
{
    public const string Started = "gameplay.started";
}
```

固定成员继承同宿主最长匹配前缀的载荷，生成名称确认及 `GameplayTriggerEvents.Bound.Started`，订阅目录仍只有原前缀映射。精确绑定和前缀成员共用字段生成及 `AKSG3004/3005/3006` 使用诊断。存在无所属前缀、空后缀、非法宿主或字段名、重复名称（含已有 `KnownEvents` / `KnownGlobalObjectEvents`）或跨映射字段冲突时，由 `AKSG3001` 拒绝；精确映射或其他宿主更具体的前缀遮蔽成员时同样拒绝，以避免生成错误载荷。冲突附另一声明位置，生成器拒绝不完整清单。仅清单所在源程序集生成，不影响外部动态注册。技能、区域、Gameplay 生命周期、表现、单位生命周期和召唤物共 29 个固定前缀绑定采用此流程；按根所有者派生的召唤物事件、无需绑定的固定通知与目录外通知保持原契约。

全局订阅默认使用 `ArgsType` 通道。仅当已有发布方提供 object 通道且全局规则使用该通道时，在精确声明或 `MobaTriggerPrefixMember` 中设置 `GlobalObjectChannel = true`。精确映射实际载荷与 `ArgsType` 不同时另填 `GlobalPayloadType`；前缀成员的实际载荷沿用所属前缀。Unit Spawn/Despawn 由成员声明同时生成强类型绑定、固定名称确认和既有 object 通道投影，真实生产者仍负责原有类型通道及按需 object 通道派发。未生成 Bound 的固定 object 通道事件才列入 `KnownGlobalObjectEvents`，无需重复列入 `KnownEvents`。重复的全局通道声明、非法前缀成员及不合法的载荷覆盖由 `AKSG3001` 拒绝，生成器也不会发布部分清单。注册、载荷校验及编辑器字段选项共用生成的通道投影；外部反射发现不扩展项目固定全局通道。生成器不改变精确优先、最长前缀次之的匹配，不产生新的发布操作，也不推断动态事件的 object 通道。

精确事件的生产者可把 `MobaTriggerEvent` 直接声明在领域的顶层非泛型 `static partial class` 上。事件身份由属性的第一个参数决定，`BindingMember` 只指定生成字段名，推荐写成 `nameof(既有事件常量)`；框架常量及嵌套类型常量也可直接使用，无需转发到宿主。例如 `DamagePipelineEvents.HealthCommitted` 和 `HealPipelineEvents.BeforeApply` 由同一声明同时提供映射、全局载荷投影及 `领域类型.Bound.成员名` 的 `static readonly MobaBoundTriggerEvent<T>` 字段；不再手写绑定或向中心目录复制映射。`BindingMember` 只用于清单所在的运行时源程序集，非精确映射、非法成员名、非 partial 宿主以及同一宿主内不同事件使用同一生成字段名，均由 `AKSG3001` 拒绝。生成器与 Analyzer 共用契约校验，生成字段仅随完整有效的映射清单输出并按宿主、成员名稳定排序；`Bound` 为生成的内部静态 partial 类，与已有手写成员的冲突由 C# 编译拒绝。伤害、治疗、投射物阶段、单位死亡与英雄击杀、小兵基地伤害、建筑和 Buff 固定事件已采用此流程。Buff 的 EffectId 派生绑定、目录外内部通知与阶段装配不强制新增生成绑定。发布方法及通道选择仍由真实生产者负责。

事件映射与全局通道契约在所有宿主中均要求生成清单，缺少生成方法或无效、残缺的清单直接失败，重新构建并导入 CodeGen。`AbilityKit.Moba.EnableDynamicEventMappingDiscovery` 仅在正式生成清单安装成功后扫描外部程序集；显式 `DiscoverAndRegister` 保留原有范围，作者化目录只读生成绑定。目标查询与启动阶段仍保留既有开发期回退，可分别用 `AbilityKit.Moba.DisableTargetQueryFactoryReflectionFallback`、`AbilityKit.Moba.DisableBootstrapStageReflectionFallback` 关闭；生产构建不回退。

目标查询注册表返回前会核对生成计数和实际映射数，并确认四类工厂齐全。开发回退仅扫描本程序集，按每条编码映射独立构造实例，接受生成代码可访问的 `public`、`internal` 或 `protected internal` 无参构造函数。非法标注、同类重码或缺类都会中止注册，不用反射补齐部分生成结果；不同类别可复用同一编码。

启动阶段按限定类型名的序号顺序注册，开发回退只发现本程序集显式标注的阶段，并遵守生成代码的类型和无参构造函数可访问性。模块和流程共用同一初始化入口；失败时撤销本批注册，后续调用可重试。注册期间不能冻结计划，阶段依赖、实际名称冲突和必需阶段仍由运行时冻结检查。

目标查询和启动阶段仅共用开发回退的实例构造检查，包括所有外层类型的可访问性。构造函数抛错时，异常消息标明清单类别和具体类型，`InnerException` 保留原始异常。两条链的开关、扫描范围和注册校验仍各自维护；这套构造规则不适用于仅接受公开构造函数的模块。

**快照发射器、战斗路由与输入处理器。** `MobaSnapshotEmitter` 按优先级、类型全名生成，允许不同类型共享优先级。`MobaBattleRoute` 按种类和操作码生成；每个 `MobaInputCommandHandler` 同时生成 RuntimeInput 路由及按操作码排序的处理器。直接路由和输入声明共用路由键，冲突或非法声明使两张清单一起拒绝注册。仅在 Runtime 源码清单所在程序集生成，不维护第二份内置名单。

声明问题看 Analyzer 的 `AKSG8001`、`AKSG9001`–`AKSG9006`；生成器仅对必需声明缺失报告 `AKSG8002`（快照）、`AKSG9007`（路由）、`AKSG9008`（输入）。即使关闭 Analyzer，残缺清单也会在注册前抛错；实际注册被拒绝则初始化失败，不交付部分结果。仅生成方法未接入时允许编辑器或开发构建回退，可用 `AbilityKit.Moba.DisableSnapshotEmitterReflectionFallback`、`AbilityKit.Moba.DisableBattleRouteReflectionFallback`、`AbilityKit.Moba.DisableInputCommandHandlerReflectionFallback` 关闭。外部程序集仍独立发现，不覆盖已生成的路由或输入键，也不计入内置数量。

**投射物发射器不生成清单。** `MobaProjectileEmitterRegistry.CreateDefault()` 和显式传入 Runtime 程序集的入口都直接注册 `Linear → RepeatProjectileLaunchSequence`（优先级 0、默认，每次新建）。旧 `AbilityKit.Moba.DisableProjectileEmitterReflectionFallback` 不再需要：内置入口不使用反射。传入其他程序集时仅扫描该程序集内带 `MobaProjectileEmitter` 的公开无参构造序列，不隐式合并内置项；要覆盖内置工厂，在默认表上调用 `RegisterFromAssembly`。高优先级胜出，同优先级冲突或不同类型同时声明默认时拒绝。外部特性检查见 [Analyzer](../DotNet~/AbilityKit.Demo.Moba.CodeGen/Analyzers/MobaProjectileEmitterAnalyzer.cs)。

**内置原型只有一份注册声明。** 在 `MobaActorArchetypeAssembler` 的静态工厂上标注 `MobaActorArchetype`，不再手写默认名单。生成器按 `MobaEntityKind` 数值排序，要求每个正值恰好对应一个工厂。缺失、未定义键、`Unknown` 或非法声明检查 `AKSG7101`，重复键检查 `AKSG7102`。`AddGenerated` 是必须实现的分部方法，生成器未运行或 DLL 过期时应检查编译错误并重建包根 DLL。`MobaActorArchetypeRegistry.Register` 仍允许调用方显式覆盖自己的注册，不依赖反射。

**显式装配只做声明检查。** [MobaExplicitRegistrationAnalyzer](../DotNet~/AbilityKit.Demo.Moba.CodeGen/Analyzers/MobaExplicitRegistrationAnalyzer.cs) 在定义特性的源码程序集检查初始化步骤的接口、ID 和顺序，伤害阶段的接口、ID、事件及扩展顺序区间，以及技能阶段标记重复。`AKSG7101` 修正声明或接口，`AKSG7102` 根据两个位置消除同域冲突。仅引用 Runtime 的程序集不在此检查范围内。

实际顺序和实例由 `MobaActorInitializerProvider`、`MobaDamageStageRegistry` 装配，阶段分发由 `TableDrivenMobaSkillPipelineLibrary.BuildPhaseDefinition` 的 `switch` 决定。标记不会自动加入执行链，Analyzer 不证明实例属性与声明一致，也不证明分支覆盖。旧公开描述类型仅为兼容保留，不再生成这三份内部清单。

### 固定触发事件调用点

MOBA 逻辑运行时（Unity `AbilityKit.Demo.Moba.Runtime` 和 .NET `AbilityKit.Demo.Moba.Core`）的固定事件由领域 `Bound` 声明绑定载荷和事件名，发布与订阅共用其类型化入口和 `Key`；是否同时派发 `object` 仍由生产者契约决定。`health.change.committed`、表现 `Play` / `Stop` 使用普通 C# 绑定，不生成新清单。

技能和服务模板的旧字符串发布重载已移除；固定事件改用领域类型化绑定，不保留字符串兼容转发。`AKSG3004` 为编译错误：对 `MobaTriggerEventCatalog` 通过精确注册或 `KnownEvents` 确认的固定事件，业务代码不得用编译期常量调用 `GetEventEid`、`StableStringId.Get("event:…")` 或配置事件派发入口 `MobaGameplayService.PublishGameplayEvent`。固定名称构造 `MobaBoundTriggerEvent<T>`（包括目标类型推断的 `new`）只允许直接初始化同类型的 `static readonly` 字段，业务代码应复用既有绑定；动态名称不受该构造限制。字面量、`const` 和常量拼接同样受限。

`AKSG3005` 校验上述固定字段绑定的 `T` 与事件目录的订阅载荷类型一致，遵循运行时的精确匹配优先、最长前缀优先；`AKSG3006` 拒绝同一固定事件重复构造正确类型的静态绑定，并指向另一声明。两者均为编译错误，直接复用绑定值不构成重复声明。先修正错误的载荷声明，再核对重复绑定；不对有歧义的目录映射重复报绑定诊断。

`AKSG3007` 为编译错误：MOBA 逻辑运行时及其 .NET 镜像中，普通 `IEventBus` / `EventBus` 的两参数 `Publish` 不应直接传入 `MobaBoundTriggerEvent<T>` 的 `Key` 或 `ObjectKey`，也不应通过仅引用一次的局部 Key 绕过绑定派发。生产者应调用绑定上的 `PublishTyped`、`PublishTypedThenObjectIfSubscribed`（支持明确提供不同的 object 载荷）或既有先检查订阅并跳过空类型载荷的 `PublishNonNullTypedThenObjectIfInitiallySubscribed`。绑定内部实现、订阅和订阅查询、带显式执行控制的发布、其他事件 Key 均不受此规则限制。检查依据实际类型与成员符号，不追踪跨方法、可变别名或多次使用的局部 Key。生成清单描述订阅通道，不自动选择发布语义；不要根据事件目录擅自改变现有生产者的通道或时序。

这些使用规则复用本程序集所有事件映射声明及绑定构造调用；由 `BindingMember` 或 `MobaTriggerPrefixMember` 生成的事件均纳入固定名称检查，手写同类型绑定由 `AKSG3006` 拒绝。检查仅覆盖两个逻辑运行时程序集的源码，未确认的前缀成员、未进入目录的内部事件、运行时配置值、其他总线和外部程序集不受新增校验限制。对局配置事件和按 Owner、EffectId 生成的事件仍由运行时边界处理；规则不做数据流推断，不要求所有目录事件具有静态绑定，也不推断 `object` 通道的实际载荷。生成与诊断共用映射解析，回归覆盖生成确定性、产物编译、拒绝不完整映射、实际订阅和载荷一致性；`moba-codegen`、真实运行时目录测试和 Unity 宿主共同验收。

### Entitas 组件字段检查

`AKSG9201` 和 `AKSG9202` 按 `Entitas.IComponent` 接口符号启用，不按宿主程序集名称或 `IComponent` 短名启用。直接和间接实现均检查，生成代码不报告。`AKSG9201` 检查未标记的非平值公共实例字段，`AKSG9202` 检查非公共字段。

对引用程序集中的普通结构体，`AKSG9201` 递归检查元数据中的实例字段，不按项目类型名放行。至少要有一个公共实例字段，且不能有可见的非公共实例字段。数值、布尔、字符、字符串、枚举及其平值组合可以通过；数组递归检查元素。外部类、接口、空结构体或超过递归深度限制的字段仍会告警。通过检查只说明字段形状符合规则，不代表生成器已经支持该类型的读写。

`AKSG9203` 是 MOBA 组件赋值告警。它仅检查 `com.abilitykit.demo.moba.runtime/Runtime/Domain/Components/` 下的顶层非泛型 `*Component` 类。MOBA 使用 `roslyn` 扫描器；Analyzer 按字段所在声明直接列出的 `Entitas.IComponent` 接口符号判断，不要求接口排在首位或与类名同一行，支持限定名。不从其他分部声明借用接口，也不把间接实现当作扫描命中。未触发告警不代表生成工具已收录组件。

生成的组件写入代码需要可写的公共实例字段，即使关闭序列化也不能使用 `static`、`const` 或 `readonly`。共享常量应移到组件外。非公共字段优先报告 `AKSG9202`，同一字段不叠加告警。其他项目不套用这条生成约束。

仓库内测试将 `tools/entitas-codegen.moba.json` 嵌入测试程序集，核对扫描器选择、扫描根和相邻目录。切换扫描器或变更扫描根时须同步核对声明条件及测试。独立包不依赖仓库工具；Analyzer 不在编译时读取该 JSON。

嵌套数据类型、交错数组和多维数组的生成支持由 Entitas 工具按扫描器和序列化配置校验，不作为通用平值告警。组件、字段或字段类型上的 `EntitasBlob` 仍按特性短名识别，允许其他项目自带同名特性。它只豁免 `AKSG9201`，不改变序列化覆盖范围，也不自动选择回滚提供者。

## 4. 失败定位与兼容

| 现象 | 核查顺序 |
| --- | --- |
| 改了生成器源码却无变化 | 是否重建并复制 DLL、保留 importer 标签、让消费程序集重新编译 |
| 编译器未产生 manifest | DLL 是否生效、完整元数据名是否吻合、壳是否属于源码、声明是否被过滤；检查编译诊断 |
| 源码可以编译但运行时空清单 | 核对实际消费程序集及其编译配置、生成输出和 fallback 开关，不把反射兼容当生成成功证据 |
| 新声明触发诊断 | 对照配对 Contract、可访问性、非泛型/构造要求和重复键；先修输入，不手改派生源码 |
| DLL 被锁定或拷贝失败 | 构建未完成交付，不用旧 DLL 冒充新构建；保留日志并协调实际持有该文件的宿主 |

Runtime 壳与具体 registry 决定 fallback 的开放范围，本包不承诺“任何外部类型都自动注册”。例如仓库 MOBA 配置壳仅在生成计数为零时考虑反射路径，并受开关及 `!UNITY_EDITOR && !DEVELOPMENT_BUILD` 编译条件禁止；包外项目应明确自己的消费合同。

## 5. 验证范围

2026-11-25 对本包 C# 源码相同的隔离副本执行 `dotnet test`，19 项通过；包括生成排序、空清单、重复回滚键、引用程序集不重新生成、Schema/Payload 与组件/可移植性诊断等具体用例。原包根 DLL 未被重建或替换，也未验证其与当前源码逐项对应。测试通过只记局部 E3。

仓库 `moba-codegen` gate 还涵盖框架分析器构建、所有权与配置语义测试；本批只执行了所有权单步及上述隔离测试，未执行完整 gate。Unity 编译、正式内容发布、跨平台与 CI 持续阻断均不在本次结果内。仓库 gate 命令和跨包链接保留在仓库设计，不作为独立包的本地相对依赖。
