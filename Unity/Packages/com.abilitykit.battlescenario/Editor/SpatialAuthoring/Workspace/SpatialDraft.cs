#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Scenario;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 编辑用的对象引用直接挂到原有积木；引用环境和派生积木只提供坐标参考。
    /// </summary>
    internal sealed class SpatialDraft
    {
        internal sealed class Item
        {
            internal readonly BattleBlock Block;
            internal readonly bool Editable;
            internal readonly string Scope;
            internal Item(BattleBlock block, bool editable, string scope) => (Block, Editable, Scope) = (block, editable, scope);
            internal string Key => Block switch { SpawnActorBlock actor => actor.Alias, PlaceObstacleBlock obstacle => obstacle.ObstacleId, _ => "" };
            internal bool IsActor => Block is SpawnActorBlock;
            internal Color Color => Block is SpawnActorBlock actor
                ? (actor.TeamId == 1 ? new Color(.35f, .83f, .96f) : new Color(1f, .66f, .39f)) : new Color(.65f, .75f, .83f);
            internal Vector3? Position => Block switch
            {
                SpawnActorBlock actor when actor.Position is { } pos => Vector(pos),
                PlaceObstacleBlock obstacle => Vector(obstacle.Position), _ => null,
            };
            internal Vector3 Size => Block is PlaceObstacleBlock obstacle ? Vector(obstacle.Size) : new Vector3(.9f, 1.6f, .9f);
            internal bool IsSphere => Block is PlaceObstacleBlock obstacle && string.Equals(obstacle.Shape, "sphere", StringComparison.OrdinalIgnoreCase);
            internal bool IsSupportedShape => IsActor || IsSphere || Block is PlaceObstacleBlock obstacle &&
                string.Equals(obstacle.Shape, "box", StringComparison.OrdinalIgnoreCase);
        }

        internal readonly Item[] Items;
        internal readonly SpatialInput[] Inputs;
        internal readonly bool CanAddSetup, CanAddInput;
        private readonly List<BattleBlock> _setup, _timeline, _authors;
        private readonly Action _undo;

        internal SpatialDraft(List<BattleBlock> setup, List<BattleBlock> timeline, List<BattleBlock> authors,
            IEnumerable<BattleBlock> expandedSetup, IEnumerable<BattleBlock> expandedInputs, bool sharedSetup, Action undo, bool readOnly = false)
        {
            (_setup, _timeline, _authors, _undo) = (setup, timeline, authors, undo);
            CanAddSetup = !readOnly && !sharedSetup && authors.Count == 0;
            CanAddInput = !readOnly && authors.Count == 0;
            Items = setup.Where(IsSpatialItem).Select(block => new Item(block, CanAddSetup,
                    readOnly ? "模板预览" : sharedSetup ? "引用场景" : "本用例"))
                .Concat(expandedSetup.Where(IsSpatialItem).Select(block => new Item(block, false, "模板展开"))).ToArray();
            Inputs = timeline.Select(block => new SpatialInput(block, CanAddInput))
                .Concat(authors.OfType<CastSkillBlock>().Select(block => new SpatialInput(block, !readOnly)))
                .Concat(expandedInputs.Select(block => new SpatialInput(block, false))).Where(input => input.Time.HasValue).ToArray();
        }

        private static bool IsSpatialItem(BattleBlock block) => block is SpawnActorBlock or PlaceObstacleBlock;
        internal static Vector3 Vector(TestVector3 value) => new Vector3(value.X, value.Y, value.Z);
        internal static TestVector3 Vector(Vector3 value) => new TestVector3(value.x, value.y, value.z);

        internal static bool Finite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        internal Item? Actor(string? alias) => string.IsNullOrEmpty(alias) ? null :
            Items.FirstOrDefault(item => item.IsActor && string.Equals(alias, item.Key, StringComparison.Ordinal));

        internal bool Position(Item item, Vector3 position)
        {
            if (!item.Editable || !Owns(item) || !Finite(position) || item.Position == position) return false;
            _undo();
            if (item.Block is SpawnActorBlock actor) actor.Position = Vector(position);
            else ((PlaceObstacleBlock)item.Block).Position = Vector(position);
            return true;
        }

        internal bool Size(Item item, Vector3 size)
        {
            if (!item.Editable || !Owns(item) || item.Block is not PlaceObstacleBlock obstacle || !Finite(size)) return false;
            size = Vector3.Max(Vector3.one * .05f, size);
            if (item.Size == size) return false;
            _undo();
            obstacle.Size = Vector(size);
            return true;
        }

        internal bool Edit(Item item, Action edit)
        {
            if (!item.Editable || !Owns(item)) return false;
            _undo();
            edit();
            return true;
        }

        internal bool SetActorHero(Item item, int heroId) => item.Block is SpawnActorBlock actor && heroId >= 0 &&
            heroId != actor.HeroId && Edit(item, () => actor.HeroId = heroId);

        internal bool SetActorTemplate(Item item, int templateId) => item.Block is SpawnActorBlock actor && templateId >= 0 &&
            templateId != actor.AttributeTemplateId && Edit(item, () => actor.AttributeTemplateId = templateId);

        internal int[] ActorCastSlots(string alias) => Inputs.Where(input => string.Equals(input.Actor, alias, StringComparison.OrdinalIgnoreCase) &&
            input.Slot.HasValue).Select(input => input.Slot.GetValueOrDefault()).Distinct().OrderBy(slot => slot).ToArray();

        internal bool Edit(SpatialInput input, Action edit)
        {
            if (!input.Editable || !Inputs.Any(candidate => ReferenceEquals(candidate.Block, input.Block) && candidate.Editable)) return false;
            _undo();
            edit();
            return true;
        }

        internal bool Time(SpatialInput input, int time) => time >= 0 && time != input.Time && Edit(input, () => input.SetTime(time));

        internal BattleBlock? DuplicateInput(SpatialInput input, int time)
        {
            if (time < 0 || !input.Editable || !Inputs.Any(candidate => ReferenceEquals(candidate.Block, input.Block) && candidate.Editable)) return null;
            var source = input.Block is CastSkillBlock ? _authors : _timeline;
            if (!source.Contains(input.Block)) return null;
            var copy = BattleScenarioCodec.CloneBlock(input.Block);
            new SpatialInput(copy, true).SetTime(time);
            _undo();
            source.Add(copy);
            return copy;
        }

        internal bool Aim(SpatialInput input, SpatialTool tool, Vector3 vector, string? target = null)
        {
            if (!input.Supports(tool) || (tool != SpatialTool.Target && !Finite(vector))) return false;
            switch (tool)
            {
                case SpatialTool.Point when input.Point != vector: return Edit(input, () => input.SetPoint(vector));
                case SpatialTool.Direction when input.Direction != vector: return Edit(input, () => input.SetDirection(vector));
                case SpatialTool.Target when target != input.Target && (target == null ? input.Block is not CastSkillBlock : Actor(target) != null):
                    return Edit(input, () => input.SetTarget(target));
                default: return false;
            }
        }

        internal BattleBlock? AddActor(Vector3 position, int heroId = 0, int attributeId = 0)
        {
            if (!CanAddSetup || !Finite(position)) return null;
            var block = new SpawnActorBlock
            {
                Alias = NewKey("hero", Items.Where(item => item.IsActor)), HeroId = heroId, AttributeTemplateId = attributeId,
                TeamId = 1, Position = Vector(position),
            };
            _undo();
            _setup.Add(block);
            return block;
        }

        internal BattleBlock? AddObstacle(Vector3 position, string shape)
        {
            if (!CanAddSetup || !Finite(position) || (shape != "box" && shape != "sphere")) return null;
            var block = new PlaceObstacleBlock
            {
                ObstacleId = NewKey(shape == "box" ? "wall" : "sphere", Items.Where(item => !item.IsActor)),
                Shape = shape, Position = Vector(position), Size = shape == "box" ? new TestVector3(4, 2, 1) : new TestVector3(2, 2, 2),
            };
            _undo();
            _setup.Add(block);
            return block;
        }

        internal BattleBlock? AddInput(string actorAlias, string action, int time)
        {
            if (!CanAddInput || Actor(actorAlias) == null || time < 0 || (action != "cast_skill" && action != "move_to" && action != "move_direction"))
                return null;
            var block = new TimelineStepBlock { AtMs = time, Action = action, ActorAlias = actorAlias, Slot = action == "cast_skill" ? 1 : 0,
                Position = action == "move_to" && Actor(actorAlias)?.Position is { } position ? Vector(position) : null,
                Direction = action == "move_direction" ? new TestVector3(0, 0, 0) : null };
            _undo();
            _timeline.Add(block);
            return block;
        }

        private bool Owns(Item item) => _setup.Contains(item.Block) && Items.Any(candidate => ReferenceEquals(candidate.Block, item.Block) && candidate.Editable);

        private static string NewKey(string prefix, IEnumerable<Item> items)
        {
            var keys = new HashSet<string>(items.Select(item => item.Key), StringComparer.Ordinal);
            var index = 1;
            while (keys.Contains($"{prefix}_{index}")) index++;
            return $"{prefix}_{index}";
        }
    }
}
#endif
