using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Game.Flow;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.CreateWorld;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;

namespace AbilityKit.Game.Battle.Testing
{
    /// <summary>
    /// 显式测试宿主的受限直线弹体配方。两端各自配置正式战斗系统；不改生产资源，
    /// 不携带恢复器，也不在共享执行链中识别技能或英雄身份。
    /// </summary>
    public sealed class MobaStraightFlightScenarioRecipe : IWorldModule, IWorldModuleInfo, IEntitasSystemsInstaller
    {
        /// <summary>
        /// 配方必须在正式服务与配置描述符之后装配，不依赖宿主追加模块的先后顺序。
        /// </summary>
        public string Id => "moba.test.straight-flight";
        /// <summary>
        /// 保持既有模块顺序，由显式依赖确定本配方的安装位置。
        /// </summary>
        public int Order => 0;
        /// <summary>
        /// 配方只覆盖正式启动模块提供的配置工厂和动作注册。
        /// </summary>
        public Type[] DependsOn => new[] { typeof(AbilityKit.Demo.Moba.Systems.MobaServicesAutoModule),
            typeof(AbilityKit.Demo.Moba.Systems.MobaWorldBootstrapModule) };
        /// <summary>
        /// 配方不额外排斥正式模块；活动机制仍由恢复准入验证。
        /// </summary>
        public Type[] ConflictsWith => Array.Empty<Type>();

        /// <summary>
        /// 本配方使用的独立空碰撞层及测试内容身份。
        /// </summary>
        public const int Mask = 1 << 24, ProjectileId = 982103, FlowId = 982101, TriggerId = 982102,
            ActionId = 982104, IdleFlowId = 982105;
        private readonly int _speed, _lifetimeMs;

        /// <summary>
        /// 速度与寿命是内容参数，恢复代码不根据这些参数分流。
        /// </summary>
        public MobaStraightFlightScenarioRecipe(int speed = 8, int lifetimeMs = 800)
        {
            if (speed <= 0 || lifetimeMs <= 0) throw new ArgumentOutOfRangeException(nameof(speed));
            _speed = speed; _lifetimeMs = lifetimeMs;
        }

