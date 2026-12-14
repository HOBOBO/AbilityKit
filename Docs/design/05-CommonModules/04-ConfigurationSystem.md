# 5.4 配置系统

> 文档类型：Canonical 设计
> 事实基线：2026-11-29 按源码复核第 7、11 节的行为配置、动作装配与扩展接线；第 6.4、8、9 节沿用 2026-11-28 核校，第 10 节沿用 2026-11-27 核校。生产输入/发布与项目事件交接沿用 2026-11-25 基线；未复核的业务逐字段规则保持既有基线。
> 核校状态：部分核校，范围见第 12 节。包的独立 API 与可运行示例见 [ConfigDatabase 使用指南](../../../Unity/Packages/com.abilitykit.ability/Documentation~/ConfigDatabase.md)；生产操作见 [MOBA Luban 管线](../../../LubanConfig/Moba/README.md)。

> 基于真实源码说明 AbilityKit 的配置体系：通用 `AbilityKit.Ability.Config` 配置数据库，以及 MOBA 示例围绕它扩展的表目录、生成清单、Luban/JSON/字节加载、业务校验和多端接入。两者处于不同所有权层级，不能合并声明为框架默认应用套件。

---

## 目录

1. [系统定位](#1-系统定位)
2. [源码入口](#2-源码入口)
3. [总体架构](#3-总体架构)
4. [通用配置数据库](#4-通用配置数据库)
5. [MOBA 配置门面](#5-moba-配置门面)
6. [Luban 与多源加载](#6-luban-与多源加载)
7. [TriggerPlan 与 ActionSchema](#7-triggerplan-与-actionschema)
8. [配置验证与启动阻断](#8-配置验证与启动阻断)
9. [多端接入流程](#9-多端接入流程)
10. [热重载与版本模型](#10-热重载与版本模型)
11. [扩展指南](#11-扩展指南)
12. [验证证据与已知限制](#12-验证证据与已知限制)
13. [关联文档](#13-关联文档)

---

## 1. 系统定位

AbilityKit 的配置系统不是一个单一的 `JsonConfigLoader`，而是一组分层能力：

| 层级 | 主要职责 | 代表类型 |
|------|----------|----------|
| 通用配置内核 | 定义配置表元数据、加载源、反序列化、DTO/运行时表构建、版本提交与热重载事件 | `ConfigDatabase`、`ConfigTableDefinition`、`IConfigSource`、`IConfigGroup` |
| 业务配置门面 | 为 MOBA Demo 暴露强类型查询方法，并屏蔽 DTO/MO/多源加载细节 | `MobaConfigDatabase`、`MobaConfigRegistry`、`MobaConfigLoadPipeline` |
| 数据导入适配 | 支持 JSON 文本、字节、混合源、Luban 配置组、DTO Provider 与 Resources 文本加载 | `LubanConfigGroup`、`LubanConfigGroupLoader`、`LubanConfigGroupDeserializer` |
| 行为配置 | 将配置中的触发计划、条件、动作与调度转换为运行时可执行计划 | `TriggerPlanConfig`、`ConfigToExecutableConverter`、`TriggerPlanJsonDatabase` |
| Action 参数 Schema | 将配置中的具名参数转换为强类型 Action 参数，并用于启动校验 | `IActionSchema<TActionArgs, TCtx>`、`ActionSchemaRegistry`、`NamedArgsPlanActionModuleBase` |
| 自动注册与代码生成 | MOBA 编译期生成配置表、PlanAction 等项目清单；Triggering 仍保留 `AutoPlanAction` 运行时 fallback | `MobaGeneratedConfigTableManifest`、`MobaPlanActionManifestGenerator`、`AutoPlanAction` |
| 运行时验证 | 在战斗启动前检查配置引用、触发计划、Action Schema、数值引用与事件绑定 | `MobaBattleConfigReferenceValidator`、`MobaTriggerPlanIntegrityValidator` |

系统目标可以概括为：

- **策划数据与代码解耦**：角色、技能、Buff、投射物、召唤物、表现模板、Gameplay 等均从配置表进入运行时。
- **DTO 与运行时 MO 分离**：加载阶段保留 DTO 表，同时构造运行时 MO 表，避免业务代码直接依赖导表结构。
- **多平台加载统一**：Unity Resources、Console 文件系统、ET 逻辑层和测试环境都通过相同配置数据库抽象接入。
- **配置驱动行为**：TriggerPlan 将事件、条件、动作、调度和 Cue 配成数据，ActionSchema 保证动作参数可解析、可校验。
- **可热重载与可观测**：配置库维护 `Version`，重载结果通过 `ConfigReloadBus` 发布，并携带全量/增量与变更 ID 信息。

### 1.1 责任边界

| 层级 | 应负责 | 不应由该层统一规定 |
|------|--------|--------------------|
| Ability Config 框架 | 表定义、加载源、DTO/Entry 候选构建、批次验证、原子提交、版本和重载结果 | 游戏有哪些表、资源路径、Luban schema、业务外键和数值规则 |
| Host / 平台接入 | 文件、Resources、字节或远端源适配，启动顺序和热重载触发 | 改写表语义或绕过提交前验证 |
| 项目应用层 | 表目录、DTO/MO、生成 factory、强类型查询、跨表校验、失败阻断和发布策略 | 要求其他游戏复用 MOBA 表结构或目录 |
| Triggering / ActionSchema | 相邻的行为配置解析与执行契约 | 充当所有运行时数据的统一配置数据库 |
| MOBA 示例 | 提供接入程度高的参考闭环 | 成为框架层开包即用的 Battle Application Runtime |

配置内核的稳定价值是“如何加载、构建和提交”，不是“游戏应该配置什么”。项目专用清单保持在 Demo 包内，既提供可参考的完整接入，又避免把高度多变的战斗应用层冻结成公共 API。

---

## 2. 源码入口

### 2.1 通用配置内核

| 文件 | 说明 |
|------|------|
| [ConfigDatabase.cs](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Database/ConfigDatabase.cs) | 查询与增量重载；具体类型的扩展能力不全在 IConfigDatabase 上。 |
| [ConfigDatabase.FullReload.cs](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Database/ConfigDatabase.FullReload.cs)、[ConfigLoadInputs.cs](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Database/ConfigLoadInputs.cs) | 六类全量输入、PreparedFullReload、输入优先级与 CommitFullReload。 |
| [ConfigTableMaterializer.cs](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Database/ConfigTableMaterializer.cs)、[PreparedIncrementalTableUpdate.cs](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Database/PreparedIncrementalTableUpdate.cs) | 构表与反射 fallback、增量替换预检及提交。 |
| [IConfigDatabase.cs](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Core/IConfigDatabase.cs) | 通用结果与实际数据库总线：Config.ConfigReloadBus.OnPublished。 |
| [IConfigTableRegistry.cs](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Core/IConfigTableRegistry.cs) | 配置表元数据 `ConfigTableDefinition` 和注册器接口。 |
| [IConfigSource.cs](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Core/IConfigSource.cs) | 抽象文本/字节配置源。 |
| [IConfigGroup.cs](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Core/IConfigGroup.cs) | 抽象配置组、配置组加载器和配置组反序列化器。 |
| [IntKeyConfigTable.cs](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Database/IntKeyConfigTable.cs) | 以 int ID 为主键的运行时配置表。 |

### 2.2 MOBA 配置体系

| 文件 | 说明 |
|------|------|
| [MobaConfigDatabase.cs](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Infrastructure/Config/Core/MobaConfigDatabase.cs) | MOBA 配置门面，包装通用 `ConfigDatabase`，提供 `GetSkill`、`TryGetBuff` 等强类型访问。 |
| [MobaConfigRegistry.cs](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Infrastructure/Config/BattleDemo/MobaConfigRegistry.cs) | 声明 MOBA 所有运行时表：角色、属性、技能、Buff、投射物、AOE、召唤、表现、Gameplay 等。 |
| [MobaConfigLoadPipeline.cs](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Infrastructure/Config/Core/MobaConfigLoadPipeline.cs) | 将 Source、DTO Provider、Resources 三类加载入口统一成可注入 Pipeline。 |
| [IMobaConfigLoadProfile.cs](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Infrastructure/Config/Core/IMobaConfigLoadProfile.cs) | 定义 Resources、Source、DTO Provider 三种加载 Profile。 |
| [MobaLubanConfigGroups.cs](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Infrastructure/Config/Core/MobaLubanConfigGroups.cs) | 当前生产分组、JSON/bytes 适配与 LubanGroupsMobaConfigLoadProfile；skill_flows 仍由 Pipeline 提供。 |
| [LubanConfigGroup.cs](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Infrastructure/Config/Core/LubanConfigGroup.cs) | 将 Luban 导出的配置组织为 `IConfigGroup`。 |
| [LubanConfigGroupLoader.cs](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Infrastructure/Config/Core/LubanConfigGroupLoader.cs) | 通过 `ITextAssetLoader` 尝试多种路径格式加载 Luban JSON。 |
| [LubanConfigGroupDeserializer.cs](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Infrastructure/Config/Core/LubanConfigGroupDeserializer.cs) | 将 Luban JSON 映射成 MOBA DTO，处理 `Code` 到 `Id` 等字段差异。 |

### 2.3 TriggerPlan、Schema 与生成器

| 文件 | 说明 |
|------|------|
| [TriggerPlanConfig.cs](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Config/Plans/TriggerPlanConfig.cs) | 静态触发计划配置：事件、阶段、优先级、条件、动作、调度、Cue、Scope。 |
| [ConfigToExecutableConverter.cs](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Executables/Conversion/ConfigToExecutableConverter.cs) | 将正式 `ExecutableConfig` 转换成运行时可执行节点。 |
| [ActionArgs.cs](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Model/ActionArgs.cs) | 定义 Action 具名参数、Action Schema 与 PlanAction 模块接口。 |
| [ActionSchemaRegistry.cs](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Execution/ActionSchemaRegistry.cs) | 全局 Action Schema 注册表，供配置解析与完整性校验使用。 |
| [NamedArgsPlanActionModuleBase.cs](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Execution/NamedArgsPlanActionModuleBase.cs) | 具名参数 Action 模块基类，注册 Action 委托和 Schema。 |
| [AutoPlanAction.cs](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Attributes/AutoPlanAction.cs) | 自动 PlanAction 基类，支持运行时注册和 Source Generator 注册。 |
| [MobaPlanActionManifestGenerator.cs](../../../Unity/Packages/com.abilitykit.demo.moba.codegen/DotNet~/AbilityKit.Demo.Moba.CodeGen/Generators/MobaPlanActionManifestGenerator.cs) | MOBA 专用 Roslyn 生成器，生成项目 PlanAction 模块清单；不是 Triggering 框架的通用自动注册器。 |
| [MobaConfigTableManifestGenerator.cs](../../../Unity/Packages/com.abilitykit.demo.moba.codegen/DotNet~/AbilityKit.Demo.Moba.CodeGen/Generators/MobaConfigTableManifestGenerator.cs) | 为 MOBA 表生成强类型 factory 与 changed-ID collector。 |

### 2.4 验证与多端接入

| 文件 | 说明 |
|------|------|
| [MobaBattleConfigReferenceValidator.cs](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Validation/MobaBattleConfigReferenceValidator.cs) | 校验战斗配置跨表引用、数值合法性、触发器引用、技能流结构等。 |
| [MobaTriggerPlanIntegrityValidator.cs](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Validation/MobaTriggerPlanIntegrityValidator.cs) | 校验 TriggerPlan 数据库、事件订阅、Action Schema、Action 参数和数值引用。 |
| [ConsoleConfigModule.cs](../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/ConsoleConfigModule.cs) | Console 端 DI 注册配置加载器、MOBA 配置库、Luban 配置组和 TriggerPlan JSON 数据库。 |
| [PlayerSpawnBuilder.cs](../../../src/AbilityKit.Demo.ET.Logic/Model/Driver/Player/PlayerSpawnBuilder.cs) | ET 逻辑层通过 `MobaConfigDatabase` 构造玩家出生数据。 |
| [export_moba_configs.ps1](../../../LubanConfig/Moba/export_moba_configs.ps1) | 转发到生产导出管线，发布 JSON、二进制与 runtime `LubanBinaryGen`。 |

---

## 3. 总体架构

```mermaid
flowchart TB
    Author["策划/工具产物"] --> Json["JSON 配置"]
    Author --> Luban["Luban JSON/Bytes"]
    Json --> Source["IConfigSource / TextAssetLoader"]
    Luban --> Group["IConfigGroup"]
    Source --> DB["ConfigDatabase"]
    Group --> DB
    DTOProvider["IMobaConfigDtoProvider"] --> MobaDB["MobaConfigDatabase"]
    DB --> DtoTables["DTO Tables"]
    DB --> MoTables["MO Runtime Tables"]
    MobaDB --> DB
    Registry["MobaConfigRegistry"] --> DB
    MoTables --> Gameplay["Skill/Buff/Projectile/Summon/Gameplay Services"]
    TriggerJson["TriggerPlan JSON"] --> TriggerDB["TriggerPlanJsonDatabase"]
    TriggerDB --> TriggerRuntime["TriggerRunner / PlannedTrigger"]
    Schema["ActionSchemaRegistry"] --> TriggerRuntime
    Validators["Runtime Validators"] --> MobaDB
    Validators --> TriggerDB
```

这个结构体现了两个核心设计：

1. **数据加载和业务查询分离**：通用 `ConfigDatabase` 只知道 DTO 类型、Entry 类型、文件路径和反序列化器；MOBA 业务通过 `MobaConfigDatabase` 提供语义化访问。
2. **配置数据和行为执行分离**：TriggerPlan JSON 只描述事件、条件、动作和调度；运行时依赖 `ActionRegistry` 与 `ActionSchemaRegistry` 将它们解析为可执行行为。

---

## 4. 通用配置数据库

### 4.1 表元数据

`ConfigTableDefinition` 是配置表的最小元数据单元：

| 字段 | 含义 |
|------|------|
| `FilePath` | 配置文件路径，不含扩展名。 |
| `FileWithoutExt` | `FilePath` 的别名，便于增量重载匹配。 |
| `DtoType` | 导入层 DTO 类型。 |
| `EntryType` | 运行时使用的 MO/Entry 类型。 |
| `GroupName` | 可选配置组名。 |
| `DtoTableFactory` | 可选的强类型 DTO 表工厂；与 Entry factory 必须成对提供。 |
| `EntryTableFactory` | 可选的强类型运行时表工厂，避免默认反射构表。 |
| `ChangedIdCollector` | 可选的增量变更主键收集器。 |

`IConfigTableRegistry` 提供 `Tables`、`GetTable(filePath)`、`TryGetTable(filePath, out definition)`，让配置数据库不依赖具体业务表集合。

### 4.2 加载源抽象

通用配置源有两类：

- `IConfigSource`：同时支持 `TryGetText(path, out text)` 与 `TryGetBytes(path, out bytes)`。
- `IConfigGroup`：把一组表绑定到一个 `IConfigGroupLoader` 和一个 `IConfigGroupDeserializer`，适合 Luban 或不同来源混合加载。

```mermaid
flowchart LR
    A["IConfigSource"] --> B["TryGetBytes"]
    A --> C["TryGetText"]
    B --> D["IConfigDeserializer.DeserializeBytes"]
    C --> E["IConfigDeserializer.DeserializeText"]
    D --> F["DTO Array"]
    E --> F
    F --> G["IntKeyConfigTable<Entry>"]
```

### 4.3 构表与提交

`ConfigDatabase` 的完整重载遵循“先构建下一版本、再一次性提交”的模式：

```mermaid
sequenceDiagram
    participant Caller as 调用方
    participant DB as ConfigDatabase
    participant Registry as IConfigTableRegistry
    participant Source as IConfigSource
    participant Deser as IConfigDeserializer
    participant Bus as ConfigReloadBus

    Caller->>DB: Reload(source, basePath, strict)
    DB->>Registry: Tables
    loop 每张 ConfigTableDefinition
        DB->>Source: TryGetBytes / TryGetText
        DB->>Deser: DeserializeBytes / DeserializeText
        Deser-->>DB: DTO[]
        DB->>DB: CreateDtoTableFromDtos
        DB->>DB: CreateAndPopulateTable
    end
    DB->>DB: CommitFullReload(prepared)
    DB->>Bus: Publish(ConfigReloadResult.Success)
    DB-->>Caller: ConfigReloadResult
```

构表时，数据库会：

1. 根据 `DtoType` 反序列化出 DTO 数组。
2. 使用 `DtoTableFactory` 构建强类型 DTO 表；未提供 factory 时才由 `CreateDtoTableFromDtos` 走反射兼容路径。
3. 使用 `EntryTableFactory` 构建运行时 Entry/MO 表；未提供 factory 时才反射调用 `new EntryType(dto)`。
4. 读取 DTO 的 `Id` 字段或属性作为主键；若没有 `Id`，则 fallback 到 Luban 常用的 `Code`。
5. 写入 `IntKeyConfigTable<TEntry>`。
6. 提交后递增 `Version` 并发布 `ConfigReloadResult`。

`Reload` 的正常失败路径采用提交前构表策略：数据库在循环中通过 `PreparedFullReload.Add` 填充候选 EntryTables 与 DtoTables，只有所有注册表都加载、反序列化和构表成功后才调用 `CommitFullReload(prepared)`。strict 模式下任一表缺失会发布 `ConfigReloadResult.Fail` 并返回，此时旧 `_tables`、旧 `_dtoTables` 和旧 `Version` 都保持不变；非 strict 模式下缺失表会以空 DTO 数组补齐。

这里的“失败结果”不能扩大成“不抛异常”。表 factory、MO 构造函数、`Add` 和其他未被当前分支捕获的异常可以在提交前直接向调用方传播，并且不会统一转换为 `ConfigReloadResult.Fail`，也不会统一发布失败事件。候选表仍保护了旧库状态，但调用方必须同时处理返回结果和异常两条失败通道。

`ConfigLoadInputs.TryReadSource` 按完整路径 bytes、完整路径 text、原始表路径 text 尝试，解析异常可继续下一候选；strict 为 false 时最终不可读可建空表。Mixed 字典入口不同：选中的 bytes 解析失败就失败，不再回退文本。不能把非 strict 当作 schema 或业务宽松校验；默认 JsonNet 适配器还会对非数组根返回空数组、跳过转换失败的单行。详细输入/异常矩阵以包内使用指南为准。

### 4.4 支持的加载模式

| 模式 | 入口 | 特点 |
|------|------|------|
| Source 全量加载 | `Reload(IConfigSource source, string basePath, bool strict)` | 同时尝试 bytes 与 text，适合统一资源源。 |
| 文本字典加载 | `ReloadFromTexts(IReadOnlyDictionary<string, string> texts, string basePath)` | 测试、工具或内存构造配置。 |
| 字节字典加载 | `ReloadFromBytes(IReadOnlyDictionary<string, byte[]> bytesByKey, string basePath)` | 适合二进制导表产物。 |
| 混合加载 | `ReloadFromMixed(bytesByKey, textsByKey, bytesBasePath, textsBasePath, strict)` | 优先字节，缺失时回落文本。 |
| 配置组加载 | `ReloadFromGroups(IReadOnlyList<IConfigGroup> groups)` | 多组按顺序查找并用组级反序列化器解析。 |
| DTO 数组加载 | `ReloadFromDtoArrays(IReadOnlyDictionary<Type, Array> dtoArraysByType, bool strict)` | 测试环境、工具生成和运行时内存注入。 |
| 增量加载 | `ReloadIncremental(IReadOnlyList<IncrementalChange> changes)` | 按表更新并发布变更 ID；删除表仍要求全量重载。 |

---

## 5. MOBA 配置门面

`MobaConfigDatabase` 是 MOBA Runtime 对通用配置系统的业务封装。它内部持有：

| 字段 | 作用 |
|------|------|
| `_innerDb` | 真正存储表和执行重载的通用 `ConfigDatabase`。 |
| `_registry` | 默认使用 `MobaConfigRegistry.Instance`，决定要加载哪些表。 |
| `_deserializer` | JSON DTO 反序列化器，默认 `JsonNetMobaConfigDtoDeserializer.Instance`。 |
| `_bytesDeserializer` | 可选字节反序列化器，如 `LubanMobaConfigDtoBytesDeserializer`。 |
| `_textAssetLoader` | 平台相关文本加载器，默认 `NullTextAssetLoader.Instance`。 |

### 5.1 MOBA 表注册

`MobaRuntimeConfigTableRegistry.Tables` 注册了战斗运行时需要的表：

| 分类 | 表 |
|------|----|
| 角色与属性 | Characters、AttributeTemplates、AttributeTypes |
| 技能 | Skills、PassiveSkills、SkillFlows、SkillLevelTables、SkillButtonTemplates |
| Buff 与标签 | Buffs、TagTemplates、ContinuousTagTemplates |
| 投射物与区域 | ProjectileLaunchers、Projectiles、Aoes、Emitters |
| 召唤与组件 | Summons、ComponentTemplates、SpawnSummonActionTemplates |
| 表现与玩法 | Models、PresentationTemplates、Gameplays、SearchQueryTemplates |

### 5.2 业务访问 API

业务系统不直接调用通用 `ConfigDatabase.GetTable<T>()`，而是通过语义化方法访问：

- `GetCharacter(id)` / `TryGetCharacter(id, out mo)`
- `GetSkill(id)` / `TryGetSkill(id, out mo)`
- `GetBuff(id)` / `TryGetBuff(id, out mo)`
- `GetProjectile(id)` / `TryGetProjectile(id, out mo)`
- `TryGetTagTemplateByName(name, out mo)`
- `TryGetGameplay(id, out mo)`

这种门面可以把“表类型是什么、表在哪里、配置如何加载”从技能、Buff、投射物、召唤物、ET 生成逻辑等业务模块中隔离出去。

### 5.3 MOBA 加载流程

```mermaid
flowchart TB
    A["构造 MobaConfigDatabase"] --> B["注入 Registry / Deserializer / Loader"]
    B --> C["创建 MobaDeserializerAdapter"]
    C --> D["创建 ConfigDatabase"]
    D --> E{"加载入口"}
    E --> F["LoadFromResources"]
    E --> G["ReloadFromSource"]
    E --> H["ReloadFromDtoProvider"]
    E --> I["ReloadFromBytes / Mixed"]
    E --> J["ReloadFromGroups"]
    F --> K["DefaultMobaConfigLoader"]
    G --> L["ConfigDatabase.Reload"]
    H --> M["ReloadFromDtoArrays"]
    I --> N["ConfigDatabase 字节/混合加载"]
    J --> O["ConfigDatabase.ReloadFromGroups"]
    K --> P["Publish ConfigReloadResult"]
    L --> P
    M --> P
    N --> P
    O --> P
```

`MobaConfigDatabase` 在正常取得内部结果后，通过 HotReload 通道包装发布 `moba.config`；内部调用、构表或通用通知抛错时，MOBA 包装发布可能尚未执行。包装成功固定为 `fullReload=true`、`changedIds=null`，不能从包装结果恢复内层完整增量信息。

---

## 6. Luban 与多源加载

### 6.1 Luban 配置组

本节的 `LubanConfigGroup` / `LubanConfigGroupDeserializer` 描述保留的 JSON 适配路径，不等于当前完整生产默认。当前生产使用 `MobaLubanConfigGroups`：按所选表分 bytes 与 Luban JSON 组，`skill_flows` 固定由 Pipeline JSON 加载；默认 `LubanGroupsMobaConfigLoadProfile` 为其余运行时表选择 bytes。

`LubanConfigGroup` 将 Luban 导出的 JSON 包装成 `IConfigGroup`：

- `Name` 固定为 `Luban` 或自定义名称。
- `Loader` 使用 `LubanConfigGroupLoader`。
- `Deserializer` 使用 `LubanConfigGroupDeserializer.Instance`。
- `Tables` 使用 `MobaRuntimeConfigTableRegistry.Tables`。

`LubanConfigGroupLoader.TryLoad(tableName, out bytes, out text)` 会尝试三种路径：

1. `resourcesDir/tableName`
2. `resourcesDir/underscore_case(tableName)`
3. `tableName`

这使导表命名可以在 PascalCase 与 snake_case 之间兼容。

### 6.2 Luban 字段映射

`LubanConfigGroupDeserializer` 处理 Luban JSON 与框架 DTO 的字段差异，最典型的是：

| Luban 字段 | 框架 DTO 字段 | 说明 |
|------------|---------------|------|
| `Code` | `Id` | Luban 表主键映射到运行时统一 ID。 |
| `ActiveSkills` | `SkillIds` / `ActiveSkills` | 角色与属性模板中的技能列表映射。 |
| `PassiveSkills` | `PassiveSkillIds` / `PassiveSkills` | 被动技能列表映射。 |
| `Modifiers.AttrTypeId` | `TargetId` | Buff Modifier 缺省目标修正。 |
| 数字或对象形式 | `NumericRefDTO` | 技能 Handler 参数支持常量或结构化引用。 |

反序列化器为 Character、AttributeTemplate、Skill、PassiveSkill、Buff、Projectile、Aoe、Emitter、Summon、SkillFlow、PresentationTemplate 等表都提供了专门映射逻辑。

当前 `LubanConfigGroupDeserializer` 是 JSON 文本适配器：`DeserializeFromText` 解析 `JArray`，逐行映射到框架 DTO；`DeserializeFromBytes` 会抛出 `NotSupportedException`，因此 `LubanConfigGroup` 路径不要被理解为直接支持 Luban bytes。字节导表仍然走 `MobaConfigDatabase.ReloadFromBytes`、`ReloadFromMixed` 或注入的 `IMobaConfigDtoBytesDeserializer` 路径。

### 6.3 权威源、离线生成与发布边界

内容编辑主源是 `LubanConfig/Moba/Production/Datas`、Defines 与规则，以及各自的 Flow、Timeline、Trigger 和状态机 authoring 源。Unity Resources 和 Console Configs 是受发布器管理的消费产物，不能把“package 是兼容副本同步的来源”误写成“生产 JSON 是数值内容编辑主源”。

```mermaid
flowchart LR
    A[Production Excel / Defines / rules] --> E[export_pipeline.py]
    E --> S[同批 JSON / bin / C# staging]
    S --> V[规则、引用与发布计划校验]
    Author[编辑器各自 authoring 源] --> Published[Flow / Trigger / 状态机发布产物]
    Published --> V
    V --> Check[check-published 比对]
    V --> Apply[显式 apply]
    Apply --> U[Unity Resources]
    Apply --> C[Console Configs]
    Apply --> Code[Runtime LubanBinaryGen]
    U --> Unity[Unity 运行时]
    C --> Console[Console / 测试消费者]
```

现行 `export_moba_configs.ps1` 是 Python 管线的薄包装，传播原生退出码；不会再读取 MiniTemplate 或写旧 `.generated`。`export_pipeline.py` 先清 staging，三次 Luban 调用均检查退出码；完成校验后由 PublicationPlan 统一计划两端资源及生成 C#。默认只验证并生成候选/报告，`--check-published` 重建后比较，显式 `--apply` 才完整发布；`--apply-prerequisites` 是另一个有写入副作用的前置发布入口，不能作为完整验收。

发布器检查目标归属、重复 owner 和差异，逐文件写入失败会尝试恢复；这不是跨文件系统原子事务，恢复也可能失败。来源/输出报告有哈希，但未包含全部规则源码和编辑器源输入。完整限制与本次只读验证见 [CodeGen 与 Luban 生产链](07-CodeGenAndLubanProductionPipeline.md)，日常命令由导表 README 维护。

`tools/sync_moba_json_configs.ps1` 保留为 package → Console 的 `moba`/`ability` JSON 兼容同步，默认 Check，仅显式 Apply 写入。它不覆盖 Luban bytes/C#，不是现行生产发布器的等价替代。Flow、Trigger、状态机仍需各自编辑器 Check；Python 验证已发布副本并不能证明原始 Unity 资产同步。

---

### 6.4 多源选择策略

```mermaid
flowchart LR
    A["离线发布产物"] --> C["宿主 Loader"]
    B["运行时表目录与工厂"] --> D{"宿主选择 Profile"}
    C --> D
    D --> E["LubanGroups 或显式替代入口"]
    E --> F{"ConfigDatabase 加载"}
    F -->|"失败或异常"| G["不交付可用配置"]
    F -->|"加载成功"| H["宿主启动校验"]
    H -->|"阻断错误"| I["拒绝启动"]
    H -->|"通过本阶段"| J["继续装配"]
```

运行时不直接读取 Excel Sync 的 Table Asset 或同步基线。生产发布器负责将编辑源转换、校验并投放到宿主可读的位置；`MobaRuntimeConfigTableRegistry.Tables` 描述输入键、DTO、运行时条目和构表定义，宿主选择加载器与 Profile。`ReloadFromGroups` 以组声明的 `Tables` 为准，不会把未分组的注册表条目隐式补齐；MOBA 默认分组直接从其运行时表目录取定义。

| 入口 | 当前源码选择 |
| --- | --- |
| Console Battle 的 [`ConsoleConfigModule`](../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/ConsoleConfigModule.cs) | 使用 `ConsoleTextAssetLoader` 和 `LubanGroupsMobaConfigLoadProfile` 构造数据库。同模块也注册旧的 `DefaultMobaConfigLoader`、`LubanConfigGroup`，但不以它们构造这个数据库；旧资源目录参数也不改变此 Profile 的组路径。 |
| MOBA Bootstrap [`ConfigStage`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Bootstrap/Flow/Stages/ConfigStage.cs) 与 Unity [`MobaConfigWorldModule`](../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Bootstrap/Moba/Config/MobaConfigWorldModule.cs) | 使用宿主提供的 `ITextAssetLoader`；可以由宿主预先注册 Profile，否则用 `LubanGroupsMobaConfigLoadProfile`。Unity 独立的 `MobaConfigLoader.LoadDefault` 也用该 Profile，配合 Resources loader。 |
| ET 默认名单的 `PlayerSpawnBuilder` | 用传入的 `ITextAssetLoader` 和 `LubanGroupsMobaConfigLoadProfile` 建临时库；已有非空名单不走这一步。见[第 9.2 节](#92-et-逻辑层)。 |
| 显式替代入口 | `ResourcesJsonMobaConfigLoadProfile`、`SourceMobaConfigLoadProfile`、`DtoProviderMobaConfigLoadProfile` 分别走文本资源、`IConfigSource`、DTO Provider；这三条不是默认 Luban 组读取失败后的逐级回退。 |

默认 Luban Profile 将除 `skill_flows` 外的运行时表分到 `luban/moba_bytes`，`skill_flows` 固定到 `moba` 的 Pipeline JSON 组；只有显式缩小 bytes 表集合才有剩余表使用 `luban/moba` 的 Luban JSON。`useLubanJsonForRemaining:false` 是直接组装分组时的兼容选项，不是默认 Profile 的故障回退。通用组加载只在 Loader 返回 `false` 时向后试，且由原声明组的反序列化器解析候选；已选输入为空或解析失败即报错。不能把后续 JSON 组当作随时可替换缺失或损坏 bytes 的等价来源。

分组加载返回失败时，`MobaConfigDatabase.LoadFromGroups` 转为异常；Console 配置工厂、`ConfigStage` 和 `MobaConfigWorldModule` 的装配失败各自记录并继续抛出，不发布一个空库继续启动。Console 的 `ConfigureWorld` 在未预先注入库时先解析数据库，再创建运行时世界。加载与业务验收仍是两步：例如 MOBA 的 [`PlanTriggeringStage`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Bootstrap/Flow/Stages/PlanTriggeringStage.cs) 在 Bootstrap 校验合约并运行校验器，报告 `ShouldBlockStartup` 时抛错；这不是通用数据库的行为，也不代表每个仅加载配置的消费者都运行该阶段。

---

## 7. TriggerPlan 与 ActionSchema

TriggerPlan 是 Triggering 包的行为配置，描述事件、条件、动作与调度；它与静态表可能引用同一业务 ID，但不由通用 `ConfigDatabase` 加载。MOBA 将两者装配到同一个 World，再校验交叉引用。

### 7.1 TriggerPlanConfig 模型

`TriggerPlanConfig` 包含：

| 字段 | 作用 |
|------|------|
| `TriggerId` | 触发计划业务 ID。 |
| `EventId` / `EventName` | 绑定的事件。 |
| `Phase`、`Priority`、`InterruptPriority` | 执行阶段、排序和中断优先级。 |
| `Predicate` | 条件配置。 |
| `Actions` | Action 调用配置列表。 |
| `Schedule` | Transient、Delayed、Periodic 等调度配置。 |
| `Cue` | 表现 Cue 配置。 |
| `Scope` | Global、OwnerBound 等作用域。 |

### 7.2 Action 参数 Schema

`IActionSchema<TActionArgs, TCtx>` 约定动作 ID、参数类型、解析和验证。具名参数由 `ActionArgValue` 表示，可携带数值引用、布尔值、字符串或黑板值；并非每种参数都应按 `NumericValueRef` 读取。验证声明与运行时取值是两步，`TryValidateArgs` 通过不代表具体事件、上下文或黑板值可解析。

### 7.3 具名参数 Action 模块

执行委托注册在宿主持有的 `ActionRegistry`；Schema 登记在按 `ActionId` 索引的静态 `ActionSchemaRegistry`。两者没有自动补齐关系。以 MOBA 的具名参数模块为例：

```mermaid
sequenceDiagram
    participant Module as NamedArgsPlanActionModuleBase
    participant Actions as ActionRegistry
    participant Schemas as ActionSchemaRegistry
    participant Gate as MOBA 启动校验
    participant Runtime as PlannedTrigger

    Module->>Actions: Register NamedAction0/1/2
    Module->>Schemas: Register(Schema)
    Gate->>Schemas: TryGet(ActionId) 并校验配置参数
    Runtime->>Actions: 按 ActionId 与委托签名绑定
    Runtime->>Module: 解析引用并调用已绑定委托
    Module->>Module: 通过支持的 Schema 入口转换成 typedArgs
    Module->>Module: Execute(triggerArgs, typedArgs, ctx)
```

计划运行时求值后直接包装具名字典，不通过注册表转发。`ActionSchemaRegistry.ParseArgs` 仍直接返回字典，不会分派到普通 Schema 的强类型解析。`NamedArgsPlanActionModuleBase` 对具名输入只在 Schema 实现解析上下文或事件参数感知接口时调用其解析；否则回落到字典并尝试转换为 `TActionArgs`。MOBA 的 `MobaPlanActionSchemaBase` 实现了解析上下文接口。包内的注册与排错见 [配置驱动 Action](../../../Unity/Packages/com.abilitykit.triggering/Documentation~/Overview.md#配置驱动-action)。

### 7.4 AutoPlanAction 与项目生成清单

`AutoPlanAction` 是 Triggering 包中显式调用模块注册时可用的运行时入口，不会自动发现，也不属于 MOBA 的正式生成路线。MOBA 的 [生成器](../../../Unity/Packages/com.abilitykit.demo.moba.codegen/DotNet~/AbilityKit.Demo.Moba.CodeGen/Generators/MobaPlanActionManifestGenerator.cs) 只在包含清单源码的编译中收集符合约束的模块，按 `Order` 再按类型全名排序；该顺序是模块装配顺序，不是计划动作执行顺序。

```mermaid
flowchart TB
    A["项目声明 MOBA PlanAction 模块"] --> B["MOBA Generator / Analyzer 共享契约"]
    B --> C["筛选有效类型并按 order 排序"]
    C --> D["生成 MobaGeneratedPlanActionManifest"]
    D --> E["PlanActionModuleRegistry 提供模块"]
    E --> F["InitializePlanActions 注册执行委托与 Schema"]
    F --> G["PlanTriggeringStage 校验后绑定全局计划"]
```

默认 registry 优先消费生成清单；只有清单为空且编译条件和开关允许时才扫描本程序集，不补漏项。执行服务逐个调用 `Register`，缺 registry、没有模块或注册抛错都会使初始化失败。模块清单与可选的 `MobaPlanActionSchemaGenerator` 是两条生成链；清单生成成功不证明 Schema 规则、编辑器描述符或业务行为正确。

---

## 8. 配置验证与启动阻断

**读到配置不等于允许开战。** `ConfigDatabase` 的加载和重载不自动运行 MOBA 校验；以下门禁属于装配了 [`PlanTriggeringStage`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Bootstrap/Flow/Stages/PlanTriggeringStage.cs) 的战斗 World。该阶段依赖 `TriggerPlans` 和 `WorldInit`，解析 `TriggerPlanJsonDatabase` 和 `MobaEffectExecutionService`，初始化 PlanAction，再做运行时校验；通过后才尝试注册全局计划。

### 8.1 装配合约与报告消费

阶段先要求 `IMobaRuntimeValidationRegistry`，由 `MobaRuntimeValidatorContract.CreateDefault()` 注册并检查必需项，再要求 `IMobaRuntimeValidationRunner`。缺服务或合约不满足时直接抛错，不等业务报告。默认 registry 按名称忽略大小写去重；合约按**精确类型或忽略大小写的名称**判断是否存在，不保证某个类型的实例一定实际执行。

| 必需项分组 | 默认合约中的名称 |
| --- | --- |
| 运行时服务依赖 | `runtime.dependencies.core`、`runtime.dependencies.skill`、`runtime.dependencies.continuous`、`runtime.dependencies.combat`、`runtime.dependencies.temp_entity`、`runtime.dependencies.output`、`runtime.dependencies.diagnostics` |
| 主流程与就绪状态 | `battle.main_flow`、`runtime.readiness`、`runtime.health.summary`、`temp_entity.lifecycle.readiness` |
| 配置、触发与上下文 | `battle.config.references`、`trigger.plan.integrity`、`gameplay.trigger.runtime`、`runtime.context.integrity` |

阶段以 `Bootstrap` 调用 `ValidateAll`。[默认校验服务](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Validation/MobaRuntimeValidation.cs)的选项为 `Enabled=true`、`Mode=BootstrapStrict`；关闭或切到 `ManualOnly` 会跳过本次校验器执行，但仍记录一份空报告，也不绕过前面的注册合约检查。

| 报告条目 | 对 `ShouldBlockStartup` 的影响 |
| --- | --- |
| `Info` / `Warning` | 仅计数，不设置阻断。 |
| `Error`，`blocksStartup: false` | 计入 `ErrorCount`，不设置阻断；`HasErrors` 不等于 `ShouldBlockStartup`。 |
| `Error`，`blocksStartup: true`（`Error(...)` 的默认值） | 设置阻断。默认服务捕获的校验器异常也按此报告。 |

阶段仅因**非空报告且 `ShouldBlockStartup` 为真**而抛出带摘要和明细的异常，终止该安装流程；不以日志级别或条目数量为判据。默认服务通过 `IMobaRuntimeValidationHistory` 保存最近一次报告；运行健康摘要读取其计数，`MobaLogicWorldDriveGate` 在其他前置条件满足后也会因最近报告阻断而拒绝驱动逻辑世界。它们读取历史，不会因此重跑校验；没有阻断报告不代表已满足其他开战条件。

### 8.2 战斗配置引用校验

`MobaBattleConfigReferenceValidator` 检查配置表之间及其与 TriggerPlan 的引用。下表是排查范围，不是逐字段门禁清单。例如废弃的 `checks` / `handlers` 技能流阶段上报阻断错误，`waitUntil` 超时为 `0` 则仅警告可能一直等待。

| 校验对象 | 典型校验内容 |
|----------|--------------|
| 属性模板 | HP、MaxHP 非负，HP 不超过 MaxHP，技能/被动引用存在。 |
| 角色 | Model、AttributeTemplate、Skill、PassiveSkill 引用存在。 |
| 技能 | Button、LevelTable、PreCastFlow、CastFlow 引用存在，冷却与范围非负。 |
| 被动技能 | TriggerIds 存在且作用域符合要求。 |
| Buff | 持续时间、叠层、间隔、表现模板、持续标签模板、Modifier 目标合法。 |
| 投射物 | OnHit/OnSpawn/OnTick/OnExit Trigger 引用存在，速度、生命周期、距离合法。 |
| 发射器 | EmitterType、Duration/Interval、CountPerShot 合法。 |
| 召唤物 | Model、AttributeTemplate、Skill、PassiveSkill、ComponentTemplate、属性缩放引用合法。 |
| AOE | Model、Trigger 引用与半径、延迟、间隔等合法。 |
| Gameplay | 全局 Trigger 引用和默认时长合法。 |
| 技能流 | 禁用旧 Handler/Checks 阶段，校验 Timeline、RulePlan、Sequence、Parallel、Repeat、Delay。 |

### 8.3 TriggerPlan 完整性校验

`MobaTriggerPlanIntegrityValidator` 主要检查行为配置是否能被运行时执行：

```mermaid
flowchart TB
    A["TriggerPlanJsonDatabase"] --> B["Records 非空"]
    B --> C["TriggerId 正数且唯一"]
    C --> D["记录和计划均可按 TriggerId 查询"]
    D --> E["Scope 与 EventName/EventId 合法"]
    E --> F["有事件声明时，检查名称、ID 和事件注册"]
    F --> G["检查 Predicate NumericRef"]
    G --> H["检查 Action 列表"]
    H --> I["ActionSchemaRegistry.TryGet"]
    I --> J["schema.TryValidateArgs"]
    J --> K["检查 PayloadField / Blackboard 引用"]
```

校验对象是装配后的 `Records`，而不是每个输入文件。无事件计划可按 TriggerId 显式执行；声明事件时须同时提供名称和非零 ID。事件注册表不可取时，本验证器对此上报警告；注册表存在但名称未注册时上报错误。

Action 缺少 Schema 时上报阻断错误 `moba.trigger.plan.action_schema_missing`；Schema 存在但 `TryValidateArgs` 返回失败时上报 `moba.trigger.plan.action_args_invalid`。`ValidateActionArgs` 优先用具名 `Args`，否则按 `Arity` 把旧式 `Arg0` / `Arg1` 转成 `arg0` / `arg1`；参数转换会解析字符串表引用，随后检查各参数的 `NumericValueRef`。深度参数校验由具体 Schema 决定，不能用 Schema 已注册替代业务验证。

---

## 9. 多端接入流程

### 9.1 Console 端

`ConsoleConfigModule` 在 World DI 中注册：

- `ITextAssetLoader` → `ConsoleTextAssetLoader`
- `IMobaConfigTableRegistry` → `MobaConfigRegistry.Instance`
- `IMobaConfigDtoDeserializer` → `JsonNetMobaConfigDtoDeserializer.Instance`
- `IMobaConfigDtoBytesDeserializer` → `LubanMobaConfigDtoBytesDeserializer`
- `DefaultMobaConfigLoader`
- `LubanConfigGroup`
- `MobaConfigDatabase`
- `TriggerPlanJsonDatabase`

这些注册不等于都参与 `MobaConfigDatabase` 的构造。表库当前显式走 Luban groups，见[多源选择策略](#64-多源选择策略)；TriggerPlan 是另一条装配路径。

`TriggerPlanJsonDatabase` 是 scoped 注册。解析时，`ConsoleConfigModule` 使用 `MobaPresentationCueSnapshotService` 创建 Cue factory，并将 `ConsoleTriggerPlanTextSource`、聚合路径和 `TriggerPlanOverlays` 交给共享的 `MobaTriggerPlanLoader.LoadWithAggregate`：

```mermaid
sequenceDiagram
    participant Module as ConsoleConfigModule
    participant Loader as MobaTriggerPlanLoader
    participant Source as ConsoleTriggerPlanTextSource
    participant DB as TriggerPlanJsonDatabase
    participant Rules as TriggerPlanDirectoryLoader

    Module->>Loader: LoadWithAggregate(source, path, overlays, cueFactory)
    Loader->>DB: Create with CueFactory, then Load(source, aggregatePath)
    DB->>Source: TryLoad(aggregatePath)
    Loader->>Rules: LoadDirectory(rules, pattern, options)
    Rules->>Source: GetFiles and TryLoad for each rule file
    Rules-->>Loader: rules database
    Loader->>DB: MergeFrom(rules, replaceExisting: true)
    Loader-->>Module: assembled database
```

- **聚合包必需。** 默认 `luban/ability/ability_trigger_plans.json`，可由 `triggerPlansPath` 改写；找不到、空文本或解析失败即抛错，不扫描规则目录兜底。
- **规则后覆盖。** 无论聚合路径如何设置，Console 都递归枚举 `luban/ability/rules` 下的 `**/*.json`。`MergeFrom` 按 `TriggerId` 覆盖完整记录，不合并单个字段；它在合并时将目标库归一为每 ID 一条生效记录。因此合并后完整性校验不等于检查所有输入文件中是否重复，也不应依赖目录枚举顺序解决规则间冲突。
- **目录容错不等于校验通过。** `failFastOnDirectoryLoad: false` 时，目录不存在或无法枚举可得到空结果，能枚举但无法读取到非空文本或解析失败的单文件会告警并跳过。最终建库、合并等未被吞掉的异常仍传播；Console 的加载工厂记录加载异常后重抛。加载成功后，由采用该阶段的 World 对最终结果执行[启动校验](#8-配置验证与启动阻断)。

### 9.2 ET 逻辑层

[`ETBattleComponentSystem.InitializeBattle`](../../../src/AbilityKit.Demo.ET.Logic/Hotfix/Systems/Battle/ETBattleComponentSystem.cs) 优先采用调用方传入的非空 `ETPlayerSpawnData` 名单。房间流程可由 `PlayerSpawnBuilder.BuildSpawnListFromRoomPlayers` 从快照构造名单，这一步不读配置库。仅在没有传入名单或名单为空时，组件才调用 `PlayerSpawnBuilder.BuildSpawnListFromConfig(loader, ...)` 生成示例默认名单。

默认名单入口用平台 `ITextAssetLoader`、`MobaConfigRegistry.Instance` 及 JSON / Luban bytes 反序列化器构造临时库，直接调用 `LubanGroupsMobaConfigLoadProfile.Load(database)`；不创建 `MobaConfigLoadPipeline`，也不走 `ResourcesJsonMobaConfigLoadProfile`。它按[默认分组](#64-多源选择策略)加载配置，再读取 `CharacterMO` 和 `BattleAttributeTemplateMO` 生成名单，不是只加载这两张表。接收现有 `MobaConfigDatabase` 的重载只读库，不会再次加载。

```mermaid
flowchart LR
    A["InitializeBattle"] --> B{"已传入非空名单？"}
    B -->|是| F["ETPlayerSpawnData 名单"]
    B -->|否| C["PlayerSpawnBuilder：Luban groups 加载临时库"]
    C --> D["读取角色和属性模板"]
    D --> F
    F --> G["ETBattleWorldFactory：启动规格与 MOBA World 装配"]
```

- **加载失败**：`LoadFromGroups` 将失败结果转为异常；名单构建和组件初始化不会在此处捕获后换用 JSON 或房间名单。`loader == null` 时构建器返回空名单，不代表加载成功。
- **条目不足**：示例跳过未找到的预设角色；属性模板缺失时用于名单的 HP 默认为 `500`，无正数 MaxHP 时用 HP；已找到的角色若没有显式技能列表则抛错。这里的默认值不是业务配置有效性的判断。
- **World 交接**：传给 [`ETBattleWorldFactory`](../../../src/AbilityKit.Demo.ET.Logic/Model/Driver/World/ETBattleWorldFactory.cs) 的是名单，不是构建名单的临时库。工厂在创建 World 前拒绝空名单并构造、验证玩家 loadout；World 的配置解析与[启动校验](#8-配置验证与启动阻断)仍由 MOBA 装配链负责。传入房间名单只跳过默认名单构建，不能绕过 World 的加载和验证。

### 9.3 测试与工具

| 使用场景 | 入口与边界 |
| --- | --- |
| 框架级内存构表 | `ConfigDatabase.ReloadFromDtoArrays` 按注册表全量构表；`strict: false` 只允许用空数组替代缺失输入，不保留旧表数据。数组元素类型和构表失败规则见[包内使用指南](../../../Unity/Packages/com.abilitykit.ability/Documentation~/ConfigDatabase.md#用-dto-数组构建测试或工具配置)。 |
| MOBA 业务单测夹具 | `MobaConfigDatabase.ReloadFromDtoProvider` 先按注册定义索取数组，再交给 DTO 数组入口。Provider 未提供数组时，`strict: true` 返回失败，`false` 补对应类型的空数组。[`MobaTestConfigBuilder`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Testing/MobaTestConfigBuilder.cs) 的 `BuildDatabase` / `CreateLoadProfile` 默认用 `strict: false`，适合只准备被测服务所需的输入。 |
| 完整战斗 World | DTO Profile 只替代配置来源，不替代 TriggerPlan、运行时服务装配或启动校验。即使数据库加载成功，缺失的必需记录和交叉引用仍可能在[启动校验](#8-配置验证与启动阻断)时阻断；反过来，`strict: true` 也不要求已提供的数组有行，更不保证业务正确。 |

---

## 10. 热重载与版本模型

### 10.1 全量重载

全量重载先构建候选表，再清空并填充数据库持有的条目表、DTO 表字典。它替换表映射中的对象，不是原子交换整个字典：

```mermaid
flowchart TB
    A["Reload 请求"] --> B["PreparedFullReload 构建候选表"]
    B --> C{"任一表失败?"}
    C -->|是| D["按入口返回失败或抛错；部分分支发送失败通知"]
    C -->|否| E["CommitFullReload"]
    E --> F["Version++"]
    F --> G["发布 ConfigReloadResult.Success(fullReload=true)"]
```

准备失败不会替换数据库表映射；构表回调的外部副作用不在此保证内。提交完成后，缓存中的旧表与行对象不会自动重定向，读取方需重新查表和查行。同步通知发生在表和版本更新之后，不是提交前置条件。

### 10.2 增量重载

`ConfigDatabase.ReloadIncremental` 支持按表变更：

- 根据 `IncrementalChange.TableName` 匹配 `FileWithoutExt` 或 `FilePath`。
- 重新反序列化指定表。
- 收集变更 DTO 的 ID。
- 成功后 `Version++`，发布 `fullReload=false` 和 `changedIds`。
- 删除表暂不支持直接增量删除，需要全量重载。

一次增量请求先构建候选 DTO/Entry 表并完成整批预检，预检通过后才开始写入。准备阶段的转换或验证失败不替换旧表或增加版本；这与写入开始后的失败不同。

增量也是指定表的内容全集替换，不是逐行合并。只有旧 DTO 表和旧条目表同时存在，并通过同类型和 `IConfigTableContentReplacer` 预检，才原位更新、保留两张表身份；缺任一侧则安装一对候选表，已有单侧引用也可能过期。行身份不保证，缺席旧行会消失。`ChangedIds` 只汇集输入 DTO 键，不含消失旧行，不分表、不保证顺序。空列表不增版本、不通知；非空但只跳过不存在表的删除仍会增版本。

[`PreparedIncrementalTableUpdate.Commit`](../../../Unity/Packages/com.abilitykit.ability/Runtime/Ability/Config/Database/PreparedIncrementalTableUpdate.cs) 按准备顺序逐对写入；原位路径先写 DTO、再写条目。若自定义条目表替换抛错，前序更新和当前 DTO 表都可能已经写入，`Version` 尚未增加，正常结果与成功通知都不会到达。不存在跨表回滚。内置表的 `All()` 是底层字典值视图，不是版本快照；宿主应串行化读取、枚举和重载。

### 10.3 重载事件

通用库发布到 **`AbilityKit.Ability.Config.ConfigReloadBus.OnPublished`**，结果 Key 为 `config`。MOBA 门面随后将其包装并发布到 **`AbilityKit.Ability.HotReload.ConfigReloadBus.Reloaded`**，Key 为 `moba.config`。两处是不同结果类型与静态通道，接入方应使用完整命名空间，不存在自动转发订阅。

通用通知同步调用静态委托，不隔离订阅者异常；一位订阅者抛错可阻止后续订阅者收到这次通知。成功路径是先写表并增加 `Version`，再通知，最后返回结果。若 `config` 成功通知抛错，数据已提交，基于返回结果的项目包装通知也可能无法发出。部分预检失败同样会发布失败通知，另一些直接返回或抛错；总线不是完整审计记录。结果没有数据库实例标识，`Key = config` 与实例自己的 `Version` 不能区分多库通知。

恢复需区分三个阶段：准备失败不替换表；自定义增量写入失败可能在旧版本下留下部分新数据；成功通知失败已提交且版本已增加。收到异常时不要直接重放重载；应停止依赖旧缓存的读取，核对受影响的 DTO/条目表和实际版本，再按宿主策略重建缓存或恢复。通知适合做缓存失效提示，不应承担提交事务、跨缓存回滚或强一致广播。

监听方可以根据：

- `Succeeded`
- `Version`
- `FullReload`
- `ChangedIds`
- `Error`

判断是否刷新缓存、重建技能管线、重新校验或阻断启动。

---

## 11. 扩展指南

### 11.1 新增一张业务配置表

以下清单适用于 **MOBA 生产运行时表**，不是 Ability 包的注册约定。其他项目使用自己的注册表，参见[包内扩展契约](../../../Unity/Packages/com.abilitykit.ability/Documentation~/ConfigDatabase.md#接入自定义配置来源)。

| 接线环节 | 核对项 |
| --- | --- |
| 作者源与发布 | 按 [MOBA Luban 表与加载](../../../LubanConfig/Moba/README.md#表与加载)登记工作簿子表和 schema；生产导出还以 `Production/complex_columns.json` 的键校验 JSON / bytes 表清单。特殊键、根形状和投影按需核对 `table_keys.json`、`table_roots.json` 和业务规则。运行时声明不会自动新增或发布产物；导出清单通过也不证明运行时已登记。 |
| 运行时登记 | DTO 提供公开可读实例 `int Id` 或 `Code`（生成器先选 `Id`）；MO 提供公开 `MO(DTO dto)` 构造函数。在 [`MobaConfigTableDeclarations.cs`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Infrastructure/Config/Core/MobaConfigTableDeclarations.cs) 以程序集特性登记表路径、DTO、MO、组名和顺序。路径、DTO、MO 各自不得重复。确认生成清单与注册表都包含该表及成对工厂；反射仅在清单为空且被允许时兜底，不补漏项。 |
| 分组与转换 | 默认 Profile 按运行时表目录选择 bytes，`skill_flows` 留在 Pipeline JSON；不能根据特性的 `LegacyJson` 组名判断生产格式。匹配表路径、产物键和生成类型：默认 bytes 适配器由 `FilePath` 的下划线分词推导 `moba_luban` 表类型，通过生成的 `ByteBuf` 构造函数和 `DataList` 读行，再经 MOBA JSON 适配器转换 DTO。字段或引用形状不一致时，核对实际分组的转换链；旧 `LubanConfigGroupDeserializer.DeserializeItem` 不是默认 bytes 组入口。 |
| 消费与验收 | 按消费需要增加类型化访问方法，不把查询包装当作注册条件。若新表有必需记录或跨表引用，在所属发布规则与运行时校验中分别落实；表能加载不代表引用可用。核对实际宿主的读取与失败路径，证据区分清单测试、产物校验和 World 启动；发布方式沿用[生产链专题](07-CodeGenAndLubanProductionPipeline.md)。 |

### 11.2 新增配置驱动 Action

通用项目从[包内的显式注册入口](../../../Unity/Packages/com.abilitykit.triggering/Documentation~/Overview.md#配置驱动-action)接入。以下只说明已获准的 **MOBA 通用机制**如何接线，不代替[机制准入](../../MobaMechanismGovernance.md)：

1. **运行时声明**：在同一业务分类下维护 Args、Schema、Module。正式模块继承 `MobaPlanActionModuleBase<TArgs, TModule>`，使用 `[PlanActionModule(order: …)]`、正确的自身类型参数以及生成代码可访问的无参构造函数。动作 ID 由 Schema 的配置名派生，执行委托和 Schema 必须使用同一 ID。
2. **作者化与产物**：在 [`MobaTriggerAuthoringExtension.RegisterActions`](../../../Unity/Packages/com.abilitykit.demo.moba.editor/Editor/TriggerAuthoring/MobaTriggerAuthoringExtension.cs) 对齐动作名、参数名和类型。源格式动作名转换时使用 `action:` 前缀生成 ID；运行时模块清单不会自动生成这份作者描述符，勿直接修改发布 JSON 或生成清单来补接线。
3. **验证三层结果**：核对 [模块清单测试](../../../src/AbilityKit.Demo.Moba.Tests/Skill/PlanActionModuleRegistryTests.cs) 的覆盖，再确认 [启动校验](#8-配置验证与启动阻断)识别 Schema 和参数错误，最后在目标事件载荷与 World 中确认委托可绑定、可解析、可执行。Schema 通过不证明对应签名的执行槽已注册，实际执行需要独立验证。

### 11.3 新增平台加载方式

1. **只换资源介质时，保留表分组。** 宿主提供实现文本和字节读取的 `ITextAssetLoader`；默认 MOBA 组按带扩展名、再无扩展名尝试。核对 Loader 能映射 [Profile 使用的实际键](#64-多源选择策略)，并让真正找不到的键返回 `false`，不要用成功但空数据伪装缺失。不要把 Loader 内的路径试探和跨组回退当成同一个机制。
2. **更换产物格式时，显式选择 Profile。** 仅替换 `ITextAssetLoader` 不会把 bytes 表切换成 JSON。可以选择 `SourceMobaConfigLoadProfile` 配合 `IConfigSource`，或自定义 Profile 以 `IConfigGroup` 组合表、Loader 与反序列化器。`ConfigStage` 和 `MobaConfigWorldModule` 可消费已注册的 `IMobaConfigLoadProfile`；Console 配置工厂和 ET 默认名单直接选用 Luban Profile，不能只靠注册服务覆盖它们。确认改的是目标宿主实际消费的入口。
3. **分别接入表库和行为计划。** 需要扫描 TriggerPlan 目录时，仅提供文本/字节读取还不够；例如 `TriggerPlansStage` 默认工厂的适配器从传入 Loader 实例读取可选 `ITextAssetDirectoryLoader`，不支持时枚举为空；Console 则使用自己的文件枚举适配器。按实际宿主确认聚合包、目录叠加和失败边界，不能用表库成功代替计划加载成功。
4. **以消费结果验收。** 确认宿主读到预期表和记录，缺文件或错误格式按入口失败，不静默发布空库；完整战斗 World 还需按[启动校验](#8-配置验证与启动阻断)验证。业务仍通过 `MobaConfigDatabase` 读取，不依赖资源介质。

---

## 12. 验证证据与已知限制

2026-11-29 静态复核业务表与平台接线，以及 Triggering 委托绑定、Schema 解析、MOBA 模块生成和启动装配。2026-11-28 的加载、启动与 DTO 核校、2026-11-27 的提交与通知核校及此前发布证据保持原范围。本批未运行生成器、导出、宿主或测试；未核对的逐字段规则沿用既有基线。

| 证据 | 等级与本次结果 |
| --- | --- |
| Ability 配置源码与 MOBA 门面/分组 | E0：确认工厂优先、兼容回退、候选构建、双通道、实际 strict 边界 |
| Console、ET、Unity 消费入口 | E2 源码调用关系；本批不据此宣称三种宿主运行通过 |
| ET 名单构建与 DTO 夹具 | E0/E2：静态区分默认名单的临时库、World 配置装配和内存夹具的全量缺表策略；未运行端到端启动 |
| [MobaTriggerPlanLoadingBaselineTests](../../../src/AbilityKit.Demo.Moba.Tests/Triggering/MobaTriggerPlanLoadingBaselineTests.cs) | 只核对测试源码；覆盖必需聚合包、Console 规则容错和先覆盖后校验，本批未运行 |
| [ConfigDatabaseFullReloadTests](../../../src/AbilityKit.Ability.Tests/ConfigDatabaseFullReloadTests.cs)、[ConfigDatabaseExtensionTests](../../../src/AbilityKit.Ability.Tests/ConfigDatabaseExtensionTests.cs) | 2026-11-27 .NET 10 聚焦复跑 17 项通过，局部 E3；覆盖六种全量入口、正常提交通知、增量身份和预检失败。缺单侧旧表、提交中途抛错及订阅者抛错按源码核校 |
| [MobaConfigTableManifestTests](../../../src/AbilityKit.Demo.Moba.Tests/MobaConfigTableManifestTests.cs) 与业务配置 suite | 保留既有测试入口；本批未重跑，不沿用旧结果作本次证据 |
| 包内最小 ConfigDatabase / Luban 例子 | 2026-11-25 提取、编译运行，两例均返回 42；本批未重跑 |
| CodeGen / Luban 发布核对 | 2026-11-25 历史证据，具体范围见生产链专题；本批未重跑 |
| 完整 gate、Unity / IL2CPP / 独立安装 / CI | 本批未覆盖，不新增 E4/E5 |

通用配置测试已由 `src/AbilityKit.Ability.Tests` 承载，不再写成“只有 MOBA 寄宿契约”。当前限制：非 strict 仅处理部分缺失输入；默认 JSON 可跳行/空表；Source 和 Mixed 的解析回退不同；返回失败与直接异常并存；成功通知抛错发生在提交后；自定义增量 Commit 不是无条件原子。GetTable 可创建未加载空表，RegisterTable 仍不真正修改 registry。使用细节以包内指南为唯一正文。

MOBA `ReloadFromJsonTexts(..., strict)` 当前仍未下传 strict，实际使用内部始终严格的文本入口；包装成功固定 `fullReload=true`、`changedIds=null`。反射 fallback 受 AppContext 与编译条件限制，不能承诺非开发宿主总有兜底。TriggerPlan/Schema 是相邻行为配置，缓存失效、内容验证、状态同步或帧同步各自的恢复策略都不由配置库统一处理。

---

## 13. 关联文档

- [事件系统](01-EventSystem.md) - 配置热重载与 TriggerPlan 执行都依赖事件/发布订阅能力。
- [触发器系统](../08-GameplayModules/02-TriggeringSystem.md) - 深入理解 TriggerPlan 如何执行。
- [技能系统架构](../08-GameplayModules/01-SkillSystemArchitecture.md) - 理解技能配置、技能流和规则计划的运行时协作。

---

文档类型：Canonical 设计 | 事实基线：2026-11-29 第 7、11 节局部核校，其余见篇首 | 证据等级：E0、消费路径 E2、局部历史 E3；无新增 E4/E5

*文档版本：v3.8 | 最后更新：2026-11-29*
