using System;
using AbilityKit.Demo.Moba.Components;
using System.Collections.Generic;
using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Nodes;
using AbilityKit.BehaviorTree.Registry;
using AbilityKit.Core.Mathematics;
using AbilityKit.Deterministic;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.Search;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Moba.Behavior;
using ExecutionContext = AbilityKit.BehaviorTree.Execution.ExecutionContext;
using ValueType = AbilityKit.BehaviorTree.Definition.ValueType;

namespace AbilityKit.Demo.Moba.Services.Behavior.BTree
{
    /// <summary>MOBA 领域节点类型 id（树 JSON 中的稳定字符串）。</summary>
    internal static class MobaBTreeNodeTypes
    {
        public const string SelectNearestEnemy = "moba.selectNearestEnemy";
        public const string SelectReadySkill = "moba.selectReadySkill";
        public const string ResolveTargetAim = "moba.resolveTargetAim";
        public const string CastSelectedSkill = "moba.castSelectedSkill";
        public const string MoveAlongLaunchHeading = "moba.moveAlongLaunchHeading";
        public const string ResolveHeadingAim = "moba.resolveHeadingAim";
        public const string MoveToEnemy = "moba.moveToEnemy";
        public const string SelectOwner = "moba.selectOwner";
        public const string MoveToOwner = "moba.moveToOwner";
        public const string HoldPosition = "moba.holdPosition";
        public const string ArbitrateCombatIntent = "moba.arbitrateCombatIntent";

        public const string HasEnemy = "moba.hasEnemy";
        public const string HasSelectedSkill = "moba.hasSelectedSkill";
        public const string CanCast = "moba.canCast";
        public const string CanMove = "moba.canMove";
        public const string SelectedSkillInRange = "moba.selectedSkillInRange";
        public const string ShouldApproachEnemy = "moba.shouldApproachEnemy";
        public const string HasOwner = "moba.hasOwner";
        public const string NoEnemy = "moba.noEnemy";
        public const string ShouldFollowOwner = "moba.shouldFollowOwner";
    }

    /// <summary>
    /// 通过共享目标查询选择敌人；默认圆形查询可选择保留仍有效的目标。
    /// </summary>
    [NodeType(MobaBTreeNodeTypes.SelectNearestEnemy, "选取最近敌人", "MOBA", NodeKind.Action)]
    public sealed class MobaSelectNearestEnemyNode : ActionNodeBase, NodeDescriptorProvider
    {
        public const string QueryTemplateIdProperty = "queryTemplateId";
        public const string SearchRadiusProperty = "searchRadius";
        public const string RetainRadiusProperty = "retainRadius";
        public const float DefaultSearchRadius = 1000f;

        private readonly List<int> _results = new List<int>(1);
        private MobaBTreeRuntimeContext _runtime = null!;
        private long _queryTemplateId;
        private string _retainedTargetKey;
        private SearchQueryTemplateMO _acquireQuery;
        private SearchQueryTemplateMO _retainQuery;
        private SearchTargetService _fallbackSearch;

        public NodeDescriptor BuildDescriptor(NodeTypeAttribute attribute) => new(
            attribute.NodeTypeId, attribute.DisplayName, attribute.Category, NodeKind.Action, 0, 0,
            () => new MobaSelectNearestEnemyNode(),
            new[]
            {
                new PropertyField(QueryTemplateIdProperty, ValueType.Int64,
                    PropertyValue.Of(0L), "搜索模板 id；0 = 用 searchRadius 构造默认圆形查询"),
                new PropertyField(SearchRadiusProperty, ValueType.Fixed64,
                    PropertyValue.Of(Fixed64.FromInt32(1000)), "默认查询半径"),
                new PropertyField(RetainRadiusProperty, ValueType.Fixed64,
                    PropertyValue.Of(Fixed64.Zero), "默认圆形查询的目标保留半径；0 禁用，启用时不得小于 searchRadius"),
            });

        public override void OnInit(in NodeInitContext context)
        {
            /*
             * 编排阶段在无活动世界时验证节点构造，宿主依赖在执行时解析。
             */
            context.Context.Services.TryResolve(out _runtime);
            _queryTemplateId = context.Properties.GetInt64(QueryTemplateIdProperty, 0);
            var searchRadius = context.Properties.GetFixed64(SearchRadiusProperty, Fixed64.FromInt32(1000));
            var retainRadius = context.Properties.GetFixed64(RetainRadiusProperty, Fixed64.Zero);
            if (retainRadius < Fixed64.Zero || (retainRadius > Fixed64.Zero &&
                (_queryTemplateId != 0 || searchRadius <= Fixed64.Zero || retainRadius < searchRadius)))
                throw new InvalidOperationException("retainRadius requires a bounded default circle with 0 < searchRadius <= retainRadius.");

            if (_queryTemplateId <= 0)
                _acquireQuery = CreateDefaultQuery(searchRadius.ToSingle());
            if (retainRadius > Fixed64.Zero)
            {
                _retainedTargetKey = RetainedTargetKey(context.Definition.Id);
                _retainQuery = CreateDefaultQuery(retainRadius.ToSingle(), retainExplicitTarget: true);
            }
        }

