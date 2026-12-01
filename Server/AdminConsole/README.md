# AbilityKit Admin Console

独立的 AbilityKit Orleans Gateway 后台前端工程，使用 Vite + Vue 3 + TypeScript。

> 核校范围（2026-11-27）：本地启动配置、开发代理和静态托管已对照源码；未启动服务、重建页面或运行浏览器验收。

## 本地开发

先按 [Orleans 本地指南](../Orleans/README.md#本地启动)启动 Host 和 Gateway。使用默认 `dev` 时，Gateway HTTP 端口是 `5001`，不是游戏 TCP 的 `4000`。在 `Server/AdminConsole/` 下用 PowerShell 启动仅供本机访问的前端：

```powershell
npm install
$env:ABILITYKIT_GATEWAY_URL = 'http://localhost:5001'
npm exec -- vite --host 127.0.0.1 --port 5173
```

打开 `http://127.0.0.1:5173/admin/`（如端口被占用，以 Vite 输出为准）。[`vite.config.ts`](vite.config.ts) 将 `/api` 与 `/debug` 转发到 `ABILITYKIT_GATEWAY_URL`；未设置时代理回退到 `http://localhost:5000`，与 Orleans `dev` profile 不同。换 Gateway 或改端口时，更新变量并重启 Vite。不要把 `VITE_ABILITYKIT_GATEWAY_URL` 当作同一变量：它改变浏览器 API 基址，跨源时不会通过这个开发代理。

仓库 `npm run dev` 脚本会监听 `0.0.0.0`，不要在共享网络把它当作本机隔离入口。后台的会话登录不是管理员鉴权；相关路由不得直接对不可信网络开放。详见[配置与访问边界](../../Docs/design/12-ServerArchitecture/03-WebAdminConsoleDesign.md#63-会话校验与部署边界)。

## Gateway 静态托管

前端依赖安装后，在 `Server/AdminConsole/` 单独构建；Gateway 的 .NET 构建不会代跑 Vite。构建会替换 `wwwroot/admin` 的既有前端产物，先确认工作区没有需要保留的产物改动。

```powershell
$logDir = "../../local/Logs/admin-console/$(Get-Date -Format yyyyMMdd-HHmmss)"
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
npm run build 2>&1 | Tee-Object -FilePath "$logDir/build.log"
```

构建成功后，`../Orleans/src/AbilityKit.Orleans.Gateway/wwwroot/admin` 下应有 `index.html` 和资源文件。打开 Gateway 的 `/admin`（默认 `http://localhost:5001/admin`）。默认 API 走页面同源，不经 Vite 代理。

- `/admin` 能跳转但页面或资源返回 404：先核对当前运行的 Gateway 是否包含 `wwwroot/admin` 产物。
- Vite 页面打开但 API 请求失败：先核对代理目标与 Gateway 的实际 HTTP 端口，再按[健康检查与排错](../Orleans/README.md#健康检查与排错)区分 Gateway 未启动和后端业务失败。页面能打开不代表 Orleans 调用成功。

## 英雄技能批次排查

用现有 .NET Battle Scenario Runner 批跑并留档，参见[运行示例](../../Docs/design/09-ImplementationExamples/MOBA/31-MobaBattleScenarioSkillAcceptanceWorkflow.md#console-批跑与离线排查)。在 Admin 的「技能分析 → 英雄技能批次排查」选择 `--output-dir` 指定的目录，或单个已发布批次。支持目录选择的浏览器（如 Edge 或 Chrome）会在本机读取索引；需要查看更多诊断时再打开单场证据。不上传文件、不需要战斗会话，不在网页启动 Unity 或运行场景。

可按用例和验收状态筛选批次，在单场证据中查看技能链、按帧排布的战斗事件、实体关系及已保存帧的属性。没有证据时仍能看验收判定；属性快照不是整场逐帧历史。刷新页面后需重新选择目录。网页暂不提供共享目录、写入、删除或跨批对比。

先点批次概览的判定卡筛选用例。打开单场证据后，事件轨道按模拟帧聚合伤害、技能、对象、告警等已记录事件；点柱子可按类别和帧区间收窄明细，再从具体事件跳到同场 Trace 或实体。柱高只用于同一轨道内比较，不表示伤害量，也不改变验收判定。
