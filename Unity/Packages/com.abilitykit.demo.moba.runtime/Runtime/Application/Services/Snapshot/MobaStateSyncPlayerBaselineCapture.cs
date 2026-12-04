using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.Host;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Moba.CreateWorld;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 从当前世界领域组合玩家基线，不消费换英雄事件，也不依赖 GM 是否启用。
    /// </summary>
    public static class MobaStateSyncPlayerBaselineCapture
    {
        /// <summary>
        /// 捕获当前完整对局名单及对应技能；绑定失效时拒绝捕获，不保留过期角色。
        /// </summary>
        public static byte[] Capture(IWorldResolver services, int opCode, int schemaVersion, byte[] projection)
        {
            if (services == null || !services.TryResolve<WorldInitData>(out var init) ||
                !MobaCreateWorldInitCodec.TryDeserialize(init.Payload, out var spec, out _))
                throw new InvalidOperationException("StateSync player roster is unavailable.");
            var roster = spec.Spec.Players;
            var players = new PlayerId[roster?.Length ?? 0];
            for (int index = 0; index < players.Length; index++) players[index] = roster[index].PlayerId;
            return Capture(services, opCode, schemaVersion, projection, players);
        }

        /// <summary>
        /// 从宿主提供的完整当前名单捕获同一基线；动态名单仍须先提交正式玩家绑定。
        /// </summary>
        public static byte[] Capture(IWorldResolver services, int opCode, int schemaVersion, byte[] projection,
            IReadOnlyList<PlayerId> roster)
        {
            if (roster == null) throw new ArgumentNullException(nameof(roster));
            if (services == null || !services.TryResolve<MobaPlayerActorMapService>(out var map) ||
                !services.TryResolve<MobaActorRegistry>(out var actors) ||
                !services.TryResolve<MobaConfigDatabase>(out var config) ||
                !services.TryResolve<MobaSkillStateSnapshotService>(out var skills))
                throw new InvalidOperationException("StateSync player baseline dependencies are unavailable.");
            var players = new MobaStateSyncPlayerBinding[roster.Count];
            var bound = new HashSet<int>();
            for (int index = 0; index < players.Length; index++)
            {
                var source = roster[index];
                var player = new MobaStateSyncPlayerBinding { PlayerId = source.Value,
                    Slots = Array.Empty<int>(), SkillIds = Array.Empty<int>() };
                if (map.TryGetActorId(source, out var actorId))
                {
                    if (!actors.TryGet(actorId, out var actor) || !actor.hasSkillLoadout || !actor.hasTeam ||
                        !actor.hasOwnerPlayerId || !actor.ownerPlayerId.Value.Equals(source) ||
                        !config.TryGetCharacter(actor.skillLoadout.HeroId, out var character) || character == null)
                        throw new InvalidOperationException($"StateSync player {source.Value} binding references unavailable actor {actorId} or its hero configuration.");
                    player.ActorId = actorId;
                    player.EntityVersion = actors.GetEntityVersion(actorId);
                    player.TeamId = (int)actor.team.Value;
                    player.HeroId = actor.skillLoadout.HeroId;
                    player.AttributeTemplateId = character.AttributeTemplateId;
                    player.Level = actor.hasChampionLevel ? actor.championLevel.Value : 1;
                    var runtimes = actor.skillLoadout.ActiveSkills;
                    player.BasicAttackSlot = SkillRuntimeSlots.ResolveBasicAttackSlot(runtimes);
                    var slots = new List<int>();
                    var ids = new List<int>();
                    for (int skillIndex = 0; skillIndex < (runtimes?.Length ?? 0); skillIndex++)
                    {
                        var runtime = runtimes[skillIndex];
                        if (runtime == null || runtime.SkillId <= 0) continue;
                        var slot = runtime.ResolveSlot(skillIndex);
                        if (slot == player.BasicAttackSlot) player.BasicAttackSkillId = runtime.SkillId;
                        else { slots.Add(slot); ids.Add(runtime.SkillId); }
                    }
                    player.Slots = slots.ToArray(); player.SkillIds = ids.ToArray();
                    bound.Add(actorId);
                }
                players[index] = player;
            }
            Array.Sort(players, (left, right) => StringComparer.Ordinal.Compare(left.PlayerId, right.PlayerId));
            var entries = skills.CaptureEntries(bound);
            var effectiveSkills = new Dictionary<(int Actor, int Slot), int>();
            foreach (var entry in entries) effectiveSkills.Add((entry.ActorId, entry.Slot), entry.SkillId);
            for (int index = 0; index < players.Length; index++)
            {
                var player = players[index];
                if (player.ActorId == 0) continue;
                /*
                 * 绑定和技能状态描述同一次只读投影的有效槽位；武器模式等候选不能一边用基础技能、一边用有效技能。
                 */
                player.BasicAttackSkillId = effectiveSkills[(player.ActorId, player.BasicAttackSlot)];
                for (int slot = 0; slot < player.Slots.Length; slot++)
                    player.SkillIds[slot] = effectiveSkills[(player.ActorId, player.Slots[slot])];
                players[index] = player;
            }
            return MobaStateSyncPlayerBaselineCodec.Encode(opCode, schemaVersion, projection, players,
                MobaSkillStateSnapshotCodec.Serialize(entries));
        }
    }
}
