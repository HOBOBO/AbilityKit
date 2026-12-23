using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Triggering.Runtime.Plan;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Triggering;

public sealed class PlayPresentationSchemaTests
{
    [Theory]
    [InlineData("template_id", "target_mode", "duration_ms")]
    [InlineData("templateid", "targetmode", "durationms")]
    [InlineData("ID", "target", "duration_ms")]
    public void Supported_aliases_parse_and_validate(string templateKey, string targetKey, string durationKey)
    {
        var namedArgs = new Dictionary<string, ActionArgValue>
        {
            [templateKey] = ActionArgValue.OfConst(123, templateKey),
            [targetKey] = ActionArgValue.OfConst(7, targetKey),
            [durationKey] = ActionArgValue.OfConst(400, durationKey),
            ["stop"] = ActionArgValue.OfConst(-1, "stop"),
            ["x"] = ActionArgValue.OfConst(12, "x"),
            ["y"] = ActionArgValue.OfConst(23, "y"),
            ["z"] = ActionArgValue.OfConst(34, "z"),
            ["scale"] = ActionArgValue.OfConst(1.5, "scale"),
            ["radius"] = ActionArgValue.OfConst(4.5, "radius"),
            ["request_key"] = ActionArgValue.OfString("must not come from config", "request_key")
        };

        var schema = PlayPresentationSchema.Instance;
        Assert.True(schema.TryValidateArgs(namedArgs.ToArray(), out var error), error);
        var parsed = schema.ParseArgs(namedArgs, default);

        Assert.Equal(123, parsed.TemplateId);
        Assert.Equal(7, parsed.TargetMode);
        Assert.Equal(400, parsed.DurationMs);
        Assert.True(parsed.Stop);
        Assert.Equal(12f, parsed.X);
        Assert.Equal(23f, parsed.Y);
        Assert.Equal(34f, parsed.Z);
        Assert.Equal(1.5f, parsed.Scale);
        Assert.Equal(4.5f, parsed.Radius);
        Assert.Null(parsed.RequestKey);
    }

    [Fact]
    public void Direct_call_keeps_single_parameter_constructor_and_defaults()
    {
        Assert.NotNull(typeof(PlayPresentationArgs).GetConstructor(new[] { typeof(int) }));
        var actual = new PlayPresentationArgs(123);
        var expected = PlayPresentationSchema.Instance.ParseArgs(new Dictionary<string, ActionArgValue>
        {
            ["template_id"] = ActionArgValue.OfConst(123, "template_id")
        }, default);

        Assert.Equal(expected, actual);
        Assert.Equal(1f, actual.Scale);
        Assert.Null(actual.RequestKey);
        var explicitKey = new PlayPresentationArgs(123) { RequestKey = "direct" };
        Assert.Equal("direct", explicitKey.RequestKey);
    }

    [Theory]
    [InlineData("id", "template_id")]
    [InlineData("template_id", "id")]
    public void First_matching_entry_wins_when_aliases_conflict(string first, string second)
    {
        var namedArgs = new Dictionary<string, ActionArgValue>
        {
            [first] = ActionArgValue.OfConst(123, first),
            [second] = ActionArgValue.OfConst(456, second)
        };

        Assert.Equal(123, PlayPresentationSchema.Instance.ParseArgs(namedArgs, default).TemplateId);
    }

    [Fact]
    public void Non_numeric_first_match_does_not_fall_through_to_a_later_alias()
    {
        var namedArgs = new Dictionary<string, ActionArgValue>
        {
            ["id"] = ActionArgValue.OfString("invalid", "id"),
            ["template_id"] = ActionArgValue.OfConst(456, "template_id")
        };

        Assert.Equal(0, PlayPresentationSchema.Instance.ParseArgs(namedArgs, default).TemplateId);
    }

    [Fact]
    public void Template_validation_checks_alias_presence_not_numeric_value()
    {
        var namedArgs = new Dictionary<string, ActionArgValue>
        {
            ["id"] = ActionArgValue.OfString("invalid", "id")
        };

        var schema = PlayPresentationSchema.Instance;
        Assert.True(schema.TryValidateArgs(namedArgs.ToArray(), out var error));
        Assert.Null(error);
        Assert.Equal(0, schema.ParseArgs(namedArgs, default).TemplateId);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(-0.25, true)]
    [InlineData(0.25, true)]
    public void Stop_uses_nonzero_instead_of_boolean_threshold(double value, bool expected)
    {
        var namedArgs = new Dictionary<string, ActionArgValue>
        {
            ["stop"] = ActionArgValue.OfConst(value, "stop")
        };

        Assert.Equal(expected, PlayPresentationSchema.Instance.ParseArgs(namedArgs, default).Stop);
    }

    [Fact]
    public void Omitted_arguments_keep_defaults_and_validation_still_requires_a_template()
    {
        var namedArgs = new Dictionary<string, ActionArgValue>();
        var schema = PlayPresentationSchema.Instance;
        var parsed = schema.ParseArgs(namedArgs, default);

        Assert.Equal(0, parsed.TemplateId);
        Assert.Equal(0, parsed.TargetMode);
        Assert.Equal(0, parsed.DurationMs);
        Assert.False(parsed.Stop);
        Assert.Equal(0f, parsed.X);
        Assert.Equal(0f, parsed.Y);
        Assert.Equal(0f, parsed.Z);
        Assert.Equal(1f, parsed.Scale);
        Assert.Equal(0f, parsed.Radius);
        Assert.Null(parsed.RequestKey);
        Assert.False(schema.TryValidateArgs(namedArgs.ToArray(), out var error));
        Assert.Equal("play_presentation is missing required parameter 'templateId'", error);
    }
}
