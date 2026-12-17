# Projectile 使用契约与接入顺序

> 文档类型：使用指南
> 适用范围：0.1.0 当前 Runtime，含单弹推进与碰撞分文件；依赖见 [package.json](../package.json)。
> 核校状态：部分核校；2026-11-30 复核整帧恢复的准备与提交边界，验证范围见文末。
> 事实基线：整帧恢复边界为 2026-11-30；其余部分沿用 2026-11-27 公共运行时及 2026-11-25 示例验收。

## 目标与前置条件

本包通过 ProjectileWorld、AreaWorld 和统一 ProjectileService 管理临时对象的运动、检测、命中策略及生命周期通知。调用方提供碰撞世界；目标、阵营、业务实体、伤害和表现由宿主接入。安装见[包入口](../README.md)。

单一逻辑驱动者提供帧号与固定步长（秒），世界尺度、速度与碰撞单位保持一致。不要让 Unity Update、项目物理系统和 ProjectileTickSystem 同时推进同一服务。

## 完整示例与预期结果

以下完整 Console 示例安排第 1 帧发射并验证命中、退出；导入第 0 帧快照后按相同输入重演。目标碰撞体是宿主前置条件，没有随本包快照重建。

```csharp
using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Combat.Collision;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Mathematics;

public static class Program
{
    public static void Main()
    {
        using var collisions = new CollisionService();
        using var service = new ProjectileService(collisions);
        var target = collisions.World.Add(
            new Transform3(new Vec3(5, 0, 0), Quat.Identity, Vec3.One),
            ColliderShape.CreateSphere(Vec3.Zero, 0.5f), layerId: 1);
        var spawn = new ProjectileSpawnParams(
            ownerId: 10, templateId: 20, launcherActorId: 10, rootActorId: 10,
            spawnFrame: 0, position: Vec3.Zero, direction: Vec3.Right, speed: 10f,
            returnAfterFrames: 0, returnSpeed: 0f, returnStopDistance: 0f,
            lifetimeFrames: 20, maxDistance: 20f, collisionLayerMask: 1 << 1,
            ignoreCollider: ColliderId.Invalid);
        var task = service.ScheduleEmit(new SingleShotPattern(), spawn,
            ProjectileScheduleParams.Once(1));
        var checkpoint = service.ExportRollback(new FrameIndex(0));
        var spawns = new List<ProjectileSpawnEvent>();
        var hits = new List<ProjectileHitEvent>();
        var exits = new List<ProjectileExitEvent>();
        for (var pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
            {
                service.ImportRollback(new FrameIndex(0), checkpoint);
                if (!service.HasSchedule(task) || service.PendingNotificationCount != 0)
                    throw new Exception("恢复未来任务失败");
            }
            spawns.Clear(); hits.Clear(); exits.Clear();
            service.Tick(1, 0.5f);
            service.DrainSpawnEvents(spawns);
            service.DrainHitEvents(hits);
            service.DrainExitEvents(exits);
            if (spawns.Count != 1 || hits.Count != 1 || exits.Count != 1 ||
                spawns[0].Frame != 1 || service.ActiveCount != 0 || service.HasSchedule(task))
                throw new Exception("调度、命中或退出不符合预期");
        }
        service.ImportRollback(new FrameIndex(0), Array.Empty<byte>());
        collisions.World.Remove(target);
        Console.WriteLine("Projectile: schedule, hit, exit, restore and replay OK");
    }
}
```

预期打印末行且不抛异常。目标没有阵营或伤害状态，例子仅验证调度、命中和服务恢复。

## 装配与唯一时钟

构造 ProjectileService 必须提供 ICollisionService。普通直线发射不需额外 provider；追踪、返程、弹射或 Actor 去重需要对应依赖。手工接入可通过 OnInit(IWorldResolver) 绑定，或直接使用 ProjectileWorld 的 setter；构造函数不自动查找宿主服务。

`ProjectileWorldModule` 注册一个 Scoped 投射物服务，不创建碰撞服务。职责接口均为同一实例的非持有别名，不能分别绑定到不同模拟实例：

| 调用方 | 优先使用 | 边界 |
| --- | --- | --- |
| 玩法 | `IProjectileGameplay` | 弹体、区域、发射任务的命令与实时查询 |
| 帧末结算 | `IProjectileNotifications` | 读取和消费分类通知，不推进模拟 |
| 宿主驱动 | `IProjectileFrameDriver` | 每个模拟步调用一次 `Tick` |
| 帧回滚 | `IProjectileRollbackState` | 导入、导出完整服务状态；不替代状态同步的局部恢复 |

