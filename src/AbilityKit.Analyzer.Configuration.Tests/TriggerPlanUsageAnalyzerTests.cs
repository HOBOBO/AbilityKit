using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace AbilityKit.Analyzer.Configuration.Tests;

public sealed class TriggerPlanUsageAnalyzerTests
{
    private const string Contracts = """
        namespace AbilityKit.Triggering.Runtime
        {
            using Plan;
            public readonly struct ExecCtx<T>
            {
                public readonly T Context;
                public readonly object EventBus, Functions, Actions, Blackboards, Payloads, StronglyTypedPayloads, IdNames,
                    NumericDomains, NumericFunctions, Policy, Control, FlatActionScheduler, Collections, RandomSource, ExecutionScheduler;
                public ExecCtx(T context, object eventBus, object functions, object actions, object blackboards, object payloads,
                    object idNames, object numericDomains, object numericFunctions, object policy, object control,
                    object flatActionScheduler = null, object collections = null, object randomSource = null, object executionScheduler = null)
                    : this(context, eventBus, functions, actions, blackboards, payloads, null, idNames, numericDomains, numericFunctions,
                        policy, control, flatActionScheduler, collections, randomSource, executionScheduler) { }
                public ExecCtx(T context, object eventBus, object functions, object actions, object blackboards, object payloads,
                    object stronglyTypedPayloads, object idNames, object numericDomains, object numericFunctions, object policy, object control,
                    object flatActionScheduler = null, object collections = null, object randomSource = null, object executionScheduler = null)
                {
                    this = default;
                }
                public ExecCtx<T> WithBlackboards(object boards) => this;
                public ExecCtx<T> WithExecutionScope(T context, object boards, object collections) => this;
            }
            public interface ITrigger<TArgs, TCtx> { }
            public struct EventKey<T> { }
            public class TriggerRunner<TCtx>
            {
                public System.IDisposable Register<TArgs>(EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger, int phase = 0, int priority = 0) => null;
            }
            public static class TriggerRunnerPlanExtensions
            {
                public static void RegisterPlan<TArgs, TCtx>(this TriggerRunner<TCtx> runner, EventKey<TArgs> key, in TriggerPlan<TArgs> plan) { }
            }
        }
        namespace AbilityKit.Triggering.Runtime.Plan
        {
            public readonly struct TriggerPlan<TArgs>
            {
                public readonly int Phase, Priority;
            }
            public sealed class PlannedTrigger<TArgs, TCtx> : ITrigger<TArgs, TCtx>
            {
                public PlannedTrigger(in TriggerPlan<TArgs> plan) { }
                public PlannedTrigger(in TriggerPlan<TArgs> plan, object executionRoot) { }
            }
        }
        """;

    private const string Consumer = """
        using AbilityKit.Triggering.Runtime;
        using AbilityKit.Triggering.Runtime.Plan;
        internal class Consumer
        {
            ExecCtx<object> Copy(ExecCtx<object> ctx, object boards) => new ExecCtx<object>(
                ctx.Context, ctx.EventBus, ctx.Functions, ctx.Actions, boards, ctx.Payloads,
                stronglyTypedPayloads: ctx.StronglyTypedPayloads, ctx.IdNames, ctx.NumericDomains, ctx.NumericFunctions,
                ctx.Policy, ctx.Control, ctx.FlatActionScheduler, ctx.Collections);
            ExecCtx<object> CopyNamed(ExecCtx<object> ctx, object boards) => new(
                context: ctx.Context, blackboards: boards, control: ctx.Control, policy: ctx.Policy,
                eventBus: ctx.EventBus, functions: ctx.Functions, actions: ctx.Actions, payloads: ctx.Payloads,
                idNames: ctx.IdNames, numericDomains: ctx.NumericDomains, numericFunctions: ctx.NumericFunctions);
            ExecCtx<object> First(object context, object services) => new(context, services, services, services,
                services, services, services, services, services, services, services);
            ExecCtx<object> NewExecution(ExecCtx<object> ctx) => new(ctx.Context, ctx.EventBus, ctx.Functions,
                ctx.Actions, ctx.Blackboards, ctx.Payloads, ctx.IdNames, ctx.NumericDomains, ctx.NumericFunctions, ctx.Policy, new object());
            ExecCtx<object> ChangeService(ExecCtx<object> ctx) => new(ctx.Context, ctx.EventBus, ctx.Functions,
                ctx.Actions, ctx.Blackboards, ctx.Payloads, ctx.IdNames, ctx.NumericDomains, ctx.NumericFunctions, ctx.Policy,
                ctx.Control, randomSource: null);
            ExecCtx<object> Mixed(ExecCtx<object> ctx, ExecCtx<object> other) => new(ctx.Context, other.EventBus, ctx.Functions,
                ctx.Actions, ctx.Blackboards, ctx.Payloads, ctx.IdNames, ctx.NumericDomains, ctx.NumericFunctions, ctx.Policy, ctx.Control);
            ExecCtx<string> DifferentType(ExecCtx<object> ctx) => new("context", ctx.EventBus, ctx.Functions,
                ctx.Actions, ctx.Blackboards, ctx.Payloads, ctx.IdNames, ctx.NumericDomains, ctx.NumericFunctions, ctx.Policy, ctx.Control);
            ExecCtx<object> Derive(ExecCtx<object> ctx, object boards) => ctx.WithBlackboards(boards);

            void Register(TriggerRunner<object> runner, EventKey<int> key, TriggerPlan<int> plan)
            {
                runner.Register(key, new PlannedTrigger<int, object>(in plan), plan.Phase, plan.Priority);
                runner.Register(key, new PlannedTrigger<int, object>(in plan), priority: plan.Priority, phase: plan.Phase);
                runner.Register(key, new PlannedTrigger<int, object>(in plan), 3, plan.Priority);
                runner.Register(key, new PlannedTrigger<int, object>(in plan, new object()), plan.Phase, plan.Priority);
                runner.RegisterPlan(key, in plan);
                var direct = new PlannedTrigger<int, object>(in plan);
            }
        }
        """;

