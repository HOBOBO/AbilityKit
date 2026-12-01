# 碰撞查询系统设计

本文说明 AbilityKit 当前碰撞包的代码结构、设计目的和使用边界。文中的“当前实现”以仓库中的接口、实现和测试为准；尚未接入运行时的能力单独列在演进章节，不作为现有契约。

> **文档类型：Canonical 设计**
> **事实基线：2026-11-27，公共 Runtime 与同源 .NET 工程；MOBA 适配保留原基线。**
> **核校状态：部分核校；本批复核查询能力、结果顺序、容量及生命周期，不重验项目消费者。**
> **适用范围：`com.abilitykit.combat.collision.abstractions` 公共查询原语；MOBA Actor 同步、Motion、Projectile、Area 与 Navigation 适配属于消费者策略。**

独立安装、完整调用与排错见[包内使用指南](../../../Unity/Packages/com.abilitykit.combat.collision.abstractions/Documentation~/Usage.md)。本文持有宿主/几何/广相/业务消费者之间的所有权和设计约束，不复制操作手册。

## 一、系统定位

| 层次 | 本文结论 |
|------|----------|
| 当前实现 | 公共包提供 Collider 生命周期、几何窄相、Naive/Grid 世界和层过滤；Dynamic Tree 尚未成为可选世界后端 |
| 规范目标 | 所有广相必须候选完整、容量可诊断、层协议一致，并由同一契约测试矩阵约束 |
| 示例策略 | MOBA 负责把 Actor/Projectile/Area/Navigation/Motion 语义映射为 ColliderId 与查询参数，不反向进入公共碰撞实体模型 |

`com.abilitykit.combat.collision.abstractions` 提供一套与 Unity Physics 解耦的几何查询能力。它管理碰撞体的几何状态，执行射线、重叠和扫掠查询，但不拥有 Actor、移动规则、技能目标选择或表现对象。

这层拆分主要解决三个问题：

1. 战斗逻辑可以在纯 .NET 测试、控制台示例和服务端进程中复用同一套查询语义。
2. 碰撞体数据与业务实体解耦，ECS 或其他宿主只需维护 `ColliderId` 映射。
3. 广相筛选和窄相计算可以分别演进，不要求上层调用方感知具体空间索引。

当前模块不是通用物理引擎。它不负责刚体积分、碰撞约束求解、反弹、摩擦或 Unity Collider 同步，也没有完整的连续碰撞检测框架。

## 二、职责与所有权

碰撞系统的调用关系如下。

```mermaid
flowchart LR
    Actor[Actor / Map / Projectile] --> Sync[宿主同步与注册]
    Sync --> World[ICollisionWorld]
    Motion[运动与导航适配器] --> World
    Skill[技能与区域查询] --> World
    World --> Filter[LayerFilter]
    World --> Broadphase[广相候选]
    Broadphase --> Narrowphase[几何窄相]
    Narrowphase --> Result[ColliderId / RaycastHit]
```

各层所有权需要保持清晰：

| 层级 | 拥有内容 | 不拥有内容 |
| --- | --- | --- |
| 业务宿主 | Actor 与 `ColliderId` 的映射、注册时机、销毁清理、层定义 | 几何相交算法 |
| `ICollisionWorld` | 碰撞体局部形状、世界变换、层 ID、查询入口 | Actor 生命周期和阵营规则 |
| 广相 | 世界 AABB 和候选 ID | 精确命中结论 |
| 窄相 | 形状相交、命中距离、法线 | 空间索引和业务过滤 |
| 运动适配器 | 移动体半径、障碍掩码、能力回退 | 碰撞体数据源 |

MOBA 示例中的 `CollisionWorldSyncSystem` 每帧把 Entitas Actor 的 Transform、Collider 和 CollisionLayer 同步到碰撞世界。它只回收自己创建的 Actor Collider，地图服务注册的静态 Collider 由地图服务管理。该规则避免某个同步系统通过全局扫描误删其他模块拥有的碰撞体。

## 三、公共契约

### 3.1 碰撞体生命周期

`ICollisionWorld` 的当前管理接口是：

```csharp
ColliderId Add(in Transform3 transform, in ColliderShape localShape, int layerId);
bool Remove(ColliderId id);
bool UpdateTransform(ColliderId id, in Transform3 transform);
bool UpdateShape(ColliderId id, in ColliderShape localShape);
bool UpdateLayer(ColliderId id, int layerId);
bool Update(ColliderId id, in Transform3 transform, in ColliderShape localShape);
```