`IProjectileService` 保留为聚合接口，原有普通源码调用不需要换入口。成员声明已归入职责接口；自定义实现若用显式接口方法，需改为对应职责接口并重新编译。替换默认服务时应注册 `IProjectileService`，由模块为各职责建立别名。

Entitas 宿主额外安装 `com.abilitykit.combat.projectile.entitas` 并引用 `AbilityKit.Combat.Projectile.Entitas`。`ProjectileSystemsModule` 和 `ProjectileTickSystem` 保留原命名空间，所在程序集已变更；显式安装和自动发现不能重复启用。系统优先使用 `IFrameTime`，否则使用 `IWorldClock` 与本地递增帧；后备帧不是可恢复的权威帧时钟。

不使用 Entitas 的宿主由自己的驱动调用 `IProjectileFrameDriver.Tick`。核心包的 `ProjectileWorld` 和 `AreaWorld` 不读取 Entitas 组件，也不负责安装宿主系统。

Tick 固定顺序为 schedules → AreaWorld → ProjectileWorld。调度新建的弹体可同帧移动；物理后由业务事件创建的 Area 在下一次正常 Tick 检测。不会补跑缺失物理帧，不应为补通知重复 Tick。

## 发射、运动与取消

| 入口或参数 | 当前契约 |
| --- | --- |
| `Spawn` | 立即创建，Spawn 通知帧固定为 0；参数 SpawnFrame 仍用于运行状态时间计算 |
| `ScheduleEmit` | 到期 Tick 构建发射列表，将每个 SpawnFrame 与通知帧设为当前 frame |
| `Once/Repeat/Infinite` | Count 是发射批次数；建议正数或 Infinite；非正间隔实际至少隔一个后续 Tick |
| `CancelSchedule` | 仅取消未来任务，不移除已发射对象；缺失返回 false |
| `LifetimeFrames` | 正数按实际 Tick 消耗，非正数视作无限寿命；挂起不消耗寿命 |
| `MaxDistanceResponse` | 默认 Exit；SuspendAtDestination 发 Arrival 后挂起且不能 Resume；ReturnToSource 与定时返程互斥 |
| `Despawn(id)` | 静默移除；需要 Exit 通知时用带 frame/reason 的重载 |
| `TrySetPosition/ResumeSimulation` | 返回是否成功，不能恢复已到达挂起的弹体 |

调度迟到时每次 Tick 对每个到期任务最多发一批，以下次 frame = 当前 frame + interval 继续，不补发遗漏批次。PatternProvider 返回 null 时任务保留待重试。服务保留模式对象/Provider 引用，调用方保证行为稳定。批次发完后才更新任务游标；若逐个创建时中途抛错，本任务此前已建的弹体及 Spawn 通知保留，游标尚未推进，直接重试可能重复发射。

命中默认 ExitOnHit，Pierce/Bounce 由 kind/param 和预算控制。碰撞体忽略、冷却、Actor 身份及分类响应分层处理；OncePerActor/PerLeg 需身份 provider，追踪和弹射需目标 provider。稳定选取由宿主负责。单步最多处理 8 次接触扫描，不代表无限密度穿透保证。

### 命中回调与失败

过滤器或 `IProjectileCollisionResponseResolver` 先处理候选接触；通过冷却、身份历史和本步去重检查后，接纳的命中才更新计数并入队 Hit。达到该步骤后才调用需要的 `IProjectileHitPolicy.ShouldExitOnHit`；显式 `HitAndContinue` / `HitAndStop` 不调用该策略，分别继续或强制退出。同步决策回调与帧后读到的命中通知不是同一接口。

`Tick` 不隔离这些扩展回调的异常。若策略或后续弹射目标选择抛错，Hit、计数和冷却可能已写入，但弹体还没有完成本次位置、寿命更新或移除。宿主不应把这组通知当作完整帧输出，也不应原地重跑同一帧；停止推进，按自身检查点或清理策略收敛。包不撤销已写入状态，也不补偿回调中的外部副作用。不要在这些同步回调里重入 `Tick` 或原地修改服务的活动列表。

## 通知队列与 Area 生命周期

Drain 将队列**追加**到调用方 List 并清空队列，传 null 不消费；Peek 只复制，重复调用会重复追加。复用 List 前自行 Clear。每种通知由唯一 drain 者读取后分发给多个消费者；分类队列不构成统一全序日志。

Arrival 通过 IProjectileArrivalEventSource 获取。PendingNotificationCount 统计十类临时通知，不含未来任务。通知不执行伤害、Trigger 或表现，不替宿主绑定实体。

`Drain` 转交给调用方后，服务不追踪分发是否成功，后续清理或恢复也不能撤回调用方已有的记录。`PendingNotificationCount == 0` 只说明服务队列已空，不说明调用方 List 或玩法提交已经处理完毕。