        internal static string RetainedTargetKey(string nodeId) => $"memory.enemySelection.{nodeId}.actorId";

        public override NodeState OnTick(ExecutionContext context)
        {
            var bb = context.Blackboard;
            MobaBTreeBlackboard.ClearTarget(bb);

            _runtime ??= context.Services.Resolve<MobaBTreeRuntimeContext>();
            var behavior = _runtime.Behavior;
            var world = _runtime.World;
            var registry = _runtime.Registry;
            if (behavior == null || world == null || registry == null
                || behavior.OwnerId.Value <= 0 || behavior.OwnerId.Value > int.MaxValue)
                return NodeState.Success;

            var search = _runtime.SearchTargets
                         ?? (_fallbackSearch ??= new SearchTargetService(registry, _runtime.Config));
            var ownerId = (int)behavior.OwnerId.Value;
            var ownerPosition = world.GetPosition(behavior.OwnerId);
            _results.Clear();

            var rememberedId = _retainedTargetKey == null ? 0L : bb.GetInt64(_retainedTargetKey);
            var found = rememberedId > 0 && rememberedId <= int.MaxValue &&
                IsEnemy(registry, ownerId, (int)rememberedId) &&
                world.IsAlive(new AbilityKit.Ability.Behavior.BehaviorEntityId(rememberedId)) &&
                search.TrySearchActorIds(_retainQuery, ownerId, in ownerPosition, (int)rememberedId, _results);
            if (!found)
            {
                found = _queryTemplateId > 0
                    ? search.TrySearchActorIds((int)_queryTemplateId, ownerId, in ownerPosition, 0, _results)
                    : search.TrySearchActorIds(_acquireQuery, ownerId, in ownerPosition, 0, _results);
            }

            var targetId = found && _results.Count > 0 ? _results[0] : 0;
            if (!registry.TryGet(targetId, out var target) || target == null || !target.hasTransform)
            {
                if (_retainedTargetKey != null) bb.SetInt64(_retainedTargetKey, 0);
                return NodeState.Success;
            }

            if (_retainedTargetKey != null) bb.SetInt64(_retainedTargetKey, targetId);
            var targetPosition = target.transform.Value.Position;
            bb.SetInt64(MobaBTreeKeys.TargetId, targetId);
            bb.SetFixed64(MobaBTreeKeys.TargetX, Fixed64.FromSingle(targetPosition.X));
            bb.SetFixed64(MobaBTreeKeys.TargetY, Fixed64.FromSingle(targetPosition.Y));
            bb.SetFixed64(MobaBTreeKeys.TargetZ, Fixed64.FromSingle(targetPosition.Z));
            bb.SetFixed64(MobaBTreeKeys.TargetDistance,
                Fixed64.FromSingle(world.GetDistanceToPosition(behavior.OwnerId, targetPosition)));
            bb.SetInt64(MobaBTreeKeys.TargetSelectedFrame, bb.GetInt64(MobaBTreeKeys.EvaluationFrame));
            bb.SetBool(MobaBTreeKeys.TargetValid, true);
            return NodeState.Success;
        }

        private static bool IsEnemy(MobaActorRegistry registry, int ownerId, int targetId)
            => registry.TryGet(ownerId, out var owner) && owner != null && owner.hasTeam &&
               registry.TryGet(targetId, out var target) && target != null && target.hasTeam &&
               target.team.Value != Team.None && target.team.Value != owner.team.Value;

        private static SearchQueryTemplateMO CreateDefaultQuery(float radius, bool retainExplicitTarget = false)
        {
            var rules = radius > 0f
                ? new[]
                {
                    new SearchTargetRuleConfig(
                        0,
                        (int)SearchTargetRuleKind.CircleShape,
                        center: (int)SearchTargetPointKind.Caster,
                        radius: radius)
                }
                : Array.Empty<SearchTargetRuleConfig>();

            return new SearchQueryTemplateMO(
                id: 0,
                name: "moba.ai.nearest-enemy",
                maxCount: 1,
                explicitTargetPolicy: (int)(retainExplicitTarget
                    ? SearchQueryExplicitTargetPolicy.PreferExplicitTarget
                    : SearchQueryExplicitTargetPolicy.IgnoreExplicitTarget),
                provider: new SearchTargetProviderConfig(0, (int)SearchTargetProviderKind.EnemyTeam),
                rules: rules,
                scorers: new[]
                {
                    new SearchTargetScorerConfig(
                        0,
                        (int)SearchTargetScorerKind.DistanceToCaster,
                        (int)SearchTargetPointKind.Caster)
                },
                selector: new SearchTargetSelectorConfig(0, (int)SearchTargetSelectorKind.TopKByScore));
        }
    }

