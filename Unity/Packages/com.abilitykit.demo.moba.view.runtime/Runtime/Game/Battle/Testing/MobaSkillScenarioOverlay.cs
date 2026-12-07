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
    /// 有限技能测试配方共用的初始化前配置覆盖。只负责内容与指纹，
    /// 不恢复世界、不持有输入会话，也不改变生产资源。
    /// </summary>
    internal sealed class MobaSkillScenarioOverlay
    {
        private readonly int _mask, _version, _flowId, _idleFlowId, _triggerId;
        private readonly object[] _identity;
        private readonly string _triggerJson;
        private readonly Func<Array, Type, Array> _content;

        internal MobaSkillScenarioOverlay(int mask, int version, int flowId, int idleFlowId, int triggerId,
            object[] identity, string triggerJson, Func<Array, Type, Array> content)
        {
            _mask = mask; _version = version; _flowId = flowId; _idleFlowId = idleFlowId; _triggerId = triggerId;
            _identity = identity; _triggerJson = triggerJson; _content = content;
        }

        internal void Configure(WorldContainerBuilder builder)
        {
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
                overlay.LoadFromJson(_triggerJson);
                database.MergeFrom(overlay);
                return database;
            });
            builder.Register<LocalStateSyncSkillRecoverySettings>(WorldLifetime.Scoped, services =>
            {
                var database = services.Resolve<MobaConfigDatabase>();
                var players = ReadPlayers(services);
                var inputs = _identity.Concat(new object[] {
                    players.Select(player => new { player.HeroId, player.AttributeTemplateId, player.Level,
                        player.BasicAttackSkillId, player.SkillIds }).ToArray(),
                    database.GetAllCharacters().OrderBy(row => row.Id).ToArray(),
                    database.GetAllSkills().OrderBy(row => row.Id).ToArray(),
                    database.GetTable<BattleAttributeTemplateMO>().All().OrderBy(row => row.Id).ToArray(),
                    database.GetTable<ModelMO>().All().OrderBy(row => row.Id).ToArray(),
                    database.GetAllMotionGroups().OrderBy(row => row.Id).ToArray(),
                    services.Resolve<TriggerPlanJsonDatabase>().ContentRevision }).ToArray();
                if (_version >= 3)
                    inputs = inputs.Concat(new object[] { database.GetTable<BuffMO>().All().OrderBy(row => row.Id).ToArray(),
                        database.GetTable<SkillFlowMO>().All().OrderBy(row => row.Id).ToArray() }).ToArray();
                if (_version >= 2)
                    inputs = inputs.Concat(new object[] { database.GetTable<BattleMapMO>().All().OrderBy(row => row.Id).Select(map => new {
                        map.Id, map.Name, Center = Vector(map.Bounds.Center), Size = Vector(map.Bounds.Size),
                        Walkable = map.WalkableAreas.Select(area => new { area.Id, area.Name, Center = Vector(area.Center), Size = Vector(area.Size) }).ToArray(),
                        Spawns = map.SpawnPoints.Select(spawn => new { spawn.Id, spawn.TeamId, Position = Vector(spawn.Position), spawn.YawDegrees }).ToArray(),
                        Colliders = map.CollisionObjects.Select(shape => new { shape.Id, shape.Name, shape.ObjectType, shape.ShapeType,
                            Position = Vector(shape.Position), Rotation = Vector(shape.RotationEuler), Size = Vector(shape.Size),
                            shape.Radius, shape.Height, shape.CollisionLayer, shape.BlocksMovement, shape.ProjectileResponse, shape.GenerateView }).ToArray()
                    }).ToArray() }).ToArray();
                using var hash = SHA256.Create();
                var fingerprint = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(inputs))))
                    .Replace("-", string.Empty);
                return new LocalStateSyncSkillRecoverySettings(_mask, fingerprint, _version);
            });
        }

        private static MobaPlayerLoadout[] ReadPlayers(IWorldResolver services)
        {
            var data = services.Resolve<WorldInitData>();
            if (!MobaCreateWorldInitCodec.TryDeserialize(data.Payload, out var payload))
                throw new InvalidOperationException("直线配方缺少正式开局装载。");
            return payload.Spec.Players;
        }

        private static float[] Vector(AbilityKit.Core.Mathematics.Vec3 value) => new[] { value.X, value.Y, value.Z };

        private Array ConfigureRows(Array original, Type type, MobaPlayerLoadout[] players, int[][] activeSkills)
        {
            if (_version >= 2 && type == typeof(BattleMapDTO))
                foreach (var map in (BattleMapDTO[])original) map.CollisionObjects = Array.Empty<MapCollisionObjectDTO>();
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
                            skill.PreCastFlowId = 0; skill.CastFlowId = index == 1 ? _flowId : _idleFlowId;
                            skill.LevelTableId = 0; skill.RequiredTargetQueryId = 0; skill.AllowCastWithoutTarget = true;
                        }
                    }
                }
            }
            if (type == typeof(SkillFlowDTO))
                return _content(((SkillFlowDTO[])original).Where(row => row.Id != _flowId && row.Id != _idleFlowId).Concat(new[] {
                    new SkillFlowDTO { Id = _flowId, Phases = new[] { new SkillPhaseDTO { Type = (int)SkillPhaseType.RulePlan,
                        PhaseId = _version == 1 ? "flight" : "motion", RulePlan = new SkillRulePlanPhaseDTO { TriggerIds = new[] { _triggerId }, AbortOnFailure = true } } } },
                    new SkillFlowDTO { Id = _idleFlowId, Phases = new[] { new SkillPhaseDTO { Type = (int)SkillPhaseType.Delay,
                        PhaseId = "idle", Delay = new SkillDelayPhaseDTO { DelayMs = 1 } } } }
                }).ToArray(), type);
            return _content(original, type);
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

    }
}
