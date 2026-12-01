using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Share.Config;

namespace AbilityKit.Demo.Moba.Config.BattleDemo.MO
{
    public sealed class CharacterMO
    {
        public int Id { get; }
        public string Name { get; }
        public int ModelId { get; }
        public int AttributeTemplateId { get; }
        public IReadOnlyList<int> SkillIds { get; }
        public IReadOnlyList<int> PassiveSkillIds { get; }
        public IReadOnlyList<int> AdditionalSkillSlots { get; }

        public CharacterMO(CharacterDTO dto)
        {
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            Id = dto.Id;
            Name = dto.Name;
            ModelId = dto.ModelId;
            AttributeTemplateId = dto.AttributeTemplateId;
            SkillIds = dto.SkillIds ?? Array.Empty<int>();
            PassiveSkillIds = dto.PassiveSkillIds ?? Array.Empty<int>();
            AdditionalSkillSlots = Array.AsReadOnly(dto.AdditionalSkillSlots ?? Array.Empty<int>());
        }
    }
}