`Add` 接收局部形状和世界变换。世界实现负责在查询时构造世界形状，并在需要广相时生成保守世界 AABB。上层不应提前把形状烘焙成世界坐标后又传入非单位 Transform，否则会重复变换。

`ColliderId` 当前从 1 单调递增。Naive 和 Grid 后端在 `Remove` 时都只标记失效，不复用 ID。这个行为便于在单局运行时保持引用稳定，但不等于 ID 可以跨世界、跨战局或跨存档使用。

注册方保存世界实例与 ID 的关联，在查询前同步业务状态；更新方法在 ID 无效或碰撞体已移除时返回 `false`。`Update` 只同步变换和局部形状，变更层另用 `UpdateLayer`。Grid 在移动或改变形状时更新广相登记；改层只改 Entry，由后续过滤读取。注册方负责显式 `Remove` 并解除业务映射，`CollisionService.Dispose` 当前不清理碰撞体，也没有公共的整世界 `Clear` 契约。重建世界时必须重新绑定新 ID，不把旧 ID 当业务身份。

### 3.2 基础查询

基础接口提供两类查询：

```csharp
bool Raycast(
    in Ray3 ray,
    float maxDistance,
    in LayerFilter filter,
    out RaycastHit hit);

int OverlapSphere(
    in Sphere sphere,
    in LayerFilter filter,
    List<ColliderId> results);
```

`Raycast` 返回参与窄相的候选中最近的 Collider、距离、点和法线。射线和扫掠只在更近时替换当前最佳项，等距时保留先遍历到的命中；Naive 遍历 Entry，Grid 受单元访问和对象登记次序影响，接口不规定跨后端的稳定决胜键。单结果 API 已丢弃其他等距项，不能靠事后排序得到同一个命中。

重叠查询把结果按遍历顺序追加，返回本次新增数量，不清空调用方 List，也不承诺按距离或 ID 排序。处理全部重叠结果的业务可显式排序，但排序只作用于已返回的候选，不能弥补广相截断。

基础接口没有 Box Overlap、Capsule Overlap、批量 Raycast 或 `Span<T>` 版本。文档和业务代码不能把这些候选能力当成当前 API。

### 3.3 可选扫掠能力

扫掠没有继续扩大 `ICollisionWorld`，而是通过能力接口表达：

```csharp
public interface IOrientedBoxSweepCollisionWorld
{
    bool SweepOrientedBox(
        in OrientedBoxSweep box,
        in Vec3 direction,
        float maxDistance,
        in LayerFilter filter,
        out RaycastHit hit);
}

public interface ISphereSweepCollisionWorld
{
    bool SweepSphere(
        in Vec3 start,
        in Vec3 direction,
        float maxDistance,
        float radius,
        in LayerFilter filter,
        out RaycastHit hit);
}
```

Naive 和 Grid 当前都实现这两个接口，第三方或精简世界未必提供。消费者通过接口探测区分“缺能力”和“查询返回无命中”；不能因一次未命中就改变几何。回退若改变了表示（如盒扫掠改射线），是消费者明确选择的近似，不是框架自动提供的等价查询。

MOBA 运动适配器的顺序是：

```mermaid
flowchart TD
    Start[运动 Sweep 请求] --> Sphere{支持 Sphere Sweep?}
    Sphere -->|是| SphereQuery[执行球扫掠]
    Sphere -->|否| OBB{支持 OBB Sweep?}
    OBB -->|是| OBBQuery[用轴对齐盒近似移动球]
    OBB -->|否| Fallback[Overlap 采样 + Raycast 回退]
    SphereQuery --> Hit[返回最近命中与 appliedDelta]
    OBBQuery --> Hit
    Fallback --> Hit
```

该回退属于 MOBA 领域适配策略，不是碰撞包的公共协议。球扫掠对 Sphere、AABB 和 OBB 使用 Minkowski 膨胀后的查询；Capsule 沿用现有近似，不能扩写为对所有形状都精确的通用 CCD。

### 3.4 可选形状重叠

当前 Naive/Grid 也实现 `IShapeOverlapCollisionWorld.OverlapShape`。它接收 XZ 平面的 Circle/Sector/Rectangle/Ring，追加 ColliderId 到调用方列表，使用 Collider 中心和近似半径作最终判定。它不是向基础接口新增任意三维精确 Overlap，也不自动执行 Actor/阵营资格。边界描述和调试形状还有各自的可选接口，不构成宿主可导入的业务快照。

