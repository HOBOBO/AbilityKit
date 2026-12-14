# com.abilitykit.network.sdk

> 文档类型：使用指南
> 事实基线：2026-11-25，当前包源码。
> 核校状态：部分核校；覆盖下述装配、所有权和失败边界，平台与真实部署验证另述。

安装入口见[包 README](../README.md)。除标为完整本地示例的代码外，其余均是装配片段，省略的 handler、codec、工厂与 dispatcher 必须由应用提供。

> AbilityKit 多人联网 SDK 的组装根与连接生命周期持有者。它不绑定房间、战斗或具体网络协议，而是把 `ITransport` / `IConnection` 组装为稳定的请求、响应、推送与重连入口。

- **版本**：0.1.0（Beta）
- **程序集**：`AbilityKit.Network.Sdk`（纯 C#，`noEngineReferences`）
- **直接依赖**：`com.abilitykit.network.runtime` 与 `com.abilitykit.protocol`，版本以 [package.json](../package.json) 为准
- **公共类型**：`NetworkSdkBuilder`、`NetworkSdkClient`、`NetworkProtocolAgent`

## 一、能力定位与非目标

```text
ITransport        TCP / InMemory / LiteNet / WebSocket 等原始字节通道
  ↓
IConnection       成帧、心跳、重连、派发（通常为 ConnectionManager）
  ↓
NetworkSdkClient  连接生命周期 + 单一 RequestClient + 统一事件
  ↓
能力包            network.room / network.battle / 游戏协议适配层
```

本包负责：

- 选择 transport factory 或 connection factory，并建立明确的所有权。
- 持有一条 `IConnection` 及一个 `RequestClient`。
- 转发生命周期、数据包、服务端推送、踢下线和重连事件。
- 为房间、战斗等上层能力提供共享连接和共享请求序号空间。

本包不负责：

- 房间、匹配、战斗协议及 DTO 编解码。
- 选择服务端监听协议，或保证任意客户端 transport 都已有配套服务端。
- 自动驱动 `Tick`，也不隐式切换到 Unity 主线程。
- 为传入或收到的 `ArraySegment<byte>` 提供长期存储所有权。

## 完整本地延迟工厂示例

此例不打开连接、不访问网络，只验证 Build 不提前创建 transport。

```csharp
using System;
using AbilityKit.Network.Runtime;
using AbilityKit.Network.Sdk;

int created = 0;
using var sdk = new NetworkSdkBuilder()
    .UseTransportFactory(() =>
    {
        created++;
        return new TcpTransport();
    })
    .Build();
if (created != 0)
    throw new InvalidOperationException("Build 不应提前创建 transport");
```

## 二、Builder 装配与所有权

`NetworkSdkBuilder` 有两条互斥装配路径，后设置的 factory 会清除先设置的 factory：

| 路径 | Builder 行为 | 创建时机 | 所有权 |
|---|---|---|---|
| `UseTransportFactory` | SDK 创建 `ConnectionManager` | connection 在 `Build()` 创建；transport 在 `Open()` 或每次重连时创建 | SDK 拥有 connection；connection 拥有每次 factory 返回的 transport |
| `UseOwnedConnectionFactory` | SDK 直接使用 factory 返回的 `IConnection` | 每次 `Build()` 调用 factory | SDK 拥有并最终释放 connection |
| `UseConnectionFactory` | `UseOwnedConnectionFactory` 的兼容别名 | 同上 | 同上，不是 borrowed connection |

关键契约：

