using System.Buffers;
using System.Diagnostics;
using System.Text.RegularExpressions;
using AbilityKit.Entitas.CodeGen.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AbilityKit.Entitas.CodeGen.Scanning;

/// <summary>
/// 语义级组件扫描器（Roslyn）。FQN 由编译器符号解析——正则扫描器的
/// "using 顺序 + 类型索引"启发式（别名不支持、歧义靠唯一短名兜底）在这里不复存在。
///
/// 编译闭包策略：组件源 + 字段引用的候选声明文件 + BCL 引用。
/// 组件字段的类型必须能够绑定；闭包内与组件无关的编译错误不阻断扫描。
/// </summary>
public sealed class RoslynComponentScanner : IComponentSourceScanner
{
    private static readonly SymbolDisplayFormat FqnFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    private static readonly string[] SkipDirs = { "obj", "bin", "node_modules", "Library", ".git", "TestResults", "Bee", "Logs", "DotNet~", "Samples", "Samples~" };

    public bool ProvidesResolvedFieldTypes => true;

    public Action<ScanMetrics>? ReportMetrics { get; init; }

    public sealed class ScanMetrics
    {
        public int ComponentFiles { get; internal set; }
        public int DependencyFilesRead { get; internal set; }
        public int CandidatesParsed { get; internal set; }
        public int DependenciesIncluded { get; internal set; }
        public TimeSpan Read { get; internal set; }
        public TimeSpan Filter { get; internal set; }
        public TimeSpan DependencyPrefilterElapsed { get; internal set; }
        public TimeSpan Parse { get; internal set; }
        public TimeSpan BindAndExtract { get; internal set; }
        public TimeSpan Total { get; internal set; }
        internal readonly Stopwatch Timer = new();
    }

    public List<Scanner.RawComponent> Scan(IEnumerable<string> sourceDirs)
        => ScanAll(sourceDirs.ToList()).Components;

    public List<Scanner.RawPlainType> ScanPlainTypes(IEnumerable<string> sourceDirs)
        => ScanAll(sourceDirs.ToList()).PlainTypes;

