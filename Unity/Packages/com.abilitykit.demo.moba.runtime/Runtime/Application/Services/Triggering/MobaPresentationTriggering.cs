using AbilityKit.Demo.Moba.Triggering;

namespace AbilityKit.Demo.Moba.Services.Triggering
{
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerEvent(MobaPresentationTriggering.Prefixes.Presentation, typeof(PresentationEventArgs), isPrefix: true)]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(MobaPresentationTriggering.Events.Play, nameof(MobaPresentationTriggering.Events.Play))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(MobaPresentationTriggering.Events.Stop, nameof(MobaPresentationTriggering.Events.Stop))]
    public static partial class MobaPresentationTriggering
    {
        public static class Prefixes
        {
            public const string Presentation = "presentation.";
        }

        public static class Events
        {
            public const string Play = Prefixes.Presentation + "play";
            public const string Stop = Prefixes.Presentation + "stop";
        }

    }
}