    /// <summary>
    /// 选择冷却就绪的技能候选。范围及施法状态检查分别作为独立条件，让同一候选可驱动施法、接近或保持分支。
    /// </summary>
    [NodeType(MobaBTreeNodeTypes.SelectReadySkill, "选取就绪技能", "MOBA", NodeKind.Action)]
    public sealed class MobaSelectReadySkillNode : ActionNodeBase, NodeDescriptorProvider
    {
        internal const float DefaultApproachRange = 0.5f;
        public const string SkillIdProperty = "skillId";
        public const string RequiredTagProperty = "requiredTag";
        public const string RequiredSkillTypeProperty = "requiredSkillType";

        private MobaBTreeRuntimeContext _runtime = null!;
        private long _requiredSkillId;
        private long _requiredTag;
        private long _requiredSkillType;

        public NodeDescriptor BuildDescriptor(NodeTypeAttribute attribute) => new(
            attribute.NodeTypeId, attribute.DisplayName, attribute.Category, NodeKind.Action, 0, 0,
            () => new MobaSelectReadySkillNode(),
            new[]
            {
                new PropertyField(SkillIdProperty, ValueType.Int64,
                    PropertyValue.Of(0L), "限定技能 id；0 = 任意"),
                new PropertyField(RequiredTagProperty, ValueType.Int64,
                    PropertyValue.Of(0L), "限定技能标签；0 = 任意"),
                new PropertyField(RequiredSkillTypeProperty, ValueType.Int64,
                    PropertyValue.Of(0L), "限定技能类型；0 = 任意，其他值对应 SkillType"),
            });

        public override void OnInit(in NodeInitContext context)
        {
            /*
             * 编排阶段在无活动世界时验证节点构造，宿主依赖在执行时解析。
             */
            context.Context.Services.TryResolve(out _runtime);
            _requiredSkillId = context.Properties.GetInt64(SkillIdProperty, 0);
            _requiredTag = context.Properties.GetInt64(RequiredTagProperty, 0);
            _requiredSkillType = context.Properties.GetInt64(RequiredSkillTypeProperty, 0);
        }

        public override NodeState OnTick(ExecutionContext context)
        {
            var bb = context.Blackboard;
            MobaBTreeBlackboard.ClearSkill(bb, Fixed64.FromSingle(DefaultApproachRange));

            _runtime ??= context.Services.Resolve<MobaBTreeRuntimeContext>();
            var behavior = _runtime.Behavior;
            var registry = _runtime.Registry;
            var config = _runtime.Config;
            if (behavior == null || registry == null || config == null
                || behavior.OwnerId.Value <= 0 || behavior.OwnerId.Value > int.MaxValue)
                return NodeState.Success;
            if (!registry.TryGet((int)behavior.OwnerId.Value, out var owner)
                || owner == null || !owner.hasSkillLoadout)
                return NodeState.Success;

            var skills = owner.skillLoadout.ActiveSkills;
            if (skills == null || skills.Length == 0) return NodeState.Success;

            var nowMs = _runtime.GetCurrentTimeMs();
            var maxConfiguredRange = 0f;
            var candidates = new List<MobaSkillSelectionCandidate>();

            for (var i = 0; i < skills.Length; i++)
            {
                var runtime = skills[i];
                if (runtime == null || runtime.SkillId <= 0) continue;
                var slot = runtime.ResolveSlot(i);
                var effectiveSkillId = runtime.SkillId;
                if (_runtime.SkillLoadout != null &&
                    _runtime.SkillLoadout.TryResolveSlot((int)behavior.OwnerId.Value, slot, out var slotSkill))
                    effectiveSkillId = slotSkill.EffectiveSkillId;
                if (!config.TryGetSkill(effectiveSkillId, out var skill) || skill == null) continue;

                if (_requiredSkillId > 0 && skill.Id != _requiredSkillId) continue;
                if (_requiredTag > 0 && !HasTag(skill, _requiredTag)) continue;
                if (_requiredSkillType > 0 && (long)skill.SkillType != _requiredSkillType) continue;
                var range = skill.Range;
                if (!(range > 0f) || float.IsInfinity(range)) continue;
                maxConfiguredRange = Math.Max(maxConfiguredRange, range);
                if (runtime.CooldownEndTimeMs > nowMs &&
                    _runtime.SkillLoadout?.IsIndependentRecastReady((int)behavior.OwnerId.Value, slot, skill.Id) != true) continue;

                candidates.Add(new MobaSkillSelectionCandidate(skill.Id, slot, range));
            }

            if (MobaBrainSkillSelectionPolicies.TrySelect(
                    _runtime.SkillSelectionPolicy,
                    candidates,
                    out var selected)
                && config.TryGetSkill(selected.SkillId, out var selectedSkill)
                && selectedSkill != null)
            {
                bb.SetInt64(MobaBTreeKeys.SkillId, selected.SkillId);
                bb.SetInt64(MobaBTreeKeys.SkillSlot, selected.Slot);
                var range = Fixed64.FromSingle(selected.Range);
                bb.SetFixed64(MobaBTreeKeys.SkillRange, range);
                bb.SetFixed64(MobaBTreeKeys.SkillApproachRange, range);
                bb.SetInt64(MobaBTreeKeys.SkillCategory, selectedSkill.Category);
                bb.SetInt64(MobaBTreeKeys.SkillType, (long)selectedSkill.SkillType);
                bb.SetInt64(MobaBTreeKeys.SkillTargetQueryId, selectedSkill.RequiredTargetQueryId);
                bb.SetBool(MobaBTreeKeys.SkillValid, true);
                return NodeState.Success;
            }

            if (maxConfiguredRange > 0f)
                bb.SetFixed64(MobaBTreeKeys.SkillApproachRange, Fixed64.FromSingle(maxConfiguredRange));
            return NodeState.Success;
        }