1. Builder 可重复 `Build()`；每次都必须获得独立 connection，不能让多个 client 共享同一个有状态连接实例。
2. transport factory 是延迟执行的。仅 `Build()` 不会创建 socket transport；首次 `Open()` 及后续重连会分别创建新实例。
3. transport 路径的每次 `Build()` 都创建独立 `ConnectionOptions`；`ConfigureConnection` 可调用多次，配置委托按注册顺序累积。
4. 未配置任何 factory、factory 返回 `null` 或 client 构造失败都会立即失败；构造过程中已取得的 connection 会被释放。
5. `ConfigureConnection` 和 `UseDispatchers` 只作用于 SDK 创建的 `ConnectionManager`，不会改写外部 connection 的内部策略。`UseDispatchers(callback, io: null)` 默认让 IO 使用同一个 callback dispatcher；队列 dispatcher 仍需宿主泵送，不能代替 Tick。
6. 默认响应解码为 `RawRequestResponseEnvelopeCodec`；Gateway 状态码包络需显式配置，不能把任意响应正文当成相同格式。`ObserveTraffic` 不接受外部 connection source，Build 时会拒绝该组合。

```csharp
var sdk = new NetworkSdkBuilder()
    .UseTransportFactory(() => new TcpTransport())
    .ConfigureConnection(options =>
    {
        options.EnableReconnect = true;
        options.ReconnectMaxAttempts = 5;
    })
    .UseDispatchers(callbackDispatcher, ioDispatcher)
    .Build();
```

若外部框架已经提供 `IConnection`，使用 owned connection 路径：

```csharp
var sdk = new NetworkSdkBuilder()
    .UseOwnedConnectionFactory(CreateGameFrameworkConnection)
    .Build();
```

## 三、Client 生命周期

`NetworkSdkClient` 持有且只持有一条 connection 和一个 `RequestClient`。房间能力通过 `CreateRoomClient()` 复用这条请求链，不应再创建第二套 request tracker。

### 多项目 Host 的 Client Hub

多项目宿主可使用 `NetworkSdkClientHub` 管理可复用的 SDK 客户端。键由 `projectId`、`role`、`instanceId` 组成；同键复用同一个 `NetworkSdkClient`，不同 role 永远不会合并。

```csharp
using var hub = new NetworkSdkClientHub();
using var room = hub.Acquire(
    new NetworkSdkClientKey("abilitykit.moba", "room", "primary"),
    roomBuilder);
using var battle = hub.Acquire(
    new NetworkSdkClientKey("abilitykit.moba", "battle", "primary"),
    battleBuilder);
```

lease 释放只减少使用计数，不会自动关闭连接；键的各部分去除首尾空白后按区分大小写的 ordinal 规则比较。`Remove` 要求没有活动 lease；`Remove(dispose: false)` 后调用方接管释放责任。Hub Dispose 先清空注册并标记已释放，再依次释放 client；某个 client 抛错可能使后续 client 未获释放，不能视为聚合清理保证。房间和战斗是否共享连接由宿主显式选择。

```text
Build
  → Open / OpenIfDisconnected
  → Connected
  → Tick + SendPacket / SendRawRequestAsync
  → Close（允许以后再次 Open）
  → Dispose（终态）
```

- `Open(host, port)` 委托给底层 connection；默认 ConnectionManager 校验非空 host 与 1..65535 端口，自定义 connection 自行约定。`OpenIfDisconnected` 自身也校验 endpoint。
- `OpenIfDisconnected` 只在当前状态为 `Disconnected` 时调用 `Open` 并返回 `true`；其他状态返回 `false`。
- `Tick(deltaTime)` 必须由宿主持续推进。默认 `ConnectionManager` 的心跳检测、重连等待和重连尝试都依赖它。
- **`Tick` 的 `deltaTime` 必须是真实墙钟时间**。心跳超时/重连计时直接累加该 delta —— 若宿主以快于墙钟的速率空转 Tick（如 fast-forward 的 console/回放宿主每空转一次喂固定 0.033），心跳计时会被加速数十倍，任何一次短暂的服务端等待（如战斗初始化阻塞响应 ~1.6s）都会被误判为心跳超时而断连。快进宿主应改用 `Stopwatch` 实测的真实间隔喂 `Tick`（参考 `AbilityKit.Demo.Moba.Console` 的 `StateSyncAdapter.Tick`）。
- `Close()` 关闭当前连接，但不释放 client；调用者仍可再次 `Open`。
- `ResetReconnect()` 仅在底层实现 `IReconnectableConnection` 时有效，否则抛出 `NotSupportedException`。
- `Dispose()` 是终态且幂等；之后 `Open`、`Tick`、发送和重连操作抛 `ObjectDisposedException`，`Close()` 则保持 no-op。

