using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace AbilityKit.Demo.Moba.CodeGen.Tests;

public sealed class MobaTriggerEventUsageAnalyzerTests
{
    private const string Contracts = """
        using System;
        namespace AbilityKit.Core.Eventing { public struct EventKey<T> { } }
        namespace AbilityKit.Triggering.Eventing
        {
            using AbilityKit.Core.Eventing;
            public static class StableStringId { public static int Get(string key) => 0; }
            public interface IEventBus
            {
                void Publish<T>(EventKey<T> key, in T args);
                void Publish<T>(EventKey<T> key, in T args, object control);
                bool HasSubscribers<T>(EventKey<T> key);
            }
            public class EventBus : IEventBus
            {
                public void Publish<T>(EventKey<T> key, in T args) { }
                public void Publish<T>(EventKey<T> key, in T args, object control) { }
                public bool HasSubscribers<T>(EventKey<T> key) => false;
            }
        }
        namespace AbilityKit.Demo.Moba.Systems
        {
            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class MobaTriggerEventAttribute : Attribute
            {
                public MobaTriggerEventAttribute(string name, Type payload, bool isPrefix = false) { }
                public string[] KnownEvents { get; set; }
                public string[] KnownGlobalObjectEvents { get; set; }
                public string BindingMember { get; set; }
            }
            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class MobaTriggerPrefixMemberAttribute : Attribute
            {
                public MobaTriggerPrefixMemberAttribute(string eventName, string bindingMember) { }
                public bool GlobalObjectChannel { get; set; }
            }
            internal static partial class MobaGeneratedEventMappingManifest { }
            [MobaTriggerEvent("health.change.committed", typeof(int))]
            [MobaTriggerEvent("presentation.", typeof(int), true, KnownEvents = new[] { "presentation.play" })]
            [MobaTriggerEvent("gameplay.", typeof(int), true, KnownEvents = new[] { "gameplay.tick" })]
            [MobaTriggerEvent("unit.", typeof(int), true, KnownEvents = new[] { "unit.die", "unit.special.enter" }, KnownGlobalObjectEvents = new[] { "unit.spawn" })]
            [MobaTriggerEvent("unit.special.", typeof(long), true)]
            [MobaTriggerEvent("unit.die", typeof(string))]
            internal class MobaTriggerEventCatalog { }
        }
        namespace AbilityKit.Demo.Moba.Services
        {
            public static class TriggeringIdUtil { public static int GetEventEid(string eventId) => 0; }
            internal readonly struct MobaBoundTriggerEvent<T>
            {
                internal MobaBoundTriggerEvent(string name) { }
                internal AbilityKit.Core.Eventing.EventKey<T> Key => default;
                internal AbilityKit.Core.Eventing.EventKey<object> ObjectKey => default;
                internal void PublishTyped(AbilityKit.Triggering.Eventing.IEventBus bus, in T args) => bus.Publish(Key, in args);
            }
        }
        namespace AbilityKit.Demo.Moba.Gameplay
        {
            public class MobaGameplayService
            {
                public void PublishGameplayEvent(string eventName, string reason = null) { }
            }
        }
        """;

    private const string Consumer = """
        using AbilityKit.Demo.Moba.Services;
        using AbilityKit.Demo.Moba.Gameplay;
        using Id = AbilityKit.Triggering.Eventing.StableStringId;

        internal class Consumer
        {
            private const string Health = "health.change.committed";
            private const string Play = "presentation." + "play";
            private static void Publish(int other, string value) { }
            private static int GetEventEid(string unrelated) => 0;

            internal void Invoke(string configuredEvent)
            {
                TriggeringIdUtil.GetEventEid(eventId: "health.change.committed");
                TriggeringIdUtil.GetEventEid(Health);
                TriggeringIdUtil.GetEventEid(Play);
                Id.Get("event:" + Health);

                TriggeringIdUtil.GetEventEid(configuredEvent);
                TriggeringIdUtil.GetEventEid("presentation.unknown_suffix");
                Id.Get("event:passive_skill_trigger");
                Id.Get("action:" + Play);
                Id.Get("event:" + configuredEvent);
                GetEventEid(Health);
                Publish(123, Play);
            }
        }
        """;