Projectile 的 Area 可消费此能力，宿主仍负责 ColliderId 到实体的映射及效果提交。能力探测不能省略，第三方 ICollisionWorld 未必实现该端口。

## 四、形状和空间变换

当前 `ColliderShape` 支持：

- Sphere
- AABB
- Capsule
- OBB

碰撞体保存局部形状。查询前按 Transform 转换为世界形状：

- Sphere 中心使用 `TransformPoint`，半径使用缩放绝对值的最大分量。
- Capsule 两端点使用 `TransformPoint`，半径使用最大缩放分量。
- AABB 的八个角点变换到世界空间，再重建保守世界 AABB。
- OBB 合并实体旋转与局部旋转，HalfExtents 使用最大缩放分量。

最大分量缩放对非均匀缩放是保守处理。它避免缩小半径造成漏检，但会牺牲一部分精度。若业务需要非均匀缩放后的精确椭球或胶囊查询，应新增明确形状语义，而不是在现有 Sphere/Capsule 名义下改变结果。

Grid 广相中的 OBB 必须转换成世界 AABB。当前实现通过三个旋转轴在世界 XYZ 轴上的绝对投影之和计算包围范围。相关回归测试用于防止旋转 OBB 因错误的零尺寸 AABB 从广相中消失。

## 五、查询流水线

Grid 后端的典型查询分为四步。

```mermaid
sequenceDiagram
    participant Caller as 调用方
    participant World as GridCollisionWorld
    participant Grid as GridBroadphase
    participant Math as Narrowphase Queries

    Caller->>World: Raycast / Overlap / Sweep
    World->>World: 构造查询路径的保守 AABB
    World->>Grid: Query(queryAabb, buffer, capacity)
    Grid-->>World: 候选 ColliderId
    loop 每个候选
        World->>World: Alive + LayerFilter + Ignore IDs
        World->>Math: 对世界形状执行精确查询
        Math-->>World: 命中、距离、法线
    end
    World-->>Caller: 最近命中或结果列表
```

广相返回的是候选集，不是命中集。即使候选 AABB 与查询 AABB 位于同一个 Cell，也仍需窄相确认。这个边界使 `IBroadphase` 可以只维护 AABB，不依赖 `ColliderShape`。

查询过滤顺序为：

1. Collider 存活且 ID 有效。
2. `LayerFilter.IsLayerIncluded` 通过。
3. `LayerFilter.ShouldIgnore` 不命中。
4. 窄相几何查询通过。
5. 单命中查询选择距离最小的结果。

同距离命中只在新距离严格小于当前最佳距离时替换。Naive 的平局顺序通常由 Collider 注册顺序决定；Grid 的平局顺序来自 Cell 遍历与 Cell 内插入顺序。当前契约没有声明跨后端一致的同距离 tie-break。依赖确定结果的调用方应避免构造完全等距的歧义场景，或在未来协议中增加显式 ColliderId 次级排序。

## 六、层过滤与层关系

### 6.1 LayerFilter 是查询过滤器

`LayerFilter` 包含：

- `IncludeMask`：非零时只包含命中的层。
- `ExcludeMask`：优先排除命中的层。
- `IgnoredColliders`：按 Collider ID 排除具体对象。

`IncludeMask == 0` 表示不限制层，不表示空集合。`LayerFilter.None` 才表示排除全部层。

当前掩码字段是 32 位 `int`，但代码接受 0 到 63 的 layer ID，并通过 `1 << layer` 计算位。C# 对 `int` 位移会截取低 5 位，因此 32 到 63 会与 0 到 31 发生位冲突。层矩阵虽然是 64×64，查询掩码实际不能无歧义表示 64 层。现阶段项目应把可查询层限制在 0 到 31；若确需 64 层，应把过滤掩码升级为 `ulong` 并补兼容迁移和测试。

`IgnoredColliders` 使用数组线性搜索，且结构体相等比较比较的是数组引用，不是内容。它适合忽略自身或少量对象，不适合作为大型排除集合或稳定值键。

### 6.2 CollisionLayerMatrix 是独立关系表

`CollisionLayerMatrix` 保存 64×64 对称关系，关系值包括 Ignore、Block 和 Overlap。默认同层 Ignore、异层 Block，并对 Layer 2 同层设置 Overlap。

`ShouldCollide`、`ShouldDetect` 和 `ICollisionLayerRelation` 可以查询或配置这张表，但当前 Raycast、OverlapSphere 和两个 Sweep 实现不会自动读取矩阵。查询是否包含某个目标层只由 `LayerFilter` 决定。