    public (List<Scanner.RawComponent> Components, List<Scanner.RawPlainType> PlainTypes) ScanAll(IReadOnlyList<string> sourceDirs)
    {
        var metrics = ReportMetrics == null ? null : new ScanMetrics();
        var started = metrics == null ? 0 : Stopwatch.GetTimestamp();
        foreach (var dir in sourceDirs)
        {
            if (!Directory.Exists(dir))
                throw new CodeGenException($"组件源目录不存在: {dir}", ExitCodes.UsageOrConfig);
        }

        var componentFiles = sourceDirs
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var componentTrees = componentFiles.Select(path => ParseFile(path, ReadFile(path, metrics), metrics)).ToList();
        var closureTrees = BuildClosure(componentTrees, sourceDirs, metrics);
        if (metrics != null)
        {
            metrics.ComponentFiles = componentTrees.Count;
            var dependencies = closureTrees.ToList();
            metrics.DependenciesIncluded = dependencies.Count;
            closureTrees = dependencies;
            metrics.Timer.Restart();
        }

        var compilation = CSharpCompilation.Create(
            "EntitasCodeGenScan",
            componentTrees.Concat(closureTrees),
            new[]
            {
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(System.Collections.Generic.List<>).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(System.Linq.Enumerable).Assembly.Location),
            },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        if (compilation.GetTypeByMetadataName("Entitas.IComponent") == null)
        {
            compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
                "namespace Entitas { public interface IComponent { } }", path: "Entitas.ComponentMarker.g.cs"));
        }
        var componentMarker = compilation.GetTypeByMetadataName("Entitas.IComponent");

        var components = new List<Scanner.RawComponent>();
        var plainTypes = new List<Scanner.RawPlainType>();

        foreach (var tree in componentTrees)
        {
            var root = tree.GetCompilationUnitRoot();
            var model = compilation.GetSemanticModel(tree);

            foreach (var typeDecl in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                var isComponent = IsComponentDeclaration(typeDecl, model, componentMarker);
                if (isComponent && typeDecl is ClassDeclarationSyntax declaration)
                {
                    ValidateComponentShape(declaration);
                }
                if (typeDecl.Parent is BaseTypeDeclarationSyntax) continue;

                var symbol = model.GetDeclaredSymbol(typeDecl);
                if (symbol is null) continue;
                var ns = symbol.ContainingNamespace.IsGlobalNamespace ? "" : symbol.ContainingNamespace.ToDisplayString();
                var name = symbol.Name;
                var line = typeDecl.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

                if (isComponent && !name.EndsWith("Component", StringComparison.Ordinal))
                {
                    throw new CodeGenException(
                        $"IComponent 类名必须以 Component 结尾（{tree.FilePath}:{line}）：{name}",
                        ExitCodes.SourceValidation);
                }

                var fields = ExtractFields(typeDecl, model, strict: isComponent, tree.FilePath);

                if (isComponent)
                {
                    components.Add(new Scanner.RawComponent(
                        componentName: name[..^"Component".Length],
                        @class: name,
                        ns,
                        UsingsOf(root),
                        fields,
                        AttributesOf(typeDecl, model),
                        tree.FilePath,
                        sealedClass: typeDecl.Modifiers.Any(SyntaxKind.SealedKeyword)));
                }
                else
                {
                    var kind = typeDecl.Kind() switch
                    {
                        SyntaxKind.StructDeclaration => "struct",
                        SyntaxKind.EnumDeclaration => "enum",
                        SyntaxKind.InterfaceDeclaration => "interface",
                        _ => "class",
                    };
                    var enumUnderlyingType = typeDecl is EnumDeclarationSyntax enumDeclaration
                        ? model.GetDeclaredSymbol(enumDeclaration)?.EnumUnderlyingType?.SpecialType switch
                        {
                            SpecialType.System_Byte => "byte",
                            SpecialType.System_SByte => "sbyte",
                            SpecialType.System_Int16 => "short",
                            SpecialType.System_UInt16 => "ushort",
                            SpecialType.System_UInt32 => "uint",
                            SpecialType.System_Int64 => "long",
                            SpecialType.System_UInt64 => "ulong",
                            _ => "int",
                        }
                        : "int";
                    plainTypes.Add(new Scanner.RawPlainType(name, ns, kind, fields, UsingsOf(root), tree.FilePath,
                        enumUnderlyingType, FindUnsupportedPlainTypeShape(typeDecl)));
                }
            }
        }

        if (metrics != null)
        {
            metrics.Timer.Stop();
            metrics.BindAndExtract = metrics.Timer.Elapsed;
            metrics.Total = Stopwatch.GetElapsedTime(started);
            ReportMetrics!(metrics);
        }
        return (components, plainTypes);
    }

    /// <summary>
    /// 只检查当前类声明直接列出的接口；扫描闭包缺少 Entitas 时使用仅供绑定的接口声明，
    /// 由编译器解析导入作用域和别名，不按未解析的接口短名猜测组件身份。
    /// </summary>
    private static bool IsComponentDeclaration(BaseTypeDeclarationSyntax declaration, SemanticModel model,
        INamedTypeSymbol? componentMarker)
    {
        if (componentMarker?.TypeKind != TypeKind.Interface || declaration is not ClassDeclarationSyntax { BaseList: { } bases })
            return false;
        foreach (var entry in bases.Types)
        {
            var symbol = model.GetTypeInfo(entry.Type).Type;
            if (SymbolEqualityComparer.Default.Equals(symbol, componentMarker)) return true;
        }
        return false;
    }

    private static void ValidateComponentShape(ClassDeclarationSyntax declaration)
    {
        var unsupported = declaration switch
        {
            { Parent: BaseTypeDeclarationSyntax } => "嵌套",
            { TypeParameterList: not null } => "泛型",
            _ when declaration.Modifiers.Any(SyntaxKind.PartialKeyword) => "partial 分部",
            _ => null,
        };
        if (unsupported == null) return;

        var identifier = declaration.Identifier;
        var line = identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        throw new CodeGenException(
            $"{declaration.SyntaxTree.FilePath}:{line}: 不支持{unsupported}组件 {identifier.ValueText}，请将所有字段集中在一个顶层、非泛型、非 partial 的组件类中。",
            ExitCodes.SourceValidation);
    }

    private static string? FindUnsupportedPlainTypeShape(BaseTypeDeclarationSyntax typeDecl)
    {
        var shape = PlainDataShape.Validate(typeDecl);
        if (shape != null) return shape;
        if (typeDecl is not TypeDeclarationSyntax dataType) return null;
        if (dataType is StructDeclarationSyntax structDeclaration && structDeclaration.Modifiers.Any(SyntaxKind.ReadOnlyKeyword))
            return "readonly data types require an explicit restore constructor";
        foreach (var field in dataType.Members.OfType<FieldDeclarationSyntax>())
        {
            if (field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword))
                return $"readonly field is not assignable during restore ({field.GetLocation().GetLineSpan().StartLinePosition.Line + 1})";
        }
        var property = dataType.Members.OfType<PropertyDeclarationSyntax>().FirstOrDefault();
        return property is null
            ? null
            : $"properties are not included in field serialization ({property.GetLocation().GetLineSpan().StartLinePosition.Line + 1})";
    }

    private static List<Scanner.RawField> ExtractFields(
        BaseTypeDeclarationSyntax typeDecl, SemanticModel model, bool strict, string path)
    {
        var fields = new List<Scanner.RawField>();

        if (strict && typeDecl is ClassDeclarationSyntax component)
        {
            var unsupported = component.Members.FirstOrDefault(member => member is not FieldDeclarationSyntax);
            if (unsupported != null)
            {
                var memberLine = unsupported.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                throw new CodeGenException(
                    $"组件声明只允许公共可写实例字段，不能忽略 {unsupported.Kind()}：{path}:{memberLine}",
                    ExitCodes.SourceValidation);
            }
        }

        foreach (var field in typeDecl.ChildNodes().OfType<FieldDeclarationSyntax>())
        {
            var line = field.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            var isPublic = field.Modifiers.Any(SyntaxKind.PublicKeyword);
            var isStaticOrConst = field.Modifiers.Any(SyntaxKind.ConstKeyword) || field.Modifiers.Any(SyntaxKind.StaticKeyword);

            if (strict && !isPublic)
            {
                var declared = string.Join(", ", field.Declaration.Variables.Select(v => v.Identifier.ValueText));
                throw new CodeGenException(
                    $"无法解析的字段行（非 public / 修饰符不支持）：{path}:{line}: {declared}", ExitCodes.SourceValidation);
            }
            if (strict && (isStaticOrConst || field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)))
            {
                throw new CodeGenException($"组件需要可写实例字段，不允许 const/static/readonly：{path}:{line}: {field.Declaration}", ExitCodes.SourceValidation);
            }
            if (!isPublic || isStaticOrConst) continue; // 普通类型宽松：只取公共实例字段

            foreach (var variable in field.Declaration.Variables)
            {
                var declaredSymbol = model.GetDeclaredSymbol(variable) as IFieldSymbol;
                if (strict)
                {
                    var reason = FieldTypeIssue(declaredSymbol?.Type);
                    if (reason != null)
                    {
                        var fieldLine = variable.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                        throw new CodeGenException(
                            $"{path}:{fieldLine}: 组件字段 {variable.Identifier.ValueText} 的类型 {field.Declaration.Type} {reason}。",
                            ExitCodes.SourceValidation);
                    }
                }
                var typeFqn = declaredSymbol is not null
                    ? declaredSymbol.Type.ToDisplayString(FqnFormat)
                    : field.Declaration.Type.ToString();
                fields.Add(new Scanner.RawField(typeFqn, variable.Identifier.ValueText, path, line));
            }
        }

        return fields;
    }

    private static string? FieldTypeIssue(ITypeSymbol? type)
    {
        switch (type)
        {
            case IErrorTypeSymbol { CandidateReason: CandidateReason.Ambiguous }:
                return "存在歧义，请使用限定名或别名";
            case null:
            case IErrorTypeSymbol:
                return "无法解析，请检查类型声明、using 和扫描依赖";
            case IArrayTypeSymbol array:
                return FieldTypeIssue(array.ElementType);
            case IPointerTypeSymbol pointer:
                return FieldTypeIssue(pointer.PointedAtType) ?? "是指针，生成的组件 API 不支持 unsafe 类型";
            case IFunctionPointerTypeSymbol function:
                foreach (var parameter in function.Signature.Parameters)
                    if (FieldTypeIssue(parameter.Type) is { } parameterError) return parameterError;
                return FieldTypeIssue(function.Signature.ReturnType) ?? "是函数指针，生成的组件 API 不支持 unsafe 类型";
            case INamedTypeSymbol named:
                if (named.IsRefLikeType) return "是 ref struct，不能存储在组件类中";
                for (var current = named; current != null; current = current.ContainingType)
                {
                    if (current.DeclaredAccessibility != Accessibility.Public || current.IsFileLocal)
                        return $"包含非公开类型 {current.Name}，请确保字段类型及其外层类型均为 public";
                    foreach (var argument in current.TypeArguments)
                        if (FieldTypeIssue(argument) is { } issue) return issue;
                }
                break;
        }
        return null;
    }

    private static HashSet<string> AttributesOf(BaseTypeDeclarationSyntax typeDecl, SemanticModel model)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var list in typeDecl.AttributeLists)
        {
            foreach (var attr in list.Attributes)
            {
                var name = attr.Name.ToString();
                if (name.EndsWith("Attribute", StringComparison.Ordinal)) name = name[..^"Attribute".Length];
                if (model.GetSymbolInfo(attr).Symbol is IMethodSymbol constructor)
                {
                    if (constructor.ContainingType.Name is "EntitasBlob" or "EntitasBlobAttribute")
                        name = "EntitasBlob";
                    else if (name == "EntitasBlob")
                        continue;
                }
                result.Add(name);
            }
        }
        return result;
    }

    private static List<string> UsingsOf(CompilationUnitSyntax root) =>
        root.Usings
            .Where(u => u.Alias is null && u.GlobalKeyword.IsKind(SyntaxKind.None) && u.StaticKeyword.IsKind(SyntaxKind.None))
            .Select(u => u.Name!.ToString())
            .ToList();

    private static string ReadFile(string path, ScanMetrics? metrics)
    {
        metrics?.Timer.Restart();
        var text = File.ReadAllText(path);
        if (metrics != null) metrics.Read += metrics.Timer.Elapsed;
        return text;
    }

    private static SyntaxTree ParseFile(string path, string text, ScanMetrics? metrics)
    {
        metrics?.Timer.Restart();
        var tree = CSharpSyntaxTree.ParseText(text, path: path);
        if (metrics != null) metrics.Parse += metrics.Timer.Elapsed;
        return tree;
    }

    private static IEnumerable<SyntaxTree> BuildClosure(IReadOnlyList<SyntaxTree> componentTrees, IReadOnlyList<string> sourceDirs, ScanMetrics? metrics)
    {
        var roots = componentTrees.Select(tree => tree.GetCompilationUnitRoot()).ToList();
        var globals = roots.SelectMany(root => root.Usings)
            .Where(import => import.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)).ToList();
        var wanted = new HashSet<(string Name, int Arity)>();
        foreach (var field in roots.SelectMany(root => root.DescendantNodes().OfType<FieldDeclarationSyntax>()))
        {
            var names = TypeReferences(field.Declaration.Type).ToList();
            if (names.Count == 0) continue;
            var scopes = NamespaceScopes(field).ToList();
            var imports = field.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().SelectMany(scope => scope.Usings)
                .Concat(field.SyntaxTree.GetCompilationUnitRoot().Usings).Concat(globals);
            var prefixes = new HashSet<string>(scopes, StringComparer.Ordinal);
            foreach (var import in imports)
            {
                if (import.Alias is { } alias)
                {
                    var key = alias.Name.Identifier.ValueText;
                    foreach (var (name, arity) in names)
                    {
                        if (name == key)
                        {
                            foreach (var reference in TypeReferences(import.NamespaceOrType))
                                foreach (var scope in scopes) wanted.Add((scope + reference.Name, reference.Arity));
                        }
                        else if (name.StartsWith(key + ".", StringComparison.Ordinal) && import.Name is { } target)
                        {
                            foreach (var scope in scopes) wanted.Add((scope + NameOf(target) + name[key.Length..], arity));
                        }
                    }
                }
                else if (import.Name is { } imported)
                {
                    foreach (var scope in scopes) prefixes.Add(scope + NameOf(imported) + ".");
                }
            }
            foreach (var (name, arity) in names)
                foreach (var prefix in prefixes) wanted.Add((prefix + name, arity));
        }
        if (wanted.Count == 0) yield break;

        var shortNames = wanted.Select(item => item.Name[(item.Name.LastIndexOf('.') + 1)..]).Distinct(StringComparer.Ordinal).ToArray();
        var possibleNames = SearchValues.Create([.. shortNames, @"\u", @"\U"], StringComparison.Ordinal);
        var candidates = string.Join("|", shortNames.Select(Regex.Escape));
        var filter = new Regex(@"\b(?:class|struct|interface|enum|record)\s*(?:@?(?:" + candidates + @")\b|[/#])|\bdelegate\b|\\[uU]",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };
        foreach (var paths in DependencyPaths(componentTrees, sourceDirs).Chunk(256))
        {
            var results = new (string? Text, TimeSpan Read, TimeSpan Filter, Exception? Error)[paths.Length];
            void Prefilter(int index)
            {
                var start = metrics == null ? 0 : Stopwatch.GetTimestamp();
                string text;
                try
                {
                    text = File.ReadAllText(paths[index]);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    results[index].Error = error;
                    return;
                }
                var readEnd = metrics == null ? 0 : Stopwatch.GetTimestamp();
                if (text.AsSpan().ContainsAny(possibleNames) && filter.IsMatch(text)) results[index].Text = text;
                if (metrics == null) return;
                results[index].Read = Stopwatch.GetElapsedTime(start, readEnd);
                results[index].Filter = Stopwatch.GetElapsedTime(readEnd);
            }

            metrics?.Timer.Restart();
            if (paths.Length < 32 || options.MaxDegreeOfParallelism == 1)
            {
                for (var index = 0; index < paths.Length; index++) Prefilter(index);
            }
            else
            {
                Parallel.For(0, paths.Length, options, Prefilter);
            }
            if (metrics != null) metrics.DependencyPrefilterElapsed += metrics.Timer.Elapsed;

            for (var index = 0; index < paths.Length; index++)
            {
                var result = results[index];
                if (result.Error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(result.Error);
                if (metrics != null)
                {
                    metrics.Read += result.Read;
                    metrics.Filter += result.Filter;
                    metrics.DependencyFilesRead++;
                }
                if (result.Text == null) continue;
                var tree = ParseFile(paths[index], result.Text, metrics);
                metrics?.Timer.Restart();
                var include = DeclaresWantedType(tree.GetCompilationUnitRoot().Members, "", wanted);
                if (metrics != null)
                {
                    metrics.Filter += metrics.Timer.Elapsed;
                    metrics.CandidatesParsed++;
                }
                if (include) yield return tree;
            }
        }
    }

    private static IEnumerable<string> DependencyPaths(IReadOnlyList<SyntaxTree> componentTrees, IReadOnlyList<string> sourceDirs)
    {
        var visited = componentTrees.Select(tree => tree.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>(sourceDirs.Select(DependencyRoot).Distinct(StringComparer.OrdinalIgnoreCase));
        while (pending.TryDequeue(out var directory))
        {
            if (!visited.Add(directory)) continue;
            foreach (var sub in Directory.EnumerateDirectories(directory))
            {
                if (!SkipDirs.Contains(Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase)) pending.Enqueue(sub);
            }
            foreach (var path in Directory.EnumerateFiles(directory, "*.cs"))
            {
                if (visited.Add(path)) yield return path;
            }
        }
    }

    private static IEnumerable<(string Name, int Arity)> TypeReferences(TypeSyntax type)
    {
        foreach (var name in type.DescendantNodesAndSelf().OfType<NameSyntax>())
        {
            if (name.Parent is NameSyntax) continue;
            var last = name switch
            {
                QualifiedNameSyntax qualified => qualified.Right,
                AliasQualifiedNameSyntax alias => alias.Name,
                _ => (SimpleNameSyntax)name,
            };
            yield return (NameOf(name), last.Arity);
        }
    }

    private static string DependencyRoot(string sourceDir)
    {
        var source = new DirectoryInfo(sourceDir);
        for (var current = source; current != null; current = current.Parent)
        {
            var marker = Path.Combine(current.FullName, ".git");
            if (current.Name.Equals("Packages", StringComparison.OrdinalIgnoreCase) || Directory.Exists(marker) || File.Exists(marker))
                return current.FullName;
        }
        return source.FullName;
    }

    private static string NameOf(NameSyntax name) => name switch
    {
        QualifiedNameSyntax qualified => NameOf(qualified.Left) + "." + qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias when alias.Alias.Identifier.ValueText == "global" => alias.Name.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Alias.Identifier.ValueText + "." + alias.Name.Identifier.ValueText,
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        _ => name.ToString(),
    };

    private static IEnumerable<string> NamespaceScopes(SyntaxNode node)
    {
        var prefix = "";
        yield return prefix;
        foreach (var scope in node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse())
        {
            foreach (var part in NameOf(scope.Name).Split('.'))
            {
                prefix += part + ".";
                yield return prefix;
            }
        }
    }

    private static bool DeclaresWantedType(SyntaxList<MemberDeclarationSyntax> members, string prefix,
        HashSet<(string Name, int Arity)> wanted)
    {
        foreach (var member in members)
        {
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax scope:
                    if (DeclaresWantedType(scope.Members, prefix + NameOf(scope.Name) + ".", wanted)) return true;
                    break;
                case BaseTypeDeclarationSyntax type when !type.Modifiers.Any(SyntaxKind.FileKeyword):
                    var fullName = prefix + type.Identifier.ValueText;
                    var data = type as TypeDeclarationSyntax;
                    if (wanted.Contains((fullName, data?.Arity ?? 0))) return true;
                    if (data != null && DeclaresWantedType(data.Members, fullName + ".", wanted)) return true;
                    break;
                case DelegateDeclarationSyntax callback when !callback.Modifiers.Any(SyntaxKind.FileKeyword):
                    if (wanted.Contains((prefix + callback.Identifier.ValueText, callback.Arity))) return true;
                    break;
            }
        }
        return false;
    }
}
