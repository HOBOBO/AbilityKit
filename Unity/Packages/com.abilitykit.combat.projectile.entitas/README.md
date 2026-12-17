# AbilityKit Combat Projectile Entitas Adapter

`com.abilitykit.combat.projectile.entitas` 把 Entitas 执行阶段接到核心包的 `IProjectileFrameDriver`，不持有投射物、区域、调度或快照状态。

## 安装与接入

Unity 宿主安装本包，并在自己的程序集引用 `AbilityKit.Combat.Projectile.Entitas`；.NET 宿主引用同名项目。`ProjectileTickSystem` 与 `ProjectileSystemsModule` 的命名空间仍为 `AbilityKit.Combat.Projectile`，但它们已不由核心程序集提供；迁移旧消费者时需要更新程序集引用并重新编译。

- 使用显式安装时，注册 `ProjectileSystemsModule` 并在 Entitas 安装阶段调用其 `Install`。该模块会注册核心服务并安装一个步进系统。
- 已有统一系统排序的宿主，仅注册 `ProjectileWorldModule`，把 `ProjectileTickSystem` 放进现有执行树；不要同时调用显式安装、自动发现或手工步进入口。
- 系统优先使用 `IFrameTime` 的帧号和步长；未提供时使用本地递增帧与 `IWorldClock`。此后备帧不属于可恢复的权威世界时钟。

不使用 Entitas 的宿主只需核心包。宿主仍负责碰撞服务、帧时钟和通知消费；本包不改变模拟或恢复语义。
