# AbilityKit MOBA View Runtime

`com.abilitykit.demo.moba.view.runtime` 是 MOBA 示例的客户端流程、会话与 Unity 表现运行时。它负责把运行时数据接到表现，不替代权威战斗模拟。

从项目配置的包来源安装本包，Unity 版本和依赖以 [`package.json`](package.json) 为准。接入已有 MOBA 示例时，从[客户端流程规格](Runtime/Game/App/Flow/MobaFlowSpec.md)和[使用与源码导航](Documentation~/Usage.md)确认装配与表现绑定，不用手工注册旧版 transport 或调试 Feature 代替正式装配。

- [早期专题索引](Document/README.md)：保留历史入口；跨包设计从仓库的 `Docs/design/00-index.md` 查阅。

## 本地英雄技能训练

在 Unity Editor 或 Development Build 的本地示例战斗中，打开左侧「英雄技能训练」面板：

- **技能与资源**：无冷却和无限法力默认关闭，仅对开启时的主控英雄生效。无冷却跳过常规主动技能（含大招）自身的冷却，不改变施法校验、前后摇、共享／全局冷却、充能和普攻间隔。关闭后后续施放正常计时。无限法力只免除法力支付，不补血或改动其他资源；「补满技能资源」与「重置技能冷却」各自独立。选技能槽可按等级表调整该槽的 Rank，不改变英雄等级、已有的冷却或已经开始的施法。
- **目标与场景**：输入相对主控位置的世界 X/Z 偏移，放置一个不会主动行动、但能正常承受战斗效果的敌方固定靶。「清除固定靶」不会移除原有敌方英雄。
- **观测**：显示主控英雄的最近一次命中、累计伤害、命中次数和最近施法失败原因。测连招前点「清零伤害统计」；输入目标 Actor ID 只统计该目标，留空统计全部目标。打开范围显示后，绿圈为普攻，蓝圈为指定技能槽的施法范围；留空时距离测量选最近敌方单位。切换主控或更换英雄会清空读数。

这些选项属于本地训练会话，不写入英雄配置、联机协议或回放数据。

## 联网 GM 工具

`BattleStartConfig.EnableGmTools` / `BattleStartPlanBuilder.WithGmTools` 显式控制联网工具，API 默认关闭；示例 BattleStartConfig 资产开启以便本地测试。Editor 或 Development Build 的同一工具栏展示同步模式、玩家和受控 Actor，并提供「重置技能自身冷却」。请求经正式会话输入提交，提示「已提交」不表示服务器已执行。服务器还须独立授权；客户端配置不能开启服务器权限。

FrameSync 预测会话禁用战斗中切英雄并显示原因，不自动关闭预测。StateSync 使用同一权威快照内的完整玩家绑定/Loadout 和 SkillState 基线重绑英雄与技能展示。其余本地训练直写操作仍仅限单机。

联网 HUD 复验扩展现有 `AbilityKit.Game.Test.UnitTest.MultiplayerHeadlessHeroReplacementCommand.Run`，使用 `-gmHud true -gmHudSync FrameSync`（或 `StateSync`）、`-gatewayPort`，并显式设置 `-multiplayerHeadlessResult` 和 `-logFile` 到 `local/Logs/`。该工具从 Starter 登录、建房并走正式战斗入口，读取实际 HUD 的冷却状态；不得把服务端 smoke 对账代替 HUD 验收。StateSync 验收包含施法、提前重置、再施法、两次正式英雄替换后的移动/施法及主动完整重同步；未开启服务器 GM 时仅由后续权威状态证明角色与冷却保持，不推断命令执行回执。

StateSync 玩家基线先校验版本、限长、实体代际、配置及技能关联，再沿原世界/HFSM 导入和 Tick 提交；成功后完整替换 Loadout、按认证玩家选择主控、更新技能模板并发布 SkillState。同内容重复推送不推进绑定 revision；名单中没有本地角色时清空技能按钮与待提交输入。失败不发布部分新 HUD 或推进准入游标，沿原门禁请求完整状态。正常与恢复共用消费者，不依赖历史 HeroChanged 事件；该合同不代表 StateSync 全技能本地预测已实现。

FrameSync 复验要求收到 GM Executed、后续施法 Accepted 及确认帧推进，再检查实际 HUD；另直接提交切英雄探针，要求服务器结算 Rejected 且绑定不变。针对未开启 GM 的宿主加 `-expectGmDenied true`，要求重置的 Rejected 结算和纠正后仍存在的冷却。首次施法资源加载后再采样，保留冷启动阻塞导致输入过期的稳定性边界。旧版无参数工具的帧同步切英雄路径不具备本批 Lifecycle 资格，不作为验收入口。