        private static bool HasTag(SkillMO skill, long requiredTag)
        {
            if (skill?.Tags == null) return false;
            for (var i = 0; i < skill.Tags.Count; i++)
            {
                if (skill.Tags[i] == requiredTag) return true;
            }

            return false;
        }
    }

    /// <summary>依据当前目标解析瞄准点与朝向。</summary>
    [NodeType(MobaBTreeNodeTypes.ResolveTargetAim, "解析目标瞄准", "MOBA", NodeKind.Action)]
    public sealed class MobaResolveTargetAimNode : ActionNodeBase
    {
        private static readonly Fixed64 MinLength = Fixed64.FromSingle(0.0001f);

        public override NodeState OnTick(ExecutionContext context)
        {
            var bb = context.Blackboard;
            if (!bb.GetBool(MobaBTreeKeys.TargetValid))
                return NodeState.Failure;

            var dx = bb.GetFixed64(MobaBTreeKeys.TargetX) - bb.GetFixed64(MobaBTreeKeys.OwnerX);
            var dy = bb.GetFixed64(MobaBTreeKeys.TargetY) - bb.GetFixed64(MobaBTreeKeys.OwnerY);
            var dz = bb.GetFixed64(MobaBTreeKeys.TargetZ) - bb.GetFixed64(MobaBTreeKeys.OwnerZ);
            var length = DeterministicMath.Sqrt(dx * dx + dy * dy + dz * dz);

            bb.SetInt64(MobaBTreeKeys.AimTargetActorId, bb.GetInt64(MobaBTreeKeys.TargetId));
            bb.SetFixed64(MobaBTreeKeys.AimX, bb.GetFixed64(MobaBTreeKeys.TargetX));
            bb.SetFixed64(MobaBTreeKeys.AimY, bb.GetFixed64(MobaBTreeKeys.TargetY));
            bb.SetFixed64(MobaBTreeKeys.AimZ, bb.GetFixed64(MobaBTreeKeys.TargetZ));
            bb.SetFixed64(MobaBTreeKeys.AimDirectionX, length > MinLength ? dx / length : Fixed64.Zero);
            bb.SetFixed64(MobaBTreeKeys.AimDirectionY, length > MinLength ? dy / length : Fixed64.Zero);
            bb.SetFixed64(MobaBTreeKeys.AimDirectionZ, length > MinLength ? dz / length : Fixed64.One);
            bb.SetBool(MobaBTreeKeys.AimValid, true);
            return NodeState.Success;
        }
    }

    /// <summary>发布施法意图（intent.cast.*）。</summary>
    [NodeType(MobaBTreeNodeTypes.CastSelectedSkill, "发布施法意图", "MOBA", NodeKind.Action)]
    public sealed class MobaCastSelectedSkillNode : ActionNodeBase, NodeDescriptorProvider
    {
        public const string PriorityProperty = "priority";
        public const long DefaultPriority = 100;

        private long _priority = DefaultPriority;

        public NodeDescriptor BuildDescriptor(NodeTypeAttribute attribute) => new(
            attribute.NodeTypeId, attribute.DisplayName, attribute.Category, NodeKind.Action, 0, 0,
            () => new MobaCastSelectedSkillNode(),
            new[] { new PropertyField(PriorityProperty, ValueType.Int64,
                PropertyValue.Of(DefaultPriority), "施法意图优先级") });

        public override void OnInit(in NodeInitContext context)
        {
            _priority = context.Properties.GetInt64(PriorityProperty, DefaultPriority);
        }

        public override NodeState OnTick(ExecutionContext context)
        {
            var bb = context.Blackboard;
            if (!bb.GetBool(MobaBTreeKeys.SkillValid) || !bb.GetBool(MobaBTreeKeys.AimValid))
                return NodeState.Failure;

            bb.SetInt64(MobaBTreeKeys.CastRequestPriority, _priority);
            bb.SetInt64(MobaBTreeKeys.CastRequestSkillId, bb.GetInt64(MobaBTreeKeys.SkillId));
            bb.SetInt64(MobaBTreeKeys.CastRequestSkillSlot, bb.GetInt64(MobaBTreeKeys.SkillSlot));
            bb.SetInt64(MobaBTreeKeys.CastRequestTargetActorId, bb.GetInt64(MobaBTreeKeys.AimTargetActorId));
            bb.SetFixed64(MobaBTreeKeys.CastRequestAimX, bb.GetFixed64(MobaBTreeKeys.AimX));
            bb.SetFixed64(MobaBTreeKeys.CastRequestAimY, bb.GetFixed64(MobaBTreeKeys.AimY));
            bb.SetFixed64(MobaBTreeKeys.CastRequestAimZ, bb.GetFixed64(MobaBTreeKeys.AimZ));
            bb.SetFixed64(MobaBTreeKeys.CastRequestDirectionX, bb.GetFixed64(MobaBTreeKeys.AimDirectionX));
            bb.SetFixed64(MobaBTreeKeys.CastRequestDirectionY, bb.GetFixed64(MobaBTreeKeys.AimDirectionY));
            bb.SetFixed64(MobaBTreeKeys.CastRequestDirectionZ, bb.GetFixed64(MobaBTreeKeys.AimDirectionZ));
            bb.SetBool(MobaBTreeKeys.CastRequestValid, true);
            return NodeState.Success;
        }
    }

