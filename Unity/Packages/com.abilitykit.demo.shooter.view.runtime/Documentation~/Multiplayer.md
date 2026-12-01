# Shooter 正式联机接入

> 文档类型：使用指南
> 适用范围：`com.abilitykit.demo.shooter.view.runtime` 的正式多人示例入口，Unity 和依赖见 [package.json](../package.json)。
> 核校状态：部分核校；对照了场景、配置、Room 交接、开战前置、加载取消与重开、退出、StateSync 恢复及观战入口边界，未实测独立安装和真实联机。
> 事实基线：2026-11-27

## 前置条件

- 本包提供 [Shooter 场景](../Scenes/ShooterDemoGameplayScene.unity)、正式多人 Root 和客户端会话，不提供登录 UI、Starter 场景或服务端。使用示例入口需另外装配 Starter，并准备已注册 Shooter 玩法的 Host 和 Room Gateway；仅安装本包不能开始多人对局。
- 将 Starter 和 Shooter 场景纳入启动工程。多人入口须在登录后选择 Multiplayer 的 `shooter-multiplayer` 组合；只打开 Shooter 场景或在 Editor 中运行本地矩阵不会产生已认证的启动请求。

## 从房间进入战斗

1. 在 Starter 登录并进入 Shooter。已有活跃房间时客户端先尝试恢复；没有活跃房间时进入房间列表。
2. 两个不同账号连接同一个 Gateway。第一个账号 `Create Room`，第二个从列表 `Join`；看成员状态，必要时手动 `Ready`，由房主在 `Start Match` 可用时开始。包内的 [正式玩法配置](../Configs/ShooterMultiplayerProfile.asset) 启用了自动准备和满足条件后的自动开始；它不会替代第二位成员或跳过 Loading。
3. 等待双方 Loading 完成、Room 进入战斗，再由客户端完成原房间的战斗连接。不要以进入房间、Loading 达到 100% 或服务器接受基线请求代替基线应用成功。

## 开战前置与排错

- 在房间大厅确认成员数达到该房间的最低人数、所有成员均显示 `Ready`，并检查是否仍有人标为 `Offline`。Shooter 的正式界面不要求选英雄或配阵容。示例配置会自动准备和开始；需要手动开始时，由当前 `Role: Owner` 在 `Start Match` 可用后操作。
- 房主断线但仍有在线成员时，房主可迁移给最早加入的在线成员。原房主若还在名单中且显示 `Offline`，新房主接管后仍不能开战；原房主重连也不会自动夺回已转移的房主身份。主动离房则会移除该成员，重新核对人数和角色。
- 按钮可点仅表示本地仍在大厅、不忙且当前快照允许该房主发起。若出现 `Error`，先看最新房主、在线状态和 Ready，再判断是否因房间版本变化而拒绝；等待房间状态更新后再决定是否重试。出现加载界面才表示已进入加载，并非战斗已就绪。

界面与按钮条件见[正式多人控制器](../Runtime/Unity/PlayMode/ShooterFormalMultiplayerController.cs)。

## 取消加载与重开

1. 房主在加载资源或等待战斗时可见 `Cancel Loading`。服务端只在房间仍为 `Loading` 时接受；如果最后一名成员的完成上报已将房间推进到 `Starting`，即使本地按钮还在也不能取消。取消加载不是 `Leave Room`，不会让成员主动退房。
2. 成员应看房间是否回到 `In lobby`，不要只看房主的取消请求已经返回。观察到房间回退时，界面会提示取消、超时或成员离开，并停止等待旧一轮战斗；进度消失不代表 `Ready` 被清空。
3. 房主点过取消后，当前房间流程会抑制自动开始；回到大厅、`Start Match` 可用时由房主手动重开。成员按新一轮重新完成加载上报，旧一轮的 `100%` 不能复用。若取消失败，先看房间阶段和当前房主；若是房间版本已变化，等界面更新后再决定是否重试。

