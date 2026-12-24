using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Ability.Host;
using AbilityKit.Protocol.Moba;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 已物化权威提交的公共身份与玩家技能基线。领域协议解码只消费核验后的名单，
    /// 不在这里恢复世界、裁剪输入或解释某一种技能对象。
    /// </summary>
    internal sealed class LocalStateSyncCommittedBaseline
    {
        internal readonly GatewayStateSyncSkillRecovery Proof;
        internal readonly GatewayStateSyncActorSnapshot[] Rows;
        private readonly Dictionary<int, MobaStateSyncPlayerBinding> _bindings;
        private readonly Dictionary<(int, int), MobaSkillStateSnapshotEntry> _skills;

        internal LocalStateSyncCommittedBaseline(in GatewayStateSyncSnapshot delivery,
            in GatewayStateSyncSnapshot committed, in LocalStateSyncCastScope scope, MobaConfigDatabase configs)
        {
            if (delivery.SkillRecovery is not { } proof || !proof.Matches(in delivery) ||
                committed.WorldId != delivery.WorldId || committed.Frame != delivery.Frame ||
                committed.SkillRecovery is not { } committedProof || !committedProof.Matches(in delivery) ||
                committedProof.InputGeneration != proof.InputGeneration || committedProof.PlayerId != proof.PlayerId ||
                committedProof.ActorId != proof.ActorId || committedProof.EntityVersion != proof.EntityVersion ||
                committedProof.TerminalThrough != proof.TerminalThrough ||
                !committedProof.CopySection().SequenceEqual(proof.CopySection()) ||
                proof.WorldId != scope.WorldId || proof.StreamGeneration != scope.Stream || proof.InputGeneration != scope.InputGeneration ||
                proof.PlayerId != scope.PlayerId || proof.ActorId != scope.ActorId || proof.EntityVersion != scope.EntityVersion ||
                committed.PlayerSkillBaseline == null || committed.Actors == null)
                throw new InvalidOperationException("技能恢复不是当前身份的同次已提交基线。");
            var baseline = MobaStateSyncPlayerBaselineCodec.Decode(committed.PlayerSkillBaseline);
            var bindings = baseline.Players
                .Where(binding => binding.ActorId > 0).ToDictionary(binding => binding.ActorId);
            var skillStates = MobaSkillStateSnapshotCodec.Deserialize(baseline.Skills)
                .ToDictionary(skill => (skill.ActorId, skill.Slot));
            var logicalRows = committed.Actors.Select(row =>
            {
                if (row.Kind != (int)SpawnEntityKind.Character) return row;
                if (!bindings.TryGetValue(row.ActorId, out var binding) ||
                    !configs.TryGetCharacter(binding.HeroId, out var character) || character == null ||
                    character.ModelId != row.Code || character.AttributeTemplateId != binding.AttributeTemplateId ||
                    row.TeamId != binding.TeamId || row.OwnerNetId != 0 ||
                    !int.TryParse(binding.PlayerId, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var playerId) || playerId <= 0)
                    throw new InvalidOperationException("网络角色投影与同次玩家装载不匹配。");
                return new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation, row.VelocityX,
                    row.VelocityZ, row.Hp, row.HpMax, row.TeamId, row.Kind, binding.HeroId, playerId);
            }).ToArray();
            Proof = proof;
            Rows = logicalRows;
            _bindings = bindings;
            _skills = skillStates;
        }

        internal void ValidateCoverage(int count, in LocalStateSyncCastScope scope)
        {
            if (_bindings.Count != count || !_bindings.TryGetValue(scope.ActorId, out var owner) ||
                owner.PlayerId != scope.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                throw new InvalidOperationException("技能恢复角色覆盖或主控绑定与当前会话不匹配。");
        }

        internal MobaPlayerLoadout CreateMovementLoadout(int actorId)
        {
            var binding = _bindings[actorId];
            if (binding.EntityVersion != 1 || binding.BasicAttackSlot <= 0)
                throw new InvalidOperationException("移动候选需要首次生命周期和完整的英雄技能装载。");
            var skills = new int[binding.BasicAttackSlot - 1];
            for (var index = 0; index < binding.Slots.Length; index++)
                if (binding.Slots[index] < binding.BasicAttackSlot)
                    skills[binding.Slots[index] - 1] = binding.SkillIds[index];
            return new MobaPlayerLoadout(new PlayerId(binding.PlayerId), binding.TeamId, binding.HeroId,
                binding.AttributeTemplateId, binding.Level, binding.BasicAttackSkillId, skills, 0, enableBrainOnSpawn: false);
        }

        internal void ValidateRole(int actorId, int version, LocalStateSyncCastSlot[] slots)
        {
            if (!_bindings.TryGetValue(actorId, out var binding) || binding.EntityVersion != version)
                throw new InvalidOperationException("角色恢复代际与已提交装载不匹配。");
            if (slots.Length != binding.Slots.Length + 1)
                throw new InvalidOperationException("角色恢复槽位名单与已提交装载不匹配。");
            foreach (var slot in slots)
            {
                if (!_skills.TryGetValue((actorId, slot.Slot), out var skill) ||
                    slot.SkillId != skill.SkillId || slot.Level != skill.Level || slot.DurationMs != skill.CooldownTotalMs ||
                    (slot.EndMs > skill.ServerTimeMs ? slot.EndMs : 0L) != skill.CooldownEndTimeMs)
                    throw new InvalidOperationException("角色恢复技能或冷却与同次已提交技能投影不匹配。");
            }
        }
    }
}