Area 使用 SpawnArea(params, frame)，正常 Tick 产生 Enter/Stay/Exit/Expire。ConsumeOnFirstEnter 的业务接纳需调用 TryConsumeAreaEnter / TryAcceptAreaEnter；候选 Enter 不等于效果已提交。ActiveCount 只统计投射物，不含 Area 和 schedules。

圆形使用球体重叠。扇形、矩形、环形要求所绑定的碰撞世界实现 `IShapeOverlapCollisionWorld`；跨帧扫掠仅限矩形，且还需实现 `IColliderBoundsSource`。不满足时生成和恢复均在写入前拒绝，不再隐式回退到球形。需要在创建业务上下文前拒绝的调用方，可以通过 `IAreaSpawnPreflight` 只读检查实际服务的能力。MOBA 自定义投射物服务如需提供非圆形区域，也应实现该端口。已知使用过回退的旧检查点需重建；现有快照无法识别原查询后端。

矩形可选 `AreaRectangleGrowth(initialWidth, initialLength, durationFrames)`，以 `Width` / `Length` 为终值，两轴可分别增长。每步先按当前尺寸检测，再推进增长；启用前也推进。居中矩形以中心扩张，前向锚定矩形从固定起点延长，宽度向两侧增加。覆盖静止目标产生普通 Enter；增长不能与跨帧扫掠合用。既有圆形半径增长不变。

矩形也可选择 `AreaRotationSweep(yawDegrees, durationFrames)`：要求 `AnchorAtOrigin=true` 和固定正宽长，`Center` 是近端支点，`Forward` 是起始水平朝向。正角从 +Z 转向 +X，范围为非零、绝对值不超过 360°。首次启用步检测起始姿态，之后经过 `durationFrames` 步到达终止姿态；区域仍按 `LifetimeFrames` 到期。`FollowOwner` 只平移支点。相邻姿态间用有限分段的保守矩形包络检测，因此边缘可能略宽于真实扫过区域；只检测本步的目标位置，不是移动目标的双向连续碰撞。扫掠候选用普通 `Enter`，不加入 `Stay` 或 `Exit` 的重叠历史；使用 `TryAcceptAreaEnter` 对同一目标角色每区域只接受一次。首版不与外扩或线性穿越合用。

端点旋转算法位于独立的 `AbilityKit.Combat.Projectile.AreaSweeps` 程序集，暂随本包交付。宿主用 `new AreaSweepCatalog(new EndpointRotationSweepExtension())` 显式安装：可传给 `AreaWorld` 或 `ProjectileService`，也可在使用 `ProjectileWorldModule` 的世界注册为实例。MOBA 默认已装配，内容配置不变。没有安装时，旋转生成及恢复会被拒绝，不会退化成固定矩形。

外部程序集可实现 `IAreaSweepExtension` / `IAreaSweep`，用 `AreaSpawnParams.sweepExtension` 指定稳定键、版本及负载。扩展只从配置、固定步数和相邻支点推导查询，不接触碰撞世界、通知或伤害；末姿态和扫掠查询使用生成时的非圆形形状类别。核心负责限量、查询、去重及结算。重复键在装配时拒绝，未知键或不支持的版本在生成和恢复写入前拒绝。当前端口不用于保留算法私有的可变状态，也未开放 MOBA 的任意扩展配置编译。

弹体的 `Block` 响应在提交普通命中前结束飞行。业务照常消费退出通知，通过 `Reason == ProjectileExitReason.Blocked` 和 `BlockerCollider` 区分格挡并取得拦截方；不增加独立队列，也不把格挡方当作普通命中目标。普通退出流程仍执行。

`AreaWorld` 持有区域、检测历史和共享认领状态；`ProjectileService` 负责在统一 Tick 内推进它、缓存通知，并把区域快照与调度和弹体快照一起恢复。宿主负责消费通知并提交玩法效果。区域快照保留活动列表的处理顺序，不按区域 ID 重排；这不等于宿主的业务结算顺序。

### 选择清理入口

| 入口 | 移除与通知边界 |
| --- | --- |
| `Despawn(id)` / `Despawn(id, frame, reason)` | 前者无新增 Exit，后者成功时入队 Exit。两者都不撤回已入队的 Spawn、Hit 等通知。 |
| `DespawnArea(id, frame)` | 玩法移除，入队 Expire，不是失败补偿。 |
| `IAreaRollbackService.CancelArea(id)` | 成功移除仍活动的区域时，删除该区域未消费的 Spawn，不新增 Expire；不撤回已入队的 Enter 等其他通知或外部效果。 |
| `CancelSchedule(id)` | 只取消该任务的未来批次，不撤回已有弹体及通知。 |
| `Dispose()` | 只清通知和调度，不清活动弹体、区域或宿主资源；不能用来重置服务。 |
| `ImportRollback(frame, null)` 或空载荷 | 静默清空本服务内的活跃对象、未来任务及队列，不产生退出或到期通知；不是新建服务或释放宿主对象的替代品。 |