    /// <summary>发布移动意图（intent.move.*），目标为当前目标位置。</summary>
    [NodeType(MobaBTreeNodeTypes.MoveToEnemy, "发布移动意图", "MOBA", NodeKind.Action)]
    public sealed class MobaMoveToEnemyNode : ActionNodeBase, NodeDescriptorProvider
    {
        public const string PriorityProperty = "priority";
        public const long DefaultPriority = 50;

        private long _priority = DefaultPriority;

        public NodeDescriptor BuildDescriptor(NodeTypeAttribute attribute) => new(
            attribute.NodeTypeId, attribute.DisplayName, attribute.Category, NodeKind.Action, 0, 0,
            () => new MobaMoveToEnemyNode(),
            new[] { new PropertyField(PriorityProperty, ValueType.Int64,
                PropertyValue.Of(DefaultPriority), "移动意图优先级") });

        public override void OnInit(in NodeInitContext context)
        {
            _priority = context.Properties.GetInt64(PriorityProperty, DefaultPriority);
        }

        public override NodeState OnTick(ExecutionContext context)
        {
            var bb = context.Blackboard;
            if (!bb.GetBool(MobaBTreeKeys.TargetValid))
                return NodeState.Failure;

            bb.SetInt64(MobaBTreeKeys.MoveRequestPriority, _priority);
            bb.SetFixed64(MobaBTreeKeys.MoveRequestX, bb.GetFixed64(MobaBTreeKeys.TargetX));
            bb.SetBool(MobaBTreeKeys.MoveRequestIsDirection, false);
            bb.SetBool(MobaBTreeKeys.MoveRequestFollowsOwner, false);
            bb.SetFixed64(MobaBTreeKeys.MoveRequestY, bb.GetFixed64(MobaBTreeKeys.TargetY));
            bb.SetFixed64(MobaBTreeKeys.MoveRequestZ, bb.GetFixed64(MobaBTreeKeys.TargetZ));
            bb.SetFixed64(MobaBTreeKeys.MoveRequestStopRange, bb.GetFixed64(MobaBTreeKeys.SkillApproachRange));
            bb.SetBool(MobaBTreeKeys.MoveRequestValid, true);
            return NodeState.Success;
        }
    }

    /// <summary>
    /// 将直接所有者关系解析为可复用黑板事实。
    /// </summary>
    [NodeType(MobaBTreeNodeTypes.SelectOwner, "选择主人", "MOBA", NodeKind.Action)]
    public sealed class MobaSelectOwnerNode : ActionNodeBase
    {
        public override NodeState OnTick(ExecutionContext context)
        {
            var bb = context.Blackboard;
            MobaBTreeBlackboard.ClearOwnerTarget(bb);
            var runtime = context.Services.Resolve<MobaBTreeRuntimeContext>();
            var behavior = runtime.Behavior;
            var world = runtime.World;
            var registry = runtime.Registry;
            if (behavior == null || world == null || registry == null || behavior.OwnerId.Value <= 0 ||
                behavior.OwnerId.Value > int.MaxValue ||
                !registry.TryGet((int)behavior.OwnerId.Value, out var self) || self == null ||
                !self.hasOwnerLink || self.ownerLink == null || self.ownerLink.OwnerActorId <= 0 ||
                !registry.TryGet(self.ownerLink.OwnerActorId, out var owner) || owner == null ||
                !owner.isEnabled || !owner.hasTransform)
                return NodeState.Success;

            var position = owner.transform.Value.Position;
            bb.SetBool(MobaBTreeKeys.OwnerTargetValid, true);
            bb.SetInt64(MobaBTreeKeys.OwnerTargetId, self.ownerLink.OwnerActorId);
            bb.SetFixed64(MobaBTreeKeys.OwnerTargetX, Fixed64.FromSingle(position.X));
            bb.SetFixed64(MobaBTreeKeys.OwnerTargetY, Fixed64.FromSingle(position.Y));
            bb.SetFixed64(MobaBTreeKeys.OwnerTargetZ, Fixed64.FromSingle(position.Z));
            var summonPosition = world.GetPosition(behavior.OwnerId);
            var delta = new Vec3(position.X - summonPosition.X, 0f, position.Z - summonPosition.Z);
            bb.SetFixed64(MobaBTreeKeys.OwnerTargetDistance, Fixed64.FromSingle(DeterministicMathBridge.Magnitude(in delta)));
            bb.SetBool(MobaBTreeKeys.OwnerTargetMovingAway, MobaOwnerFollowMovement.OutwardDot(owner, in delta) > 0f);
            return NodeState.Success;
        }
    }

