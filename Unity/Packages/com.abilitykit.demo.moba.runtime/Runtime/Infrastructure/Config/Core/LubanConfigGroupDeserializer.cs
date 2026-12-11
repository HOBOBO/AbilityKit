using System;
using System.Collections.Generic;
using AbilityKit.Ability.Config;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using Newtonsoft.Json.Linq;
using AbilityKit.Demo.Moba.Share.Config;

namespace AbilityKit.Demo.Moba.Config.Core
{
    /// <summary>
    /// Luban 配置组反序列化器。
    /// 将 Luban 导出的 JSON 转换为框架的 MO DTO 类型。
    ///
    /// Luban 导出的 JSON 字段名与框架 DTO 不同：
    /// - Luban 使用 "Code"，框架使用 "Id"
    /// - 需要处理字段映射和默认值
    /// </summary>
    public sealed class LubanConfigGroupDeserializer : ConfigGroupDeserializerBase
    {
        public static readonly LubanConfigGroupDeserializer Instance = new LubanConfigGroupDeserializer();

        private LubanConfigGroupDeserializer() { }

        public override Array DeserializeFromBytes(byte[] bytes, Type dtoType)
        {
            throw new NotSupportedException(
                $"[{nameof(LubanConfigGroupDeserializer)}] Bytes deserialization not supported. Use JSON format.");
        }

        public override Array DeserializeFromText(string text, Type dtoType)
        {
            if (string.IsNullOrEmpty(text)) return Array.CreateInstance(dtoType, 0);

            try
            {
                var token = JToken.Parse(text);
                if (token is not JArray array)
                {
                    throw new InvalidOperationException(
                        $"Expected a JSON array root for DTO type '{dtoType.FullName}', but found '{token.Type}'.");
                }

                var list = new List<object>();
                foreach (var item in array)
                {
                    var obj = DeserializeItem(item as JObject, dtoType);
                    if (obj != null) list.Add(obj);
                }

                var result = Array.CreateInstance(dtoType, list.Count);
                for (int i = 0; i < list.Count; i++) result.SetValue(list[i], i);
                return result;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Failed to deserialize {dtoType.Name}: {ex.Message}", ex);
            }
        }

        public override bool CanHandle(Type dtoType)
        {
            return dtoType.Namespace == "AbilityKit.Demo.Moba.Config.BattleDemo.MO";
        }

        private static object DeserializeItem(JObject obj, Type dtoType)
        {
            if (obj == null) return null;

            // 根据类型分发。
            if (dtoType == typeof(CharacterDTO)) return DeserializeCharacter(obj);
            if (dtoType == typeof(BattleAttributeTemplateDTO)) return DeserializeBattleAttributeTemplate(obj);
            if (dtoType == typeof(SkillDTO)) return DeserializeSkill(obj);
            if (dtoType == typeof(PassiveSkillDTO)) return DeserializePassiveSkill(obj);
            if (dtoType == typeof(SkillButtonTemplateDTO)) return DeserializeSkillButtonTemplate(obj);
            if (dtoType == typeof(ContinuousTagTemplateDTO)) return DeserializeContinuousTagTemplate(obj);
            if (dtoType == typeof(SearchQueryTemplateDTO)) return DeserializeSearchQueryTemplate(obj);
            if (dtoType == typeof(BuffDTO)) return DeserializeBuff(obj);
            if (dtoType == typeof(ContinuousProcessDTO)) return DeserializeContinuousProcess(obj);
            if (dtoType == typeof(ModelDTO)) return DeserializeModel(obj);
            if (dtoType == typeof(ProjectileLauncherDTO)) return DeserializeProjectileLauncher(obj);
            if (dtoType == typeof(ProjectileDTO)) return DeserializeProjectile(obj);
            if (dtoType == typeof(AoeDTO)) return DeserializeAoe(obj);
            if (dtoType == typeof(EmitterDTO)) return DeserializeEmitter(obj);
            if (dtoType == typeof(SummonDTO)) return DeserializeSummon(obj);
            if (dtoType == typeof(SummonAttrInheritDTO)) return DeserializeSummonAttrInherit(obj);
            if (dtoType == typeof(SkillFlowDTO)) return DeserializeSkillFlow(obj);
            if (dtoType == typeof(SkillLevelTableDTO)) return DeserializeSkillLevelTable(obj);
            if (dtoType == typeof(ComponentTemplateDTO)) return DeserializeComponentTemplate(obj);
            if (dtoType == typeof(PresentationTemplateDTO)) return DeserializePresentationTemplate(obj);
            if (dtoType == typeof(SpawnSummonActionTemplateDTO)) return DeserializeSpawnSummonActionTemplate(obj);

            // 默认：尝试使用 JObject 反序列化。
            return obj.ToObject(dtoType);
        }

