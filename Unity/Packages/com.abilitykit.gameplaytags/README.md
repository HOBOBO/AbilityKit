# AbilityKit GameplayTags

注册点分层级标签，使用容器保存显式标签，并按层级、精确匹配或组合条件查询。本包提供模板、名称序列化和 `IGameplayTagService` 接口；按 Owner 和来源计数的服务由 Ability 包实现，独立使用标签目录和容器不需要该服务。

运行时程序集与命名空间均为 `AbilityKit.GameplayTags`，不依赖 UnityEngine。版本、最低 Unity 版本和依赖以 [package.json](package.json) 为准；本地安装可在 Unity Package Manager 中选择 **Add package from disk**。

标签管理器的 C# 导出生成 `AbilityKit.GameplayTags.Generated.ProjectGameplayTags`。升级时在原输出路径重新导出，并将原先使用生成类的代码改为引用新类型；运行时 `AbilityKit.GameplayTags.GameplayTagsLib` 保持不变。不要把旧生成文件与新生成文件一同编译。

打开管理器或使用 `New` 时，如果路径已被占用但无法加载为本包的标签库，窗口会提示具体路径，不会覆盖原文件或更新已保存的选库设置。遇到旧库请先备份并迁移，或用 `DB` 选择其他库、用 `New` 选择空路径。没有加载有效库时，编辑和导出不可用。

- [文档入口](Documentation~/README.md)
- [使用指南与示例](Documentation~/Usage.md)：注册、层级匹配、条件和可变容器。