    /// <summary>
    /// 发布朝已解析所有者的移动，直到达到配置的停止范围。
    /// </summary>
    [NodeType(MobaBTreeNodeTypes.MoveToOwner, "移动至主人", "MOBA", NodeKind.Action)]
    public sealed class MobaMoveToOwnerNode : ActionNodeBase, NodeDescriptorProvider
    {
        public const string PriorityProperty = "priority";
        public const string StopRangeProperty = "stopRange";
        public const long DefaultPriority = 40;
        public const float DefaultStopRange = 5f;
        private long _priority = DefaultPriority;
        private Fixed64 _stopRange = Fixed64.FromSingle(DefaultStopRange);

        public NodeDescriptor BuildDescriptor(NodeTypeAttribute attribute) => new(
            attribute.NodeTypeId, attribute.DisplayName, attribute.Category, NodeKind.Action, 0, 0,
            () => new MobaMoveToOwnerNode(), new[]
            {
                new PropertyField(PriorityProperty, ValueType.Int64, PropertyValue.Of(DefaultPriority), "移动意图优先级"),
                new PropertyField(StopRangeProperty, ValueType.Fixed64,
                    PropertyValue.Of(Fixed64.FromSingle(DefaultStopRange)), "停止距离")
            });

        public override void OnInit(in NodeInitContext context)
        {
            _priority = context.Properties.GetInt64(PriorityProperty, DefaultPriority);
            _stopRange = context.Properties.GetFixed64(StopRangeProperty, Fixed64.FromSingle(DefaultStopRange));
            if (_stopRange < Fixed64.Zero) _stopRange = Fixed64.Zero;
        }

        public override NodeState OnTick(ExecutionContext context)
        {
            var bb = context.Blackboard;
            if (!bb.GetBool(MobaBTreeKeys.OwnerTargetValid)) return NodeState.Failure;
            bb.SetInt64(MobaBTreeKeys.MoveRequestPriority, _priority);
            bb.SetBool(MobaBTreeKeys.MoveRequestIsDirection, false);
            bb.SetBool(MobaBTreeKeys.MoveRequestFollowsOwner, true);
            bb.SetFixed64(MobaBTreeKeys.MoveRequestX, bb.GetFixed64(MobaBTreeKeys.OwnerTargetX));
            bb.SetFixed64(MobaBTreeKeys.MoveRequestY, bb.GetFixed64(MobaBTreeKeys.OwnerTargetY));
            bb.SetFixed64(MobaBTreeKeys.MoveRequestZ, bb.GetFixed64(MobaBTreeKeys.OwnerTargetZ));
            bb.SetFixed64(MobaBTreeKeys.MoveRequestStopRange, _stopRange);
            bb.SetBool(MobaBTreeKeys.MoveRequestValid, true);
            return NodeState.Success;
        }
    }

    /// <summary>发布保持意图（intent.hold.*）。</summary>
    [NodeType(MobaBTreeNodeTypes.HoldPosition, "发布保持意图", "MOBA", NodeKind.Action)]
    public sealed class MobaHoldPositionNode : ActionNodeBase, NodeDescriptorProvider
    {
        public const string PriorityProperty = "priority";
        public const long DefaultPriority = 0;

        private long _priority = DefaultPriority;

        public NodeDescriptor BuildDescriptor(NodeTypeAttribute attribute) => new(
            attribute.NodeTypeId, attribute.DisplayName, attribute.Category, NodeKind.Action, 0, 0,
            () => new MobaHoldPositionNode(),
            new[] { new PropertyField(PriorityProperty, ValueType.Int64,
                PropertyValue.Of(DefaultPriority), "保持意图优先级") });

        public override void OnInit(in NodeInitContext context)
        {
            _priority = context.Properties.GetInt64(PriorityProperty, DefaultPriority);
        }

        public override NodeState OnTick(ExecutionContext context)
        {
            var bb = context.Blackboard;
            bb.SetInt64(MobaBTreeKeys.HoldRequestPriority, _priority);
            bb.SetBool(MobaBTreeKeys.HoldRequestValid, true);
            return NodeState.Success;
        }
    }

    /// <summary>
    /// 唯一允许发布 out.* 的节点。候选分支可组合或并行运行，无需依赖执行顺序解决冲突。
    /// </summary>
    [NodeType(MobaBTreeNodeTypes.ArbitrateCombatIntent, "仲裁战斗意图", "MOBA", NodeKind.Action)]
    public sealed class MobaArbitrateCombatIntentNode : ActionNodeBase, NodeDescriptorProvider
    {
        private bool _allowMoveWithCast;
        public NodeDescriptor BuildDescriptor(NodeTypeAttribute attribute) => new(
            attribute.NodeTypeId, attribute.DisplayName, attribute.Category, NodeKind.Action, 0, 0,
            () => new MobaArbitrateCombatIntentNode(),
            new[] { new PropertyField("allowMoveWithCast", ValueType.Bool, PropertyValue.Of(false), "允许同时发布移动与施法") });
        public override void OnInit(in NodeInitContext context) =>
            _allowMoveWithCast = context.Properties.GetBool("allowMoveWithCast", false);