释放顺序是契约的一部分：

1. 标记 client 已释放并退订 connection 事件。
2. 释放 `RequestClient`，让所有 pending request 失败完成。
3. 调用 connection `Close()`。
4. 即使 `Close()` 失败，也在 `finally` 中调用 connection `Dispose()`。
5. 前述步骤成功后清空 client 对外事件。

失败边界：自定义 request client 在第 2 步抛错会跳过 connection 清理；第 3/4 步异常也会跳过最后的事件清空。由于一开始已置为 disposed，重复 Dispose 不会补偿未完成步骤。宿主须记录释放错误，不能依赖无条件完成全部清理。

## 四、请求、推送与缓冲区

- `SendPacket` 发送原始信封，不创建请求跟踪项。
- `SendRawRequestAsync` 分配 seq，并按 seq 配对响应；超时、取消、断线、错误或 client 释放都会结束 pending task。
- `RequestClient` 在完成请求 task 前复制响应 payload，因此成功返回的请求响应可在回调结束后继续持有。
- `PacketReceived` 与 `ServerPushReceived` 是同步透传边界。TCP 和 WebSocket 对较大接收块会使用池化数组，并在事件回调返回后归还；业务若需异步处理或长期保存，必须在回调内复制 payload。
- `ITransport.BytesReceived` 同样不承诺底层数组的长期所有权。自定义 transport 应明确自己的回调线程和缓冲区生命周期。

## 五、线程与派发边界

未调用 `UseDispatchers` 时，callback dispatcher 和 IO dispatcher 都是 `InlineDispatcher`。这意味着事件可能直接发生在 transport 的 IO 线程：

- `TcpTransport` 和 `WebSocketTransport` 的接收循环运行在后台 task。
- `LiteNetTransport` 使用 `UnsyncedEvents = true`，由 LiteNetLib 内部线程触发事件。
- `InMemoryTransport.Send` 在调用线程同步触发对端事件。

Unity 业务若访问场景对象或 UI，应注入主线程 callback dispatcher。IO dispatcher 可独立配置，但不能假设所有回调天然位于 PlayerLoop。

## 六、Transport 选型与证据边界

| Transport | 包 / 实现 | 当前验证 | 当前采用与限制 |
|---|---|---|---|
| TCP | `network.runtime/TcpTransport` | SDK 有契约测试；Orleans 有 TCP smoke 链路 | Room、Battle、Moba、Shooter 的默认或实际运行路径；未发现客户端 transport 级独立真实 socket 回环测试 |
| InMemory | `network.transport.inmemory` | linked-pair 同步回环测试；另有一条较弱的 SDK 集成测试 | 面向进程内测试；不模拟 socket、延迟、丢包、乱序、线程切换或真实断网 |
| LiteNet | `network.transport.litenet` | 本机 LiteNetLib UDP echo round-trip | 客户端候选实现；未发现 AbilityKit LiteNet/UDP 服务端网关和生产消费者，未做真实弱网或性能对比 |
| WebSocket | `network.transport.websocket` | 本机 `HttpListener` echo round-trip；Unity WebGL JavaScript bridge；Orleans Gateway 服务端路径/帧协议/生命周期契约测试 | 客户端候选实现；WebGL 需要浏览器允许的 `ws/wss` endpoint。Orleans Gateway 已注册可配置服务端，但默认关闭，仍未形成生产默认链路 |
| KCP | `network.transport.kcp`；`network.host.kcp` | KCP client/server UDP echo；listener + channel 回环测试 | 可选可靠 UDP 通道；客户端和服务端需配置相同 `ConversationId`，保留 ET 派生实现版权声明并核对上游许可 |
| GameFramework bridge | `gameframework.network` 的 `IConnection` 适配 | Shooter 接入路径存在 | 走 connection factory，不是 `ITransport` 实现 |