    private const string BindingConsumer = """
        using AbilityKit.Demo.Moba.Services;
        using AbilityKit.Demo.Moba.Gameplay;

        internal class Consumer
        {
            private const string Health = "health.change.committed";
            private static readonly MobaBoundTriggerEvent<int> Fixed = new(Health);
            private static readonly MobaBoundTriggerEvent<int> OtherFixed = new MobaBoundTriggerEvent<int>("presentation.play");
            private MobaBoundTriggerEvent<int> Mutable = new(Health);
            private readonly MobaBoundTriggerEvent<int> Instance = new("presentation.play");

            internal void Invoke(MobaGameplayService gameplay, string configuredEvent)
            {
                var temporary = new MobaBoundTriggerEvent<int>(name: Health);
                MobaBoundTriggerEvent<int> targetTyped = new("presentation." + "play");
                gameplay.PublishGameplayEvent(reason: "reason", eventName: "gameplay.tick");

                var dynamicBinding = new MobaBoundTriggerEvent<int>(configuredEvent);
                var unknownBinding = new MobaBoundTriggerEvent<int>("presentation.unknown_suffix");
                gameplay.PublishGameplayEvent(configuredEvent);
                gameplay.PublishGameplayEvent("gameplay.custom");
                PublishGameplayEvent("gameplay.tick");
                var unrelated = new OtherBinding(Health);
            }

            private void PublishGameplayEvent(string name) { }
            private class OtherBinding { public OtherBinding(string name) { } }
        }
        """;

    private const string DeclarationConsumer = """
        using AbilityKit.Demo.Moba.Services;

        internal static class A
        {
            internal static readonly MobaBoundTriggerEvent<int> Spawn = new("unit.spawn");
            internal static readonly MobaBoundTriggerEvent<string> Die = new("unit.die");
            internal static readonly MobaBoundTriggerEvent<long> Enter = new("unit.special.enter");
            internal static readonly MobaBoundTriggerEvent<int> WrongDie = new("unit.die");
            internal static readonly MobaBoundTriggerEvent<int> WrongEnter = new("unit.special.enter");
            internal static readonly MobaBoundTriggerEvent<object> WrongExact = new("health.change.committed");
            internal static readonly MobaBoundTriggerEvent<int> Unregistered = new("unit.unknown");
            internal static readonly MobaBoundTriggerEvent<int> InternalOnly = new("internal.event");
            internal static readonly MobaBoundTriggerEvent<int> Alias = Spawn;
        }

        internal static class B
        {
            private const string SpawnName = "unit." + "spawn";
            internal static readonly MobaBoundTriggerEvent<int> Duplicate = new(SpawnName);
            internal static readonly MobaBoundTriggerEvent<int> DuplicateAgain = new("unit.spawn");
            internal static readonly MobaBoundTriggerEvent<object> Unknown = new("unit.unknown");
        }
        """;