        private static CharacterDTO DeserializeCharacter(JObject obj)
        {
            // Luban: Code, Name, Career, ModelId, AttributeTemplateId
            // 妗嗘灦: Id, Name, SkillIds, PassiveSkillIds, ModelId, AttributeTemplateId
            var dto = new CharacterDTO
            {
                Id = obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                ModelId = obj["ModelId"]?.Value<int>() ?? 0,
                AttributeTemplateId = obj["AttributeTemplateId"]?.Value<int>() ?? 0,
                SkillIds = obj["ActiveSkills"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                AdditionalSkillSlots = obj["AdditionalSkillSlots"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                PassiveSkillIds = obj["PassiveSkills"]?.ToObject<int[]>() ?? Array.Empty<int>()
            };
            return dto;
        }

        private static BattleAttributeTemplateDTO DeserializeBattleAttributeTemplate(JObject obj)
        {
            // 框架 DTO: Id, ActiveSkills, PassiveSkills, Hp, MaxHp, ExtraHp, ...
            // 没有 Name 字段。
            var dto = new BattleAttributeTemplateDTO
            {
                Id = obj["Code"]?.Value<int>() ?? obj["Id"]?.Value<int>() ?? 0,
                BasicAttackSkillId = obj["BasicAttackSkillId"]?.Value<int>() ?? 0,
                ActiveSkills = obj["ActiveSkills"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                PassiveSkills = obj["PassiveSkills"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                Hp = obj["Hp"]?.Value<int>() ?? 0,
                MaxHp = obj["MaxHp"]?.Value<int>() ?? 0,
                ExtraHp = obj["ExtraHp"]?.Value<int>() ?? 0,
                PhysicsAttack = obj["PhysicsAttack"]?.Value<int>() ?? 0,
                MagicAttack = obj["MagicAttack"]?.Value<int>() ?? 0,
                ExtraPhysicsAttack = obj["ExtraPhysicsAttack"]?.Value<int>() ?? 0,
                ExtraMagicAttack = obj["ExtraMagicAttack"]?.Value<int>() ?? 0,
                PhysicsDefense = obj["PhysicsDefense"]?.Value<int>() ?? 0,
                MagicDefense = obj["MagicDefense"]?.Value<int>() ?? 0,
                Mana = obj["Mana"]?.Value<int>() ?? 0,
                MaxMana = obj["MaxMana"]?.Value<int>() ?? 0,
                CriticalR = obj["CriticalR"]?.Value<int>() ?? 0,
                AttackSpeedR = obj["AttackSpeedR"]?.Value<int>() ?? 0,
                CooldownReduceR = obj["CooldownReduceR"]?.Value<int>() ?? 0,
                PhysicsPenetrationR = obj["PhysicsPenetrationR"]?.Value<int>() ?? 0,
                MagicPenetrationR = obj["MagicPenetrationR"]?.Value<int>() ?? 0,
                MoveSpeed = obj["MoveSpeed"]?.Value<float>() ?? 0f,
                PhysicsBloodsuckingR = obj["PhysicsBloodsuckingR"]?.Value<int>() ?? 0,
                MagicBloodsuckingR = obj["MagicBloodsuckingR"]?.Value<int>() ?? 0,
                AttackRange = obj["AttackRange"]?.Value<int>() ?? 0,
                PerSecondBloodR = obj["PerSecondBloodR"]?.Value<int>() ?? 0,
                PerSecondManaR = obj["PerSecondManaR"]?.Value<int>() ?? 0,
                ResilienceR = obj["ResilienceR"]?.Value<int>() ?? 0,
                ManaRegenPerSecond = obj["ManaRegenPerSecond"]?.Value<float>() ?? 0f,
                ManaRegenPerSecondGrowth = obj["ManaRegenPerSecondGrowth"]?.Value<float>() ?? 0f,
                HpGrowth = obj["HpGrowth"]?.Value<int>() ?? 0,
                MaxHpGrowth = obj["MaxHpGrowth"]?.Value<int>() ?? 0,
                ExtraHpGrowth = obj["ExtraHpGrowth"]?.Value<int>() ?? 0,
                PhysicsAttackGrowth = obj["PhysicsAttackGrowth"]?.Value<int>() ?? 0,
                MagicAttackGrowth = obj["MagicAttackGrowth"]?.Value<int>() ?? 0,
                ExtraPhysicsAttackGrowth = obj["ExtraPhysicsAttackGrowth"]?.Value<int>() ?? 0,
                ExtraMagicAttackGrowth = obj["ExtraMagicAttackGrowth"]?.Value<int>() ?? 0,
                PhysicsDefenseGrowth = obj["PhysicsDefenseGrowth"]?.Value<int>() ?? 0,
                MagicDefenseGrowth = obj["MagicDefenseGrowth"]?.Value<int>() ?? 0,
                ManaGrowth = obj["ManaGrowth"]?.Value<int>() ?? 0,
                MaxManaGrowth = obj["MaxManaGrowth"]?.Value<int>() ?? 0,
                CriticalRGrowth = obj["CriticalRGrowth"]?.Value<int>() ?? 0,
                AttackSpeedRGrowth = obj["AttackSpeedRGrowth"]?.Value<int>() ?? 0,
                CooldownReduceRGrowth = obj["CooldownReduceRGrowth"]?.Value<int>() ?? 0,
                PhysicsPenetrationRGrowth = obj["PhysicsPenetrationRGrowth"]?.Value<int>() ?? 0,
                MagicPenetrationRGrowth = obj["MagicPenetrationRGrowth"]?.Value<int>() ?? 0,
                MoveSpeedGrowth = obj["MoveSpeedGrowth"]?.Value<float>() ?? 0f,
                PhysicsBloodsuckingRGrowth = obj["PhysicsBloodsuckingRGrowth"]?.Value<int>() ?? 0,
                MagicBloodsuckingRGrowth = obj["MagicBloodsuckingRGrowth"]?.Value<int>() ?? 0,
                AttackRangeGrowth = obj["AttackRangeGrowth"]?.Value<int>() ?? 0,
                PerSecondBloodRGrowth = obj["PerSecondBloodRGrowth"]?.Value<int>() ?? 0,
                PerSecondManaRGrowth = obj["PerSecondManaRGrowth"]?.Value<int>() ?? 0,
                ResilienceRGrowth = obj["ResilienceRGrowth"]?.Value<int>() ?? 0
            };
            return dto;
        }

        private static SkillDTO DeserializeSkill(JObject obj)
        {
            var dto = new SkillDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                CooldownMs = obj["CooldownMs"]?.Value<int>() ?? 0,
                Range = obj["Range"]?.Value<int>() ?? 0,
                IconId = obj["IconId"]?.Value<int>() ?? 0,
                Category = obj["Category"]?.Value<int>() ?? 0,
                SkillType = obj["SkillType"]?.Value<int>() ?? 0,
                CastConflictGroup = obj["CastConflictGroup"]?.Value<int>() ?? 0,
                InterruptPriority = obj["InterruptPriority"]?.Value<int>() ?? 0,
                InterruptRunning = obj["InterruptRunning"]?.Value<bool>() ?? false,
                Uninterruptible = obj["Uninterruptible"]?.Value<bool>() ?? false,
                TargetLostPolicy = obj["TargetLostPolicy"]?.Value<int>() ?? 0,
                Tags = obj["Tags"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                SkillButtonTemplateId = obj["SkillButtonTemplateId"]?.Value<int>() ?? 0,
                RequiredTargetQueryId = obj["RequiredTargetQueryId"]?.Value<int>() ?? 0,
                AllowCastWithoutTarget = obj["AllowCastWithoutTarget"]?.Value<bool>() ?? false,
                LevelTableId = obj["LevelTableId"]?.Value<int>() ?? 0,
                PreCastFlowId = obj["PreCastFlowId"]?.Value<int>() ?? 0,
                CastFlowId = obj["CastFlowId"]?.Value<int>() ?? 0,
                ExecutionBlockedResultMask = obj["ExecutionBlockedResultMask"]?.Value<ulong>() ?? 0UL
            };
            return dto;
        }

        private static PassiveSkillDTO DeserializePassiveSkill(JObject obj)
        {
            var dto = new PassiveSkillDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                CooldownMs = obj["CooldownMs"]?.Value<int>() ?? 0,
                TriggerIds = obj["TriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                ContinuousProcessIds = obj["ContinuousProcessIds"]?.ToObject<int[]>() ?? Array.Empty<int>()
            };
            return dto;
        }

        private static SkillButtonTemplateDTO DeserializeSkillButtonTemplate(JObject obj)
        {
            var dto = new SkillButtonTemplateDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                LongPressSeconds = obj["LongPressSeconds"]?.Value<float>() ?? 0,
                DragThreshold = obj["DragThreshold"]?.Value<float>() ?? 0,
                EnableAim = obj["EnableAim"]?.Value<bool>() ?? false,
                AimMode = obj["AimMode"]?.Value<int>() ?? 0,
                AimMaxRadius = obj["AimMaxRadius"]?.Value<float>() ?? 0,
                IndicatorShape = obj["IndicatorShape"]?.Value<int>() ?? 0,
                IndicatorWorldWidth = obj["IndicatorWorldWidth"]?.Value<float>() ?? 0,
                UsePointMode = obj["UsePointMode"]?.Value<int>() ?? 0,
                SelectRange = obj["SelectRange"]?.Value<float>() ?? 0,
                PointRangePolicy = (AbilityKit.Demo.Moba.Share.Config.PointRangePolicy)(obj["PointRangePolicy"]?.Value<int>() ?? 0),
                FaceToAim = obj["FaceToAim"]?.Value<bool>() ?? false
            };
            return dto;
        }

        private static ContinuousTagTemplateDTO DeserializeContinuousTagTemplate(JObject obj)
        {
            var dto = new ContinuousTagTemplateDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                ExecutionBlockedResultMask = obj["ExecutionBlockedResultMask"]?.Value<ulong>() ?? 0UL,
            };

            dto.ActivationRequiredTagNames = ReadTagNames(obj["ActivationRequiredTags"] ?? obj["ActivationRequiredTagNames"]);
            dto.ActivationBlockedTagNames = ReadTagNames(obj["ActivationBlockedTags"] ?? obj["ActivationBlockedTagNames"]);
            dto.ApplicationTagNames = ReadTagNames(obj["ApplicationTags"] ?? obj["ApplicationTagNames"]);
            dto.RemovalRequiredTagNames = ReadTagNames(obj["RemovalRequiredTags"] ?? obj["RemovalRequiredTagNames"]);
            dto.RemovalBlockedTagNames = ReadTagNames(obj["RemovalBlockedTags"] ?? obj["RemovalBlockedTagNames"]);
            dto.OngoingRequiredTagNames = ReadTagNames(obj["OngoingRequiredTags"] ?? obj["OngoingRequiredTagNames"]);
            dto.OngoingBlockedTagNames = ReadTagNames(obj["OngoingBlockedTags"] ?? obj["OngoingBlockedTagNames"]);
            dto.ActivationCondition = obj["ActivationCondition"]?.ToObject<TagConditionDTO>();
            dto.RemovalCondition = obj["RemovalCondition"]?.ToObject<TagConditionDTO>();
            dto.OngoingCondition = obj["OngoingCondition"]?.ToObject<TagConditionDTO>();
            return dto;
        }

        private static string[] ReadTagNames(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return Array.Empty<string>();

            var names = new List<string>();
            IEnumerable<JToken> values = token.Type == JTokenType.Array ? token.Children() : new[] { token };
            foreach (var value in values)
            {
                if (value == null || value.Type == JTokenType.Null) continue;
                var name = value.Value<string>();
                if (!string.IsNullOrWhiteSpace(name)) names.Add(name.Trim());
            }

            return names.Count > 0 ? names.ToArray() : Array.Empty<string>();
        }

        private static SearchQueryTemplateDTO DeserializeSearchQueryTemplate(JObject obj)
        {
            var dto = new SearchQueryTemplateDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                MaxCount = obj["MaxCount"]?.Value<int>() ?? 0,
                ExplicitTargetPolicy = obj["ExplicitTargetPolicy"]?.Value<int>() ?? 0,
                Provider = DeserializeSearchTargetProvider(obj["Provider"]),
                Rules = DeserializeSearchTargetRules(obj["Rules"]),
                Scorers = DeserializeSearchTargetScorers(obj["Scorers"]),
                Selector = DeserializeSearchTargetSelector(obj["Selector"])
            };
            return dto;
        }

        private static SearchTargetProviderDTO DeserializeSearchTargetProvider(JToken token)
        {
            var obj = token as JObject;
            if (obj == null) return null;

            return new SearchTargetProviderDTO
            {
                Id = obj["Id"]?.Value<int>() ?? 0,
                Kind = obj["Kind"]?.Value<int>() ?? 0,
                Param = obj["Param"]?.Value<int>() ?? 0
            };
        }

        private static SearchTargetRuleDTO[] DeserializeSearchTargetRules(JToken token)
        {
            if (token == null || token.Type != JTokenType.Array) return Array.Empty<SearchTargetRuleDTO>();
            var array = token as JArray;
            var result = new List<SearchTargetRuleDTO>();
            foreach (var item in array)
            {
                var obj = item as JObject;
                if (obj == null) continue;
                result.Add(new SearchTargetRuleDTO
                {
                    Id = obj["Id"]?.Value<int>() ?? 0,
                    Kind = obj["Kind"]?.Value<int>() ?? 0,
                    Center = obj["Center"]?.Value<int>() ?? 0,
                    Forward = obj["Forward"]?.Value<int>() ?? 0,
                    Radius = obj["Radius"]?.Value<float>() ?? 0,
                    HalfAngleDeg = obj["HalfAngleDeg"]?.Value<float>() ?? 0,
                    LocalOffsetForward = obj["LocalOffsetForward"]?.Value<float>() ?? 0,
                    LocalOffsetRight = obj["LocalOffsetRight"]?.Value<float>() ?? 0,
                    Width = obj["Width"]?.Value<float>() ?? 0,
                    Length = obj["Length"]?.Value<float>() ?? 0,
                    UnitSubType = obj["UnitSubType"]?.Value<int>() ?? 0,
                    ActorIds = obj["ActorIds"]?.ToObject<int[]>() ?? Array.Empty<int>()
                });
            }
            return result.ToArray();
        }

        private static SearchTargetScorerDTO DeserializeSearchTargetScorer(JToken token)
        {
            var obj = token as JObject;
            if (obj == null) return null;

            return new SearchTargetScorerDTO
            {
                Id = obj["Id"]?.Value<int>() ?? 0,
                Kind = obj["Kind"]?.Value<int>() ?? 0,
                Source = obj["Source"]?.Value<int>() ?? 0,
                RandomSeed = obj["RandomSeed"]?.Value<int>() ?? 0,
                Direction = obj["Direction"]?.Value<int>() ?? 0
            };
        }

        private static SearchTargetScorerDTO[] DeserializeSearchTargetScorers(JToken token)
        {
            if (token == null || token.Type != JTokenType.Array) return Array.Empty<SearchTargetScorerDTO>();
            var scorers = new List<SearchTargetScorerDTO>();
            foreach (var item in token)
            {
                var scorer = DeserializeSearchTargetScorer(item);
                if (scorer != null) scorers.Add(scorer);
            }
            return scorers.ToArray();
        }

        private static SearchTargetSelectorDTO DeserializeSearchTargetSelector(JToken token)
        {
            var obj = token as JObject;
            if (obj == null) return null;

            return new SearchTargetSelectorDTO
            {
                Id = obj["Id"]?.Value<int>() ?? 0,
                Kind = obj["Kind"]?.Value<int>() ?? 0
            };
        }

        private static BuffDTO DeserializeBuff(JObject obj)
        {
            var dto = new BuffDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                DurationMs = obj["DurationMs"]?.Value<int>() ?? 0,
                OnAddEffects = obj["OnAddEffects"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnRemoveEffects = obj["OnRemoveEffects"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnIntervalEffects = obj["OnIntervalEffects"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                IntervalMs = obj["IntervalMs"]?.Value<int>() ?? 0,
                PresentationTemplateId = obj["PresentationTemplateId"]?.Value<int>() ?? 0,
                StackingPolicy = obj["StackingPolicy"]?.Value<int>() ?? 0,
                RefreshPolicy = obj["RefreshPolicy"]?.Value<int>() ?? 0,
                MaxStacks = obj["MaxStacks"]?.Value<int>() ?? 1,
                TriggerIds = obj["TriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                ContinuousTagTemplateId = obj["ContinuousTagTemplateId"]?.Value<int>() ?? 0,
                Modifiers = DeserializeContinuousModifiers(obj["Modifiers"]),
                DispelPolicy = obj["DispelPolicy"]?.Value<int>() ?? 0,
                DispelCategory = obj["DispelCategory"]?.Value<int>() ?? 0,
                DispelBlockedByTagNames = ReadTagNames(obj["DispelBlockedByTags"] ?? obj["DispelBlockedByTagNames"])
            };
            dto.TagNames = ReadTagNames(obj["Tags"] ?? obj["TagNames"]);
            return dto;
        }

        private static ContinuousProcessDTO DeserializeContinuousProcess(JObject obj)
        {
            var dto = new ContinuousProcessDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                DurationMs = obj["DurationMs"]?.Value<int>() ?? 0,
                IntervalMs = obj["IntervalMs"]?.Value<int>() ?? 0,
                IntervalTriggerIds = obj["IntervalTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                TriggerIds = obj["TriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                ContinuousTagTemplateId = obj["ContinuousTagTemplateId"]?.Value<int>()
                    ?? obj["TagTemplateId"]?.Value<int>()
                    ?? 0,
                Modifiers = DeserializeContinuousModifiers(obj["Modifiers"]),
                RequireOutOfCombat = obj["RequireOutOfCombat"]?.Value<bool>() ?? false,
                OutOfCombatSeconds = obj["OutOfCombatSeconds"]?.Value<int>() ?? 0
            };
            dto.TagNames = ReadTagNames(obj["Tags"] ?? obj["TagNames"]);
            return dto;
        }

        private static ContinuousModifierDTO[] DeserializeContinuousModifiers(JToken token)
        {
            if (token == null) return Array.Empty<ContinuousModifierDTO>();

            return token.ToObject<ContinuousModifierDTO[]>() ?? Array.Empty<ContinuousModifierDTO>();
        }

        private static ModelDTO DeserializeModel(JObject obj)
        {
            // 妗嗘灦 DTO: Id, PrefabPath, Scale (娌℃湁 Name, IconPath)
            var dto = new ModelDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                PrefabPath = obj["PrefabPath"]?.Value<string>() ?? string.Empty,
                Scale = obj["Scale"]?.Value<float>() ?? 1.0f
            };
            return dto;
        }

        private static ProjectileLauncherDTO DeserializeProjectileLauncher(JObject obj)
        {
            var dto = new ProjectileLauncherDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                EmitterType = obj["EmitterType"]?.Value<int>() ?? 0,
                DurationMs = obj["DurationMs"]?.Value<int>() ?? 0,
                IntervalMs = obj["IntervalMs"]?.Value<int>() ?? 0,
                CountPerShot = obj["CountPerShot"]?.Value<int>() ?? 1,
                FanAngleDeg = obj["FanAngleDeg"]?.Value<float>() ?? 0
            };
            return dto;
        }

        private static ProjectileDTO DeserializeProjectile(JObject obj)
        {
            // 妗嗘灦 DTO: Id, Name, VfxId, Speed, LifetimeMs, MaxDistance, HitPolicyKind, HitsRemaining, HitCooldownMs, TickIntervalMs, OnHitEffectId, OnSpawnVfxId, OnHitVfxId, OnExpireVfxId, ReturnAfterMs, ReturnSpeed, ReturnStopDistance
            var dto = new ProjectileDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                VfxId = obj["VfxId"]?.Value<int>() ?? 0,
                Speed = obj["Speed"]?.Value<float>() ?? 0,
                LifetimeMs = obj["LifetimeMs"]?.Value<int>() ?? 0,
                MaxDistance = obj["MaxDistance"]?.Value<float>() ?? 0,
                CollisionWidth = obj["CollisionWidth"]?.Value<float>() ?? 0,
                CollisionHeight = obj["CollisionHeight"]?.Value<float>() ?? 0,
                CollisionLength = obj["CollisionLength"]?.Value<float>() ?? 0,
                HitPolicyKind = obj["HitPolicyKind"]?.Value<int>() ?? 0,
                HitsRemaining = obj["HitsRemaining"]?.Value<int>() ?? 0,
                HitUnitSubType = obj["HitUnitSubType"]?.Value<int>() ?? 0,
                CollisionLayerMask = obj["CollisionLayerMask"]?.Value<int>() ?? 0,
                BounceSearchRadius = obj["BounceSearchRadius"]?.Value<float>() ?? 0,
                TrackingArcHeight = obj["TrackingArcHeight"]?.Value<float>() ?? 0,
                TrackingArcHeightPerUnit = obj["TrackingArcHeightPerUnit"]?.Value<float>() ?? 0,
                PresentationArcHeight = obj["PresentationArcHeight"]?.Value<float>() ?? 0,
                TrackingArcDurationSeconds = obj["TrackingArcDurationSeconds"]?.Value<float>() ?? 0,
                HitCooldownMs = obj["HitCooldownMs"]?.Value<int>() ?? 0,
                HitIdentityPolicy = obj["HitIdentityPolicy"]?.Value<int>() ?? 0,
                CollisionRules = obj["CollisionRules"]?.ToObject<ProjectileCollisionRuleDTO[]>() ?? Array.Empty<ProjectileCollisionRuleDTO>(),
                TickIntervalMs = obj["TickIntervalMs"]?.Value<int>() ?? 0,
                OnHitEffectId = obj["OnHitEffectId"]?.Value<int>() ?? 0,
                OnSpawnTriggerIds = obj["OnSpawnTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnHitTriggerIds = obj["OnHitTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnTickTriggerIds = obj["OnTickTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnExitTriggerIds = obj["OnExitTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnSpawnVfxId = obj["OnSpawnVfxId"]?.Value<int>() ?? 0,
                OnHitVfxId = obj["OnHitVfxId"]?.Value<int>() ?? 0,
                HitOrdinalVfxIds = obj["HitOrdinalVfxIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnExpireVfxId = obj["OnExpireVfxId"]?.Value<int>() ?? 0,
                ReturnAfterMs = obj["ReturnAfterMs"]?.Value<int>() ?? 0,
                ReturnSpeed = obj["ReturnSpeed"]?.Value<float>() ?? 0,
                ReturnStopDistance = obj["ReturnStopDistance"]?.Value<float>() ?? 0,
                StateMachineProfileId = obj["StateMachineProfileId"]?.Value<string>() ?? string.Empty,
                SpawnRandomOffsetX = obj["SpawnRandomOffsetX"]?.Value<float>() ?? 0,
                SpawnRandomOffsetY = obj["SpawnRandomOffsetY"]?.Value<float>() ?? 0,
                SpawnRandomOffsetZ = obj["SpawnRandomOffsetZ"]?.Value<float>() ?? 0
            };
            return dto;
        }

        private static AoeDTO DeserializeAoe(JObject obj)
        {
            // DTO also accepts ConsumeOnFirstEnter for one-shot Area semantics.
            var dto = new AoeDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                ModelId = obj["ModelId"]?.Value<int>() ?? 0,
                VfxId = obj["VfxId"]?.Value<int>() ?? 0,
                AttachMode = obj["AttachMode"]?.Value<int>() ?? 0,
                OffsetX = obj["OffsetX"]?.Value<float>() ?? 0,
                OffsetY = obj["OffsetY"]?.Value<float>() ?? 0,
                OffsetZ = obj["OffsetZ"]?.Value<float>() ?? 0,
                Radius = obj["Radius"]?.Value<float>() ?? 0,
                InnerRadius = obj["InnerRadius"]?.Value<float>() ?? 0,
                DelayMs = obj["DelayMs"]?.Value<int>() ?? 0,
                DurationMs = obj["DurationMs"]?.Value<int>() ?? 0,
                CollisionLayerMask = obj["CollisionLayerMask"]?.Value<int>() ?? 0,
                MaxTargets = obj["MaxTargets"]?.Value<int>() ?? 0,
                OnDelayTriggerIds = obj["OnDelayTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnEnterTriggerIds = obj["OnEnterTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnCrossTriggerIds = obj["OnCrossTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnExitTriggerIds = obj["OnExitTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OnIntervalTriggerIds = obj["OnIntervalTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                IntervalMs = obj["IntervalMs"]?.Value<int>() ?? 0,
                ConsumeOnFirstEnter = obj["ConsumeOnFirstEnter"]?.Value<bool>() ?? false
            };
            return dto;
        }

        private static EmitterDTO DeserializeEmitter(JObject obj)
        {
            // 妗嗘灦 DTO: Id, Name, EmitKind, TemplateId, DelayMs, DurationMs, IntervalMs, TotalCount, CountPerShot, FanAngleDeg, CenterMode, OffsetX, OffsetY, OffsetZ
            var dto = new EmitterDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                EmitKind = obj["EmitKind"]?.Value<int>() ?? 0,
                TemplateId = obj["TemplateId"]?.Value<int>() ?? 0,
                DelayMs = obj["DelayMs"]?.Value<int>() ?? 0,
                DurationMs = obj["DurationMs"]?.Value<int>() ?? 0,
                IntervalMs = obj["IntervalMs"]?.Value<int>() ?? 0,
                TotalCount = obj["TotalCount"]?.Value<int>() ?? 0,
                CountPerShot = obj["CountPerShot"]?.Value<int>() ?? 1,
                FanAngleDeg = obj["FanAngleDeg"]?.Value<float>() ?? 0,
                CenterMode = obj["CenterMode"]?.Value<int>() ?? 0,
                OffsetX = obj["OffsetX"]?.Value<float>() ?? 0,
                OffsetY = obj["OffsetY"]?.Value<float>() ?? 0,
                OffsetZ = obj["OffsetZ"]?.Value<float>() ?? 0
            };
            return dto;
        }

        private static SummonDTO DeserializeSummon(JObject obj)
        {
            // 妗嗘灦 DTO: Id, Name, UnitSubType, ModelId, AttributeTemplateId, LifetimeMs, DespawnOnOwnerDie, MaxAlivePerOwner, OverflowPolicy, StatsMode, AttrScales, SkillIds, PassiveSkillIds, DefaultComponentTemplateIds, Tags
            var dto = new SummonDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                UnitSubType = obj["UnitSubType"]?.Value<int>() ?? 0,
                ModelId = obj["ModelId"]?.Value<int>() ?? 0,
                AttributeTemplateId = obj["AttributeTemplateId"]?.Value<int>() ?? 0,
                LifetimeMs = obj["LifetimeMs"]?.Value<int>() ?? 0,
                DespawnOnOwnerDie = obj["DespawnOnOwnerDie"]?.Value<bool>() ?? false,
                MaxAlivePerOwner = obj["MaxAlivePerOwner"]?.Value<int>() ?? 0,
                OverflowPolicy = obj["OverflowPolicy"]?.Value<int>() ?? 0,
                StatsMode = obj["StatsMode"]?.Value<int>() ?? 0,
                AttrScales = DeserializeSummonAttrScales(obj["AttrScales"]),
                SkillIds = obj["SkillIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                PassiveSkillIds = obj["PassiveSkillIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                BrainId = obj["BrainId"]?.Value<int>() ?? 0,
                SpawnVfxId = obj["SpawnVfxId"]?.Value<int>() ?? 0,
                DeathVfxId = obj["DeathVfxId"]?.Value<int>() ?? 0,
                DespawnVfxId = obj["DespawnVfxId"]?.Value<int>() ?? 0,
                InheritAttributeConfigId = obj["InheritAttributeConfigId"]?.Value<int>() ?? 0,
                DefaultComponentTemplateIds = obj["DefaultComponentTemplateIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                Tags = obj["Tags"]?.ToObject<int[]>() ?? Array.Empty<int>()
            };
            return dto;
        }

        private static SummonAttrInheritDTO DeserializeSummonAttrInherit(JObject obj)
        {
            return new SummonAttrInheritDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                Scales = DeserializeSummonAttrScales(obj["Scales"])
            };
        }

        private static SummonAttrScaleDTO[] DeserializeSummonAttrScales(JToken token)
        {
            if (token == null || token.Type != JTokenType.Array) return Array.Empty<SummonAttrScaleDTO>();
            var array = token as JArray;
            var result = new List<SummonAttrScaleDTO>();
            foreach (var item in array)
            {
                if (item is JObject obj)
                {
                    result.Add(new SummonAttrScaleDTO
                    {
                        AttrId = obj["AttrId"]?.Value<int>() ?? 0,
                        Ratio = obj["Ratio"]?.Value<float>() ?? 1.0f,
                        Add = obj["Add"]?.Value<float>() ?? 0
                    });
                }
            }
            return result.ToArray();
        }

        private static SkillFlowDTO DeserializeSkillFlow(JObject obj)
        {
            var dto = new SkillFlowDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                PipelineContinuousTagTemplateId = obj["PipelineContinuousTagTemplateId"]?.Value<int>()
                    ?? obj["ContinuousTagTemplateId"]?.Value<int>()
                    ?? obj["TagTemplateId"]?.Value<int>()
                    ?? 0,
                ChildChannelId = obj["ChildChannelId"]?.Value<int>() ?? 0,
                RecastChannelId = obj["RecastChannelId"]?.Value<int>() ?? 0,
                QueueRecastInFlight = obj["QueueRecastInFlight"]?.Value<bool>() ?? false,
                ContinueThroughControl = obj["ContinueThroughControl"]?.Value<bool>() ?? false,
                PreserveCharacterCastContext = obj["PreserveCharacterCastContext"]?.Value<bool>() ?? false,

                RequiredBuffQualificationId = obj["RequiredBuffQualificationId"]?.Value<int>() ?? 0,
                UseCommitCooldownFactor = obj["UseCommitCooldownFactor"]?.Value<bool>() ?? false,
                BasicAttack = obj["BasicAttack"]?.ToObject<BasicAttackFlowDTO>(),
                Phases = DeserializeSkillPhases(obj["Phases"])
            };
            return dto;
        }

        private static SkillPhaseDTO[] DeserializeSkillPhases(JToken token)
        {
            if (token == null || token.Type != JTokenType.Array) return Array.Empty<SkillPhaseDTO>();
            var array = token as JArray;
            var result = new List<SkillPhaseDTO>();
            foreach (var item in array)
            {
                if (item is JObject obj)
                {
                    result.Add(new SkillPhaseDTO
                    {
                        Type = obj["Type"]?.Value<int>() ?? 0,
                        PhaseId = obj["PhaseId"]?.Value<string>() ?? obj["Name"]?.Value<string>() ?? string.Empty,
                        Checks = DeserializeSkillChecks(obj["Checks"]),
                        Timeline = DeserializeSkillTimeline(obj["Timeline"]),
                        Handlers = DeserializeSkillFlowHandlers(obj["Handlers"]),
                        RulePlan = DeserializeSkillRulePlan(obj["RulePlan"]),
                        Children = DeserializeSkillPhases(obj["Children"]),
                        Repeat = DeserializeSkillRepeat(obj["Repeat"]),
                        Delay = DeserializeSkillDelay(obj["Delay"]),
                        WaitUntil = DeserializeSkillWaitUntil(obj["WaitUntil"]),
                        AwaitEvent = DeserializeSkillAwaitEvent(obj["AwaitEvent"]),
                        Window = DeserializeSkillWindow(obj["Window"]),
                        CommitPoint = DeserializeSkillCommitPoint(obj["CommitPoint"]),
                        Economy = DeserializeSkillEconomy(obj["Economy"]),
                        DerivedSkill = DeserializeSkillDerivedSkill(obj["DerivedSkill"])
                    });
                }
            }
            return result.ToArray();
        }

        private static SkillRepeatPhaseDTO DeserializeSkillRepeat(JToken token)
        {
            if (token == null) return null;
            var obj = token as JObject;
            if (obj == null) return null;

            return new SkillRepeatPhaseDTO
            {
                RepeatCount = obj["RepeatCount"]?.Value<int>() ?? 0,
                IntervalMs = obj["IntervalMs"]?.Value<int>() ?? 0,
                Phase = DeserializeSkillPhase(obj["Phase"])
            };
        }

        private static SkillDelayPhaseDTO DeserializeSkillDelay(JToken token)
        {
            if (token == null) return null;
            var obj = token as JObject;
            if (obj == null) return null;

            return new SkillDelayPhaseDTO
            {
                DelayMs = obj["DelayMs"]?.Value<int>() ?? 0
            };
        }

        private static SkillWaitUntilPhaseDTO DeserializeSkillWaitUntil(JToken token)
        {
            if (token == null) return null;
            var obj = token as JObject;
            if (obj == null) return null;

            return new SkillWaitUntilPhaseDTO
            {
                Condition = obj["Condition"]?.Value<string>() ?? string.Empty,
                TimeoutMs = obj["TimeoutMs"]?.Value<int>() ?? 0,
                CompleteOnTimeout = obj["CompleteOnTimeout"]?.Value<bool>() ?? true,
                ObservedSlots = obj["ObservedSlots"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                Arguments = DeserializeSkillWaitConditionArguments(obj["Arguments"])
            };
        }

        private static SkillWaitConditionArgumentDTO[] DeserializeSkillWaitConditionArguments(JToken token)
        {
            if (token == null || token.Type != JTokenType.Array) return Array.Empty<SkillWaitConditionArgumentDTO>();

            var result = new List<SkillWaitConditionArgumentDTO>();
            foreach (var item in (JArray)token)
            {
                if (!(item is JObject obj)) continue;

                result.Add(new SkillWaitConditionArgumentDTO
                {
                    Name = obj["Name"]?.Value<string>() ?? string.Empty,
                    Value = obj["Value"]?.Value<string>() ?? string.Empty
                });
            }

            return result.ToArray();
        }

        private static SkillPhaseDTO DeserializeSkillPhase(JToken token)
        {
            var obj = token as JObject;
            if (obj == null) return null;

            return new SkillPhaseDTO
            {
                Type = obj["Type"]?.Value<int>() ?? 0,
                PhaseId = obj["PhaseId"]?.Value<string>() ?? obj["Name"]?.Value<string>() ?? string.Empty,
                Checks = DeserializeSkillChecks(obj["Checks"]),
                Timeline = DeserializeSkillTimeline(obj["Timeline"]),
                Handlers = DeserializeSkillFlowHandlers(obj["Handlers"]),
                RulePlan = DeserializeSkillRulePlan(obj["RulePlan"]),
                Children = DeserializeSkillPhases(obj["Children"]),
                Repeat = DeserializeSkillRepeat(obj["Repeat"]),
                Delay = DeserializeSkillDelay(obj["Delay"]),
                WaitUntil = DeserializeSkillWaitUntil(obj["WaitUntil"]),
                AwaitEvent = DeserializeSkillAwaitEvent(obj["AwaitEvent"]),
                Window = DeserializeSkillWindow(obj["Window"]),
                CommitPoint = DeserializeSkillCommitPoint(obj["CommitPoint"]),
                Economy = DeserializeSkillEconomy(obj["Economy"]),
                DerivedSkill = DeserializeSkillDerivedSkill(obj["DerivedSkill"])
            };
        }

        private static SkillAwaitEventPhaseDTO DeserializeSkillAwaitEvent(JToken token)
        {
            if (!(token is JObject obj)) return null;
            return new SkillAwaitEventPhaseDTO
            {
                EventId = obj["EventId"]?.Value<string>() ?? string.Empty,
                TimeoutMs = obj["TimeoutMs"]?.Value<int>() ?? 0,
                CompleteOnTimeout = obj["CompleteOnTimeout"]?.Value<bool>() ?? true,
                Filters = DeserializeSkillEventIntFilters(obj["Filters"]),
                Captures = DeserializeSkillEventCaptures(obj["Captures"]),
            };
        }

        private static SkillEventCaptureDTO[] DeserializeSkillEventCaptures(JToken token)
        {
            if (!(token is JArray array)) return Array.Empty<SkillEventCaptureDTO>();
            var result = new List<SkillEventCaptureDTO>(array.Count);
            foreach (var item in array)
            {
                if (!(item is JObject obj)) continue;
                result.Add(new SkillEventCaptureDTO
                {
                    FieldId = obj["FieldId"]?.Value<int>() ?? 0,
                    Key = obj["Key"]?.Value<string>() ?? string.Empty,
                    Scope = obj["Scope"]?.Value<int>() ?? 0,
                    ValueType = obj["ValueType"]?.Value<int>() ?? 0,
                    Required = obj["Required"]?.Value<bool>() ?? true,
                });
            }
            return result.ToArray();
        }

        private static SkillEventIntFilterDTO[] DeserializeSkillEventIntFilters(JToken token)
        {
            if (!(token is JArray array)) return Array.Empty<SkillEventIntFilterDTO>();
            var result = new List<SkillEventIntFilterDTO>(array.Count);
            foreach (var item in array)
            {
                if (!(item is JObject obj)) continue;
                result.Add(new SkillEventIntFilterDTO
                {
                    FieldId = obj["FieldId"]?.Value<int>() ?? 0,
                    ExpectedValue = obj["ExpectedValue"]?.Value<int>() ?? 0,
                    UseCasterActorId = obj["UseCasterActorId"]?.Value<bool>() ?? false,
                    UseTargetActorId = obj["UseTargetActorId"]?.Value<bool>() ?? false,
                    UseSkillId = obj["UseSkillId"]?.Value<bool>() ?? false,
                });
            }
            return result.ToArray();
        }

        private static SkillWindowPhaseDTO DeserializeSkillWindow(JToken token)
        {
            if (!(token is JObject obj)) return null;
            return new SkillWindowPhaseDTO
            {
                WindowId = obj["WindowId"]?.Value<string>() ?? string.Empty,
                Kind = obj["Kind"]?.Value<int>() ?? 0,
                DurationMs = obj["DurationMs"]?.Value<int>() ?? 0,
                CompleteOnTimeout = obj["CompleteOnTimeout"]?.Value<bool>() ?? true,
                ChannelIntervalMs = obj["ChannelIntervalMs"]?.Value<int>() ?? 0,
                ChargeTierThresholdMs = obj["ChargeTierThresholdMs"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                OpenTriggerIds = obj["OpenTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                TickTriggerIds = obj["TickTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                CloseTriggerIds = obj["CloseTriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                AbortOnTriggerFailure = obj["AbortOnTriggerFailure"]?.Value<bool>() ?? true,
                FailReason = obj["FailReason"]?.Value<string>(),
            };
        }

        private static SkillCommitPointPhaseDTO DeserializeSkillCommitPoint(JToken token)
        {
            if (!(token is JObject obj)) return null;
            return new SkillCommitPointPhaseDTO
            {
                CommitId = obj["CommitId"]?.Value<string>() ?? string.Empty,
                RequireEconomyReservation = obj["RequireEconomyReservation"]?.Value<bool>() ?? false,
            };
        }

        private static SkillEconomyPhaseDTO DeserializeSkillEconomy(JToken token)
        {
            if (!(token is JObject obj)) return null;
            return new SkillEconomyPhaseDTO
            {
                Operation = obj["Operation"]?.Value<int>() ?? 0,
                ResourceType = obj["ResourceType"]?.Value<int>() ?? 0,
                ResourceAmount = obj["ResourceAmount"]?.Value<float>() ?? 0f,
                UseResolvedResourceCost = obj["UseResolvedResourceCost"]?.Value<bool>() ?? true,
                ChargeCost = obj["ChargeCost"]?.Value<int>() ?? 1,
                MaxCharges = obj["MaxCharges"]?.Value<int>() ?? 1,
                ChargeRecoveryMs = obj["ChargeRecoveryMs"]?.Value<int>() ?? 0,
                StartSkillCooldown = obj["StartSkillCooldown"]?.Value<bool>() ?? true,
                SkillCooldownMs = obj["SkillCooldownMs"]?.Value<int>() ?? 0,
                UseResolvedSkillCooldown = obj["UseResolvedSkillCooldown"]?.Value<bool>() ?? true,
                CooldownGroup = obj["CooldownGroup"]?.Value<string>() ?? string.Empty,
                SharedCooldownMs = obj["SharedCooldownMs"]?.Value<int>() ?? 0,
                GlobalCooldownMs = obj["GlobalCooldownMs"]?.Value<int>() ?? 0,
                IgnoreGlobalCooldown = obj["IgnoreGlobalCooldown"]?.Value<bool>() ?? false,
                IgnoreResourceCostCheck = obj["IgnoreResourceCostCheck"]?.Value<bool>() ?? false,
                IgnoreResourceConsumption = obj["IgnoreResourceConsumption"]?.Value<bool>() ?? false,
                RefundBeforeCommit = obj["RefundBeforeCommit"]?.Value<bool>() ?? true,
                RequireExplicitCommit = obj["RequireExplicitCommit"]?.Value<bool>() ?? false,
                FailReason = obj["FailReason"]?.Value<string>(),
            };
        }

        private static SkillDerivedSkillPhaseDTO DeserializeSkillDerivedSkill(JToken token)
        {
            if (!(token is JObject obj)) return null;
            return new SkillDerivedSkillPhaseDTO
            {
                SkillId = obj["SkillId"]?.Value<int>() ?? 0,
                InheritAim = obj["InheritAim"]?.Value<bool>() ?? true,
                InheritTarget = obj["InheritTarget"]?.Value<bool>() ?? true,
                WaitForCompletion = obj["WaitForCompletion"]?.Value<bool>() ?? false,
                AbortOnFailure = obj["AbortOnFailure"]?.Value<bool>() ?? true,
                MaxDepth = obj["MaxDepth"]?.Value<int>() ?? 4,
                FailReason = obj["FailReason"]?.Value<string>() ?? string.Empty,
            };
        }

        private static SkillRulePlanPhaseDTO DeserializeSkillRulePlan(JToken token)
        {
            if (token == null) return null;
            var obj = token as JObject;
            if (obj == null) return null;

            return new SkillRulePlanPhaseDTO
            {
                TriggerIds = obj["TriggerIds"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                AbortOnFailure = obj["AbortOnFailure"]?.Value<bool>() ?? true,
                FailReason = obj["FailReason"]?.Value<string>()
            };
        }

        private static SkillFlowHandlerConfigDTO DeserializeSkillFlowHandlers(JToken token)
        {
            if (token == null) return null;
            var obj = token as JObject;
            if (obj == null) return null;

            return new SkillFlowHandlerConfigDTO
            {
                PreCastHandlers = DeserializeSkillHandlers(obj["PreCastHandlers"]),
                PostCastHandlers = DeserializeSkillHandlers(obj["PostCastHandlers"]),
                OnFailHandlers = DeserializeSkillHandlers(obj["OnFailHandlers"])
            };
        }

        private static SkillHandlerDTO[] DeserializeSkillHandlers(JToken token)
        {
            if (token == null || token.Type != JTokenType.Array) return Array.Empty<SkillHandlerDTO>();
            var array = token as JArray;
            var result = new List<SkillHandlerDTO>();
            foreach (var item in array)
            {
                if (item is JObject obj)
                {
                    var dto = DeserializeSkillHandler(obj);
                    if (dto != null) result.Add(dto);
                }
            }
            return result.ToArray();
        }

        private static SkillHandlerDTO DeserializeSkillHandler(JObject obj)
        {
            if (obj == null) return null;
            var type = ReadHandlerType(obj["Type"]);
            SkillHandlerDTO dto = type switch
            {
                EHandlerType.CheckCooldown => new CheckCooldownDTO(),
                EHandlerType.CheckResource => new CheckResourceDTO
                {
                    ResourceType = obj["ResourceType"]?.Value<int>() ?? 0,
                    MinAmount = DeserializeNumericRef(obj["MinAmount"])
                },
                EHandlerType.CheckState => new CheckStateDTO
                {
                    RequiredTags = obj["RequiredTags"]?.ToObject<string[]>() ?? Array.Empty<string>(),
                    BlockedTags = obj["BlockedTags"]?.ToObject<string[]>() ?? Array.Empty<string>(),
                    Target = obj["Target"]?.Value<int>() ?? 0
                },
                EHandlerType.CheckTarget => new CheckTargetDTO
                {
                    RequireTarget = obj["RequireTarget"]?.Value<bool>() ?? false,
                    MinDistance = DeserializeNumericRef(obj["MinDistance"]),
                    MaxDistance = DeserializeNumericRef(obj["MaxDistance"]),
                    TargetTags = obj["TargetTags"]?.ToObject<string[]>() ?? Array.Empty<string>()
                },
                EHandlerType.ConsumeResource => new ConsumeResourceDTO
                {
                    ResourceType = obj["ResourceType"]?.Value<int>() ?? 0,
                    Amount = DeserializeNumericRef(obj["Amount"]),
                    FailMessageKey = obj["FailMessageKey"]?.Value<string>()
                },
                EHandlerType.StartCooldown => new StartCooldownDTO
                {
                    CooldownMs = DeserializeNumericRef(obj["CooldownMs"])
                },
                EHandlerType.ApplyBuff => new ApplyBuffDTO
                {
                    BuffId = obj["BuffId"]?.Value<int>() ?? 0,
                    Target = obj["Target"]?.Value<int>() ?? 0,
                    StackPolicy = obj["StackPolicy"]?.Value<int>() ?? 0
                },
                EHandlerType.AddTag => new AddTagDTO
                {
                    Tags = obj["Tags"]?.ToObject<string[]>() ?? Array.Empty<string>(),
                    Target = obj["Target"]?.Value<int>() ?? 0,
                    DurationMs = DeserializeNumericRef(obj["DurationMs"])
                },
                EHandlerType.RemoveTag => new RemoveTagDTO
                {
                    Tags = obj["Tags"]?.ToObject<string[]>() ?? Array.Empty<string>(),
                    Target = obj["Target"]?.Value<int>() ?? 0
                },
                EHandlerType.CustomAction => new CustomActionDTO
                {
                    ActionName = obj["ActionName"]?.Value<string>(),
                    Args = DeserializeNamedArgs(obj["Args"])
                },
                _ => null
            };

            if (dto != null) dto.Type = (int)type;
            return dto;
        }

        private static NamedArgDTO[] DeserializeNamedArgs(JToken token)
        {
            if (token == null || token.Type != JTokenType.Array) return Array.Empty<NamedArgDTO>();
            var array = token as JArray;
            var result = new List<NamedArgDTO>();
            foreach (var item in array)
            {
                if (item is JObject obj)
                {
                    result.Add(new NamedArgDTO
                    {
                        Name = obj["Name"]?.Value<string>(),
                        Value = DeserializeNumericRef(obj["Value"])
                    });
                }
            }
            return result.ToArray();
        }

        private static NumericRefDTO DeserializeNumericRef(JToken token)
        {
            if (token == null) return null;
            if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
            {
                return NumericRefDTO.Const(token.Value<double>());
            }

            var obj = token as JObject;
            if (obj == null) return null;

            return new NumericRefDTO
            {
                Kind = ReadNumericRefKind(obj["Kind"]),
                ConstValue = obj["ConstValue"]?.Value<double>() ?? obj["Value"]?.Value<double>() ?? 0d,
                BoardId = obj["BoardId"]?.Value<int>() ?? 0,
                KeyId = obj["KeyId"]?.Value<int>() ?? 0,
                FieldId = obj["FieldId"]?.Value<int>() ?? 0,
                DomainId = obj["DomainId"]?.Value<string>(),
                Key = obj["Key"]?.Value<string>(),
                ExprText = obj["ExprText"]?.Value<string>(),
                Actor = obj["Actor"]?.Value<int>() ?? 0,
                AttributeType = obj["AttributeType"]?.Value<int>() ?? 0,
                ResourceType = obj["ResourceType"]?.Value<int>() ?? 0,
                Coefficient = obj["Coefficient"]?.Value<double>() ?? 1d,
                Add = obj["Add"]?.Value<double>() ?? 0d
            };
        }

        private static EHandlerType ReadHandlerType(JToken token)
        {
            if (token == null) return 0;
            if (token.Type == JTokenType.Integer) return (EHandlerType)token.Value<int>();
            var raw = token.Value<string>();
            return Enum.TryParse(raw, true, out EHandlerType parsed) ? parsed : 0;
        }

        private static ENumericRefKind ReadNumericRefKind(JToken token)
        {
            if (token == null) return ENumericRefKind.Const;
            if (token.Type == JTokenType.Integer) return (ENumericRefKind)token.Value<int>();
            var raw = token.Value<string>();
            return Enum.TryParse(raw, true, out ENumericRefKind parsed) ? parsed : ENumericRefKind.Const;
        }

        private static SkillChecksPhaseDTO DeserializeSkillChecks(JToken token)
        {
            if (token == null) return null;
            var obj = token as JObject;
            if (obj == null) return null;

            return new SkillChecksPhaseDTO
            {
                CheckCooldown = obj["CheckCooldown"]?.Value<bool>() ?? true,
                CheckCastingState = obj["CheckCastingState"]?.Value<bool>() ?? true,
                RequiredTags = obj["RequiredTags"]?.ToObject<int[]>() ?? Array.Empty<int>(),
                BlockedTags = obj["BlockedTags"]?.ToObject<int[]>() ?? Array.Empty<int>()
            };
        }

        private static SkillTimelinePhaseDTO DeserializeSkillTimeline(JToken token)
        {
            if (token == null) return null;
            var obj = token as JObject;
            if (obj == null) return null;

            return new SkillTimelinePhaseDTO
            {
                DurationMs = obj["DurationMs"]?.Value<int>() ?? 0,
                RecoveryStartMs = obj["RecoveryStartMs"]?.Value<int>() ?? -1,
                CastGateTagTemplateId = obj["CastGateTagTemplateId"]?.Value<int>() ?? 0,
                CastGateEndMs = obj["CastGateEndMs"]?.Value<int>() ?? 0,
                Windup = obj["Windup"] is JObject windup ? new SkillTimelineWindupDTO
                {
                    AuthoredMs = windup["AuthoredMs"]?.Value<int>() ?? 0,
                    BaseMs = windup["BaseMs"]?.Value<int>() ?? 0,
                    MinimumMs = windup["MinimumMs"]?.Value<int>() ?? 0,
                    AttackSpeedPercentAtMinimum = windup["AttackSpeedPercentAtMinimum"]?.Value<int>() ?? 0
                } : null,
                Events = DeserializeSkillTimelineEvents(obj["Events"])
            };
        }

        private static SkillTimelineEventDTO[] DeserializeSkillTimelineEvents(JToken token)
        {
            if (token == null || token.Type != JTokenType.Array) return Array.Empty<SkillTimelineEventDTO>();
            var array = token as JArray;
            var result = new List<SkillTimelineEventDTO>();
            foreach (var item in array)
            {
                if (item is JObject obj)
                {
                    result.Add(new SkillTimelineEventDTO
                    {
                        RequestCastAction = obj["RequestCastAction"]?.Value<bool>() ?? false,
                        AtMs = obj["AtMs"]?.Value<int>() ?? 0,
                        EffectId = obj["EffectId"]?.Value<int>() ?? 0,
                        ExecuteMode = obj["ExecuteMode"]?.Value<int>() ?? 0,
                        AbortOnFailure = obj["AbortOnFailure"]?.Value<bool>() ?? false,
                        EventTag = obj["EventTag"]?.Value<string>() ?? string.Empty
                    });
                }
            }
            return result.ToArray();
        }

        private static SkillLevelTableDTO DeserializeSkillLevelTable(JObject obj)
        {
            // 妗嗘灦 DTO: Id, Levels
            var dto = new SkillLevelTableDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Levels = DeserializeSkillLevels(obj["Levels"]),
                ParamNames = obj["ParamNames"]?.ToObject<string[]>() ?? Array.Empty<string>()
            };
            return dto;
        }

        private static SkillLevelDTO[] DeserializeSkillLevels(JToken token)
        {
            if (token == null || token.Type != JTokenType.Array) return Array.Empty<SkillLevelDTO>();
            var array = token as JArray;
            var result = new List<SkillLevelDTO>();
            foreach (var item in array)
            {
                if (item is JObject obj)
                {
                    // 妗嗘灦 DTO: CooldownMs, Cost, Params (娌℃湁 Level, Damage)
                    result.Add(new SkillLevelDTO
                    {
                        CooldownMs = obj["CooldownMs"]?.Value<int>() ?? 0,
                        Cost = obj["Cost"]?.Value<int>() ?? 0,
                        Params = obj["Params"]?.ToObject<float[]>() ?? Array.Empty<float>()
                    });
                }
            }
            return result.ToArray();
        }

        private static ComponentTemplateDTO DeserializeComponentTemplate(JObject obj)
        {
            // 妗嗘灦 DTO: Id, Name, Ops
            var dto = new ComponentTemplateDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                Ops = DeserializeComponentOps(obj["Ops"])
            };
            return dto;
        }

        private static ComponentOpDTO[] DeserializeComponentOps(JToken token)
        {
            if (token == null || token.Type != JTokenType.Array) return Array.Empty<ComponentOpDTO>();
            var array = token as JArray;
            var result = new List<ComponentOpDTO>();
            foreach (var item in array)
            {
                if (item is JObject op)
                {
                    result.Add(new ComponentOpDTO
                    {
                        Kind = op["Kind"]?.Value<int>() ?? 0,
                        IntValue = op["IntValue"]?.Value<int>() ?? 0,
                        FloatValue = op["FloatValue"]?.Value<float>() ?? 0,
                        BoolValue = op["BoolValue"]?.Value<bool>() ?? false
                    });
                }
            }
            return result.ToArray();
        }

        private static PresentationTemplateDTO DeserializePresentationTemplate(JObject obj)
        {
            // DTO: presentation template fields, including explicit offset and parent-scale policies.
            var dto = new PresentationTemplateDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                Kind = obj["Kind"]?.Value<int>() ?? 0,
                AssetId = obj["AssetId"]?.Value<int>() ?? 0,
                DefaultDurationMs = obj["DefaultDurationMs"]?.Value<int>() ?? 0,
                AttachMode = obj["AttachMode"]?.Value<int>() ?? 0,
                Socket = obj["Socket"]?.Value<string>() ?? string.Empty,
                Follow = obj["Follow"]?.Value<bool>() ?? false,
                StackPolicy = obj["StackPolicy"]?.Value<int>() ?? 0,
                StopPolicy = obj["StopPolicy"]?.Value<int>() ?? 0,
                TargetLossPolicy = obj["TargetLossPolicy"]?.Value<int>() ?? 0,
                CompletionPolicy = obj["CompletionPolicy"]?.Value<int>() ?? 0,
                StopGraceMs = obj["StopGraceMs"]?.Value<int>() ?? 0,
                Scale = obj["Scale"]?.Value<float>() ?? 1.0f,
                ColorR = obj["ColorR"]?.Value<float>() ?? 1.0f,
                ColorG = obj["ColorG"]?.Value<float>() ?? 1.0f,
                ColorB = obj["ColorB"]?.Value<float>() ?? 1.0f,
                ColorA = obj["ColorA"]?.Value<float>() ?? 1.0f,
                Radius = obj["Radius"]?.Value<float>() ?? 0,
                OffsetX = obj["OffsetX"]?.Value<float>() ?? 0,
                OffsetY = obj["OffsetY"]?.Value<float>() ?? 0,
                OffsetZ = obj["OffsetZ"]?.Value<float>() ?? 0,
                OffsetSpace = obj["OffsetSpace"]?.Value<int>() ?? 0,
                ParentScaleMode = obj["ParentScaleMode"]?.Value<int>() ?? 0,
                PlacementSpace = obj["PlacementSpace"]?.Value<int>() ?? 0,
                OrderingMode = obj["OrderingMode"]?.Value<int>() ?? 0,
                OrderingPriority = obj["OrderingPriority"]?.Value<int>() ?? 0
            };
            return dto;
        }

        private static SpawnSummonActionTemplateDTO DeserializeSpawnSummonActionTemplate(JObject obj)
        {
            // 妗嗘灦 DTO: Id, Name, SummonId, TargetMode, PositionMode, RotationMode, OwnerKeyMode, PatternMode, PatternCount, Spacing, Radius, StartAngleDeg, ArcAngleDeg, YawOffsetDeg, RandomSeed, RandomRadiusMin, RandomRadiusMax, GridRows, GridCols, GridSpacingX, GridSpacingZ, PerPointRotationMode, PerPointYawOffsetDeg, IntervalMs
            var dto = new SpawnSummonActionTemplateDTO
            {
                Id = obj["Id"]?.Value<int>() ?? obj["Code"]?.Value<int>() ?? 0,
                Name = obj["Name"]?.Value<string>() ?? string.Empty,
                SummonId = obj["SummonId"]?.Value<int>() ?? 0,
                TargetMode = obj["TargetMode"]?.Value<int>() ?? 0,
                PositionMode = obj["PositionMode"]?.Value<int>() ?? 0,
                RotationMode = obj["RotationMode"]?.Value<int>() ?? 0,
                OwnerKeyMode = obj["OwnerKeyMode"]?.Value<int>() ?? 0,
                PatternMode = obj["PatternMode"]?.Value<int>() ?? 0,
                PatternCount = obj["PatternCount"]?.Value<int>() ?? 0,
                Spacing = obj["Spacing"]?.Value<float>() ?? 0,
                Radius = obj["Radius"]?.Value<float>() ?? 0,
                StartAngleDeg = obj["StartAngleDeg"]?.Value<float>() ?? 0,
                ArcAngleDeg = obj["ArcAngleDeg"]?.Value<float>() ?? 0,
                YawOffsetDeg = obj["YawOffsetDeg"]?.Value<float>() ?? 0,
                RandomSeed = obj["RandomSeed"]?.Value<int>() ?? 0,
                RandomRadiusMin = obj["RandomRadiusMin"]?.Value<float>() ?? 0,
                RandomRadiusMax = obj["RandomRadiusMax"]?.Value<float>() ?? 0,
                GridRows = obj["GridRows"]?.Value<int>() ?? 0,
                GridCols = obj["GridCols"]?.Value<int>() ?? 0,
                GridSpacingX = obj["GridSpacingX"]?.Value<float>() ?? 0,
                GridSpacingZ = obj["GridSpacingZ"]?.Value<float>() ?? 0,
                PerPointRotationMode = obj["PerPointRotationMode"]?.Value<int>() ?? 0,
                PerPointYawOffsetDeg = obj["PerPointYawOffsetDeg"]?.Value<float>() ?? 0,
                IntervalMs = obj["IntervalMs"]?.Value<int>() ?? 0
            };
            return dto;
        }
    }
}
