namespace AbilityKit.Game.Editor
{
    internal sealed class BattleDebugRefreshRegistryCommand : IBattleDebugToolbarCommand
    {
        public string Label => "重载界面";
        public int Order => 100;

        public bool IsVisible(in BattleDebugContext ctx) => true;

        public bool IsEnabled(in BattleDebugContext ctx) => ctx.RefreshPanels != null;

        public void Execute(in BattleDebugContext ctx)
        {
            ctx.RefreshPanels?.Invoke();
            BattleDebugToolbarCommandRegistry.Refresh();
            ctx.RequestRepaint?.Invoke();
        }
    }
}