    [Theory]
    [InlineData("AbilityKit.Demo.Moba.Runtime")]
    [InlineData("AbilityKit.Demo.Moba.Core")]
    public async Task Reports_one_error_per_fixed_id_bypass_and_ignores_dynamic_and_unrelated_calls(string assembly)
    {
        var diagnostics = (await AnalyzeAsync(assembly, "Consumer.cs")).OrderBy(d => d.Location.SourceSpan.Start).ToArray();
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal("AKSG3004", diagnostic.Id);
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.Equal("Consumer.cs", diagnostic.Location.SourceTree!.FilePath);
        });
        var eventNames = new[] { "health.change.committed", "health.change.committed", "presentation.play", "health.change.committed" };
        Assert.Equal(eventNames.Length, diagnostics.Length);
        for (var index = 0; index < eventNames.Length; index++)
        {
            Assert.Contains($"'{eventNames[index]}'", diagnostics[index].GetMessage());
        }
        Assert.Equal(new[] { @"""health.change.committed""", "Health", "Play", @"""event:"" + Health" },
            diagnostics.Select(diagnostic => Consumer.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length)));
    }

    [Theory]
    [InlineData("External.Game", "Consumer.cs")]
    [InlineData("AbilityKit.Demo.Moba.Runtime", "Consumer.g.cs")]
    public async Task Skips_external_assemblies_and_generated_source(string assembly, string path)
    {
        Assert.Empty(await AnalyzeAsync(assembly, path));
        Assert.Empty(await AnalyzeAsync(assembly, path, BindingConsumer));
        Assert.Empty(await AnalyzeAsync(assembly, path, DeclarationConsumer));
    }

    [Theory]
    [InlineData("AbilityKit.Demo.Moba.Runtime")]
    [InlineData("AbilityKit.Demo.Moba.Core")]
    public async Task Fixed_bindings_require_generation_and_callsites_cannot_bypass_them(string assembly)
    {
        var diagnostics = (await AnalyzeAsync(assembly, "Consumer.cs", BindingConsumer))
            .OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start).ToArray();
        Assert.Equal(new[] { "AKSG3008", "AKSG3008", "AKSG3004", "AKSG3004", "AKSG3004", "AKSG3004", "AKSG3004" },
            diagnostics.Select(diagnostic => diagnostic.Id));
        Assert.All(diagnostics, diagnostic => Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity));
        Assert.Equal(new[] { "Health", @"""presentation.play""", "Health", @"""presentation.play""", "Health", @"""presentation."" + ""play""", @"""gameplay.tick""" },
            diagnostics.Select(diagnostic => BindingConsumer.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length)));
        Assert.Contains("BindingMember", diagnostics[0].GetMessage());
        Assert.Contains("MobaTriggerPrefixMember", diagnostics[1].GetMessage());
    }

    [Theory]
    [InlineData("AbilityKit.Demo.Moba.Runtime")]
    [InlineData("AbilityKit.Demo.Moba.Core")]
    public async Task Fixed_declarations_match_effective_catalog_payload_and_cannot_be_handwritten(string assembly)
    {
        var diagnostics = (await AnalyzeAsync(assembly, "Consumer.cs", DeclarationConsumer))
            .OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start).ToArray();
        Assert.Equal(new[] { "AKSG3008", "AKSG3008", "AKSG3008", "AKSG3005", "AKSG3005", "AKSG3005", "AKSG3008", "AKSG3008" },
            diagnostics.Select(diagnostic => diagnostic.Id));
        Assert.All(diagnostics, diagnostic => Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity));
        Assert.Equal(new[] { @"""unit.spawn""", @"""unit.die""", @"""unit.special.enter""", @"""unit.die""", @"""unit.special.enter""", @"""health.change.committed""", "SpawnName", @"""unit.spawn""" },
            diagnostics.Select(diagnostic => DeclarationConsumer.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length)));
        Assert.Contains("string", diagnostics[3].GetMessage());
        Assert.Contains("long", diagnostics[4].GetMessage());
        Assert.Contains(@"MobaTriggerEvent(""unit.special.""", Assert.Single(diagnostics[2].AdditionalLocations).SourceTree!
            .GetText().ToString(diagnostics[2].AdditionalLocations[0].SourceSpan));
        foreach (var diagnostic in diagnostics.Where(diagnostic => diagnostic.Id == "AKSG3008"))
        {
            var declaration = Assert.Single(diagnostic.AdditionalLocations);
            Assert.Contains("MobaTriggerEvent", declaration.SourceTree!.GetText().ToString(declaration.SourceSpan));
        }
    }

    private const string PublishConsumer = """
        using AbilityKit.Core.Eventing;
        using AbilityKit.Demo.Moba.Services;
        using AbilityKit.Triggering.Eventing;
        internal class Consumer
        {
            private static readonly MobaBoundTriggerEvent<int> Bound = new("internal.event");
            void Publish(IEventBus bus, EventBus concrete, string dynamicName, EventKey<int> unrelated)
            {
                bus.Publish(Bound.Key, 42);
                bus.Publish(Bound.ObjectKey, (object)42);
                concrete.Publish(args: 42, key: Bound.Key);
                var key = Bound.Key;
                foreach (var value in new[] { 1, 2 }) bus.Publish(key, value);
                new MobaBoundTriggerEvent<int>(dynamicName).PublishTyped(bus, 42);
                Bound.PublishTyped(bus, 42);
                bus.HasSubscribers(Bound.Key);
                bus.Publish(unrelated, 42);
                bus.Publish(Bound.Key, 42, new object());
                var changed = Bound.Key;
                changed = unrelated;
                bus.Publish(changed, 42);
                var inspected = Bound.Key;
                bus.HasSubscribers(inspected);
                bus.Publish(inspected, 42);
                OtherPublish(Bound.Key, 42);
            }
            void OtherPublish(EventKey<int> key, int args) { }
        }
        """;

    [Theory]
    [InlineData("AbilityKit.Demo.Moba.Runtime")]
    [InlineData("AbilityKit.Demo.Moba.Core")]
    public async Task Bound_key_publishing_uses_the_channel_entry(string assembly)
    {
        var diagnostics = (await AnalyzeAsync(assembly, "Consumer.cs", PublishConsumer)).OrderBy(d => d.Location.SourceSpan.Start).ToArray();
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal("AKSG3007", diagnostic.Id);
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        });
        Assert.Equal(new[] { "bus.Publish(Bound.Key, 42)", "bus.Publish(Bound.ObjectKey, (object)42)",
            "concrete.Publish(args: 42, key: Bound.Key)", "bus.Publish(key, value)" },
            diagnostics.Select(d => PublishConsumer.Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length)));
    }

    [Theory]
    [InlineData("External.Game", "Consumer.cs")]
    [InlineData("AbilityKit.Demo.Moba.Core", "Consumer.g.cs")]
    public async Task Bound_publish_rule_skips_external_and_generated_sources(string assembly, string path)
        => Assert.Empty(await AnalyzeAsync(assembly, path, PublishConsumer));

    [Theory]
    [InlineData("AbilityKit.Demo.Moba.Runtime")]
    [InlineData("AbilityKit.Demo.Moba.Core")]
    public async Task Domain_owned_generated_bindings_are_fixed_events_and_reject_manual_duplicates(string assembly)
    {
        const string source = """
            using AbilityKit.Demo.Moba.Systems;
            using AbilityKit.Demo.Moba.Services;
            [MobaTriggerEvent(CombatEvents.Committed, typeof(int), BindingMember = nameof(CombatEvents.Committed))]
            internal static partial class CombatEvents
            {
                internal const string Committed = "combat.committed";
            }
            internal class Consumer
            {
                static readonly MobaBoundTriggerEvent<int> Duplicate = new(CombatEvents.Committed);
                static readonly MobaBoundTriggerEvent<string> Wrong = new(CombatEvents.Committed);
                int Get() => TriggeringIdUtil.GetEventEid(CombatEvents.Committed);
            }
            """;
        var diagnostics = (await AnalyzeAsync(assembly, "Consumer.cs", source)).OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start).ToArray();
        Assert.Equal(new[] { "AKSG3006", "AKSG3005", "AKSG3004" }, diagnostics.Select(diagnostic => diagnostic.Id));
        Assert.Contains("CombatEvents.Bound.Committed", diagnostics[0].GetMessage());
        Assert.Single(diagnostics[0].AdditionalLocations);
    }

    [Theory]
    [InlineData("AbilityKit.Demo.Moba.Runtime")]
    [InlineData("AbilityKit.Demo.Moba.Core")]
    public async Task Generated_prefix_members_are_fixed_events_and_reject_manual_duplicates(string assembly)
    {
        const string source = """
            using AbilityKit.Demo.Moba.Systems;
            using AbilityKit.Demo.Moba.Services;
            [MobaTriggerEvent("domain.", typeof(int), true)]
            [MobaTriggerPrefixMember("domain.start", "Start", GlobalObjectChannel = true)]
            internal static partial class DomainEvents { }
            internal class Consumer
            {
                static readonly MobaBoundTriggerEvent<int> Duplicate = new("domain.start");
                static readonly MobaBoundTriggerEvent<string> Wrong = new("domain.start");
                int Get() => TriggeringIdUtil.GetEventEid("domain.start");
                int Dynamic() => TriggeringIdUtil.GetEventEid("domain.unknown");
            }
            """;
        var diagnostics = (await AnalyzeAsync(assembly, "Consumer.cs", source)).OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start).ToArray();
        Assert.Equal(new[] { "AKSG3006", "AKSG3005", "AKSG3004" }, diagnostics.Select(diagnostic => diagnostic.Id));
        Assert.Contains("DomainEvents.Bound.Start", diagnostics[0].GetMessage());
        Assert.Single(diagnostics[0].AdditionalLocations);
    }

    private static Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string assembly, string path, string consumer = Consumer)
    {
        var compilation = CSharpCompilation.Create(assembly,
            new[] { CSharpSyntaxTree.ParseText(Contracts), CSharpSyntaxTree.ParseText(consumer, path: path) },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(compilation.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        return compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MobaTriggerEventUsageAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
    }
}