因此，下面两种概念不能混写：

- “本次查询想检测哪些层”使用 `LayerFilter`。
- “两个业务层之间的默认响应关系”使用 `CollisionLayerMatrix`。

如果未来要让查询自动应用 source layer 与矩阵，接口必须显式携带 source layer 或 query context，并定义 Block/Overlap 对每类查询的影响。不能在现有签名下隐式推断。

## 七、后端设计

### 7.1 NaiveCollisionWorld

Naive 后端线性遍历全部 Entry，然后执行过滤和窄相。

它的价值不只是在少量对象时省去索引开销，还包括：

- 结构简单，适合作为几何正确性的参考实现。
- 候选不会因广相容量截断而丢失。
- 测试可以将 Grid 结果与 Naive 结果对照。
- 调试时更容易定位问题属于空间索引还是窄相数学。

它的查询复杂度随存活与历史 Entry 数量线性增长。由于移除后槽位不回收，长生命周期世界中即使活跃 Collider 不多，历史注册量仍会增加遍历成本。

### 7.2 GridCollisionWorld

Grid 后端使用 `GridBroadphase` 将世界 AABB 登记到覆盖的所有 Cell。Collider 移动到不同 Cell 范围时，会先从旧范围移除，再写入新范围；跨多个 Cell 的对象会出现在多个列表中，查询时执行去重。

适用场景是对象空间分布相对均匀、查询范围相对局部，并且 Cell Size 能与对象和查询尺度匹配。Cell 太小会让大对象写入大量 Cell；Cell 太大会让候选集退化为接近全量扫描。

当前实现有几项需要明确的容量和复杂度边界：

- `_entries` 会按需扩容，但 `_queryResults` 只按构造时的 `initialCapacity` 分配，之后不会随 Entry 扩容。
- `GridBroadphase.Query` 先按遍历顺序对候选去重，再写出前 `maxResults` 个。World 拿到这些候选之后才检查 `LayerFilter`、忽略名单和窄相几何。因此无资格候选也占缓冲；截断可能令世界查询返回 `false` 或 `0`，或者返回并非全世界最近的命中。接口没有溢出标志，输出 List 扩容、减小层掩码或结果排序都不能补回被截断的对象。
- Grid 去重使用 `List<int>.Contains`，候选较多时去重成本会接近平方级。
- 构造参数 `cellSize` 没有显式校验。零或负值不属于有效配置，调用方当前必须自行保证大于零。
- Cell Key 使用 `((long)cx << 42) | ((long)cy << 21) | (long)cz`，没有掩码或范围校验。负 `cz` 会先符号扩展为高位全 1，再覆盖 `cx/cy` 位段，因此普通负 Z 坐标就可能产生大量键冲突；这不只是极端坐标溢出风险。

在这些问题修复前，`initialCapacity` 不只是预分配提示，也决定单次查询候选上限。配置须按最坏查询覆盖范围与候选密度（包括最终被过滤的对象）留余量，并在代表性场景中用 Naive 对照、验证漏检风险。

### 7.3 DynamicAabbTree 的当前状态

仓库中已有实现 `IBroadphase` 的 `DynamicAabbTree` 数据结构，包含 Fat AABB、基于表面积代价的兄弟节点选择和树查询。但目前没有使用它的 `ICollisionWorld`：

- `BroadphaseType.DynamicAabbTree` 在工厂中返回 `GridCollisionWorld`。
- `CreateWithDynamicTree` 同样返回 Grid。
- 名为 Dynamic Tree 的示例实际创建的也是 Grid。
- 当前测试目录没有发现动态树的专项正确性测试。

因此，动态树只能视为未完成接入的数据结构，不能作为已交付后端。其现实现还需要处理或验证：

- 查询遍历栈固定为 64，超深节点会被静默跳过。
- Node 只增加不复用，频繁 Remove/Update 会持续扩容。
- `Clear` 固定重置为 64，而不是恢复构造容量。
- Fat AABB 更新的位移判断基于旧 `OriginalAabb`，轻微连续移动的累计语义需要专项测试。
- 树没有旋转或平衡步骤，长期更新后的高度和最坏查询成本未验证。

接入顺序应是先补 `IBroadphase` 契约测试和动态树压力测试，再让世界实现注入任意 Broadphase，最后修改工厂。只改变枚举分支会把未验证的数据结构直接带入所有窄相查询。