不能从“实现存在”或“本机 echo 测试通过”推导生产成熟。TCP 有仓库业务运行时消费者；各可选 transport 的独立局部测试不代表同等级部署证据。本表中的历史 smoke 或其他 suite 描述为入口线索，本轮实际执行范围以下文为准。

## 七、失败矩阵

| 场景 | 可见行为 | 调用方责任 |
|---|---|---|
| 未设置 factory / factory 返回 `null` | `Build()` 抛异常 | 启动期完成装配自检 |
| 非法 host 或 port | `Open` / `OpenIfDisconnected` 抛参数异常 | 在配置边界校验 endpoint |
| 尚未连接时发送 | 底层 connection/transport 抛错 | 以 `State` 或 Connected 事件门控发送 |
| 请求超时或取消 | request task 失败或取消 | 区分可重试业务与不可重试业务 |
| 断线、transport error、Dispose | pending requests 统一失败 | 不要让业务 task 无限等待 |
| 重连耗尽 | `ReconnectExhausted` 事件 | 切换到登录恢复、会话重建或退出流程 |
| 回调访问 Unity 对象 | 默认可能发生在线程池或 IO 线程 | 注入主线程 dispatcher |
| 回调后继续持有推送 payload | 池化缓冲区可能已复用 | 在同步回调内复制所需数据 |
| 客户端 transport 无配套服务端 | 连接失败 | 同时交付并验收对应服务端监听端 |

## 八、最小接入

```csharp
using var sdk = new NetworkSdkBuilder()
    .UseTransportFactory(() => new TcpTransport())
    .ConfigureConnection(options => options.EnableReconnect = true)
    .Build();

sdk.ServerPushReceived += (opCode, payload) =>
{
    // 需要跨回调保存时，在这里复制 payload。
};

sdk.Open(host, port);

// 宿主主循环持续调用：
sdk.Tick(deltaTime);

var response = await sdk.SendRawRequestAsync(MyOpCodes.Login, requestPayload);
```

替换 transport 只保证客户端上层装配不变，不保证目标平台和服务端已经具备对应协议。选择 LiteNet 或 WebSocket 前，必须同时验证服务端监听、部署网络、TLS/代理、断线恢复和目标平台运行时。

## 九、采用证据与未覆盖范围

证据分级采用 E0-E5：E0 源码、E1 Sample/Editor、E2 业务运行时、E3 自动测试、E4 Smoke/Acceptance、E5 CI/发布门禁。

- SDK Builder/Client：Room、Battle、Moba、Shooter 有 E2 运行时消费者；`AbilityKit.Network.Sdk.Tests` 提供 E3 生命周期和请求契约测试。
- TCP：仓库 Room/Battle 与示例有消费者（E2）；本轮未重跑 Orleans smoke，没有新增 E4 部署结论。
- InMemory、LiteNet：实现为 E0，独立回环测试为 E3；未发现 AbilityKit 生产消费者，不标记 E2。
- WebSocket：客户端、WebGL bridge 和 Orleans Gateway 服务端实现为 E0，独立回环与 Gateway 服务端契约测试为 E3；默认关闭，未发现 AbilityKit 生产消费者，不标记 E2。
- KCP：客户端、服务端 listener/channel 和 UDP 回环测试为 E0/E3；尚未标记生产链路，且 ET 派生源码需遵循其仓库许可证。
- 本轮 SDK suite 149/150 通过（E3）：`Modules_CoverEveryBuiltInCatalogMessage` 对 `abilitykit.room` 失败，缺少 `subscribe-state-sync-movement-proof.request/response` 两条诊断 decoder；该失败在文档改动前已复现。不能声称诊断模块覆盖全部当前 catalog。
- 本轮选定网络 suites 合计 307/308；可选 transport 的五项本地回环（InMemory、LiteNet、WebSocket、KCP client、KCP host）各通过 1 项。未执行完整 network-sdk gate、Unity、WebGL、真实弱网或正式部署，未形成新的 E4/E5 结论。
- Traffic/editor 工具与所有业务同步组合未逐项核校；源码存在不代表本轮已验证。

