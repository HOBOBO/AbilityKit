# ET Smoke Rule

## 目的

用于验证 ET 控制台本地 `Lockstep` 战斗的正式输入、技能执行和快照输出，不作为网络帧同步或状态同步验收。

## 运行入口

建议统一使用仓库根目录下的脚本，默认读取 `tools/et-battle-smoke.config.json`：

```powershell
powershell -ExecutionPolicy Bypass -File tools/run_et_battle_smoke.ps1 -OutputDirectory local/Logs/dotnet/et-battle-smoke
```

如需临时切换参数，可以直接覆盖配置值：

```powershell
powershell -ExecutionPolicy Bypass -File tools/run_et_battle_smoke.ps1 -ConsistencyRuns 1 -SmokeFrames 300
```

如需使用另一套配置，可以传入 `-ConfigPath`：

```powershell
powershell -ExecutionPolicy Bypass -File tools/run_et_battle_smoke.ps1 -ConfigPath tools/et-battle-smoke.config.json
```

## 默认判定规则

ET App 从应用程序集同目录的 `Configs/` 加载配置。构建和发布都会复制这套配置；直接启动发布包时也要保留该目录。默认加载器不向父目录回查，应用包缺配置时应重新构建或发布，不用上层目录补齐。

Smoke 通过至少需要满足以下条件：

- 配置门禁先通过，能定位并校验 ET smoke 依赖的角色、属性模板、技能、触发器和 gameplay 配置。
- 战斗流程已启动，且进入 battle 状态。
- runtime 已 ready，且具备 state read model 能力。
- runtime 至少产出一次实体快照和一次 runtime 快照。
- 已提交正式输入：移动输入和技能输入。
- 已解析技能目标，并能定位到目标 actor。
- 已解析正式 DTO 快照：ActorSpawn、ActorTransform 和 StateHash。
- ActorSpawn 快照能覆盖本地 actor 与目标 actor。
- 正式 Damage 快照中，本地 actor 对指定目标以预期技能命中恰好一次，且目标实际掉血。
- 观察到一次扣蓝，重试后不重复扣费或重开冷却；ET 输入队列耗尽，且经过重试帧与 drain 才结束。

当前默认运行参数来自 `tools/et-battle-smoke.config.json`：

- `SmokeFrames=600`
- `MinBattleFrames=30`
- `TimeoutMilliseconds=15000`
- `SleepMilliseconds=16`
- `DrainFrames=5`
- `ConsistencyRuns=2`
- `SmokeCasePaths` 默认运行 `tools/et-battle-smoke.case.damage.json` 和 `tools/et-battle-smoke.case.projectile.json`；`-SmokeCasePath` 可单独选择用例。
- `NoBuild=false`
- `SkipConfigValidation=false`

命令行参数优先级高于配置文件，配置文件优先级高于脚本内置兜底值。正式回归建议修改配置文件或新增独立配置文件；临时排查才直接传命令行参数。

## Smoke Case 规则

运行参数配置负责决定“怎么跑”，Smoke Case 配置负责决定“跑什么、期望什么”。直接运行应用时默认读取随构建复制的 `SmokeCases/damage.json`。脚本默认执行两种场景，均不启用后台自动化：

- **直伤**：正式安妮 W（焚烧，`30030301`），移动后在帧 5 施放，一级耗蓝 70、冷却 7000 ms；在帧 100（首次施法结束、仍在冷却）重试。
- **投射物**：正式妲己 W（偶像魅力，`10050201`），移动后在帧 5 施放，一级耗蓝 65。要求模板 `30050201` 的同一弹体先生成再命中，并验证指定目标实扣血。

两个场景都检查提交后的 ET 驱动帧与世界 `IFrameTime` 一致，且世界步长为正。ET 在提交本帧输入前对齐已注册的世界帧时间；不改变网络同步链的时钟所有者。

Smoke Case 当前支持：

- `Name`：用例名称，会写入 `[ETBattleSmoke]` 和 `DeterminismSignature`。
- `Scenario`：角色、属性、主动/普攻槽及出生点装配；配置预检和战斗启动使用同一份场景。
- `Inputs`：输入序列。
- `Inputs[].Type=move`：提交移动输入，使用 `FrameOffset`、`MoveX`、`MoveZ`。
- `Inputs[].Type=skill`：提交技能输入，使用 `FrameOffset`、`SkillSlot`、`Target=current-target`。
- `Expected`：期望结果集合，用于替代代码内置判定。
- `Expected.RequireMoveInput` / `RequireSkillInput`：要求对应输入已提交。
- `Expected.RequireTransformSnapshot` / `RequireStateHashSnapshot` / `RequireActorSpawnSnapshot` / `RequireEventSnapshot`：要求对应正式 DTO 输出已被解析。
- `Expected.MinEventSnapshots` / `MinActorSpawns`：事件及出生条目下限，不用总事件数判断重复伤害。
- `Expected.ExpectedDamageSkillId` / `ExpectedDamageHits` / `MinTargetHpLost`：匹配本地来源、目标和技能的命中计数及最低实扣血量。
- `Expected.ExpectedProjectileTemplateId`：检查本地角色的指定弹体恰好生成一次、且同一弹体恰好命中一次。
- `Expected.RequireTargetAttributeGroup` / `RequireTargetResourceContainer` / `RequireTargetSkillLoadout` / `MinTargetActiveSkillCount`：要求目标 read-model 具备正式战斗数据。
- `Expected.RequireLocalSkillCooldown` / `ExpectedCooldownSkillSlot` / `MinLocalSkillCooldownRemainingMs`：检查指定槽进入冷却且达到剩余时间门槛。若同槽有重试，比较重试前后的冷却截止点，不把首发结算期间的更新算作重试。
- `Expected.RequireLocalManaConsumed` / `ExpectedManaSpent` / `ManaSampleTolerance`：逐次比较相邻采样，要求恰好一次下降；默认 case 允许最多 0.1 的同帧回蓝偏差。

