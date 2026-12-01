# com.abilitykit.base.editor

面向 Unity 编辑器的共享基础设施：模块注册、诊断、文档会话、导出、状态存储和 UI 基元。Unity 版本及直接依赖见 [package.json](package.json)。

- 领域编辑器引用 `AbilityKit.Editor.Platform`；共享平台程序集不引用领域或运行时程序集。
- `AbilityKit.Base.Editor` 保留对象池监视器和旧标签资产兼容代码。包依赖 Core 是为了读取对象池快照，不是 Platform 的运行要求。
- 时间线预览由 `com.abilitykit.actioneditor.impl` 提供，不随本包安装。

接入边界见[包内设计](Document/BaseEditor基础编辑器工具模块开发设计文档.md)。