## 十、源码阅读路径

1. [NetworkSdkBuilder](../Runtime/NetworkSdkBuilder.cs)：factory 互斥、延迟实例化和构造失败释放。
2. [NetworkSdkClient](../Runtime/NetworkSdkClient.cs)：事件转发、单一 RequestClient 和 Dispose 顺序。
3. `network.runtime/Runtime/Network/Runtime/ConnectionManager.cs`：连接、心跳、重连和 dispatcher。
4. `network.runtime/Runtime/Network/Runtime/RequestResponse/RequestClient.cs`：seq、pending task、响应复制和失败收敛。
5. `network.runtime/Runtime/Network/Abstractions/ITransport.cs`：自定义传输的最小契约。
6. 仓库 `src/AbilityKit.Network.Sdk.Tests/`：Builder/Client 的可执行契约；不作为发布包内路径。

## 十一、相关

- 房间会话：`com.abilitykit.network.room`
- 战斗数据面：`com.abilitykit.network.battle`
- 传输与连接原语：`com.abilitykit.network.runtime`
- 可选传输：`com.abilitykit.network.transport.inmemory`、`com.abilitykit.network.transport.litenet`、`com.abilitykit.network.transport.websocket`
- 多人接入清单：`Docs/design/07-NetworkSynchronization/07-MultiplayerSdkIntegrationGuide.md`
## 十二、强类型协议 Agent

`NetworkSdkClient.CreateProtocolAgent(codec)` 在现有连接与请求链上提供强类型协议收发。`codec` 实现 `INetworkProtocolCodec`；Agent 借用 SDK，持有自己的推送订阅；应先释放 Agent 再释放 SDK。释放 Agent 不结束已经发出的 RPC，也不关闭 SDK。

新项目可由 catalog 编译器生成域级 `XxxProtocolClient`，将 catalog/message id 和泛型参数隐藏在生成代码中；通过 `NetworkSdkBuilder.UseRawResponseBody()` 使用无 envelope 的通用协议，使用既有 Gateway envelope 的项目则显式使用 `TcpGatewayRequestResponseEnvelopeCodec`。详见仓库根目录 `Docs/ProtocolNetworkCodegenGuide.md`。

```csharp
using var agent = sdk.CreateProtocolAgent(codec);
var response = await agent.RequestAsync<MyRequest, MyResponse>(
    catalog, "my.catalog", "login.request", request,
    cancellationToken: cancellationToken);
using var pushes = agent.Subscribe<MyPush>(
    catalog, "my.catalog", "state.push", OnPush);
```

Catalog 重载校验消息方向、载荷类型和请求响应映射；动态路由可直接传 OpCode。推送订阅通过 `IDisposable` 释放，解码或回调失败通过 `PushDispatchFailed` 报告，不中断其他订阅者。回调仍遵循 SDK 的 dispatcher 配置。Room 协议使用 `sdk.CreateRoomClient()`，其内部已使用 Agent，无需业务再创建一个。

## 十三、在 Unity 中排查本地协议

从 **Window → AbilityKit → 网络流量监视器** 打开工作台。先启动接入 `NetworkTrafficMonitor.Default` 的自有本地会话并触发一次协议操作。连接和路由页有数据，并不代表应用已接入流量采集。