        public override NodeState OnTick(ExecutionContext context)
        {
            var bb = context.Blackboard;
            bb.SetInt64(MobaBTreeKeys.OutputKind, (long)MobaBTreeIntentKind.Hold);
            bb.SetBool(MobaBTreeKeys.HasMove, false);
            bb.SetBool(MobaBTreeKeys.HasCast, false);

            var hasCast = bb.GetBool(MobaBTreeKeys.CastRequestValid);
            var hasMove = bb.GetBool(MobaBTreeKeys.MoveRequestValid);
            var hasHold = bb.GetBool(MobaBTreeKeys.HoldRequestValid);
            var castPriority = hasCast ? bb.GetInt64(MobaBTreeKeys.CastRequestPriority) : long.MinValue;
            var movePriority = hasMove ? bb.GetInt64(MobaBTreeKeys.MoveRequestPriority) : long.MinValue;
            var holdPriority = hasHold ? bb.GetInt64(MobaBTreeKeys.HoldRequestPriority) : long.MinValue;

            if (hasCast && castPriority >= movePriority && castPriority >= holdPriority)
            {
                if (_allowMoveWithCast && hasMove && movePriority >= holdPriority) PublishMove(bb);
                PublishCast(bb);
            }
            else if (hasMove && movePriority >= holdPriority)
            {
                PublishMove(bb);
            }

            return NodeState.Success;
        }

        private static void PublishCast(Blackboard bb)
        {
            bb.SetInt64(MobaBTreeKeys.OutputKind, (long)MobaBTreeIntentKind.Cast);
            bb.SetBool(MobaBTreeKeys.HasCast, true);
            bb.SetInt64(MobaBTreeKeys.CastSkillId, bb.GetInt64(MobaBTreeKeys.CastRequestSkillId));
            bb.SetInt64(MobaBTreeKeys.CastSkillSlot, bb.GetInt64(MobaBTreeKeys.CastRequestSkillSlot));
            bb.SetInt64(MobaBTreeKeys.CastTargetActorId, bb.GetInt64(MobaBTreeKeys.CastRequestTargetActorId));
            bb.SetFixed64(MobaBTreeKeys.CastAimX, bb.GetFixed64(MobaBTreeKeys.CastRequestAimX));
            bb.SetFixed64(MobaBTreeKeys.CastAimY, bb.GetFixed64(MobaBTreeKeys.CastRequestAimY));
            bb.SetFixed64(MobaBTreeKeys.CastAimZ, bb.GetFixed64(MobaBTreeKeys.CastRequestAimZ));
            bb.SetFixed64(MobaBTreeKeys.CastDirectionX, bb.GetFixed64(MobaBTreeKeys.CastRequestDirectionX));
            bb.SetFixed64(MobaBTreeKeys.CastDirectionY, bb.GetFixed64(MobaBTreeKeys.CastRequestDirectionY));
            bb.SetFixed64(MobaBTreeKeys.CastDirectionZ, bb.GetFixed64(MobaBTreeKeys.CastRequestDirectionZ));
        }

        private static void PublishMove(Blackboard bb)
        {
            bb.SetInt64(MobaBTreeKeys.OutputKind, (long)MobaBTreeIntentKind.Move);
            bb.SetBool(MobaBTreeKeys.HasMove, true);
            bb.SetBool(MobaBTreeKeys.MoveIsDirection, bb.GetBool(MobaBTreeKeys.MoveRequestIsDirection));
            bb.SetFixed64(MobaBTreeKeys.MoveX, bb.GetFixed64(MobaBTreeKeys.MoveRequestX));
            bb.SetFixed64(MobaBTreeKeys.MoveY, bb.GetFixed64(MobaBTreeKeys.MoveRequestY));
            bb.SetFixed64(MobaBTreeKeys.MoveZ, bb.GetFixed64(MobaBTreeKeys.MoveRequestZ));
            bb.SetFixed64(MobaBTreeKeys.MoveStopRange, bb.GetFixed64(MobaBTreeKeys.MoveRequestStopRange));
            bb.SetBool(MobaBTreeKeys.MoveFollowsOwner, bb.GetBool(MobaBTreeKeys.MoveRequestFollowsOwner));
        }
    }

    // ------------------------------------------------------------------
    // 条件节点
    // ------------------------------------------------------------------

    [NodeType(MobaBTreeNodeTypes.HasEnemy, "有目标", "MOBA", NodeKind.Condition)]
    public sealed class MobaHasEnemyNode : ConditionNodeBase
    {
        protected override bool Validate(ExecutionContext context)
            => context.Blackboard.GetBool(MobaBTreeKeys.TargetValid);
    }

