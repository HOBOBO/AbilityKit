using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Demo.Moba.Systems;


namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public sealed class PlayPresentationSchema : MobaPlanActionSchemaBase<PlayPresentationArgs>
    {
        private static readonly string[] TemplateIdAliases = { "template_id", "templateid", "id" };
        private static readonly string[] TargetModeAliases = { "target_mode", "targetmode", "target" };
        private static readonly string[] DurationMsAliases = { "duration_ms", "durationms" };
        private static readonly string[] StopAliases = { "stop" };
        private static readonly string[] XAliases = { "x" };
        private static readonly string[] YAliases = { "y" };
        private static readonly string[] ZAliases = { "z" };
        private static readonly string[] ScaleAliases = { "scale" };
        private static readonly string[] RadiusAliases = { "radius" };

        public static readonly PlayPresentationSchema Instance = new PlayPresentationSchema();

        protected override string ActionName => TriggeringConstants.Actions.PlayPresentation;

        public override PlayPresentationArgs ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            return new PlayPresentationArgs(ReadInt(namedArgs, ctx, 0, TemplateIdAliases))
            {
                TargetMode = ReadInt(namedArgs, ctx, 0, TargetModeAliases),
                RequestKey = null,
                DurationMs = ReadInt(namedArgs, ctx, 0, DurationMsAliases),
                Stop = ReadBoolNonZero(namedArgs, ctx, false, StopAliases),
                X = ReadFloat(namedArgs, ctx, 0f, XAliases),
                Y = ReadFloat(namedArgs, ctx, 0f, YAliases),
                Z = ReadFloat(namedArgs, ctx, 0f, ZAliases),
                Scale = ReadFloat(namedArgs, ctx, 1f, ScaleAliases),
                Radius = ReadFloat(namedArgs, ctx, 0f, RadiusAliases)
            };
        }

        public override bool TryValidateArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            return RequireAny(args, "templateId", out error, TemplateIdAliases);
        }
    }
}
