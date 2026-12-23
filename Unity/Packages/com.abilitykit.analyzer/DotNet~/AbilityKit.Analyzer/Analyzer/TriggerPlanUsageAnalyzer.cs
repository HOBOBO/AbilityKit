using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace AbilityKit.Analyzer
{
    /// <summary>
    /// 检查可由正式触发计划和上下文入口替代的静态装配表达式，只跟踪相邻的单次局部变量注册。
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class TriggerPlanUsageAnalyzer : DiagnosticAnalyzer
    {
        /// <summary>
        /// 上下文派生与普通计划注册的诊断。
        /// </summary>
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
            DiagnosticRules.PreferExecCtxDerivationRule, DiagnosticRules.PreferRegisterPlanRule);

        /// <summary>
        /// 仅在能解析框架类型和对应正式入口时检查用户源码。
        /// </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(start =>
            {
                var compilation = start.Compilation;
                var execCtx = compilation.GetTypeByMetadataName("AbilityKit.Triggering.Runtime.ExecCtx`1");
                if (execCtx != null && execCtx.GetMembers("WithBlackboards").Length != 0 &&
                    execCtx.GetMembers("WithExecutionScope").Length != 0)
                {
                    start.RegisterOperationAction(operation => AnalyzeContext(operation, execCtx), OperationKind.ObjectCreation);
                }

                var runner = compilation.GetTypeByMetadataName("AbilityKit.Triggering.Runtime.TriggerRunner`1");
                var planned = compilation.GetTypeByMetadataName("AbilityKit.Triggering.Runtime.Plan.PlannedTrigger`2");
                var plan = compilation.GetTypeByMetadataName("AbilityKit.Triggering.Runtime.Plan.TriggerPlan`1");
                var extensions = compilation.GetTypeByMetadataName("AbilityKit.Triggering.Runtime.TriggerRunnerPlanExtensions");
                if (runner != null && planned != null && plan != null && extensions != null &&
                    extensions.GetMembers("RegisterPlan").Length != 0)
                {
                    start.RegisterOperationAction(operation => AnalyzeRegistration(operation, runner, planned, plan), OperationKind.Invocation);
                }
            });
        }

        private static void AnalyzeContext(OperationAnalysisContext context, INamedTypeSymbol execCtx)
        {
            var creation = (IObjectCreationOperation)context.Operation;
            var constructed = creation.Constructor?.ContainingType;
            if (!Same(constructed?.OriginalDefinition, execCtx)) return;

            var control = FindArgument(creation.Arguments, "control");
            var source = CopiedFieldReceiver(control, "Control", execCtx);
            if (source == null) return;

            foreach (var argument in creation.Arguments)
            {
                var name = argument.Parameter?.Name;
                if (string.IsNullOrEmpty(name)) return;
                if (name == "context" || name == "blackboards" || name == "collections") continue;
                if (argument.ArgumentKind == ArgumentKind.DefaultValue) continue;

                var fieldName = char.ToUpperInvariant(name[0]) + name.Substring(1);
                if (!Same(CopiedFieldReceiver(argument, fieldName, execCtx), source)) return;
            }

            /*
             * 只匹配相同封闭泛型类型；跨类型上下文转换仍由宿主决定。
             */
            var sourceType = source is ILocalSymbol local ? local.Type : ((IParameterSymbol)source).Type;
            if (!Same(sourceType, constructed)) return;
            context.ReportDiagnostic(Diagnostic.Create(DiagnosticRules.PreferExecCtxDerivationRule, creation.Syntax.GetLocation()));
        }

        private static void AnalyzeRegistration(OperationAnalysisContext context, INamedTypeSymbol runner,
            INamedTypeSymbol planned, INamedTypeSymbol plan)
        {
            var invocation = (IInvocationOperation)context.Operation;
            if (invocation.TargetMethod.Name != "Register" ||
                !Same(invocation.TargetMethod.ContainingType.OriginalDefinition, runner)) return;

            var trigger = FindArgument(invocation.Arguments, "trigger");
            var triggerValue = Unwrap(trigger?.Value);
            var creation = ResolveRegistrationCreation(context, invocation, triggerValue);
            if (creation == null || creation.Initializer != null ||
                !Same(creation.Constructor?.ContainingType.OriginalDefinition, planned)) return;
            if (creation.Constructor.Parameters.Length != 1 &&
                (creation.Constructor.Parameters.Length != 2 || !IsNullConstant(FindArgument(creation.Arguments, "executionRoot")?.Value))) return;

            var source = ReferencedLocalOrParameter(Unwrap(FindArgument(creation.Arguments, "plan")?.Value));
            var phase = FindArgument(invocation.Arguments, "phase");
            var priority = FindArgument(invocation.Arguments, "priority");
            if (source == null || !Same(CopiedFieldReceiver(phase, "Phase", plan), source) ||
                !Same(CopiedFieldReceiver(priority, "Priority", plan), source)) return;

            var key = FindArgument(invocation.Arguments, "key");
            if (key == null) return;
            if (triggerValue is IObjectCreationOperation)
            {
                if (!IsSimpleRead(key.Value) && (key.Syntax.SpanStart >= trigger.Syntax.SpanStart ||
                    key.Syntax.SpanStart >= phase.Syntax.SpanStart || key.Syntax.SpanStart >= priority.Syntax.SpanStart)) return;
            }
            else if (!IsSimpleRead(invocation.Instance) || !IsSimpleRead(key.Value)) return;

            context.ReportDiagnostic(Diagnostic.Create(DiagnosticRules.PreferRegisterPlanRule, invocation.Syntax.GetLocation()));
        }

        private static IObjectCreationOperation ResolveRegistrationCreation(OperationAnalysisContext context,
            IInvocationOperation invocation, IOperation trigger)
        {
            if (trigger is IObjectCreationOperation direct) return direct;
            if (!(trigger is ILocalReferenceOperation reference) || reference.Local.RefKind != RefKind.None ||
                reference.Local.DeclaringSyntaxReferences.Length != 1) return null;

            var declarator = reference.Local.DeclaringSyntaxReferences[0].GetSyntax(context.CancellationToken) as VariableDeclaratorSyntax;
            if (declarator?.Initializer == null || !(declarator.Parent is VariableDeclarationSyntax declaration) ||
                declaration.Variables.Count != 1 || !(declaration.Parent is LocalDeclarationStatementSyntax localStatement) ||
                !(localStatement.Parent is BlockSyntax block)) return null;

            var index = block.Statements.IndexOf(localStatement);
            if (index < 0 || index + 1 >= block.Statements.Count) return null;
            var next = block.Statements[index + 1];
            if (!IsWholeRegistrationStatement(next, invocation.Syntax)) return null;

            IOperation blockOperation = invocation.Parent;
            while (blockOperation != null && (!(blockOperation is IBlockOperation) || blockOperation.Syntax != block))
                blockOperation = blockOperation.Parent;
            if (blockOperation == null) return null;

            var references = 0;
            IVariableDeclaratorOperation declarationOperation = null;
            foreach (var operation in blockOperation.Descendants())
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (operation is IVariableDeclaratorOperation variable && Same(variable.Symbol, reference.Local))
                    declarationOperation = variable;
                if (operation is ILocalReferenceOperation usage && Same(usage.Local, reference.Local) && ++references > 1)
                    return null;
            }

            if (references != 1) return null;
            return Unwrap(declarationOperation?.Initializer?.Value) as IObjectCreationOperation;
        }

        private static bool IsWholeRegistrationStatement(StatementSyntax statement, SyntaxNode invocation)
        {
            if (statement is ExpressionStatementSyntax expression) return expression.Expression == invocation;
            if (statement is ReturnStatementSyntax result) return result.Expression == invocation;
            if (statement is LocalDeclarationStatementSyntax local && local.Declaration.Variables.Count == 1)
                return local.Declaration.Variables[0].Initializer?.Value == invocation;
            return false;
        }

        private static bool IsNullConstant(IOperation operation) => operation != null &&
            operation.ConstantValue.HasValue && operation.ConstantValue.Value == null;

        private static bool IsSimpleRead(IOperation operation)
        {
            operation = Unwrap(operation);
            if (operation == null) return false;
            if (operation.ConstantValue.HasValue || operation is IDefaultValueOperation ||
                operation is ILocalReferenceOperation || operation is IParameterReferenceOperation ||
                operation is IInstanceReferenceOperation) return true;
            return operation is IFieldReferenceOperation field && !field.Field.IsStatic && IsSimpleRead(field.Instance);
        }

        private static IArgumentOperation FindArgument(ImmutableArray<IArgumentOperation> arguments, string parameterName)
        {
            foreach (var argument in arguments)
            {
                if (argument.Parameter?.Name == parameterName) return argument;
            }
            return null;
        }

        private static ISymbol CopiedFieldReceiver(IArgumentOperation argument, string name, INamedTypeSymbol containingType)
        {
            if (!(Unwrap(argument?.Value) is IFieldReferenceOperation field) || field.Field.Name != name ||
                !Same(field.Field.ContainingType.OriginalDefinition, containingType)) return null;
            return ReferencedLocalOrParameter(Unwrap(field.Instance));
        }

        private static ISymbol ReferencedLocalOrParameter(IOperation operation)
        {
            if (operation is ILocalReferenceOperation local) return local.Local;
            if (operation is IParameterReferenceOperation parameter) return parameter.Parameter;
            return null;
        }

        private static IOperation Unwrap(IOperation operation)
        {
            while (operation is IConversionOperation conversion && conversion.IsImplicit &&
                (conversion.Conversion.IsIdentity || conversion.Conversion.IsReference))
            {
                operation = conversion.Operand;
            }
            return operation;
        }

        private static bool Same(ISymbol left, ISymbol right) => left != null && right != null &&
            SymbolEqualityComparer.Default.Equals(left, right);
    }
}