    [Theory]
    [InlineData("AbilityKit.Demo.Moba.Core")]
    [InlineData("External.TriggerConsumer")]
    public async Task Reports_only_statically_equivalent_assembly_patterns(string assembly)
    {
        var diagnostics = (await Analyze(assembly, Consumer, "Consumer.cs")).OrderBy(item => item.Location.SourceSpan.Start).ToArray();
        Assert.Equal(new[] { "AK1005", "AK1005", "AK1006", "AK1006" }, diagnostics.Select(item => item.Id));
        Assert.All(diagnostics.Take(2), item => Assert.Equal(DiagnosticSeverity.Error, item.Severity));
        Assert.All(diagnostics.Skip(2), item => Assert.Equal(DiagnosticSeverity.Error, item.Severity));
        Assert.StartsWith("new ExecCtx<object>(", Slice(diagnostics[0]));
        Assert.StartsWith("new(", Slice(diagnostics[1]));
        Assert.All(diagnostics.Skip(2), item => Assert.StartsWith("runner.Register(", Slice(item)));
    }

    [Fact]
    public async Task Generated_code_is_ignored()
        => Assert.Empty(await Analyze("Consumer", "// <auto-generated/>\n" + Consumer, "Consumer.g.cs"));

    [Theory]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); return runner.Register(key, trigger, plan.Phase, plan.Priority);")]
    [InlineData("ITrigger<int, object> trigger = new PlannedTrigger<int, object>(in plan); return runner.Register(key, trigger, priority: plan.Priority, phase: plan.Phase);")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan, null); var handle = runner.Register(key, trigger, plan.Phase, plan.Priority); return handle;")]
    [InlineData("return runner.Register(key, new PlannedTrigger<int, object>(in plan, executionRoot: null), plan.Phase, plan.Priority);")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); _runner.Register(_key, trigger, plan.Phase, plan.Priority); return null;")]
    [InlineData("return runner.Register(EventKey, new PlannedTrigger<int, object>(in plan), plan.Phase, plan.Priority);")]
    [InlineData("return GetRunner(ref plan).Register(Change(ref plan), new PlannedTrigger<int, object>(in plan), plan.Phase, plan.Priority);")]
    public async Task Ordinary_plan_registration_requires_formal_entry(string body)
    {
        var diagnostic = Assert.Single(await Analyze("External.TriggerConsumer", RegistrationConsumer(body), "Consumer.cs"));
        Assert.Equal("AK1006", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains(".Register(", Slice(diagnostic));
    }

    [Theory]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); runner.Register(key, trigger, plan.Phase, plan.Priority); return runner.Register(key, trigger, plan.Phase, plan.Priority);")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); var alias = trigger; return runner.Register(key, alias, plan.Phase, plan.Priority);")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); plan = default; return runner.Register(key, trigger, plan.Phase, plan.Priority);")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); trigger = new PlannedTrigger<int, object>(in other); return runner.Register(key, trigger, plan.Phase, plan.Priority);")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); if (flag) return runner.Register(key, trigger, plan.Phase, plan.Priority); return null;")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); return runner.Register(key, trigger, other.Phase, plan.Priority);")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan, new object()); return runner.Register(key, trigger, plan.Phase, plan.Priority);")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); return runner.Register(Change(ref plan), trigger, plan.Phase, plan.Priority);")]
    [InlineData("return runner.Register(trigger: new PlannedTrigger<int, object>(in plan), key: Change(ref plan), phase: plan.Phase, priority: plan.Priority);")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); return GetRunner(ref plan).Register(key, trigger, plan.Phase, plan.Priority);")]
    [InlineData("var trigger = new CustomTrigger(); return runner.Register(key, trigger, plan.Phase, plan.Priority);")]
    [InlineData("var trigger = new Other.PlannedTrigger<int, object>(in plan); return runner.Register(key, trigger, plan.Phase, plan.Priority);")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); Consume(trigger); return null;")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); runner.Register(key, trigger, plan.Phase, plan.Priority); Consume(trigger); return null;")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); runner.Register(key, trigger, plan.Phase, plan.Priority); void Later() => Consume(trigger); return null;")]
    [InlineData("var trigger = new PlannedTrigger<int, object>(in plan); return runner.Register(EventKey, trigger, plan.Phase, plan.Priority);")]
    [InlineData("return runner.Register(phase: plan.Phase, key: Change(ref plan), trigger: new PlannedTrigger<int, object>(in plan), priority: plan.Priority);")]
    public async Task Non_equivalent_or_unproven_registrations_are_not_rejected(string body)
        => Assert.Empty(await Analyze("Consumer", RegistrationConsumer(body), "Consumer.cs"));

    [Fact]
    public async Task Generated_local_registration_is_ignored()
        => Assert.Empty(await Analyze("Consumer", "// <auto-generated/>\n" + RegistrationConsumer(
            "var trigger = new PlannedTrigger<int, object>(in plan); return runner.Register(key, trigger, plan.Phase, plan.Priority);"), "Consumer.g.cs"));

    private static string RegistrationConsumer(string body) => $$"""
        using AbilityKit.Triggering.Runtime;
        using AbilityKit.Triggering.Runtime.Plan;
        internal class Consumer
        {
            private TriggerRunner<object> _runner;
            private EventKey<int> _key;
            private static readonly EventKey<int> EventKey = default;
            private sealed class CustomTrigger : ITrigger<int, object> { }
            System.IDisposable Register(TriggerRunner<object> runner, EventKey<int> key, TriggerPlan<int> plan, TriggerPlan<int> other, bool flag)
            {
                {{body}}
            }
            static EventKey<int> Change(ref TriggerPlan<int> plan) { plan = default; return default; }
            TriggerRunner<object> GetRunner(ref TriggerPlan<int> plan) { plan = default; return _runner; }
            static void Consume(ITrigger<int, object> trigger) { }
        }
        namespace Other
        {
            internal sealed class PlannedTrigger<TArgs, TCtx> : ITrigger<TArgs, TCtx>
            {
                public PlannedTrigger(in TriggerPlan<TArgs> plan) { }
            }
        }
        """;

    [Fact]
    public async Task Missing_framework_types_do_not_activate_the_rules()
    {
        const string unrelated = "namespace Other { public struct ExecCtx<T> { public ExecCtx(T value) {} } class C { ExecCtx<int> M() => new ExecCtx<int>(1); } }";
        Assert.Empty(await Analyze("Other", unrelated, "Unrelated.cs", contracts: ""));
    }

    [Fact]
    public async Task Older_framework_without_derivation_api_has_no_context_diagnostic()
    {
        var old = Contracts.Replace("public ExecCtx<T> WithBlackboards", "public ExecCtx<T> OldWithBlackboards")
            .Replace("public ExecCtx<T> WithExecutionScope", "public ExecCtx<T> OldWithExecutionScope");
        var source = Consumer.Replace("ctx.WithBlackboards(boards)", "ctx");
        var diagnostics = await Analyze("Consumer", source, "Consumer.cs", old);
        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, item => Assert.Equal("AK1006", item.Id));
    }

    private static string Slice(Diagnostic item) => item.Location.SourceTree.GetText().ToString(item.Location.SourceSpan);

    private static Task<ImmutableArray<Diagnostic>> Analyze(string assembly, string consumer, string path, string contracts = Contracts)
    {
        var reference = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var contractCompilation = CSharpCompilation.Create("TriggeringContracts", new[] { CSharpSyntaxTree.ParseText(contracts) },
            new[] { reference }, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        Assert.True(contractCompilation.Emit(stream).Success);
        var compilation = CSharpCompilation.Create(assembly, new[] { CSharpSyntaxTree.ParseText(consumer, path: path) },
            new[] { reference, MetadataReference.CreateFromImage(stream.ToArray()) }, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(compilation.GetDiagnostics(), item => item.Severity == DiagnosticSeverity.Error);
        return compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new TriggerPlanUsageAnalyzer())).GetAnalyzerDiagnosticsAsync();
    }
}
