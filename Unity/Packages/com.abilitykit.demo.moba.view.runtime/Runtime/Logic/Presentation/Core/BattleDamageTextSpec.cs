namespace AbilityKit.Game.Flow
{
    public readonly struct BattleDamageTextSpec
    {
        public BattleDamageTextSpec(string text, bool isHeal)
        {
            Text = text;
            IsHeal = isHeal;
        }

        public string Text { get; }
        public bool IsHeal { get; }
    }
}
