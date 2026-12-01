# ActionSchema 使用指南

> 文档类型：使用指南。适用版本见 [package.json](../package.json)。
> 核校状态：部分核校，2026-11-27；覆盖 DTO 分层、严格加载与公共播放器，不覆盖 Editor 导出、项目 Clip 执行或回滚。

ActionSchema 提供纯 C# 时间线 DTO、JSON 读取与分层校验，不负责编辑器资产保存、文件发布或战斗执行。旧说明保留在[包内设计](../Document/ActionSchema动作时间线数据模块开发设计文档.md)。

1. 编写 DTO，显式设置参与导出的 Group、Track 的 `active = true`，以及每个 Clip 的 `runtimeType`（`logic` 或 `presentation`，区分大小写）。调用 `ActionTimelinePartition.Create` 分别生成两侧 DTO，每次先检查所有活动轨道下的非空 Clip，再选择目标侧。输出不修改源数据，复制入选 Clip 的参数字典并保持顺序；非活动分支、空分支和编辑锁定/折叠状态不随分层产物保留。
2. 生产者序列化后，消费者从自身用途确定预期运行侧，并调用 `LoadForRuntime(json, expectedRuntimeType)`。该入口检查版本 `1`、顶层运行侧和活动 Clip；不要从文件自身读取运行侧再当作预期值。`LoadFromJson` / `LoadFromFile` 是兼容反序列化入口；`ActionTimelinePartition.Validate` 检查 DTO 内容，但不检查顶层版本或运行侧。
3. 加载通过不等于能执行。Clip 类型的业务支持、参数和资源由对应消费者检查。发布后的 DTO 和集合按只读使用；公共 `TimelinePlayer` 不是通用技能或动画播放器，也不会在构造时补做严格加载的校验。

## 严格加载的检查范围

| 检查 | 当前契约 |
| --- | --- |
| 对象结构 | 顶层 `groups` 不能为 `null`；活动 Group 的 `tracks` 和活动 Track 的 `clips` 不能为 `null`，非活动分支和列表里的空条目跳过。允许空时间线；缺字段可由反序列化保留 DTO 的默认值，不保证字段都显式出现。 |
| 类型和时间 | 活动分支里的非空 Clip 必须属于预期运行侧，`type` 不能为空。以秒为单位：总时长、Clip 时长与 blend 值须有限且非负；`start` 须在 `[0, asset.length]`。不检查 `start + length` 或 blend 值是否越过 Clip 或资产末尾。 |
| 失败处理 | 格式或类型反序列化异常直接传播。预期运行侧为 `ActionTimelineRuntimeTypes.Logic` 或 `.Presentation` 时，反序列化得到空 DTO、版本或运行侧不匹配、DTO 数据不合规，均抛出 `InvalidDataException`。 |

## 公共播放器

- `new TimelinePlayer(asset, sink)` 借用 DTO。宿主用有限秒增量调用 `Update`；负增量按零处理，零增量仍会扫描到期 Clip。它按 DTO 顺序尝试触发，不按开始时间重新排序，也不按 `asset.length` 自动停止。
- 仅处理类型名以 `.TriggerLog` 结尾的 Clip：`OnTriggerLog` 收到 `Update` 后的当前时间与 `args["log"]`（缺省为空串）。其他类型或空 sink 不输出，但仍会消费该 key。去重 key 由 Group 名、Track 名、Clip 类型、开始时间和时长拼接，不是稳定 Clip ID；字段相同的不同 Clip 可能只触发一次。
- `Reset(time)` 设定当前位置并清空已触发集合。非零重置后，下一次 `Update(0)` 也会重新扫描此前到期的 Clip；它不是无副作用的 seek 或状态恢复。sink 抛异常会中断该次扫描；时间和先前成功触发不回退，失败 Clip 没有标记，后续推进可能重复尝试。

## 完整示例

本地 .NET Console，引用 ActionSchema 镜像和它的 Newtonsoft.Json 依赖。直接构造最小 DTO，不读取项目生产资产。

```csharp
using System;
using System.IO;
using AbilityKit.ActionSchema;
using Newtonsoft.Json;

var source = new SkillAssetDto { length = 1f };
var group = new GroupDto { active = true };
var track = new TrackDto { active = true };
group.tracks.Add(track);
source.groups.Add(group);
track.clips.Add(new ClipDto { type = "Sample.TriggerLog", runtimeType = ActionTimelineRuntimeTypes.Logic });
track.clips.Add(new ClipDto { type = "Sample.PlayAnimation", runtimeType = ActionTimelineRuntimeTypes.Presentation });

var logicJson = JsonConvert.SerializeObject(ActionTimelinePartition.Create(source, ActionTimelineRuntimeTypes.Logic));
var presentationJson = JsonConvert.SerializeObject(ActionTimelinePartition.Create(source, ActionTimelineRuntimeTypes.Presentation));
var logic = ActionTimelineJson.LoadForRuntime(logicJson, ActionTimelineRuntimeTypes.Logic);
var presentation = ActionTimelineJson.LoadForRuntime(presentationJson, ActionTimelineRuntimeTypes.Presentation);
if (logic.groups[0].tracks[0].clips.Count != 1 || presentation.groups[0].tracks[0].clips.Count != 1 ||
    track.clips.Count != 2)
    throw new Exception("分层结果或源数据不符合预期");

try
{
    ActionTimelineJson.LoadForRuntime(presentationJson, ActionTimelineRuntimeTypes.Logic);
    throw new Exception("错误的运行侧不应加载成功");
}
catch (InvalidDataException)
{
    Console.WriteLine("ActionSchema: partition, load and wrong-runtime rejection OK");
}
```

预期输出 `ActionSchema: partition, load and wrong-runtime rejection OK`。2026-11-27 在 Windows / .NET 10 Debug 原样执行通过；示例只验证分层与加载，不检查实际效果 ID、动画资源、文件发布或回滚。同期 7 项本地探针覆盖分层、严格加载和公共播放器边界；未运行 Unity 或项目消费链。源码见 [ActionTimelineRuntime](../Runtime/Ability/Share/ActionSchema/ActionTimelineRuntime.cs) 与 [DTO](../Runtime/Ability/Share/ActionSchema/ActionTimelineDtos.cs)。
