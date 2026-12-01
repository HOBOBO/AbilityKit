# AbilityKit Orleans 服务器

本指南用于在 Windows 本机启动和排查 Orleans Host 与 HTTP/TCP Gateway。跨进程职责、部署角色与生产限制见 [Orleans 运行时与部署设计](../../Docs/design/12-ServerArchitecture/01-OrleansRuntimeAndDeployment.md)。

> 核校范围（2026-11-27）：当前启动/停止脚本、profile 配置及 Gateway 健康端点已对照源码；仅实跑只读 profile 列举，未启动服务或运行联机验收。

## 项目

- `AbilityKit.Orleans.Contracts`: Grain 接口、DTO 和共享结果状态码。
- `AbilityKit.Orleans.Grains`: 房间、战斗和玩法 Grain 实现。
- `AbilityKit.Orleans.Gateway`: HTTP/TCP 网关和房间操作错误映射。
- `AbilityKit.Orleans.Host`: 独立的 silo 宿主。
- `AbilityKit.Orleans.ShooterSmoke`: 自托管 Shooter TCP 网关端到端冒烟运行器。
- `AbilityKit.Orleans.Grains.Tests`: Grain 与运行时适配器测试。
- `AbilityKit.Orleans.Gateway.Tests`: 网关集成、配置与协议兼容测试。

## 本地启动

从 `Server/Orleans/` 目录运行下列 PowerShell 命令。Host 和 Gateway 工程面向 `net10.0`，需要 .NET 10 SDK；相关端口应留给当前实例。先列出 profile（不会启动或清理进程），再启动默认开发环境：

```powershell
.\tools\start_abilitykit.ps1 -ListProfiles
.\tools\start_abilitykit.ps1 -Profile dev
```

配置来源是 [abilitykit_launch_profiles.json](tools/abilitykit_launch_profiles.json)，默认 profile 是 `dev`。下表列出常用端口；多 Silo profile 的完整端口以 `silos` 列表为准。

| Profile | HTTP / Admin | 客户端游戏 TCP | 首个 Host 的 Silo / Orleans client gateway | 用途 |
| --- | --- | --- | --- | --- |
| `dev` | `5001` | `4000` | `11111` / `30000` | 默认单 Silo |
| `dev-scaled` | `5031` | `4030` | `11411` / `30300` | 本地多 Silo 配置，不验证按角色放置 Grain |
| `ops-a` | `5011` | `4010` | `11211` / `30100` | 并行本地环境 A |
| `ops-b` | `5021` | `4020` | `11311` / `30200` | 并行本地环境 B |

`dev` 启动后，管理页是 `http://localhost:5001/admin`；游戏客户端连 `127.0.0.1:4000`，不是 HTTP 端口或 Orleans client gateway 端口。

Admin 页面构建、开发代理与 404 排查见 [Admin Console 使用指南](../AdminConsole/README.md)。这是本地开发和验收入口，不是已鉴权的生产管理面；部署限制见 [Admin 设计](../../Docs/design/12-ServerArchitecture/03-WebAdminConsoleDesign.md#63-会话校验与部署边界)。

并行开发可用端口和集群 ID 不同的 `ops-a`、`ops-b`。默认构建 Host 和 Gateway；已有对应构建配置的产物时，才加 `-NoBuild`。

```powershell
.\tools\start_abilitykit.ps1 -Profile ops-a,ops-b
```

只改 HTTP 和游戏 TCP 时，可用 `-GatewayPort` 和 `-TcpPort`。如需更改 Silo 监听、Orleans client gateway 或 primary Silo 端口，请使用 `-ProfileConfig` 指向自定义配置并更新相应 `silos` 条目：即使默认 `dev` 只有一个 Silo，显式 `silos` 也优先于顶层 Silo 端口参数。不要用端口覆盖让多个 profile 共用同一监听端口。

[`restart_all.ps1`](tools/restart_all.ps1) 是兼容入口，会传入自身的构建配置和端口默认值；按 profile 启动时优先使用 [`start_abilitykit.ps1`](tools/start_abilitykit.ps1)。

## 健康检查与排错

```powershell
Invoke-RestMethod 'http://localhost:5001/health/ready'
Invoke-RestMethod 'http://localhost:5001/health/live'
Test-NetConnection -ComputerName 127.0.0.1 -Port 4000
```

这里用的是 `dev` 的默认端口。先区分 HTTP 健康响应与游戏 TCP 可达；二者都正常也不证明登录、房间或战斗链路可用。旧写法 `/health` 不是当前 Gateway 的健康端点。各检查的准确含义见[启动顺序与健康语义](../../Docs/design/12-ServerArchitecture/01-OrleansRuntimeAndDeployment.md#51-本地启动顺序与健康语义)。

- 若启动器提示 Orleans client gateway 未监听并跳过 Gateway，先查 `logs/<instanceName>/host-<Role>-<SiloPort>.log` 和对应的 Orleans 端口，不要先排查 Admin 或游戏 TCP。
- 若 Host 已监听但 HTTP 或游戏 TCP 不通，查 `logs/<instanceName>/gateway.log`、实际 profile 的端口配置及占用情况。上述是开发服务日志；测试报告另存仓库根的 `local/Logs/`。

## 停止与清理

启动默认按所选配置的端口清理监听进程；只有确认是本机专用端口才运行。`-NoCleanup` 跳过清理（不会释放已占用的端口）；并行开发时不要使用会额外按项目命令行匹配进程的 `-CleanAll`。

只有一套开发环境运行时，可用停止脚本：

```powershell
.\tools\stop_abilitykit.ps1 -Profile dev
```

若启动时使用了自定义配置文件或有效端口覆盖，停止时须传入相同配置文件和对应端口参数。**停止脚本并不按实例隔离**：除按端口清理外，[`stop_abilitykit.ps1`](tools/stop_abilitykit.ps1) 还按 Host/Gateway 项目名匹配 `dotnet` 命令行，可能停止其他 profile。并行运行时，只结束已核对属于目标实例的 Host/Gateway 进程，不要用此脚本做隔离停止。

## Shooter 冒烟验证

从仓库根运行统一门禁，测试结果放在 `local/Logs/`。两条入口覆盖不同范围，不以本地启动检查代替：

```powershell
.\tools\run_test_gate.ps1 -Gate shooter-integration -ResultsDirectory local/Logs/test-gates
.\tools\run_test_gate.ps1 -Gate shooter-multiprocess -ResultsDirectory local/Logs/test-gates
```

`shooter-integration` 执行 Gateway、Grains 与 Smoke 契约测试；`shooter-multiprocess` 执行 TEST-01B 的 `minimal` 故障预设。[`run_shooter_smoke.ps1`](tools/run_shooter_smoke.ps1) / [`run_shooter_smoke.bat`](tools/run_shooter_smoke.bat) 仍可用于单进程自托管调试，不能当作两个独立客户端均为真实房间成员的验收。Smoke 拓扑和协议证据见 [Shooter 设计专题](../../Docs/design/09-ImplementationExamples/Shooter/03-GatewayOrleansSmoke.md#9-smokerunner-验收链路)。
