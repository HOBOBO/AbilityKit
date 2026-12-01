using System;
using System.Collections.Generic;
using AbilityKit.Game.Battle.View;
using AbilityKit.Game.Battle.View.Lib.Skill;
using UnityEngine;
using UnityEngine.UI;

namespace AbilityKit.Game.Flow
{
    internal sealed class BattleHudInputUiFactory
    {
        private const int DefaultSkillButtonCount = 3;

        private readonly BattleHudInputControlFactory _controls;

        public BattleHudInputUiFactory()
            : this(new BattleHudInputControlFactory())
        {
        }

        public BattleHudInputUiFactory(BattleHudInputControlFactory controls)
        {
            _controls = controls ?? new BattleHudInputControlFactory();
        }

        public BattleHudInputUi Create(RectTransform root, Canvas canvas, Transform cameraTransform, Action infoClicked)
        {
            return Create(root, canvas, cameraTransform, infoClicked, DefaultSkillButtonCount);
        }

        public BattleHudInputUi Create(RectTransform root, Canvas canvas, Transform cameraTransform, Action infoClicked, int skillButtonCount)
        {
            if (skillButtonCount <= 0) skillButtonCount = DefaultSkillButtonCount;
            var slots = new int[skillButtonCount];
            for (var index = 0; index < slots.Length; index++) slots[index] = index + 1;
            return Create(root, canvas, cameraTransform, infoClicked, slots);
        }

        public BattleHudInputUi Create(RectTransform root, Canvas canvas, Transform cameraTransform, Action infoClicked, IReadOnlyList<int> slots)
        {
            var inputUiRoot = new GameObject("BattleHudInput", typeof(RectTransform));
            inputUiRoot.transform.SetParent(root, worldPositionStays: false);
            inputUiRoot.SetActive(false);

            BattleHudRectTransformLayout.StretchToParent(inputUiRoot.GetComponent<RectTransform>());

            var inputView = inputUiRoot.AddComponent<BattleHudInputView>();
            var moveJoystick = _controls.CreateMoveJoystick(inputUiRoot.transform, canvas);
            var moveMapper = new BattleHudMoveInputMapper();
            var skillAimMapper = new BattleHudSkillAimInputMapper();

            var skillViews = new List<SkillButtonView>(slots.Count);
            for (var index = 0; index < slots.Count; index++)
            {
                var slot = slots[index];
                var layout = BattleHudInputLayout.GetSkill(index + 1);
                var view = _controls.CreateSkillButton(inputUiRoot.transform, root, canvas, slot, "Skill" + slot, layout.AnchoredPos);
                view.InputSlot = slot;
                skillViews.Add(view);
            }
            var infoButton = _controls.CreateInfoButton(
                inputUiRoot.transform,
                BattleHudInputLayout.InfoButtonPosition,
                infoClicked);
            var skillBuffStatusBar = BattleHudSkillBuffStatusBar.Create(inputUiRoot.transform);

            inputUiRoot.SetActive(true);

            inputView.Initialize(moveJoystick, skillViews);
            moveMapper.Initialize(inputView, cameraTransform);
            skillAimMapper.Initialize(inputView, cameraTransform);

            return new BattleHudInputUi(
                inputUiRoot,
                inputView,
                moveJoystick,
                moveMapper,
                skillAimMapper,
                skillViews,
                infoButton,
                skillBuffStatusBar);
        }

    }
}
