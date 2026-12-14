# 协议源文件格式

协议目录与线协议结构定义各有职责：

- `Catalogs/*.protocol.yaml` 分配传输标识并定义运行时策略。
- `WireSchemas/*.wire.yaml` 定义载荷字段和序列化兼容性。

协议目录的每条 `messages` 条目可声明可选的 `displayName`，例如在 `renew-session.request` 的 `id` 下添加
`displayName: 续签会话 · 请求`。监视器优先显示此名称；省略时显示原始 `id`。只改显示名不需要提升目录修订号，
也不会改变操作码、载荷格式或兼容性基线。修改后按下文的目录编译和项目导出入口重新生成，不单独维护编辑器映射。

分组线协议结构生成覆盖已登记到协议目录的 `memorypack` 传输载荷。
仅用于 `custom-binary` 编解码器、旧版解码、临时缓冲区或进程本地持久化的类型，
仍由相应专用实现负责，不计为缺失的线协议结构。

`Catalogs/system.protocol.yaml` 是交换一个或多个协议目录通告的正式引导契约。
其动态载荷由有界的 `ProtocolCatalogAdvertisementCodec` 自定义二进制编解码器负责；
应用不应在业务协议目录中重复定义此契约，也不应将其建模为线协议 DTO。

房间状态同步中，`subscribe-fixed-baseline-state-sync`（123）使观察者采用外层快照结构版本 4。
快照操作码和 `WireStateSyncSnapshotPush` 布局不变。
有界的 `FixedBaselineStateSyncProtocol` 编解码器负责不透明的 `Payload`：
先写入 16 字节 .NET GUID，再写入小端 int64 快照 ID 和基线 ID、int32 内层结构版本，
最后附上原始玩法载荷字节。基线 ID 为零表示完整快照；非零值指向同一流代际、同一世界中的某个完整快照。
事件游标与载荷操作码保留既有含义。旧订阅者继续使用操作码 103 和原有包络。

## 分组线协议结构

规范的线协议格式将同一项目、稳定业务域 `groupId` 和 C# 命名空间下的相关类型归为一组。
文档默认值应用于所有类型，类型可单独覆盖。每个类型仍有自己的字段 ID、
保留 ID、兼容性标识和生成源文件。

```yaml
# yaml-language-server: $schema=../wire-schema.schema.json
schemaVersion: 2
projectId: abilitykit.shooter
groupId: battle
namespace: AbilityKit.Protocol.Shooter
defaults:
  memoryPackMode: sequential
  declaration: struct
  memberStyle: field
types:
  - name: ShooterPlayerCommand
    fields:
      - id: 0
        name: playerId
        scalarType: int32
        required: true
      - id: 1
        name: moveX
        scalarType: float
        required: true

  - name: ShooterInputPayload
    declaration: class
    memberStyle: property
    fields:
      - id: 0
        name: commands
        type: AbilityKit.Protocol.Shooter.ShooterPlayerCommand
        array: true
        required: true
```

省略 `defaults` 时，默认值为 `version-tolerant`、`class` 和 `property`。
`types` 中的每一项均可覆盖默认值。分组文档至少包含一个类型，且类型名在文档内必须唯一。

`groupId` 在项目内唯一，使用小写字母、数字、点和连字符。应选择职责集中的业务域，
如 `battle`、`state-sync` 或 `room.auth`。项目内共享类型归入正式的 `common` 组；
跨项目共享类型归入专门的共享项目。类型的维护归属或发布节奏不同时应拆组。
不要在同一文档中混放协议目录消息和线协议类型。

C# `byte` 字段使用 `scalarType: uint8`。自定义 `type` 通常会加入生成依赖闭包。
仅当该确切类型已由其他包拥有并编译时（例如共享值对象或枚举），才设置 `external: true`；
字段保留声明的 C# 类型，当前项目不再生成另一份定义。
不要用 `external` 掩盖缺失的项目内线协议类型。

Unity 协议工作区将分组文档展开为独立类型。保存类型时只更新对应条目，并保留同组其他类型；
`添加类型` 为所选组暂存新类型，保存时追加。检查器显示类型的最终有效设置；
文档级默认值及 `projectId`、`groupId`、`namespace` 直接在 YAML 中编辑。
导出清单按所属组记录每个生成类型。

修改协议源文件后，重新生成并检查入库产物：

```powershell
./tools/compile-protocol-catalogs.ps1
./tools/export-protocol-wire.ps1 -Projects shooter,moba,room

./tools/compile-protocol-catalogs.ps1 -Check
./tools/export-protocol-wire.ps1 -Projects shooter,moba -Check -Strict
./tools/export-protocol-wire.ps1 -Projects room -Check
```

## 房间内部 StateSync 移动载体

`WireRoomGatewayTypes.cs` 是房间内部 opaque wrapper 的声明源，`MemoryPack` 源生成器随
Protocol.Room / Unity 编译生成序列化实现；这些内部载体不属于上述业务 YAML 目录导出闭包。
修改声明后构建并运行版本布局与有界解码测试，禁止手改生成代码。

schema 5 `WireStateSyncMovementPayload` 保持原布局，只表示既有无碰撞移动证明。
schema 6 `WireStateSyncCollisionMovementPayload` 顺序为：0 固定基线 bytes、1 同次 movement proof、
2 碰撞依赖 bytes。`WireStateSyncCollisionMovementCodec` 在分配前检查两个 section 长度
（4 MiB / 256 KiB）及完整对象布局，拒绝截断与尾随。缺碰撞 section 不授予隔离移动资格，
完整空障碍 section 则是合法值；权威状态导入仍按原固定基线流程处理。

schema 7 `WireStateSyncSkillRecoveryPayload` 独立携带固定基线 bytes、同次技能输入终结证明、
MOBA 技能恢复 bytes。声明源为 `WireStateSyncSkillRecoveryCodec.cs`，由同一 MemoryPack 源生成器生成；
`WireStateSyncSkillRecoveryCodec` 在分配前核对 4 MiB 总载体与 512 KiB 技能 section 预算、布局和完整性。
它不复用 movement proof 或帧同步确认帧。可选订阅 127 绑定连接/输入代际；未订阅客户端仍使用原载体。
缺 section 不表示完整空名单；独立 MOBA 领域 section 内的显式空弹体名单才具有该含义。
版本 5/6 的固定布局与版本 7 的限长/截断/尾随拒绝由现有 `MobaProtocolWireRoundTripTests` 验证。

MOBA 碰撞 section v1 用 BinaryWriter 的小端标量：版本 int32、来源 Guid 的 16 bytes、
revision int64、stableSinceTick int32、backend int32、cellSize float32、count int32（头 44 bytes）。
每项保存 colliderId、layer、shapeType 三个 int32、position/rotation/scale 共 10 个 float32，
再依类型保存局部 Sphere(center/radius)、Aabb(min/max)、Capsule(a/b/radius) 或 OBB(center/rotation/halfExtents)。
上限为 2048 项、ID 16384、256 KiB；形状仅 World 层、ID 严格递增，有限值、几何与 Grid 重建预算
由 `MobaMovementCollisionBaseline` 预检。来源修订不替代快照 ID、输入终结或帧同步确认。
