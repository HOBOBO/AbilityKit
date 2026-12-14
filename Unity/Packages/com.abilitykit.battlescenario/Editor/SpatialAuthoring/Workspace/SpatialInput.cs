#if UNITY_EDITOR
#nullable enable
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    internal enum SpatialTool { Move, Size, Point, Direction, Target }

    /// <summary>
    /// 直接编辑现有输入的适配器；只公开该积木已经保存的参数。
    /// </summary>
    internal sealed class SpatialInput
    {
        internal readonly BattleBlock Block;
        internal readonly bool Editable;
        internal SpatialInput(BattleBlock block, bool editable) => (Block, Editable) = (block, editable);
        internal string? Actor => Block switch { TimelineStepBlock step => step.ActorAlias, CastSkillBlock cast => cast.CasterAlias, MoveToBlock move => move.ActorAlias, _ => null };
        internal string? Target => Block switch { TimelineStepBlock step => step.TargetAlias, CastSkillBlock cast => cast.TargetAlias, _ => null };
        internal int? Slot => Action == "cast_skill" ? Block switch { TimelineStepBlock step => step.Slot, CastSkillBlock cast => cast.Slot, _ => null } : null;
        internal int? Time => Block switch { TimelineStepBlock step => step.AtMs, CastSkillBlock cast => cast.AtMs, MoveToBlock move => move.AtMs, WaitBlock wait => wait.AtMs, _ => null };
        internal string Action => Block switch { TimelineStepBlock step => step.Action, CastSkillBlock => "cast_skill", MoveToBlock => "move_to", WaitBlock => "wait", _ => "" };
        internal Vector3? Point => Block switch
        {
            TimelineStepBlock step when step.Position is { } point => SpatialDraft.Vector(point),
            MoveToBlock move when move.Position is { } point => SpatialDraft.Vector(point), _ => null,
        };
        internal Vector3? Direction => Block is TimelineStepBlock step && step.Direction is { } direction ? SpatialDraft.Vector(direction) : null;
        internal bool Supports(SpatialTool tool) => tool switch
        {
            SpatialTool.Point => Action == "move_to" || Block is TimelineStepBlock && Action == "cast_skill",
            SpatialTool.Direction => Block is TimelineStepBlock && Action is "cast_skill" or "move_direction",
            SpatialTool.Target => Action == "cast_skill",
            _ => false,
        };
        internal void SetTime(int value)
        {
            switch (Block)
            {
                case TimelineStepBlock step: step.AtMs = value; break;
                case CastSkillBlock cast: cast.AtMs = value; break;
                case MoveToBlock move: move.AtMs = value; break;
                case WaitBlock wait: wait.AtMs = value; break;
            }
        }
        internal void SetSlot(int value)
        {
            if (Block is TimelineStepBlock step) step.Slot = value;
            else if (Block is CastSkillBlock cast) cast.Slot = value;
        }
        internal void SetPoint(Vector3? value)
        {
            var point = value.HasValue ? SpatialDraft.Vector(value.Value) : (AbilityKit.Scenario.TestVector3?)null;
            if (Block is TimelineStepBlock step) step.Position = point;
            else if (Block is MoveToBlock move) move.Position = point;
        }
        internal void SetDirection(Vector3? value)
        {
            if (Block is TimelineStepBlock step) step.Direction = value.HasValue ? SpatialDraft.Vector(value.Value) : null;
        }
        internal void SetTarget(string? alias)
        {
            if (Block is TimelineStepBlock step) step.TargetAlias = alias;
            else if (Block is CastSkillBlock cast && !string.IsNullOrWhiteSpace(alias)) cast.TargetAlias = alias;
        }
    }
}
#endif