源码入口：[正式多人控制器](../Runtime/Unity/PlayMode/ShooterFormalMultiplayerController.cs)和[房间会话控制器](../Runtime/Client/Room/ShooterRoomSessionController.cs)。

## 离开房间或返回 Starter

| 所在位置 | 操作与预期 |
| --- | --- |
| Lobby / Loading 房间页 | `Leave Room` 发送离房请求，成功后刷新房间列表；此时点 `Back` 则在离房成功后返回 Starter。若请求失败，先看 `Error` 和房间当前阶段，不假定成员已退出。 |
| 房间列表或战斗交接失败页 | `Back` 在没有可离开的房间会话时只清理本地流程并返回 Starter，并不代替离房请求。 |
| 正在运行、未暂停的战斗 | `Disconnect and Return` 停止本地战斗会话并返回 Starter，不发送战斗中的 `Leave Room`，也不关闭房间或销毁服务端战斗。 |

按钮分支见 [正式多人控制器](../Runtime/Unity/PlayMode/ShooterFormalMultiplayerController.cs)，离房请求与本地状态见 [房间会话控制器](../Runtime/Client/Room/ShooterRoomSessionController.cs)。

## 断线后恢复战斗

- 在 `Battle Control (Sync Demo)` 中点 `Pause Client` 模拟断线：客户端停止接收和提交，服务端战斗继续。点 `Resume & Refresh` 重连原房间并等待客户端应用权威全量快照。真实 socket 断开时，[远端 PlayMode 宿主](../Runtime/Unity/PlayMode/ShooterRemoteStateSyncPlayModeHost.cs) 会有限次自动恢复，先查日志中的 `Session restore attempt` 与异常。
- 若此前从战斗返回或重启客户端，从 Starter 用原账号、原区服重新进入。客户端查询活跃房间并尝试接回；没有可恢复的房间时回到列表。`Retry Battle Connection` 只在战斗交接失败页重试原房间，不是新建房间或战斗内的通用重连按钮。
- 按顺序确认：仍有原房间成员身份 → 重新绑定战斗订阅 → 权威全量快照实际应用并恢复输入。已连接、已进房或全量请求已接受都不是最终判据。服务端的整房间遗弃宽限不是每位玩家的重连期限。

## 观战与参战的区别

- 正式 Starter → Shooter 多人界面没有独立观战入口。[房间列表](../Runtime/Unity/PlayMode/ShooterFormalMultiplayerController.cs)的 `Join` 是参战加入请求；仅在列表有空位时可点，是否接受晚加入仍由服务端决定。用原账号重新进入时走活跃房间恢复，不是观战。
- StateSync 的 observer 是战斗状态的推送订阅，不等于观战身份。现有死亡玩家仍可能通过原订阅看到世界变化；这是参战账号的状态投影，不是旁观账号的入场方式。

## 排错

| 现象 | 先查什么 |
| --- | --- |
| `Authentication required` | 从已登录的多人 Starter 重新进入；检查场景、组合 Profile 和请求是否送到 [`ShooterFormalMultiplayerController`](../Runtime/Unity/PlayMode/ShooterFormalMultiplayerController.cs) |
| 无法开始或一直 Loading | 查 Room 成员、Ready、房主身份和本次 Loading 的进度，不用本地模拟玩家代替 Room 成员 |
| `Battle connection failed` | 查看错误，确认仍有原房间成员身份和有效登录；重试针对原房间，不自动新建 |
| `Resume failed` 或自动重试耗尽 | 对照原账号、区服和房间 ID，再区分恢复房间失败、战斗订阅失败或全量应用失败；返回 Starter 重进也不保证原房间仍存在 |
| 等待初始全量基线超时 | 区分全量请求被拒绝、等待推送超时和快照没有应用；晚加入或重连的显式基线等待见 [初始全量同步](../Runtime/Unity/PlayMode/ShooterInitialFullStateSyncCoordinator.cs) |

本页只说明既有示例接入，不承诺其他宿主或同步策略同样装配。无服务端的 [程序化验收](README.md) 不是该链路的端到端验证。
