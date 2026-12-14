using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Presentation;
using UnityEngine;
using PureDamageFloatingTextFormatter = AbilityKit.Game.Flow.Presentation.BattleDamageFloatingTextFormatter;

namespace AbilityKit.Game.Flow.Battle.ViewEvents
{
    internal sealed class BattleDamageFloatingTextFormatter
    {
        private readonly PureDamageFloatingTextFormatter _formatter;

        public BattleDamageFloatingTextFormatter(BattleDamageTextFormatter formatter = null)
        {
            _formatter = new PureDamageFloatingTextFormatter(formatter);
        }

        public bool TryFormat(float value, bool isHeal, out BattleFloatingTextSpec spec)
        {
            spec = default;
            if (!_formatter.TryFormat(value, isHeal, out var formatted)) return false;

            spec = new BattleFloatingTextSpec(formatted.Text, ToUnityColor(formatted.Color));
            return true;
        }

        private static Color ToUnityColor(MobaColor32 color)
        {
            return new Color32(color.R, color.G, color.B, color.A);
        }
    }
}
