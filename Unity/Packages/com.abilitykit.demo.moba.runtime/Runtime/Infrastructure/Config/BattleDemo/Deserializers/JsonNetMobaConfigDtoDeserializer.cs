using System;
using System.Collections.Generic;
using AbilityKit.Ability.Config;
using AbilityKit.Demo.Moba.Config.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using AbilityKit.Demo.Moba.Share.Config;

namespace AbilityKit.Demo.Moba.Config.BattleDemo
{
    public sealed class JsonNetMobaConfigDtoDeserializer : IMobaConfigDtoDeserializer
    {
        public static readonly JsonNetMobaConfigDtoDeserializer Instance = new JsonNetMobaConfigDtoDeserializer();

        private static readonly HashSet<Type> SupportedTypes = new HashSet<Type>
        {
            typeof(CharacterDTO),
            typeof(IndicatorDefinitionDTO),
            typeof(OverheadLayoutDTO),
            typeof(ActorOverheadBindingDTO),
            typeof(ResourceRegenerationRuleDTO),
            typeof(SkillDTO),
            typeof(SkillButtonTemplateDTO),
            typeof(ContinuousTagTemplateDTO),
            typeof(SearchQueryTemplateDTO),
            typeof(PassiveSkillDTO),
            typeof(SkillFlowDTO),
            typeof(SkillLevelTableDTO),
            typeof(HeroLevelSkillGrowthParameterDTO),
            typeof(BattleAttributeTemplateDTO),
            typeof(AttrTypeDTO),
            typeof(ModelDTO),
            typeof(BuffDTO),
            typeof(ProjectileLauncherDTO),
            typeof(ProjectileDTO),
            typeof(AoeDTO),
            typeof(EmitterDTO),
            typeof(SummonDTO),
            typeof(SpawnSummonActionTemplateDTO),
            typeof(ComponentTemplateDTO),
            typeof(PresentationTemplateDTO),
            typeof(BattleMapDTO),
            typeof(GameplayDTO),
            typeof(DungeonDTO),
        };

        private JsonNetMobaConfigDtoDeserializer() { }

        /// <summary>
        /// MOBA 专用：从 JSON 文本反序列化 DTO 数组。
        /// </summary>
        public Array DeserializeDtoArray(string text, Type dtoType)
        {
            if (dtoType == null) throw new ArgumentNullException(nameof(dtoType));
            if (string.IsNullOrEmpty(text)) return Array.CreateInstance(dtoType, 0);

            if (dtoType == typeof(SkillFlowDTO) || dtoType == typeof(BuffDTO) ||
                dtoType == typeof(ContinuousTagTemplateDTO))
            {
#if NET10_0_OR_GREATER
                using var group = AbilityKit.Diagnostics.ThreadStage.Begin("config.dtoGroup");
#endif
                return LubanConfigGroupDeserializer.Instance.DeserializeFromText(text, dtoType);
            }

            JToken token;
#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("config.dtoParse"))
#endif
                token = JToken.Parse(text);
            if (token is not JArray array) return Array.CreateInstance(dtoType, 0);

            var list = new List<object>();
#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("config.dtoConvert"))
#endif
            foreach (var item in array)
            {
                var obj = item.ToObject(dtoType);
                if (obj != null)
                {
                    list.Add(obj);
                }
            }

            var result = Array.CreateInstance(dtoType, list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                result.SetValue(list[i], i);
            }
            return result;
        }

        /// <summary>
        /// 通用 IConfigDeserializer 实现。
        /// </summary>
        public Array DeserializeBytes(byte[] bytes, Type targetType)
        {
            throw new NotSupportedException(
                $"[{nameof(JsonNetMobaConfigDtoDeserializer)}] Bytes deserialization not supported for: {targetType.FullName}");
        }

        public Array DeserializeText(string text, Type targetType)
        {
            if (string.IsNullOrEmpty(text)) return Array.CreateInstance(targetType, 0);
            return DeserializeDtoArray(text, targetType);
        }

        public bool CanHandle(Type targetType)
        {
            return SupportedTypes.Contains(targetType);
        }
    }
}
