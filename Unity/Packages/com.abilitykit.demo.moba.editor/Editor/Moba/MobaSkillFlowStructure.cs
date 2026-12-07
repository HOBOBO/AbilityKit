using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 用 Unity 序列化路径定位作者阶段，结构操作不改变组合节点的执行语义。
    /// </summary>
    internal sealed class MobaSkillFlowStructure
    {
        internal readonly SkillPhaseDef Phase;
        internal readonly string Path;
        internal readonly List<MobaSkillFlowStructure> Children = new List<MobaSkillFlowStructure>();
        private readonly List<SkillPhaseDef> _siblings;
        private readonly SkillRepeatPhaseDef _repeat;
        private readonly int _index;

        private MobaSkillFlowStructure(SkillPhaseDef phase, string path, List<SkillPhaseDef> siblings, int index,
            SkillRepeatPhaseDef repeat)
        {
            Phase = phase;
            Path = path;
            _siblings = siblings;
            _index = index;
            _repeat = repeat;
        }

        internal static List<MobaSkillFlowStructure> Read(SkillFlowDef flow, int flowIndex) =>
            ReadList(flow?.Phases, $"dataList.Array.data[{flowIndex}].Phases", new HashSet<SkillPhaseDef>());

        private static List<MobaSkillFlowStructure> ReadList(List<SkillPhaseDef> list, string path, HashSet<SkillPhaseDef> visited)
        {
            var stages = new List<MobaSkillFlowStructure>();
            if (list == null) return stages;
            for (var index = 0; index < list.Count; index++)
            {
                var stage = ReadStage(list[index], $"{path}.Array.data[{index}]", list, index, null, visited);
                if (stage != null) stages.Add(stage);
            }
            return stages;
        }

        private static MobaSkillFlowStructure ReadStage(SkillPhaseDef phase, string path, List<SkillPhaseDef> siblings,
            int index, SkillRepeatPhaseDef parent, HashSet<SkillPhaseDef> visited)
        {
            if (phase == null || !visited.Add(phase)) return null;
            var stage = new MobaSkillFlowStructure(phase, path, siblings, index, parent);
            if (phase is SkillCompositePhaseDef composite)
                stage.Children.AddRange(ReadList(composite.Children, path + ".Children", visited));
            else if (phase is SkillRepeatPhaseDef repeat)
            {
                var child = ReadStage(repeat.Phase, path + ".Phase", null, 0, repeat, visited);
                if (child != null) stage.Children.Add(child);
            }
            return stage;
        }

        internal IEnumerable<MobaSkillFlowStructure> Flatten() => new[] { this }.Concat(Children.SelectMany(child => child.Flatten()));

        internal bool CanAddChild => Phase is SkillCompositePhaseDef || Phase is SkillRepeatPhaseDef repeat && repeat.Phase == null;

        internal bool CanMove(int offset) => _siblings != null && offset != 0 && _index < _siblings.Count &&
            ReferenceEquals(_siblings[_index], Phase) && _index + offset >= 0 && _index + offset < _siblings.Count;

        internal bool Move(SkillFlowSO asset, int offset)
        {
            if (!CanMove(offset)) return false;
            return Edit(asset, "移动技能阶段", () =>
            {
                _siblings.RemoveAt(_index);
                _siblings.Insert(_index + offset, Phase);
            });
        }

        internal bool Remove(SkillFlowSO asset)
        {
            if (_siblings != null && _index < _siblings.Count && ReferenceEquals(_siblings[_index], Phase))
                return Edit(asset, "删除技能阶段", () => _siblings.RemoveAt(_index));
            return _repeat != null && ReferenceEquals(_repeat.Phase, Phase) &&
                Edit(asset, "删除循环子阶段", () => _repeat.Phase = null);
        }

        internal static bool Add(SkillFlowSO asset, SkillFlowDef flow, MobaSkillFlowStructure parent, SkillPhaseDef phase)
        {
            if (flow == null || phase == null || parent != null && !parent.CanAddChild) return false;
            return Edit(asset, "添加技能阶段", () =>
            {
                phase.PhaseId = $"flow_{flow.Id}_{phase.PhaseType.ToString().ToLowerInvariant()}_{Guid.NewGuid():N}";
                if (parent == null) (flow.Phases ??= new List<SkillPhaseDef>()).Add(phase);
                else if (parent.Phase is SkillCompositePhaseDef composite)
                    (composite.Children ??= new List<SkillPhaseDef>()).Add(phase);
                else if (parent.Phase is SkillRepeatPhaseDef repeat) repeat.Phase = phase;
            });
        }

        private static bool Edit(SkillFlowSO asset, string label, Action change)
        {
            if (asset == null || EditorApplication.isPlayingOrWillChangePlaymode) return false;
            Undo.RegisterCompleteObjectUndo(asset, label);
            change();
            EditorUtility.SetDirty(asset);
            return true;
        }
    }
}
