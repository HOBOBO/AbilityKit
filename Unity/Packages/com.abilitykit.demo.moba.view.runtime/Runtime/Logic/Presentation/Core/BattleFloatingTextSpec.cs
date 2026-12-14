namespace AbilityKit.Game.Flow.Presentation
{
    public readonly struct BattleFloatingTextSpec
    {
        public BattleFloatingTextSpec(string text, MobaColor32 color)
        {
            Text = text;
            Color = color;
        }

        public string Text { get; }
        public MobaColor32 Color { get; }
    }
}