        /// <summary>
        /// 包装配置工厂，确保在任何角色初始化和被动激活前完成本次世界的测试装配。
        /// </summary>
        public void Configure(WorldContainerBuilder builder)
        {
            ActionSchemaRegistry.Register(new AbilityKit.Triggering.Registry.ActionId(ActionId), new RecipeSchema());
            using var metadata = builder.Build();
            var plans = metadata.GetDescriptor(typeof(TriggerPlanJsonDatabase)) ??
                throw new InvalidOperationException("直线配方需要先安装正式计划模块。");
            builder.Register<MobaConfigDatabase>(WorldLifetime.Singleton, services =>
            {
                var assets = services.Resolve<ITextAssetLoader>();
                var registry = services.Resolve<IMobaConfigTableRegistry>();
                var players = ReadPlayers(services);
                var database = new MobaConfigDatabase(registry, services.Resolve<IMobaConfigDtoDeserializer>());
                var groups = MobaLubanConfigGroups.Create(assets, registry.Tables
                    .Where(table => table.FilePath != MobaConfigPaths.SkillFlowsFile).Select(table => table.FilePath).ToArray());
                database.LoadFromGroups(groups);
                var activeSkills = players.Select(player =>
                {
                    if (!database.TryGetAttributeTemplate(player.AttributeTemplateId, out var template) ||
                        template.ActiveSkills.Count < 3)
                        throw new InvalidOperationException("直线配方需要正式属性模板中的两个技能槽。");
                    return template.ActiveSkills.ToArray();
                }).ToArray();
                database.LoadFromGroups(groups.Select(group => (IConfigGroup)new ConfigGroup(group.Name, group.Loader,
                    new RecipeDeserializer(group.Deserializer, (rows, type) => ConfigureRows(rows, type, players, activeSkills)), group.Tables.ToArray())).ToArray());
                return database;
            });
            builder.Register<TriggerPlanJsonDatabase>(WorldLifetime.Scoped, services =>
            {
                var database = (TriggerPlanJsonDatabase)plans.Factory(services);
                var overlay = new TriggerPlanJsonDatabase();
                overlay.LoadFromJson("{\"format\":\"runtime\",\"formatVersion\":1,\"triggers\":[" +
                    "{\"triggerId\":" + TriggerId + ",\"actions\":[{\"actionId\":" + ActionId + ",\"arity\":0}]}]}");
                database.MergeFrom(overlay);
                return database;
            });
            builder.Register<LocalStateSyncSkillRecoverySettings>(WorldLifetime.Scoped, services =>
            {
                var database = services.Resolve<MobaConfigDatabase>();
                var players = ReadPlayers(services);
                var inputs = new object[] { "moba-straight-flight-n1-v1", _speed, _lifetimeMs,
                    players.Select(player => new { player.HeroId, player.AttributeTemplateId, player.Level,
                        player.BasicAttackSkillId, player.SkillIds }).ToArray(),
                    database.GetAllCharacters().OrderBy(row => row.Id).ToArray(),
                    database.GetAllSkills().OrderBy(row => row.Id).ToArray(),
                    database.GetTable<BattleAttributeTemplateMO>().All().OrderBy(row => row.Id).ToArray(),
                    database.GetTable<ModelMO>().All().OrderBy(row => row.Id).ToArray(),
                    database.GetAllMotionGroups().OrderBy(row => row.Id).ToArray(),
                    services.Resolve<TriggerPlanJsonDatabase>().ContentRevision };
                using var hash = SHA256.Create();
                var fingerprint = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(inputs))))
                    .Replace("-", string.Empty);
                return new LocalStateSyncSkillRecoverySettings(Mask, fingerprint);
            });
        }

        private static MobaPlayerLoadout[] ReadPlayers(IWorldResolver services)
        {
            var data = services.Resolve<WorldInitData>();
            if (!MobaCreateWorldInitCodec.TryDeserialize(data.Payload, out var payload))
                throw new InvalidOperationException("直线配方缺少正式开局装载。");
            return payload.Spec.Players;
        }

        private Array ConfigureRows(Array original, Type type, MobaPlayerLoadout[] players, int[][] activeSkills)
        {
            if (type == typeof(CharacterDTO))
            {
                foreach (var character in (CharacterDTO[])original)
                    if (players.Any(player => player.HeroId == character.Id)) character.PassiveSkillIds = Array.Empty<int>();
            }
            if (type == typeof(BattleAttributeTemplateDTO))
                foreach (var template in (BattleAttributeTemplateDTO[])original)
                    if (players.Any(player => player.AttributeTemplateId == template.Id)) template.PassiveSkills = Array.Empty<int>();
            if (type == typeof(SkillDTO))
            {
                foreach (var skills in activeSkills)
                {
                    for (var index = 1; index < 3; index++)
                    {
                        foreach (var skill in ((SkillDTO[])original).Where(skill => skill.Id == skills[index]))
                        {
                            skill.PreCastFlowId = 0; skill.CastFlowId = index == 1 ? FlowId : IdleFlowId;
                            skill.LevelTableId = 0; skill.RequiredTargetQueryId = 0; skill.AllowCastWithoutTarget = true;
                        }
                    }
                }
            }
            if (type == typeof(ProjectileDTO))
                return ((ProjectileDTO[])original).Where(row => row.Id != ProjectileId).Append(
                    new ProjectileDTO { Id = ProjectileId, Speed = _speed, LifetimeMs = _lifetimeMs,
                        MaxDistance = 40, CollisionLayerMask = Mask, HitPolicyKind = (int)ProjectileHitPolicyKind.ExitOnHit }).ToArray();
            if (type == typeof(SkillFlowDTO))
                return ((SkillFlowDTO[])original).Where(row => row.Id != FlowId && row.Id != IdleFlowId).Concat(new[] {
                    new SkillFlowDTO { Id = FlowId, Phases = new[] { new SkillPhaseDTO { Type = (int)SkillPhaseType.RulePlan,
                        PhaseId = "flight", RulePlan = new SkillRulePlanPhaseDTO { TriggerIds = new[] { TriggerId }, AbortOnFailure = true } } } },
                    new SkillFlowDTO { Id = IdleFlowId, Phases = new[] { new SkillPhaseDTO { Type = (int)SkillPhaseType.Delay,
                        PhaseId = "idle", Delay = new SkillDelayPhaseDTO { DelayMs = 1 } } } }
                }).ToArray();
            return original;
        }

        private sealed class RecipeDeserializer : IConfigGroupDeserializer
        {
            private readonly IConfigGroupDeserializer _original;
            private readonly Func<Array, Type, Array> _configure;
            internal RecipeDeserializer(IConfigGroupDeserializer original, Func<Array, Type, Array> configure)
            { _original = original; _configure = configure; }
            public Array DeserializeFromText(string text, Type type) => _configure(_original.DeserializeFromText(text, type), type);
            public Array DeserializeFromBytes(byte[] bytes, Type type) => _configure(_original.DeserializeFromBytes(bytes, type), type);
            public bool CanHandle(Type type) => _original.CanHandle(type);
        }

        private sealed class RecipeSchema : IActionSchema
        {
            public AbilityKit.Triggering.Registry.ActionId ActionId => new(MobaStraightFlightScenarioRecipe.ActionId);
            public Type ArgsType => typeof(object);
            public object ParseArgs(Dictionary<string, ActionArgValue> args, object context) => args;
            public bool TryValidateArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
            {
                error = args.Length == 0 ? null : "直线测试动作不接受参数。";
                return error == null;
            }
        }

        /// <summary>
        /// 正常施法经正式发射服务执行；仅测试内容绑定使用上述内容 ID。
        /// </summary>
        public void Install(Entitas.IContexts contexts, Entitas.Systems systems, IWorldResolver services)
        {
            services.Resolve<ActionRegistry>().Register<NamedAction0<object, object, IWorldResolver>>(
                new AbilityKit.Triggering.Registry.ActionId(ActionId), (args, _, action) =>
                {
                    if (args is not SkillPipelineContext cast || !cast.TryGetOrigin(out var origin))
                    {
                        action.Control.RejectAction("直线配方缺少施法来源。");
                        return;
                    }
                    var source = new ProjectileSourceContext(cast.CasterActorId, 0, ProjectileId,
                        origin.ImmediateContextId, origin.EffectiveRootContextId, origin.OwnerContextId, cast.RuntimeHandle, in origin);
                    var delta = action.Context.Resolve<IFrameTime>().DeltaTime;
                    if (!(delta > 0f) || float.IsInfinity(delta))
                        throw new InvalidOperationException("直线配方需要正式固定步长。");
                    var lifetimeFrames = Math.Max(1, checked((int)Math.Round(_lifetimeMs / (1000d * delta))));
                    if (!action.Context.Resolve<MobaProjectileService>().Shoot(cast.CasterActorId, ProjectileEmitterType.Linear,
                            ProjectileId, _speed, lifetimeFrames, 40, cast.AimPos, cast.AimDir, in source))
                        action.Control.RejectAction("直线配方发射失败。");
                }, isDeterministic: true);
        }
    }
}
