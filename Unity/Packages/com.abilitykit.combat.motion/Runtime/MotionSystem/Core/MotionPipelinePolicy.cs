using System;
using System.Collections.Generic;

namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 保存管线的跨组抑制映射；由组内胜出的覆盖型来源触发，叠加来源不会触发映射。
    /// </summary>
    public sealed class MotionPipelinePolicy
    {
        private Dictionary<int, int[]> _suppressedByGroup;

        /// <summary>
        /// 创建不含任何抑制规则的策略。
        /// </summary>
        public MotionPipelinePolicy()
        {
            _suppressedByGroup = new Dictionary<int, int[]>(8);
        }

        /// <summary>
        /// 创建默认抑制规则：技能与路径跟随抑制基础移动，控制抑制基础移动、技能与路径跟随。
        /// </summary>
        public static MotionPipelinePolicy CreateDefault()
        {
            var p = new MotionPipelinePolicy();
            p.SetSuppressedGroups(MotionGroups.Ability, MotionGroups.Locomotion);
            p.SetSuppressedGroups(MotionGroups.Path, MotionGroups.Locomotion);
            p.SetSuppressedGroups(MotionGroups.Control, MotionGroups.Locomotion, MotionGroups.Ability, MotionGroups.Path);
            return p;
        }

        /// <summary>
        /// 设置指定组的完整目标列表；保留顺序和重复项，并复制输入数组。
        /// 传入空引用或空数组时删除该组的规则。
        /// </summary>
        public void SetSuppressedGroups(int suppressorGroupId, params int[] suppressedGroupIds)
        {
            if (suppressedGroupIds == null || suppressedGroupIds.Length == 0)
            {
                _suppressedByGroup.Remove(suppressorGroupId);
                return;
            }

            var copy = new int[suppressedGroupIds.Length];
            Array.Copy(suppressedGroupIds, copy, suppressedGroupIds.Length);
            _suppressedByGroup[suppressorGroupId] = copy;
        }

        /// <summary>
        /// 查询指定组的抑制目标列表；未找到时输出空引用。
        /// 返回的是策略内部数组，不是副本；仅用于读取，改规则应调用设置方法。
        /// </summary>
        public bool TryGetSuppressedGroups(int suppressorGroupId, out int[] suppressedGroupIds)
        {
            return _suppressedByGroup.TryGetValue(suppressorGroupId, out suppressedGroupIds);
        }

        /// <summary>
        /// 捕获完整策略值，并为规则和每条规则的组数组创建独立副本。
        /// </summary>
        public MotionPipelinePolicyState CaptureState()
        {
            var rules = new MotionGroupSuppressionState[_suppressedByGroup.Count];
            var index = 0;
            foreach (var pair in _suppressedByGroup)
            {
                var groups = new int[pair.Value.Length];
                Array.Copy(pair.Value, groups, groups.Length);
                rules[index++] = new MotionGroupSuppressionState
                {
                    SuppressorGroupId = pair.Key,
                    SuppressedGroupIds = groups,
                };
            }

            Array.Sort(rules, CompareRules);
            return new MotionPipelinePolicyState { Rules = rules };
        }

        /// <summary>
        /// 只读检查完整策略状态，不访问或修改运行中的策略。
        /// </summary>
        public static void ValidateState(in MotionPipelinePolicyState state)
        {
            if (state.Rules == null)
                throw new ArgumentException("Rules must not be null.", nameof(state));

            var previousKey = 0;
            for (var i = 0; i < state.Rules.Length; i++)
            {
                var rule = state.Rules[i];
                if (rule.SuppressedGroupIds == null)
                    throw new ArgumentException($"Rules[{i}].SuppressedGroupIds must not be null.", nameof(state));
                if (rule.SuppressedGroupIds.Length == 0)
                    throw new ArgumentException($"Rules[{i}].SuppressedGroupIds must not be empty.", nameof(state));
                if (i > 0 && rule.SuppressorGroupId <= previousKey)
                    throw new ArgumentException($"Rules[{i}].SuppressorGroupId must be unique and strictly ascending.", nameof(state));
                previousKey = rule.SuppressorGroupId;
            }
        }

        /// <summary>
        /// 完整替换策略映射；验证或准备失败时保留当前映射不变。
        /// </summary>
        public void RestoreState(in MotionPipelinePolicyState state)
        {
            ValidateState(in state);

            var restored = new Dictionary<int, int[]>(state.Rules.Length);
            for (var i = 0; i < state.Rules.Length; i++)
            {
                var rule = state.Rules[i];
                var groups = new int[rule.SuppressedGroupIds.Length];
                Array.Copy(rule.SuppressedGroupIds, groups, groups.Length);
                restored.Add(rule.SuppressorGroupId, groups);
            }

            _suppressedByGroup = restored;
        }

        private static int CompareRules(MotionGroupSuppressionState left, MotionGroupSuppressionState right)
        {
            return left.SuppressorGroupId.CompareTo(right.SuppressorGroupId);
        }
    }
}
