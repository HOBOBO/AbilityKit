#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 搜索项目提供的配置名称和 ID；选择结果只交回草稿字段。
    /// </summary>
    internal sealed class SpatialConfigDropdown : AdvancedDropdown
    {
        private readonly string _title;
        private readonly IReadOnlyList<(int Id, string Name)> _choices;
        private readonly Action<int> _select;

        internal SpatialConfigDropdown(string title, IReadOnlyList<(int Id, string Name)> choices, Action<int> select)
            : base(new AdvancedDropdownState())
        {
            (_title, _choices, _select) = (title, choices, select);
            minimumSize = new Vector2(300, 260);
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(_title);
            for (var index = 0; index < _choices.Count; index++)
            {
                var choice = _choices[index];
                root.AddChild(new AdvancedDropdownItem($"{choice.Name}  #{choice.Id}") { id = index + 1 });
            }
            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item.id > 0 && item.id <= _choices.Count) _select(_choices[item.id - 1].Id);
        }
    }
}
#endif