## 八、业务接入

### 8.1 服务注册

`CollisionService` 只负责按 `CollisionWorldOptions` 创建并暴露一个 `ICollisionWorld`。它不驱动更新，也不在 `Dispose` 中清理外部业务对象。

默认配置选择 Naive。需要 Grid 时应显式配置 BroadphaseType、Cell Size 和 Initial Capacity。当前 DynamicAabbTree 配置等价 Grid，调用方不应根据枚举名推断实际类型。

### 8.2 Actor 同步

MOBA Actor 同步链路是：

```text
Entitas Transform + Collider + CollisionLayer
-> CollisionWorldSyncSystem
-> Add / Update / UpdateLayer / Remove
-> Actor CollisionId Component
```

CollisionLayer Component 使用单 bit mask。同步系统会把该 bit 转换成 layer ID；多 bit mask 会抛出异常。这里的单层归属与查询时可组合的 LayerFilter 是两种不同数据。

### 8.3 Projectile、Area、Navigation 和 Motion

ProjectileWorld 与 AreaWorld 直接依赖 `ICollisionWorld` 执行命中和范围查询。Navigation Bake 使用 OverlapSphere 复用窄相，形成地图可走性条件的一部分。Motion 使用领域适配器把 ColliderId 转换为 mover/actor 语义，并负责忽略自身、障碍掩码和无 Sweep 能力时的回退。

这些模块都不应反向修改碰撞包的实体模型。需要阵营、技能来源或运动状态时，应在查询结果返回后通过业务注册表解析 ColliderId。

## 九、确定性与性能边界

当前查询不使用 Unity Physics，也没有内部随机数；在相同注册、更新和查询顺序下，Naive 与 Grid 的几何结果具备可重复基础。但“可重复”仍受以下条件约束：

- 浮点运算平台和编译环境一致。
- Collider 注册与更新顺序一致。
- 不依赖未定义的同距离命中顺序。
- Grid 候选没有被容量截断。
- 业务层不会用 Dictionary 枚举顺序生成注册顺序。

仓库中的示例包含简单 Stopwatch 对比，但它不是正式 Benchmark，也没有稳定硬件、预热、GC 和分布模型控制。设计文档不承诺固定实体数下的毫秒指标，也不宣称 Grid 在所有规模下必然快于 Naive。

性能验收应至少记录：

- 活跃 Collider 数和历史注册数。
- 形状占比与平均覆盖 Cell 数。
- 查询类型、范围和每帧次数。
- 候选数、窄相次数和候选截断次数。
- Update/Remove 频率。
- 分配量与 GC。

## 十、测试证据

2026-11-27 在 Windows / .NET 10 Debug 执行 `core-stability` 的 `Combat collision deterministic query tests` 单步，26 项通过。测试覆盖选定几何原语、定点射线和扫掠；查询端口缺失与未命中的区别、等距顺序、过滤前截断及清理归属按源码核对，未计为专项测试。未重跑完整 gate、Unity、项目消费者、跨平台或压力预算。

2026-11-25 的历史 D4 证据（本批未重新执行）：

| 验证 | 结果与范围 |
| --- | --- |
| 公共直属 suite | `./tools/run_test_gate.ps1 -Gate core-stability -StepName "Combat collision deterministic query tests" -Configuration Release -NoRestore -ResultsDirectory <本批目录>/tests/collision`，16/16；SingleStep，非完整 gate |
| 指南完整示例 | 从包内 Usage 原样提取并引用 .NET 镜像；Naive/Grid 注册、Raycast、Overlap、None 过滤与删除通过 |
| 本地限制探针 | 复现 int 层掩码别名、矩阵不参与 Raycast、Grid 容量 2 截断 3 个匹配候选；未改实现 |
| 消费者定位 | MOBA 同步/运动入口只读核对；Projectile suite 的 97 项是公共消费者证据，不能外推为完整 MOBA 运动或技能验收 |

历史 2026-08-16 的公共 13/13 与 MOBA 碰撞消费者 16 项保留为日期化结论，不作当前测试计数。原表将构建称为 E2、将 gate 配置称为 E5 不准确：E1–E2 看真实消费者，E5 需实际 CI/发布运行及阻断证据，本轮只提供局部 E3。