关闭时先停止驱动。需要正常业务结束就显式移除并消费应处理的通知；只需静默清空时用空载荷；外部来源、碰撞体及引用仍由原所有者释放。

## 可选恢复契约

普通使用不要求回滚。启用时优先捕获整个服务；单独 ProjectileWorld 载荷不能代替服务级捕获。

| 状态 | 当前服务快照范围 |
| --- | --- |
| Projectile | 物理、分配器、身份历史、挂起/返程等；子载荷版本 18 |
| Area | 区域、重叠/边界采样、组资格、分配器、矩形增长进度和扫掠键、版本、配置、步数及认领；当前导出版本 8，已安装端点旋转时可读取 v7 的旋转条目 |
| 未来任务 | 顺序、NextFrame、Remaining、模式描述、基础参数、过滤描述、NextScheduleId；服务 envelope 版本 2 |
| 未消费通知 | 不捕获；Import 成功后清空十类通知，不补历史事件 |
| 外部依赖 | 碰撞世界、目标/provider、随机流、Actor/Cast/来源、伤害与表现由宿主恢复 |

内建 SingleShot/Burst/Fan/Scatter 支持值描述。自定义 pattern/provider 需描述与 IProjectileSchedulePatternResolver；计划发射显式 HitPolicy 实例不支持捕获，应使用可恢复 kind/param。自定义 filter 须按 key 或值描述绑定目标世界，不能静默回退默认过滤。

全量 `ExportRollback` 不要求通知队列已空，但也不会保存队列。由宿主选择一致的捕获点：在把检查点作为已完成帧之前，确认通知及其派生业务已按各自所有权处理，不能期待导入后补发。

非空服务快照仅接受当前版本并校验帧、名单和依赖；旧版拒绝。协调器预检不调用策略工厂或过滤器解析器。导入在写入服务前解析快照、构造策略、准备任务和过滤器绑定；这些步骤拒绝时保留原物理、任务、分配器和待消费通知。提交仅安装已准备的状态，成功后清空原通知，不重播事件。

该保证只覆盖本服务的准备失败，不保证提交期间的系统故障、扩展的外部副作用或跨 Provider 失败可回退。恢复失败后不要继续推进或发布通知，仍由宿主决定重建或重同步。帧同步和状态同步由会话分别选择输入重演或权威基线恢复；本包不决定同步模式，不提供输入确认或可靠事件水位。

`CaptureLocalFlightCut` / `RestoreLocalFlightCut` 是单独的受限入口，不替代全量服务快照。它只覆盖符合约束的零枚或单枚未命中直线弹体，拒绝待消费通知、调度与区域状态，导入必须面向空候选。两侧指定碰撞层没有碰撞体、过滤器正确重绑等条件由宿主保证。

## 常见问题与验证范围

| 现象 | 检查方向 |
| --- | --- |
| 一帧移动两次 | 手工 Tick、自动发现与 SystemsModule 是否重复安装 |
| 第二个消费者没有事件 | 首个已 Drain，应统一读取后分发 |
| 导入后没有历史 Spawn/Hit | 通知不恢复；按恢复状态重建投影，按宿主合同重演后续输入 |
| 自定义策略捕获失败 | 是否缺值描述/解析器，或保存不可恢复实例 |
| Dispose 后仍有活动对象 | Dispose 不清物理状态，需显式删除或空载荷导入 |

2026-11-30 在 Windows / .NET 10 Release 执行 `core-stability` 的 `Combat projectile deterministic kinematics tests` 单步，108 项通过，覆盖任务过滤器准备失败不写入、共享及任务独占过滤器的恢复。2026-11-25 的完整示例与限制探针为历史证据，本次未重跑。

源码：[服务](../Runtime/Projectile/Services/ProjectileService.cs)、[服务恢复](../Runtime/Projectile/Services/ProjectileService.Rollback.cs)、[单弹推进](../Runtime/Projectile/Runtime/ProjectileWorld.TickProcessing.cs)、[碰撞处理](../Runtime/Projectile/Runtime/ProjectileWorld.Collision.cs)。未执行 Unity GUI/Player、干净 UPM 安装、完整技能/表现/绑定恢复、跨平台确定性、压力预算或 CI；旧资料见[历史索引](../Document/README.md)。