1. **收发记录**：用「全部方向 / 仅接收 / 仅发送」切换方向，可叠加协议匹配状态、角色、协议名或连接；`操作码:42` 和 `序号:99` 按字段精确匹配，也兼容 `opcode:42` 和 `seq:99`。`Ctrl/Cmd+F` 聚焦搜索，选中记录后可用上下方向键浏览。手动选择或滚动会退出跟随。暂停只冻结视图，后台仍采集、采样或覆盖旧记录。
2. **协议概览**：按方向、目录和协议身份汇总已采集流量。点一组可查看对应包；收发记录页可单独清除这项精确筛选。
3. **定位和详情**：流量图以当前筛选的最新包为右端，展示之前 30 秒的收发包数或载荷字节数，点击柱子定位记录。拖动列表和详情之间的分隔线调整宽度，双击恢复默认比例。详情支持定位同一连接代次或同一连接代次的同序号记录；后者不是请求响应配对。未知、不唯一或标记敏感的协议不在窗口展示原始预览。JSON 默认导出当前筛选的脱敏正文，不附原始字节。
4. **拦截队列**：仅在自有本地运行会话开启。只挂起已接入拦截的发送包；请求计时不会暂停。队列可按消息、连接、协议目录、`操作码:42`、`序号:99` 或收藏筛选；筛选只影响显示，不改变拦截范围，「全部丢弃」仍作用于整条队列。停止拦截只对新包生效，已有队列仍需处理。十六进制编辑只修改正文；还原不会改变原包，释放后不保证服务端已接受。
5. **从模拟定位协议**：独立网络状态模拟器中的「查看协议候选」按方向、操作码和序号定位本地采集记录，保留当前暂停状态。候选可能来自不同连接；按角色、连接代次和时间核对，不把候选当作投递回执。采样、缓冲覆盖或上游丢弃都可能使记录缺失。
6. **扫读异常与挂起包**：流量图顶部的红线表示存在未匹配记录，黄线表示存在匹配多义的记录；可悬停查看两类数量，收发列表也有对应标签。两者都不是丢包。拦截队列用黄色标签提示挂起数量和每包等待时长，时长不代表请求超时倒计时。

如果同一连接同时承载多个协议目录，在流量采集选项中设置主 `CatalogId` 和 `AdditionalCatalogIds`，并注册这些目录的正文解码器。工作台只在该名单内依据包头匹配；有多个候选时不猜测正文。详情会区分连接主目录和实际匹配目录；导出对应 `catalogId` 和 `resolvedCatalogId`。带标志的传输心跳独立显示，不计作未知协议。已匹配但无法解码时，检查详情提示的解码器缺失、预览截断等原因，而不是补加操作码映射。

监视器优先显示协议目录的可选 `displayName`，搜索同时接受显示名和原始协议 ID。「包头与协议」保留原始 ID；没有显示名的协议直接显示原始 ID。名称只影响编辑器展示，不参与协议匹配或流量 JSON 导出。

## 十四、使用网络状态模拟器

从 **工具（Tools）→ AbilityKit → 网络 → 网络状态模拟器** 打开，也可从协议工作台工具栏打开。进入运行模式后，选择项目明确接入的测试连接。只有一个目标时初次自动选中；当前连接退出后，不会把草稿自动应用到其他连接。

双向预设模拟延迟、抖动和带宽，不主动丢包或乱序。也可独立设置发送、接收的基础延迟、抖动、丢包、乱序和带宽。滑杆上限只约束基础延迟与抖动；点「应用自定义参数」才会修改所选连接。可限定一个操作码，其余协议通常直通。主动丢包或乱序可能导致请求超时、同步等待或断开。

「模拟概况」分别显示最近一次收发实际在本地模拟器等待的时间，不是网络往返时延。切换配置后，新包使用新规则，旧包仍按原计划投递；未开启乱序时，新包不会越过切换前仍在队列中的同向包。关闭模拟会清空队列，关闭窗口不会关闭模拟。

接入已有 `ConnectionManager` 时，由会话所有者创建一个 `NetworkConditionBinding`，在连接所属线程调用 `AttachForDiagnostics(connection, "连接名称")`，并于会话结束时调用 `Detach()`。仅需配置能力而不希望在工具展示时，可用 `Attach(connection)`。不需要扫描网络或另开代理；工具只改变对应连接的协议包投递，不修改项目的同步、回滚或重连策略。