    [NodeType(MobaBTreeNodeTypes.NoEnemy, "没有敌方目标", "MOBA", NodeKind.Condition)]
    public sealed class MobaNoEnemyNode : ConditionNodeBase
    {
        protected override bool Validate(ExecutionContext context)
            => !context.Blackboard.GetBool(MobaBTreeKeys.TargetValid);
    }

    [NodeType(MobaBTreeNodeTypes.HasOwner, "主人有效", "MOBA", NodeKind.Condition)]
    public sealed class MobaHasOwnerNode : ConditionNodeBase
    {
        protected override bool Validate(ExecutionContext context)
            => context.Blackboard.GetBool(MobaBTreeKeys.OwnerTargetValid);
    }

    [NodeType(MobaBTreeNodeTypes.ShouldFollowOwner, "超出跟随距离", "MOBA", NodeKind.Condition)]
    public sealed class MobaShouldFollowOwnerNode : ConditionNodeBase, NodeDescriptorProvider
    {
        public const string StopRangeProperty = "stopRange";
        public const float DefaultStopRange = 5f;
        private Fixed64 _stopRange = Fixed64.FromSingle(DefaultStopRange);

        public NodeDescriptor BuildDescriptor(NodeTypeAttribute attribute) => new(
            attribute.NodeTypeId, attribute.DisplayName, attribute.Category, NodeKind.Condition, 0, 0,
            () => new MobaShouldFollowOwnerNode(), new[]
            {
                new PropertyField(StopRangeProperty, ValueType.Fixed64,
                    PropertyValue.Of(Fixed64.FromSingle(DefaultStopRange)), "跟随停止距离")
            });

        public override void OnInit(in NodeInitContext context)
        {
            _stopRange = context.Properties.GetFixed64(StopRangeProperty, Fixed64.FromSingle(DefaultStopRange));
            if (_stopRange < Fixed64.Zero) _stopRange = Fixed64.Zero;
        }

        protected override bool Validate(ExecutionContext context)
        {
            var bb = context.Blackboard;
            if (!bb.GetBool(MobaBTreeKeys.OwnerTargetValid)) return false;
            var distance = bb.GetFixed64(MobaBTreeKeys.OwnerTargetDistance);
            return distance > _stopRange || (bb.GetBool(MobaBTreeKeys.OwnerTargetMovingAway) &&
                distance >= _stopRange - Fixed64.FromSingle(MobaOwnerFollowMovement.DistanceEpsilon));
        }
    }

    [NodeType(MobaBTreeNodeTypes.HasSelectedSkill, "有技能候选", "MOBA", NodeKind.Condition)]
    public sealed class MobaHasSelectedSkillNode : ConditionNodeBase
    {
        protected override bool Validate(ExecutionContext context)
            => context.Blackboard.GetBool(MobaBTreeKeys.SkillValid);
    }

    [NodeType(MobaBTreeNodeTypes.CanCast, "可施法", "MOBA", NodeKind.Condition)]
    public sealed class MobaCanCastNode : ConditionNodeBase
    {
        protected override bool Validate(ExecutionContext context)
            => context.Blackboard.GetBool(MobaBTreeKeys.OwnerCanCast);
    }

    [NodeType(MobaBTreeNodeTypes.CanMove, "可移动", "MOBA", NodeKind.Condition)]
    public sealed class MobaCanMoveNode : ConditionNodeBase
    {
        protected override bool Validate(ExecutionContext context)
            => context.Blackboard.GetBool(MobaBTreeKeys.OwnerCanMove);
    }

    [NodeType(MobaBTreeNodeTypes.SelectedSkillInRange, "技能射程内", "MOBA", NodeKind.Condition)]
    public sealed class MobaSelectedSkillInRangeNode : ConditionNodeBase
    {
        protected override bool Validate(ExecutionContext context)
        {
            var bb = context.Blackboard;
            if (!bb.GetBool(MobaBTreeKeys.TargetValid) || !bb.GetBool(MobaBTreeKeys.SkillValid))
                return false;

            var range = bb.GetFixed64(MobaBTreeKeys.SkillRange);
            return range > Fixed64.Zero && bb.GetFixed64(MobaBTreeKeys.TargetDistance) <= range;
        }
    }

    [NodeType(MobaBTreeNodeTypes.ShouldApproachEnemy, "需要接近", "MOBA", NodeKind.Condition)]
    public sealed class MobaShouldApproachEnemyNode : ConditionNodeBase
    {
        private static readonly Fixed64 DefaultApproachRange = Fixed64.FromSingle(0.5f);

        protected override bool Validate(ExecutionContext context)
        {
            var bb = context.Blackboard;
            if (!bb.GetBool(MobaBTreeKeys.TargetValid)) return false;
            var range = bb.GetFixed64(MobaBTreeKeys.SkillApproachRange);
            if (range <= Fixed64.Zero) range = DefaultApproachRange;
            return bb.GetFixed64(MobaBTreeKeys.TargetDistance) > range;
        }
    }
}
