# AbilityKit Ability Template

独立的平面实时技能战斗模板。宿主按固定步驱动，不需要接入 MOBA 示例、Unity 表现或传输层。

## 快速接入

- 仓库内 .NET 工程引用 `AbilityKit.Ability.Template` 项目，使用现有 .NET 10 构建链。
- Unity 包入口与直接依赖见 [package.json](package.json)。依赖可解析后，从 Package Manager 导入 `Squad Encounter Quickstart` 体验单位装配，或导入 `Area Buff Quickstart` 体验区域与 Buff，按[使用指南](Documentation~/README.md)运行。
- 通过 `BattleWorldDefinition` 校验并复用单位、技能与效果配置，用 `CreateWorld()` 创建独立对局。装配边界和各模块维护入口见[使用指南](Documentation~/README.md#装配与所有权)及[源码导航](Documentation~/README.md#源码导航)。
- [完整用例](Samples~/AreaBuffQuickstart/AreaBuffQuickstart.cs)只使用模板公共 API，演示固定步移动、施法扣费、减防、弹体与直击伤害、治疗及击杀清理。调用方负责持有并释放世界。

当前为预览版，已交付固定步直线移动、直击、直线投射物、命中派生圆形区域、护甲 Buff、单一施法资源与直疗；未包含导航、多资源、自动回能、Jobs/Burst 或同步恢复。API 尚未冻结。
