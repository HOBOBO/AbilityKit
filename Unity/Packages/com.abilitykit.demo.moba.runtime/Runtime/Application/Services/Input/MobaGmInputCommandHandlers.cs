using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Protocol.Moba;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 按执行帧玩家绑定清除存活英雄的自身技能冷却，沿用原领域状态与恢复能力。
    /// </summary>
    [MobaInputCommandHandler(MobaOpCodes.Input.DebugResetCooldowns)]
    public sealed class MobaGmResetCooldownsInputCommandHandler : IMobaInputCommandHandler
    {
        /// <inheritdoc />
        public bool Handle(MobaInputCommandContext context, FrameIndex frame, PlayerInputCommand command,
            out MobaInputCommandResult result)
        {
            if (!MobaGmInputActor.TryResolve(context, out var actor, in command, out result)) return false;
            if (!MobaGmInputCodec.TryReadResetCooldowns(command.Payload, out var error) ||
                actor.hasActorDespawnRequest || !actor.hasUnitSubType || actor.unitSubType.Value != UnitSubType.Hero ||
                !actor.hasResourceContainer || actor.resourceContainer.Value?.Map == null ||
                !actor.resourceContainer.Value.Map.TryGetValue(ResourceType.Hp, out var hp) || hp == null ||
                hp.Current <= AbilityKit.Deterministic.Fixed64.Zero ||
                !context.Services.TryResolve<MobaSkillEconomyService>(out var economy) ||
                economy.ResetOwnSkillCooldowns(actor.actorId.Value) <= 0)
            {
                result = MobaInputCommandResult.Rejected(command, MobaInputCommandFailureCode.GmOperationRejected,
                    error ?? "Cooldown reset requires a living hero with configured active skills.");
                return false;
            }
            result = MobaInputCommandResult.Accepted(command, "Own skill cooldowns reset.", actor.actorId.Value);
            return true;
        }
    }

    /// <summary>
    /// GM 位置与资源输入的共同角色解析，只使用执行帧的玩家绑定。
    /// </summary>
    internal static class MobaGmInputActor
    {
        internal static bool TryResolve(MobaInputCommandContext context, out global::ActorEntity actor,
            in PlayerInputCommand command, out MobaInputCommandResult result)
        {
            actor = null;
            if (context?.Phase == null || !context.Phase.InGame || context.PlayerActorMap == null ||
                !context.PlayerActorMap.TryGetActorId(command.Player, out var id) || !context.TryGetEntity(id, out actor))
            {
                result = MobaInputCommandResult.Rejected(command, MobaInputCommandFailureCode.GmOperationRejected,
                    "GM requires an in-game player actor.");
                return false;
            }
            result = default;
            return true;
        }
    }

    /// <summary>
    /// 执行通过输入合同与可选宿主策略校验的位置请求。
    /// </summary>
    [MobaInputCommandHandler(MobaOpCodes.Input.DebugSetPosition)]
    public sealed class MobaGmSetPositionInputCommandHandler : IMobaInputCommandHandler
    {
        /// <inheritdoc />
        public bool Handle(MobaInputCommandContext context, FrameIndex frame, PlayerInputCommand command, out MobaInputCommandResult result)
        {
            if (!MobaGmInputActor.TryResolve(context, out var actor, in command, out result)) return false;
            if (!MobaGmInputCodec.TryReadPosition(command.Payload, out var x, out var y, out var z, out var error) ||
                !MobaGmActorOperations.TrySetPosition(actor, new Vec3(x, y, z), out error))
            {
                result = MobaInputCommandResult.Rejected(command, MobaInputCommandFailureCode.GmOperationRejected, error);
                return false;
            }
            result = MobaInputCommandResult.Accepted(command, "Position set.", actor.actorId.Value);
            return true;
        }
    }

    /// <summary>
    /// 执行通过输入合同与可选宿主策略校验的当前资源请求。
    /// </summary>
    [MobaInputCommandHandler(MobaOpCodes.Input.DebugSetResource)]
    public sealed class MobaGmSetResourceInputCommandHandler : IMobaInputCommandHandler
    {
        /// <inheritdoc />
        public bool Handle(MobaInputCommandContext context, FrameIndex frame, PlayerInputCommand command, out MobaInputCommandResult result)
        {
            if (!MobaGmInputActor.TryResolve(context, out var actor, in command, out result)) return false;
            if (!MobaGmInputCodec.TryReadResource(command.Payload, out var resource, out var raw, out var error) ||
                !MobaGmActorOperations.TrySetResource(actor, resource, raw, out error))
            {
                result = MobaInputCommandResult.Rejected(command, MobaInputCommandFailureCode.GmOperationRejected, error);
                return false;
            }
            result = MobaInputCommandResult.Accepted(command, "Resource set.", actor.actorId.Value);
            return true;
        }
    }
}
