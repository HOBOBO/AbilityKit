# AbilityKit Battle Template World Adapter

将平面战斗模板接入 `WorldManager` 的可选纯 C# 适配包。已有宿主负责登记、调度和销毁世界；只想运行单场战斗时，无需安装本包。

- Unity：提供 [包声明](package.json) 中的依赖及其传递依赖，然后在 Package Manager 中导入 **Managed Battle Quickstart**。
- .NET：引用 `AbilityKit.Ability.Template.World` 程序集。示例的主体同样可由 .NET 宿主运行。
- 入口、固定步、每局服务与失败处理见[使用指南](Documentation~/README.md)。
