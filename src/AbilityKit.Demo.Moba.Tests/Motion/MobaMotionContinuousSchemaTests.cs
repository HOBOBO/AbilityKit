using System.Collections.Generic;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Triggering.Runtime.Plan;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Motion;

public sealed class MobaMotionContinuousSchemaTests
{
    [Theory]
    [InlineData("continuous_process_id", "continuous_tag_template_id", "trigger_ids", "interval_ms", "interval_trigger_ids")]
    [InlineData("continuousid", "tag_template_id", "ownertriggerids", "interval", "interval_effect_ids")]
    public void Motion_actions_preserve_shared_fields_and_ordered_positive_ids(
        string processKey, string tagKey, string triggerKey, string intervalKey, string intervalTriggerKey)
    {
        var args = new Dictionary<string, ActionArgValue>();
        Add(processKey, 101);
        Add(tagKey, 102);
        Add($"{triggerKey}_3", 301);
        Add($"{triggerKey}_1", 0);
        Add($"{triggerKey}_2", 302);
        Add($"{triggerKey}_4", 301);
        Add(intervalKey, 250);
        Add($"{intervalTriggerKey}_2", 401);
        Add($"{intervalTriggerKey}_1", -2);
        Add($"{intervalTriggerKey}_3", 402);
        Add("landing_trigger_ids_1", 501);

        foreach (var settings in ParseContinuousSettings(args))
        {
            Assert.Equal(101, settings.ContinuousProcessId);
            Assert.Equal(102, settings.ContinuousTagTemplateId);
            Assert.Equal(250, settings.IntervalMs);
            Assert.Equal(new[] { 301, 302, 301 }, settings.TriggerIds);
            Assert.Equal(new[] { 401, 402 }, settings.IntervalTriggerIds);
        }

        Assert.Equal(new[] { 501 }, JumpSchema.Instance.ParseArgs(args, default).LandingTriggerIds);

        void Add(string key, int value) => args.Add(key, ActionArgValue.OfConst(value, key));
    }

    [Fact]
    public void Motion_actions_preserve_empty_continuous_settings()
    {
        foreach (var settings in ParseContinuousSettings(new Dictionary<string, ActionArgValue>()))
        {
            Assert.Equal(0, settings.ContinuousProcessId);
            Assert.Equal(0, settings.ContinuousTagTemplateId);
            Assert.Equal(0, settings.IntervalMs);
            Assert.Empty(settings.TriggerIds);
            Assert.Empty(settings.IntervalTriggerIds);
        }
    }

    [Fact]
    public void Jump_keeps_scalar_defaults_and_direct_list_construction()
    {
        var args = new Dictionary<string, ActionArgValue>
        {
            ["height"] = ActionArgValue.OfString("not a number", "height")
        };
        var schema = JumpSchema.Instance;
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        var parsed = schema.ParseArgs(args, default);
        Assert.Equal((0f, 0f, 10, true, 0), (parsed.Height, parsed.DurationMs, parsed.Priority, parsed.ApplyToCaster, parsed.MotionGroupId));
        Assert.Empty(parsed.LandingTriggerIds);

        IReadOnlyList<int> triggers = new List<int> { 701, 0, 701 };
        Assert.Same(triggers, new JumpArgs(0f, 0f, landingTriggerIds: triggers).LandingTriggerIds);
    }

    [Fact]
    public void Jump_reads_scalar_aliases_and_ordered_positive_landing_ids()
    {
        var args = new Dictionary<string, ActionArgValue>();
        Add("JUMP_HEIGHT", 2.25d);
        Add("duration", 175.5d);
        Add("priority", 12.5d);
        Add("applytocaster", 0.25d);
        Add("group_id", 41);
        Add("landing_trigger_id", 701);
        Add("on_landing_trigger_ids_3", 703);
        Add("on_landing_trigger_ids_1", 0);
        Add("on_landing_trigger_ids_2", 702);
        Add("landingtriggerids_4", 701);

        var parsed = JumpSchema.Instance.ParseArgs(args, default);
        Assert.Equal((2.25f, 175.5f, 12, false, 41), (parsed.Height, parsed.DurationMs, parsed.Priority, parsed.ApplyToCaster, parsed.MotionGroupId));
        Assert.Equal(new[] { 701, 703, 702, 701 }, parsed.LandingTriggerIds);

        void Add(string key, double value) => args.Add(key, ActionArgValue.OfConst(value, key));
    }

