# AbilityKit Demo MOBA CodeGen

本包为 MOBA 项目生成静态清单、配置工厂和部分字段访问/Schema 代码，并提供对应 Roslyn 诊断。它是项目专用编译资产；普通 AbilityKit 配置使用不要求引用本包。

## 定位与环境

包版本、Unity 最低版本和直接依赖见 [package.json](package.json)，当前为 0.0.1 / Unity 2022.3。生成器工程面向 `netstandard2.0`，依赖 Roslyn 3.9；本包测试工程面向 .NET 10。包声明为空依赖不代表它能为任意项目生成内容：实际生成取决于消费编译中的 MOBA 特性、接口、命名空间与 partial 壳。

框架侧现存分析器位于仓库的 `com.abilitykit.analyzer`；旧的 `com.abilitykit.codegen` 已移除。二者的维护边界和仓库级 gate 由仓库设计维护。

## 主要能力

- 为配置表、计划动作、载荷字段、事件、目标查询、引导阶段、实体原型、快照、战斗路由和输入处理器生成代码。各域消费者见[使用指南](Documentation~/Usage.md#31-生成结果与实际消费者)。
- 配置表清单包含强类型 DTO 表和运行时条目表工厂，以及变更 ID 收集器。运行时条目仍通过现有的 `MO(DTO)` 构造函数创建，因此自定义字段转换归 MO 实现负责，不由生成器推断。
- 配置表诊断（`AKSG1001` 和 `AKSG1002`）要求路径/组非空、DTO/MO 类型具体、DTO 整数键公开、DTO 到 MO 构造函数公开，并保证路径/DTO/MO 注册唯一。
- MOBA 计划动作契约诊断（`AK2001` 至 `AK2006`）。
- 载荷字段诊断（`AKSG2001`）要求受支持的分部访问器形态、有效的字段目录和解析器签名、可访问的常量字段，以及生成方法/ID 成员无冲突。
- 战斗路由和输入处理器诊断（`AKSG9001` 至 `AKSG9008`）。无效形态、重复路由标识、不支持的派生路由特性、零值/未知路由标识、非法路由类型及必需清单为空均为错误。缺少公开无参输入处理器构造函数属于警告，因为仍支持 DI 构造，但 `Activator` 回退不可用。
- 引导阶段诊断（`AKSG6001` 和 `AKSG6002`）要求生成代码可访问、阶段为具体非泛型类型、具有可访问的无参构造函数，且可静态解析的阶段名称唯一。
- `AKSG7001`–`AKSG7003` 检查 WorldService 声明、生命周期冲突及重复绑定；`AKSG7004`、`AKSG7005` 检查 WorldSystem 声明和顺序冲突。
- `AKSG7101`、`AKSG7102` 分别报告非法注册声明和重复键。实体原型与回滚由生成器检查；初始化、伤害和技能阶段由独立 Analyzer 检查，不生成这三份清单。
- 事件映射诊断（`AKSG3001` 和 `AKSG3002`）要求编译期事件映射参数，并保证精确或前缀映射类型内部 ID 唯一。
- 目标查询工厂诊断（`AKSG4001` 和 `AKSG4002`）要求实现工厂接口、生成代码可访问、类型具体且非泛型、具有可访问的无参构造函数，并保证各工厂类型内编码唯一。`AKSG4003` 检查内置清单缺失的工厂类别。
- 外部投射物发射器特性仅提供声明检查：`AKSG5001` 检查类型与构造，`AKSG5002` 检查同类型同优先级冲突，`AKSG5003` 检查默认类型歧义。内置序列由 Runtime 显式注册，不生成发射器清单。
- 快照发射器诊断（`AKSG8001`）要求运行时发射器具体、非泛型、可由生成代码访问、实现快照接口，并使用常量整数优先级。缺少内置发射器声明时生成器报告 `AKSG8002`。没有运行时清单的外部程序集继续使用反射/DI 扩展路径。

此外还有服务/类型注册、World/回滚 manifest、PlanAction Schema 和源码可移植性、Entitas 组件字段检查。具体入口见 [使用指南](Documentation~/Usage.md)，不以本页枚举代替源码诊断目录。

成对 Generator/Analyzer 的声明形态校验复用 `Contracts/`；部分 Generator 还会报告空清单等完整性诊断，不能概括为“生成器从不发诊断”。

## 首次使用与维护

Unity 消费包根 `AbilityKit.Demo.Moba.CodeGen.dll` 及其 `RoslynAnalyzer` importer 设置，不会自动构建 `DotNet~` 工程。维护者从 [构建、导入与排错指南](Documentation~/Usage.md) 开始；正常的 Release 构建会覆盖包根 DLL 并校验 SHA256，Debug 和设计时构建不更新包根。

- [包内导航](Documentation~/README.md)
- [使用契约、编译输入和失败定位](Documentation~/Usage.md)
- [生成器与分析器源码](DotNet~/AbilityKit.Demo.Moba.CodeGen)
- [契约测试源码](DotNet~/AbilityKit.Demo.Moba.CodeGen.Tests)

## 核校与限制

2026-11-25 已在源码相同的隔离副本中通过 19 项测试，未覆盖原包 DLL。仓库所有权检查单步通过；完整 `moba-codegen` gate、Unity 导入/生成结果和现有 DLL 与源码的对应关系未在本批验证。数据 reload 的提交、身份、事件及线程语义由数据库消费者定义，生成成功不保证运行时事务或业务有效性。
