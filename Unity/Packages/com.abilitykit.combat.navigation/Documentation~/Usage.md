# Navigation 使用指南

> 文档类型：使用指南。适用范围：0.1.0 当前 Runtime，见 [package.json](../package.json)。
> 核校状态：部分核校；2026-11-27 复核装配、投影、预算、路径消费与工作区复用；示例沿用 2026-11-25 的验收。

## 装配与所有权

1. 宿主准备 XZ 网格：原点、有限正格距、正宽高和长度等于宽×高的 `blocked` 数组，索引按 `z * width + x`。`NavigationGrid` 不复制数组；发布后按只读数据使用。实际坐标换算读取 `NavigationGrid.CellSize`，不是 `NavigationWorldOptions.CellSize`。查询使用选项里的 `AllowDiagonal`、`MaxIterations`、`SimplifyPath`；默认分别为 `true`、`16384`、`true`。
2. 使用 `NavigationWorldFactory.Create` 或 `new NavigationWorld`，两者不接受空网格。通过 `NavigationService` 装配时，第一次查询前调用 `Rebuild(grid, options)`；初始、`Rebuild(null)` 或 `Dispose` 后 `World` 为空。`Rebuild` 换的是服务里的世界引用，不使外部持有的旧世界或路径自动失效。换图时在安全点发布新网格与新选项，并由宿主重绑查询入口、处理旧路径。
3. `NavigationWorld` 持有传入的选项引用；装配后和 `blocked` 一样按只读使用。单个世界复用可变搜索工作区，不并发或重入查询。查询没有 `Tick`，何时重规划由移动宿主决定。

## 完整示例与预期结果

以下 Console 示例在 3×2 网格绕过障碍，验证查到路径、保留精确请求点，且搜索预算耗尽时不会把旧路径当成新结果。

```csharp
using System;
using AbilityKit.Combat.Navigation;
using AbilityKit.Core.Mathematics;

var blocked = new bool[6];
blocked[1] = true;
var grid = new NavigationGrid(Vec3.Zero, 1f, 3, 2, blocked);
using var navigation = new NavigationService();
navigation.Rebuild(grid, new NavigationWorldOptions { AllowDiagonal = false, SimplifyPath = false });
var start = new Vec3(0.25f, 0f, 0.25f);
var target = new Vec3(2.75f, 0f, 0.25f);
if (navigation.World.FindPath(start, target, 0f, out var path) != PathStatus.Found || path.Length != 5 ||
    path.Waypoints[0].X != start.X || path.Waypoints[path.Length - 1].X != target.X)
    throw new Exception("绕行或终点不符合预期");

navigation.Rebuild(grid, new NavigationWorldOptions { AllowDiagonal = false, MaxIterations = 1 });
if (navigation.World.FindPath(start, target, 0f, out var limited) != PathStatus.Failed || limited.HasPath)
    throw new Exception("预算耗尽不应返回可用路径");
Console.WriteLine("Navigation: detour, exact endpoint and search budget OK");
```

预期输出末行。示例用于校验查询，不执行角色移动。

## 状态与限制

| 状态 | 何时返回 | 怎样消费 |
| --- | --- | --- |
| `Found` | A* 到达映射后的未阻挡目标格 | 末点替换为原请求坐标；起终点映射会夹取越界值，所以即使 `Found`，末点也可能仍在网格外。 |
| `Partial` | 目标格被阻挡，逐圈选出的首个空闲替代格也确实可达 | 末点是替代格中心。只尝试这个候选，不继续找第二个可达格；是否接受由玩法决定。 |
| `Failed` | 找不到投影格、选定目标不可达或搜索预算耗尽 | 本次返回 `NavigationPath.Failed` 和空数组，不提供最佳进度，也不区分失败原因；保留、取消或重试旧路径由宿主决定。 |

`MaxIterations` 限制 A* 的弹堆次数，跳过的重复条目也计数；不覆盖前置目标投影、路径重建或简化，不是总耗时预算。`MaxIterations <= 0` 使用 `int.MaxValue`，不是关闭查询。

需要严格边界时先用 `WorldToCell` 和 `IsInBounds`；`IsWalkable` 会夹取越界坐标，`TryProjectToWalkable` 也会夹取并返回选中格的中心，不验证它与起点连通，失败时 `projected` 保留输入。三种查询都忽略调用传入的半径，`NavigationWorldOptions.AgentRadius` 也不参与公共查询。连续间隙和动态碰撞由宿主预处理或单独校验。

### 消费路径

先判 `PathStatus`，不要只判 `HasPath`：`Partial` 也可能有路径。可以用 `NavigationPath.Failed` 表示没有路径；不要把 `default(NavigationPath)` 当失败结果，其状态是 `Found` 且 waypoint 数组为 `null`。返回数组独立于搜索工作区，但复制结构体会共享数组；交给多个消费者时按只读使用，确需改写时先复制。

`AllowDiagonal = false` 只约束 A* 的邻接；启用 `SimplifyPath` 后，整数直线检查仍可能把路径连成斜线。精确起终点的替换发生在简化之后。`Found` 不代表所有世界坐标线段都满足角色半径、物理约束或动态障碍检测；将路径交给移动系统后仍需按宿主规则执行。

## 恢复边界与证据

默认服务没有时钟、历史或快照提供者。需要重演的宿主须确定采用的网格与选项、重规划输入与时序、已选 waypoint 及消费游标；要恢复跟随进度时，不应以当前地图重新寻路来替代导入原路径。帧同步的检查点重演和状态同步的权威状态导入均由各自宿主负责。

2026-11-27 在 Windows / .NET 10 Debug 直接运行 Navigation suite，13 项通过，覆盖网格基本契约和搜索序号回绕。装配引用、投影/失败边界、路径消费与简化限制按源码复核；2026-11-25 完整示例及限制探针未复跑。未跑 Unity、完整烘焙、真实战斗、独立安装或跨平台确定性。源码见 [NavigationGrid](../Runtime/Math/NavigationGrid.cs)、[NavigationService](../Runtime/Navigation/NavigationWorldFactory.cs)和 [GridPathfinder](../Runtime/Navigation/GridPathfinder.cs)。