    [Fact]
    public void Dash_preserves_scalar_defaults_and_aliases()
    {
        var schema = DashSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>();
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        var defaults = schema.ParseArgs(args, default);
        Assert.Equal((0f, 0f, 0, 10, true, 0, 0),
            (defaults.Speed, defaults.DurationMs, defaults.DirectionMode, defaults.Priority, defaults.ApplyToCaster, defaults.HitTriggerPlanId, defaults.MotionGroupId));
        Assert.Equal((false, false, 0, false),
            (defaults.MoveToAimPosition, defaults.PassThroughWalls, defaults.CollisionSelection, defaults.StopOnCollision));

        Add("speed", 2.25d);
        Add("duration", 175.5d);
        Add("DIR_MODE", 1);
        Add("priority", 12.5d);
        Add("applytocaster", 0.25d);
        Add("hitTriggerId", 701);
        Add("group_id", 41);
        Add("to_aim_position", 0.5d);
        Add("pass_walls", 1);
        Add("collision_selection", 1);
        Add("stop_on_collision", 1);
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        var parsed = schema.ParseArgs(args, default);
        Assert.Equal((2.25f, 175.5f, 1, 12, false, 701, 41),
            (parsed.Speed, parsed.DurationMs, parsed.DirectionMode, parsed.Priority, parsed.ApplyToCaster, parsed.HitTriggerPlanId, parsed.MotionGroupId));
        Assert.Equal((true, true, 1, true),
            (parsed.MoveToAimPosition, parsed.PassThroughWalls, parsed.CollisionSelection, parsed.StopOnCollision));

        void Add(string key, double value) => args.Add(key, ActionArgValue.OfConst(value, key));
    }

    [Fact]
    public void Dash_keeps_constant_collision_selection_validation_and_diagnostic()
    {
        const string field = "collision_selection";
        var schema = DashSchema.Instance;
        foreach (var value in new[] { 0d, 1d })
            Assert.True(schema.TryValidateArgs(new[] { KeyValuePair.Create(field, ActionArgValue.OfConst(value, field)) }, out var error), error);

        foreach (var value in new[]
        {
            ActionArgValue.OfConst(-1, field), ActionArgValue.OfConst(2, field), ActionArgValue.OfConst(0.5d, field),
            ActionArgValue.OfBool(true, field), ActionArgValue.Of(NumericValueRef.Blackboard(1, 2), field)
        })
        {
            Assert.False(schema.TryValidateArgs(new[] { KeyValuePair.Create(field, value) }, out var error));
            Assert.Equal("collision_selection must be 0 (default) or 1 (living enemies)", error);
        }
    }

    [Theory]
    [InlineData("origin_source", 1.5d, "origin_source must be CasterPosition (0), FrozenAimPosition (1), or ContextPoint (2).")]
    [InlineData("distance_scale_reference", double.PositiveInfinity, "Distance scaling arguments must be finite nonnegative floats.")]
    [InlineData("distance_scale_far", (double)float.MaxValue * 2, "Distance scaling arguments must be finite nonnegative floats.")]
    [InlineData("distance_scale_near", -1d, "Distance scaling arguments must be finite nonnegative floats.")]
    [InlineData("distance_scale_near", 2d, "Distance scaling endpoints require a positive reference distance.")]
    public void Pull_preserves_constant_validation_diagnostics(string field, double value, string expected)
    {
        var args = new[] { KeyValuePair.Create(field, ActionArgValue.OfConst(value, field)) };
        Assert.False(PullSchema.Instance.TryValidateArgs(args, out var error));
        Assert.Equal(expected, error);
    }

    [Fact]
    public void Pull_does_not_compare_runtime_references_as_distance_defaults()
    {
        const string reference = "distance_scale_reference";
        const string near = "distance_scale_near";
        const string origin = "origin_source";
        var args = new[]
        {
            KeyValuePair.Create(reference, ActionArgValue.Of(NumericValueRef.Blackboard(1, 2), reference)),
            KeyValuePair.Create(near, ActionArgValue.OfConst(2, near)),
            KeyValuePair.Create(origin, ActionArgValue.Of(NumericValueRef.Blackboard(1, 3), origin))
        };
        Assert.True(PullSchema.Instance.TryValidateArgs(args, out var error), error);
        args[0] = KeyValuePair.Create(reference, ActionArgValue.OfConst(0, reference));
        Assert.False(PullSchema.Instance.TryValidateArgs(args, out error));
        Assert.Equal("Distance scaling endpoints require a positive reference distance.", error);
        args[1] = KeyValuePair.Create(near, ActionArgValue.Of(NumericValueRef.Blackboard(1, 4), near));
        Assert.True(PullSchema.Instance.TryValidateArgs(args, out error), error);
    }

    private static MobaMotionContinuousSettings[] ParseContinuousSettings(Dictionary<string, ActionArgValue> args) =>
        new[]
        {
            DashSchema.Instance.ParseArgs(args, default).Continuous,
            JumpSchema.Instance.ParseArgs(args, default).Continuous,
            PullSchema.Instance.ParseArgs(args, default).Continuous,
        };
}
