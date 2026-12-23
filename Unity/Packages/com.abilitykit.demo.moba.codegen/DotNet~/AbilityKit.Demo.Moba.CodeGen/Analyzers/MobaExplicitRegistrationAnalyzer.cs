using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AbilityKit.Demo.Moba.CodeGen
{
    /// <summary>
    /// 检查显式装配的初始化步骤、伤害阶段和技能阶段声明，不参与运行时注册。
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class MobaExplicitRegistrationAnalyzer : DiagnosticAnalyzer
    {
        private const string Services = "AbilityKit.Demo.Moba.Services.";
        private const string Construction = Services + "EntityConstruction.";

        /// <summary>
        /// 沿用注册声明错误与重复键的诊断编号。
        /// </summary>
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
            MobaDiagnosticRules.InvalidRegistrationManifestRule, MobaDiagnosticRules.DuplicateRegistrationManifestKeyRule);

        /// <summary>
        /// 只分析定义对应特性的源码程序集，避免对引用 Runtime 的外部项目重复施加约束。
        /// </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(start =>
            {
                var assembly = start.Compilation.Assembly;
                var initializer = assembly.GetTypeByMetadataName(Construction + "MobaActorInitializerAttribute");
                var damage = assembly.GetTypeByMetadataName(Services + "MobaDamageStageAttribute");
                var phase = assembly.GetTypeByMetadataName(Services + "MobaSkillPhaseAttribute");
                if (initializer == null && damage == null && phase == null) return;

                var stepInterface = start.Compilation.GetTypeByMetadataName(Construction + "IMobaActorInitializerStep");
                var stageInterface = start.Compilation.GetTypeByMetadataName(Services + "IMobaDamagePipelineStage");
                var keys = new ConcurrentBag<(string Domain, string Key, Location Site, string Owner)>();
                start.RegisterSymbolAction(symbolContext =>
                {
                    var type = (INamedTypeSymbol)symbolContext.Symbol;
                    foreach (var attribute in type.GetAttributes())
                    {
                        var kind = attribute.AttributeClass;
                        if (kind == null || attribute.ApplicationSyntaxReference == null) continue;
                        var isStep = SymbolEqualityComparer.Default.Equals(kind, initializer);
                        var isDamage = SymbolEqualityComparer.Default.Equals(kind, damage);
                        if (!isStep && !isDamage && !SymbolEqualityComparer.Default.Equals(kind, phase)) continue;
                        var site = attribute.ApplicationSyntaxReference.GetSyntax(symbolContext.CancellationToken).GetLocation();
                        var args = attribute.ConstructorArguments;
                        var owner = type.ToDisplayString();
                        if (!isStep && !isDamage)
                        {
                            if (args.Length > 0 && args[0].Value != null)
                                keys.Add(("phase", args[0].Value!.ToString()!, site, owner));
                            continue;
                        }

                        var contract = isStep ? stepInterface : stageInterface;
                        if (contract == null || args.Length < 2 || !(args[1].Value is int order)) continue;
                        var id = args[0].Value as string;
                        var eventId = args.Length > 2 ? args[2].Value as string : null;
                        if (string.IsNullOrWhiteSpace(id) || (isDamage && string.IsNullOrWhiteSpace(eventId)) ||
                            !type.AllInterfaces.Any(item => SymbolEqualityComparer.Default.Equals(item, contract)))
                        {
                            symbolContext.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidRegistrationManifestRule,
                                site, owner, isStep ? "initializer id is required and type must implement IMobaActorInitializerStep"
                                    : "stage id/event id are required and type must implement IMobaDamagePipelineStage"));
                            continue;
                        }
                        if (isStep)
                        {
                            keys.Add(("initializer id", id!, site, owner));
                            keys.Add(("initializer order", order.ToString(), site, owner));
                            continue;
                        }
                        var core = args.Length > 3 && args[3].Value is true;
                        if (!core && (order <= 1000 || order >= 4000 || order == 2000 || order == 3000))
                        {
                            symbolContext.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidRegistrationManifestRule,
                                site, owner, "extension stage order must be inside (1000, 2000), (2000, 3000) or (3000, 4000)"));
                            continue;
                        }
                        keys.Add(("damage id", id!, site, owner));
                        keys.Add(("damage event", eventId!, site, owner));
                    }
                }, SymbolKind.NamedType);

                start.RegisterCompilationEndAction(end =>
                {
                    foreach (var group in keys.GroupBy(entry => (entry.Domain, entry.Key)))
                    {
                        if (group.Count() < 2) continue;
                        var sorted = group.OrderBy(entry => entry.Site.SourceTree?.FilePath, StringComparer.Ordinal)
                            .ThenBy(entry => entry.Site.SourceSpan.Start).ThenBy(entry => entry.Owner, StringComparer.Ordinal).ToArray();
                        var first = sorted[0];
                        foreach (var other in sorted.Skip(1))
                            end.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.DuplicateRegistrationManifestKeyRule,
                                other.Site, new[] { first.Site }, null, first.Domain + ": " + first.Key, first.Owner, other.Owner));
                    }
                });
            });
        }
    }
}