后续新增 `movement-only`、`multi-skill`、`long-run` 等用例时，优先新增独立 case 文件，再通过 `SmokeCasePath` 或 `-SmokeCasePath` 切换。

## 一致性规则

脚本默认会独立启动两次 smoke 流程，并比较 `[ETBattleSmoke]` 输出中的 `DeterminismSignature`。通过条件是每次 smoke 都成功，且所有签名完全一致。

`DeterminismSignature` 当前覆盖以下关键结果：

- `BattleFrame`
- `InputTargetFrame`
- `Entities`
- `Snapshots`
- `Transforms`
- `StateHashFrame`
- `StateHash`
- `Events`
- `ActorSpawns`
- `SpawnLocalActor`
- `SpawnTargetActor`
- `TargetHp`
- `CooldownSkill`
- `CooldownRemainingMs`
- `PendingInputs`
- `LocalActor`
- `TargetActor`
- `DamageHits`、`ProjectileSpawns`、`ProjectileHits`、`LocalManaSpent`、`ManaDebits`

如需临时只跑单次流程，可以给脚本传入 `-ConsistencyRuns 1`，或在配置文件中调整 `ConsistencyRuns`。正式回归建议保持默认双跑，优先暴露同输入下状态哈希、事件输出或 actor 映射不稳定的问题。

## 自动退出规则

- smoke 模式默认会在通过后返回退出码 `0`。
- 为避免控制台挂住，smoke 默认会在通过后执行短暂 drain，然后强制退出进程。
- 如果需要保留进程用于人工观察，可以传入 `--smoke-no-force-exit`。
- 如果需要调整总运行时间，优先调 `--smoke-timeout-ms`，而不是单纯拉大帧数。

## 临时日志清理约定

排查过程中允许存在短期诊断日志，但合入前需要清理或降级，以下类型应视为临时输出：

- `[AI-DIAG]` 前缀日志。
- 只用于定位执行链路的 success-path 逐步日志。
- 高频逐帧采样日志。
- 只为确认某个转换器、执行器、handler 已进入的调试输出。

应保留的日志：

- 参数缺失、配置缺失、依赖缺失。
- 解析失败、执行失败、异常堆栈。
- 影响流程判断的 warning/error。

## 配置校验规则

`tools/run_et_battle_smoke.ps1` 默认会在 build 成功后、正式 smoke 前运行 ET App 的 `--validate-config-only` 模式。当前门禁覆盖 smoke 依赖的最小正式配置集合：

- 应用输出 `Configs/luban/moba/characters.json` 中存在 case 选定角色，并绑定场景声明的属性模板、包含对应主动技能。
- `luban/moba/attribute_templates.json` 中存在相应模板，且 `Hp`、`MaxHp`、`MoveSpeed` 为正数；`ActiveSkills` 覆盖 case 的正式主动技能，且普攻一致。
- `luban/moba/skills.json` 有上述技能，主动技能的 `CastFlowId` 对应发布的 `moba/skill_flows.json`。
- `luban/ability/ability_trigger_plans.json` 有上述主动技能的已编译计划；`luban/moba/gameplays.json` 可解析。

配置预检不回查源码目录或 ET 旧配置副本，不替代实际运行的伤害、资源或事件断言。检查历史构建迁移时应使用干净输出目录，避免旧 `Configs` 遗留文件。

配置门禁失败时，脚本会在启动战斗前退出，失败摘要以 `[ETConfigValidation]` 开头。临时排查可以传 `-SkipConfigValidation`，正式回归不建议跳过。

## 脚本行为

`tools/run_et_battle_smoke.ps1` 会：

- 读取 `tools/et-battle-smoke.config.json`，并应用命令行覆盖参数。
- 先构建到 `-OutputDirectory` 下的 `app/`，将同一 case 文件传给配置预检和每次正式运行，再比较独立进程的签名。
- `-OutputDirectory` 必须位于 `local/Logs/`；省略时使用带时间戳的默认目录。保留 `build.log`、`config-case-*.log` 和 `case-*-run-*/smoke.log`，不清理源码目录或终止其他运行。`-NoBuild` 只复用同一输出目录已构建的 `app/`。
- 旧 `tools/et-battle-smoke.case.self-bleed-trace.json`（见 Git 修订 `5ae32e0eb`）已退役。自流血由 `MobaCastContextBattleTests.Self_applied_bleed_deals_periodic_damage_and_stops_after_expiry` 验证，不依赖旧技能、发布配置或 ET 宿主。
