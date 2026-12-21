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
using AbilityKit.Modifiers;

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

        internal void Configure(WorldContainerBuilder builder, LocalCandidateConfigDescriptionReuse descriptions = null,
            AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages.LocalCandidateTriggerDocumentReuse documents = null)
        {
            using var metadata = builder.Build();
            var plans = metadata.GetDescriptor(typeof(TriggerPlanJsonDatabase)) ??
                throw new InvalidOperationException("直线配方需要先安装正式计划模块。");
            if (documents != null)
                builder.Register<AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages.IMobaTriggerPlanDatabaseFactory>(
                    WorldLifetime.Singleton, _ => new AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages.MobaTriggerPlanDatabaseFactory(documents));
            builder.Register<MobaConfigDatabase>(WorldLifetime.Singleton, services =>
            {
                var assets = services.Resolve<ITextAssetLoader>();
                var registry = services.Resolve<IMobaConfigTableRegistry>();
                var players = ReadPlayers(services);
                var database = new MobaConfigDatabase(registry, services.Resolve<IMobaConfigDtoDeserializer>());
                if (descriptions != null) descriptions.Load(assets, Load);
                else Load(MobaLubanConfigGroups.Create(assets, registry.Tables
                    .Where(table => table.FilePath != MobaConfigPaths.SkillFlowsFile).Select(table => table.FilePath).ToArray()));
                return database;

                void Load(IReadOnlyList<IConfigGroup> groups)
                {
                    /*
                     * 覆盖技能只需要属性模板的原始槽位。按正式配置组读取这一张表，
                     * 避免为查询槽位先构造一份随后立刻被覆盖的完整运行数据库。
                     * 后续全表仍经原配置组提交，每个世界持有独立 DTO 和运行表。
                     */
                    var templateGroup = groups.Single(group => group.Tables.Any(table => table.DtoType == typeof(BattleAttributeTemplateDTO)));
                    var templateTable = templateGroup.Tables.Single(table => table.DtoType == typeof(BattleAttributeTemplateDTO));
                    if (!templateGroup.Loader.TryLoad(templateTable.FilePath, out var templateBytes, out var templateText))
                        throw new InvalidOperationException("直线配方缺少正式属性模板表。");
                    var templates = (BattleAttributeTemplateDTO[])(templateBytes != null
                        ? templateGroup.Deserializer.DeserializeFromBytes(templateBytes, typeof(BattleAttributeTemplateDTO))
                        : templateGroup.Deserializer.DeserializeFromText(templateText, typeof(BattleAttributeTemplateDTO)));
                    var activeSkills = players.Select(player =>
                    {
                        var template = templates.SingleOrDefault(row => row.Id == player.AttributeTemplateId);
                        if (template?.ActiveSkills == null || template.ActiveSkills.Length < 3)
                            throw new InvalidOperationException("直线配方需要正式属性模板中的两个技能槽。");
                        return template.ActiveSkills.ToArray();
                    }).ToArray();
                    database.LoadFromGroups(groups.Select(group => (IConfigGroup)new ConfigGroup(group.Name, group.Loader,
                        new RecipeDeserializer(group.Deserializer, (rows, type) => ConfigureRows(rows, type, players, activeSkills),
                            descriptions != null && ReferenceEquals(group, templateGroup) ? templates : null,
                            templateBytes, templateText), group.Tables.ToArray())).ToArray());
                }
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
                var fingerprint = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(
                    JsonConvert.SerializeObject(inputs, new MagnitudeFingerprintConverter()))))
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

        /// <summary>
        /// 配方摘要只记录数值来源的有效值与稳定上下文键，不读取其他联合类型的派生属性。
        /// 负系数转无符号键及进程内上下文编号不能作为跨 Mono/.NET 的配置身份。
        /// </summary>
        private sealed class MagnitudeFingerprintConverter : JsonConverter<MagnitudeSource>
        {
            public override bool CanRead => false;
            public override MagnitudeSource ReadJson(JsonReader reader, Type objectType, MagnitudeSource existingValue,
                bool hasExistingValue, JsonSerializer serializer) => throw new NotSupportedException();
            public override void WriteJson(JsonWriter writer, MagnitudeSource value, JsonSerializer serializer)
            {
                serializer.Serialize(writer, new { value.Type, value.Data0, value.Data1,
                    Data2 = value.Type == MagnitudeSourceType.ContextFloat ? 0 : value.Data2,
                    ContextKey = value.Type == MagnitudeSourceType.ContextFloat ? value.ContextFloatKey : null,
                    value.ArrayData, value.PipelineData });
            }
        }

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
            private BattleAttributeTemplateDTO[] _prepared;
            private readonly byte[] _bytes;
            private readonly string _text;

            internal RecipeDeserializer(IConfigGroupDeserializer original, Func<Array, Type, Array> configure,
                BattleAttributeTemplateDTO[] prepared, byte[] bytes, string text)
            {
                _original = original;
                _configure = configure;
                _prepared = prepared;
                _bytes = prepared == null ? null : bytes;
                _text = prepared == null || bytes != null ? null : text;
            }

            private Array TakePrepared(Type type, byte[] bytes, string text)
            {
                if (_prepared == null || type != typeof(BattleAttributeTemplateDTO)) return null;
                var rows = _prepared;
                _prepared = null;
                var matches = bytes != null ? _bytes != null && bytes.AsSpan().SequenceEqual(_bytes) :
                    _bytes == null && text != null && string.Equals(text, _text, StringComparison.Ordinal);
                return matches ? rows : null;
            }

            /// <summary>
            /// 同次加载、相同文本的属性表只交付一次，其他请求沿用原解码器。
            /// </summary>
            public Array DeserializeFromText(string text, Type type) =>
                _configure(TakePrepared(type, null, text) ?? _original.DeserializeFromText(text, type), type);

            /// <summary>
            /// 核对完整源字节后移交当前世界的属性表，不跨世界保存可变行。
            /// </summary>
            public Array DeserializeFromBytes(byte[] bytes, Type type) =>
                _configure(TakePrepared(type, bytes, null) ?? _original.DeserializeFromBytes(bytes, type), type);
            public bool CanHandle(Type type) => _original.CanHandle(type);
        }

    }
}