| 等级 | 当前证据 | 可得结论 |
| --- | --- | --- |
| E0 | 公共契约、Naive/Grid、工厂及 Tree 数据结构 | 可定位过滤、容量和未接入的后端 |
| E1–E2 | MOBA Collision/Motion/Projectile/Area/Navigation 源码消费者 | 多条主链复用几何，未在本批执行完整业务 |
| E3 | 当前直属 26 项；D4 示例和本地限制探针单列为历史证据 | 不证明所有几何、坐标和容量配置正确 |
| E4 | 本批未运行场景或性能验收 | 不承诺固定规模耗时、GC、跨平台或 Grid 收益 |
| E5 | core-stability 配置含该工程；本批只执行单步 | 配置可追溯，不据此宣称本次 CI/发布已通过 |

历史范围见 [D4 核校记录](../../../plans/2026-11-24-DocumentationSystemInventory.md#14-d4-战斗索引碰撞与投射物核校记录2026-11-25)。

待修或待补测试的范围仍包括：候选缓冲扩容/溢出报告、CellSize 配置校验、32/64 层协议、等距 tie-break、负坐标 Cell Key、Dynamic Tree 深树/复用/平衡、长期增删成本与非均匀缩放矩阵。探针复现已知限制不等于完成修复或机制验收。

## 十一、演进顺序

后续优化应按正确性优先于后端扩展的顺序推进。

### P0：关闭静默漏检

- 让 Grid 查询缓冲区随 Entry 容量扩展，或改为可检测溢出的池化结果容器。
- 为 Broadphase Query 增加溢出语义，调用方能区分“没有更多候选”和“缓冲区已满”。
- 校验 Cell Size、Initial Capacity 和坐标范围。
- 统一查询同距离时按 ColliderId 排序。

### P1：统一层协议

- 在 32 层与 64 层中选择一套真实协议。
- 若保留 64 层，将 Include/Exclude Mask 升级为 `ulong`。
- 决定 CollisionLayerMatrix 是只供业务查询，还是进入带 source layer 的查询上下文。
- 补全 Block、Overlap 和 Ignore 对各类调用方的解释。

### P2：广相可替换化

- 建立所有 `IBroadphase` 必须通过的候选完整性契约测试。
- 让 GridCollisionWorld 的查询与存储逻辑依赖可注入 Broadphase，而不是具体 Grid 类型。
- 修复并验证 DynamicAabbTree 的节点复用、遍历栈、平衡和更新策略。
- 接入工厂后再修正示例名称和运行输出。

### P3：性能工程

- 建立 BenchmarkDotNet 或等价稳定基准。
- 记录候选数、窄相数、Cell 覆盖和溢出指标。
- 根据真实场景决定是否需要池化缓冲区、无分配查询、批量 API 或 Jobs/Burst 后端。

## 十二、源码入口

- 公共世界契约：`Unity/Packages/com.abilitykit.combat.collision.abstractions/Runtime/Math/CollisionWorld.cs`
- 查询过滤：`Unity/Packages/com.abilitykit.combat.collision.abstractions/Runtime/Collision/LayerFilter.cs`
- 广相契约：`Unity/Packages/com.abilitykit.combat.collision.abstractions/Runtime/Collision/IBroadphase.cs`
- Grid 广相：`Unity/Packages/com.abilitykit.combat.collision.abstractions/Runtime/Collision/GridBroadphase.cs`
- Grid 世界：`Unity/Packages/com.abilitykit.combat.collision.abstractions/Runtime/Collision/GridCollisionWorld.cs`
- 动态树数据结构：`Unity/Packages/com.abilitykit.combat.collision.abstractions/Runtime/Collision/DynamicAabbTree.cs`
- 世界工厂：`Unity/Packages/com.abilitykit.combat.collision.abstractions/Runtime/Collision/CollisionWorldFactory.cs`
- 层关系矩阵：`Unity/Packages/com.abilitykit.combat.collision.abstractions/Runtime/Collision/CollisionLayerMatrix.cs`
- MOBA Actor 同步：`Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Collision/CollisionWorldSyncSystem.cs`
- MOBA 运动适配：`Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Motion/MobaMotionHitTriggerRuntime.cs`
- Grid 正确性测试：`src/AbilityKit.Demo.Moba.Tests/Collision/GridCollisionWorldTests.cs`
- 碰撞修复回归：`src/AbilityKit.Demo.Moba.Tests/Collision/CollisionCorrectnessFixTests.cs`

---

文档类型：Canonical 设计 | 公共事实基线：2026-11-27 | 证据等级：E0、消费者 E1–E2、局部 E3；本批无 E4/E5

*文档版本：v3.1 | 最后更新：2026-11-25*
