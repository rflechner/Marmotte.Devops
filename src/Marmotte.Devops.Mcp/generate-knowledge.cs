#!/usr/bin/env dotnet
#:property PublishAot=false
#:package Microsoft.Build.Framework ExcludeAssets=runtime PrivateAssets=all
#:package Microsoft.NET.StringTools ExcludeAssets=runtime PrivateAssets=all
#:package Microsoft.Build.Locator
#:package Microsoft.CodeAnalysis.CSharp.Workspaces
#:package Microsoft.CodeAnalysis.Workspaces.MSBuild
#:include Knowledge/KnowledgeModels.cs

using Marmotte.Devops.Mcp.Knowledge;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.MSBuild;

var repository = Path.GetFullPath(Path.Combine(ScriptDirectory(), "..", ".."));
var output = Path.Combine(repository, "artefacts", "mcp", "knowledge.json");
string? version = null;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--output" when i + 1 < args.Length:
            output = Path.GetFullPath(args[++i]);
            break;
        case "--version" when i + 1 < args.Length:
            version = args[++i];
            break;
        case "--help" or "-h":
            PrintUsage();
            return 0;
        default:
            Console.Error.WriteLine($"Unknown or incomplete argument: {args[i]}");
            PrintUsage();
            return 1;
    }
}

try
{
    // Register before entering any method that uses MSBuildWorkspace.
    MSBuildLocator.RegisterDefaults();
    await KnowledgeGenerator.GenerateAsync(repository, output, version);
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Knowledge generation failed: {exception.Message}");
    return 1;
}

static string ScriptDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

static void PrintUsage() => Console.WriteLine("""
    Usage: dotnet run --file src/Marmotte.Devops.Mcp/generate-knowledge.cs -- [options]

      --output PATH     Output JSON file (default: artefacts/mcp/knowledge.json).
      --version VERSION Override the library version used by the documentation build.
      --help            Show this help.

    Restore Marmotte.Devops.slnx before running the generator.
    """);

internal static class KnowledgeGenerator
{
    private static readonly string[] ProjectNames =
        ["Marmotte.Devops", "Marmotte.Devops.Build", "Marmotte.Devops.Deploy", "Marmotte.Deploy.Unix", "Marmotte.Devops.Ai"];

    private static readonly SymbolDisplayFormat SignatureFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints,
        memberOptions: SymbolDisplayMemberOptions.IncludeAccessibility | SymbolDisplayMemberOptions.IncludeModifiers |
            SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeContainingType |
            SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeConstantValue |
            SymbolDisplayMemberOptions.IncludeRef,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName |
            SymbolDisplayParameterOptions.IncludeDefaultValue | SymbolDisplayParameterOptions.IncludeParamsRefOut |
            SymbolDisplayParameterOptions.IncludeExtensionThis,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        kindOptions: SymbolDisplayKindOptions.IncludeTypeKeyword,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes |
            SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers |
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    internal static async Task GenerateAsync(string repository, string output, string? version)
    {
        var properties = new Dictionary<string, string> { ["Configuration"] = "Release" };
        if (version is not null)
            properties["Version"] = version;

        using var workspace = MSBuildWorkspace.Create(properties);
        foreach (var name in ProjectNames)
        {
            var path = Path.Combine(repository, "src", name, name + ".csproj");
            if (!workspace.CurrentSolution.Projects.Any(project => project.FilePath == path))
                await workspace.OpenProjectAsync(path);
        }

        var failures = workspace.Diagnostics.Where(diagnostic => diagnostic.Kind == WorkspaceDiagnosticKind.Failure).ToArray();
        if (failures.Length > 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, failures.Select(diagnostic => diagnostic.Message)));

        var projects = new List<KnowledgeProject>();
        var entries = new List<KnowledgeEntry>();
        var implementations = new List<MethodImplementation>();
        var warnings = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in ProjectNames)
        {
            var project = workspace.CurrentSolution.Projects.Single(project => project.Name == name);
            var compilation = await project.GetCompilationAsync()
                ?? throw new InvalidOperationException($"Cannot compile {name}.");
            var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length > 0)
                throw new InvalidOperationException($"Cannot extract {name}. Restore the solution and fix compilation errors first.\n" +
                    string.Join(Environment.NewLine, errors.Take(20).Select(error => error.ToString())));

            var informationalVersion = compilation.Assembly.GetAttributes()
                .FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == "System.Reflection.AssemblyInformationalVersionAttribute")
                ?.ConstructorArguments.FirstOrDefault().Value as string;
            projects.Add(new(name, informationalVersion ?? compilation.Assembly.Identity.Version.ToString(), Relative(repository, project.FilePath!)));

            var documentation = new DocumentationReader(compilation, warnings);
            var sourceFiles = project.Documents.Select(document => document.FilePath)
                .OfType<string>().Where(path => !IsBuildOutput(Relative(repository, path))).ToHashSet(StringComparer.Ordinal);
            foreach (var symbol in PublicSymbols(compilation.Assembly.GlobalNamespace, sourceFiles))
            {
                var id = symbol.GetDocumentationCommentId();
                if (id is null)
                    continue;

                var sources = symbol.Locations.Where(location => location.IsInSource && sourceFiles.Contains(location.SourceTree!.FilePath))
                    .Select(location => location.GetLineSpan())
                    .Select(span => new SourceLocation(Relative(repository, span.Path), span.StartLinePosition.Line + 1))
                    .Distinct().OrderBy(source => source.Path, StringComparer.Ordinal).ThenBy(source => source.Line).ToArray();
                entries.Add(new KnowledgeEntry(id, symbol is INamedTypeSymbol ? "type" : symbol.Kind.ToString().ToLowerInvariant(), symbol.ToDisplayString(), sources)
                {
                    Project = name,
                    Namespace = symbol.ContainingNamespace.ToDisplayString(),
                    Name = SymbolName(symbol),
                    Signature = Signature(symbol, sourceFiles),
                    ContainingTypeId = symbol.ContainingType?.GetDocumentationCommentId(),
                    BaseType = (symbol as INamedTypeSymbol)?.BaseType?.ToDisplayString(),
                    BaseTypeId = (symbol as INamedTypeSymbol)?.BaseType?.OriginalDefinition.GetDocumentationCommentId(),
                    Interfaces = (symbol as INamedTypeSymbol)?.Interfaces.Select(type => type.ToDisplayString()).ToArray(),
                    RelatedIds = RelatedTypes(symbol).Select(type => type.OriginalDefinition.GetDocumentationCommentId())
                        .OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray(),
                    Documentation = documentation.Read(symbol)
                });
            }
            ExtractImplementations(compilation, sourceFiles, repository, name, implementations);
        }

        AddDocuments(repository, entries);
        if (entries.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count() != entries.Count)
            throw new InvalidOperationException("The knowledge index contains duplicate entry IDs.");
        var implementationIds = implementations.Select(method => method.Id).ToHashSet(StringComparer.Ordinal);
        var knowledge = new KnowledgeBase(2, projects, entries.OrderBy(entry => entry.Id, StringComparer.Ordinal).ToArray(), warnings.ToArray(),
            implementations.OrderBy(method => method.Id, StringComparer.Ordinal)
                .Select(method => method with { Calls = method.Calls.Where(implementationIds.Contains).ToArray() }).ToArray());
        var json = JsonSerializer.Serialize(knowledge, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = true
        }) + "\n";

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        // Replace the previous index only after all projects have been extracted successfully.
        var temporary = output + ".tmp";
        await File.WriteAllTextAsync(temporary, json, new UTF8Encoding(false));
        File.Move(temporary, output, overwrite: true);
        foreach (var warning in warnings)
            Console.Error.WriteLine($"Warning: {warning}");
        Console.WriteLine($"Wrote {entries.Count(entry => entry.Project is not null)} API entries and {entries.Count(entry => entry.Project is null)} documents to {output}.");
    }

    private static string SymbolName(ISymbol symbol) => symbol is INamedTypeSymbol ? symbol.ToDisplayString() :
        $"{symbol.ContainingType.ToDisplayString()}.{symbol.Name}";

    private static IEnumerable<INamedTypeSymbol> RelatedTypes(ISymbol symbol)
    {
        IEnumerable<ITypeSymbol> types = symbol switch
        {
            IMethodSymbol method => method.Parameters.Select(parameter => parameter.Type).Append(method.ReturnType),
            IPropertySymbol property => [property.Type],
            IFieldSymbol field => [field.Type],
            _ => []
        };
        return types.SelectMany(ExpandType).Where(type => ProjectNames.Contains(type.ContainingAssembly.Name));

        static IEnumerable<INamedTypeSymbol> ExpandType(ITypeSymbol type) => type switch
        {
            IArrayTypeSymbol array => ExpandType(array.ElementType),
            INamedTypeSymbol named => new[] { named }.Concat(named.TypeArguments.SelectMany(ExpandType)),
            _ => []
        };
    }

    private static void ExtractImplementations(Compilation compilation, HashSet<string> sourceFiles,
        string repository, string project, List<MethodImplementation> implementations)
    {
        foreach (var tree in compilation.SyntaxTrees.Where(tree => sourceFiles.Contains(tree.FilePath)))
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
            {
                if (declaration.Body is null && declaration.ExpressionBody is null)
                    continue;
                if (model.GetDeclaredSymbol(declaration) is not IMethodSymbol symbol || symbol.GetDocumentationCommentId() is not { } id)
                    continue;
                var span = declaration.GetLocation().GetLineSpan();
                var lines = declaration.ToString().ReplaceLineEndings("\n").Split('\n');
                for (var line = 1; line < lines.Length; line++)
                {
                    var indentation = Math.Min(span.StartLinePosition.Character, lines[line].TakeWhile(char.IsWhiteSpace).Count());
                    lines[line] = lines[line][indentation..];
                }
                var calls = declaration.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Select(invocation => model.GetSymbolInfo(invocation).Symbol as IMethodSymbol)
                    .OfType<IMethodSymbol>().Select(method => (method.ReducedFrom ?? method).OriginalDefinition.GetDocumentationCommentId())
                    .OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray();
                implementations.Add(new(id, SymbolName(symbol), project, symbol.ContainingNamespace.ToDisplayString(),
                    symbol.ToDisplayString(SignatureFormat), string.Join('\n', lines),
                    new SourceLocation(Relative(repository, tree.FilePath), span.StartLinePosition.Line + 1), calls));
            }
        }
    }

    private static IEnumerable<ISymbol> PublicSymbols(INamespaceOrTypeSymbol container, HashSet<string> sourceFiles)
    {
        foreach (var member in container.GetMembers())
        {
            if (member is INamespaceSymbol childNamespace)
            {
                foreach (var symbol in PublicSymbols(childNamespace, sourceFiles))
                    yield return symbol;
                continue;
            }

            if (member.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal) ||
                !member.Locations.Any(location => location.IsInSource && sourceFiles.Contains(location.SourceTree!.FilePath)))
                continue;

            // Positional record properties/constructors have explicit declarations; synthesized equality helpers do not.
            if (member.IsImplicitlyDeclared)
                continue;
            if (member is IMethodSymbol method && method.MethodKind is not
                (MethodKind.Ordinary or MethodKind.Constructor or MethodKind.UserDefinedOperator or MethodKind.Conversion))
                continue;

            yield return member;
            if (member is INamedTypeSymbol type)
                foreach (var symbol in PublicSymbols(type, sourceFiles))
                    yield return symbol;
        }
    }

    private static string Signature(ISymbol symbol, HashSet<string> sourceFiles)
    {
        // Type headers preserve primary constructors and union cases that symbol display omits.
        if (symbol is INamedTypeSymbol && symbol.DeclaringSyntaxReferences
            .Where(reference => sourceFiles.Contains(reference.SyntaxTree.FilePath))
            .OrderBy(reference => reference.SyntaxTree.FilePath, StringComparer.Ordinal)
            .FirstOrDefault()?.GetSyntax() is BaseTypeDeclarationSyntax declaration)
        {
            var end = declaration.OpenBraceToken.IsMissing || declaration.OpenBraceToken.RawKind == 0
                ? declaration.SemicolonToken.SpanStart : declaration.OpenBraceToken.SpanStart;
            if (end > declaration.SpanStart)
                return declaration.SyntaxTree.GetText().ToString(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(declaration.SpanStart, end))
                    .ReplaceLineEndings("\n").Trim();
        }
        return symbol.ToDisplayString(SignatureFormat);
    }

    private static void AddDocuments(string repository, List<KnowledgeEntry> entries)
    {
        var guides = Directory.EnumerateFiles(Path.Combine(repository, "docs"), "*.md")
            .Concat(Directory.EnumerateFiles(Path.Combine(repository, "samples"), "README.md", SearchOption.AllDirectories))
            .Append(Path.Combine(repository, "README.md"));
        var examples = Directory.EnumerateFiles(Path.Combine(repository, "samples"), "*.cs", SearchOption.AllDirectories)
            .Concat(new[] { "build.cs", "deploy-ssh.cs", "deploy-winrm.cs", "deploy-service.cs" }.Select(path => Path.Combine(repository, path)));

        foreach (var path in guides.Concat(examples).Order(StringComparer.Ordinal))
        {
            var relative = Relative(repository, path);
            if (IsBuildOutput(relative))
                continue;
            var content = File.ReadAllText(path).ReplaceLineEndings("\n");
            var isGuide = Path.GetExtension(path) == ".md";
            var title = isGuide ? content.Split('\n').FirstOrDefault(line => line.StartsWith("# "))?[2..].Trim() : null;
            entries.Add(new KnowledgeEntry($"{(isGuide ? "guide" : "sample")}:{relative}", isGuide ? "guide" : "sample", title ?? relative,
                [new SourceLocation(relative, 1)]) { Content = content });
        }
    }

    private static string Relative(string repository, string path) => Path.GetRelativePath(repository, path).Replace('\\', '/');

    private static bool IsBuildOutput(string path) => path.Split('/').Any(part =>
        part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase));
}

internal sealed class DocumentationReader(Compilation compilation, SortedSet<string> warnings)
{
    private readonly Dictionary<ISymbol, XElement> cache = new(SymbolEqualityComparer.Default);

    internal ApiDocumentation Read(ISymbol symbol)
    {
        var xml = Resolve(symbol, new HashSet<ISymbol>(SymbolEqualityComparer.Default));
        return new ApiDocumentation(
            Section(xml, "summary"), Section(xml, "remarks"), Section(xml, "returns") ?? Section(xml, "return"), Section(xml, "value"),
            NamedSections(xml, "param"), NamedSections(xml, "typeparam"),
            xml.Elements("example").Select(Render).ToArray(),
            xml.Elements("exception").Select(element => new DocumentationReference((string?)element.Attribute("cref"), Render(element))).ToArray(),
            xml.Elements("seealso").Select(element => new DocumentationReference((string?)element.Attribute("cref") ?? (string?)element.Attribute("href"), Render(element))).ToArray(),
            xml.ToString(SaveOptions.DisableFormatting));
    }

    private XElement Resolve(ISymbol symbol, HashSet<ISymbol> visiting)
    {
        if (cache.TryGetValue(symbol, out var cached))
            return new XElement(cached);
        if (!visiting.Add(symbol))
            throw new InvalidOperationException($"Documentation inheritance cycle at {symbol.GetDocumentationCommentId()}.");

        var comment = symbol.GetDocumentationCommentXml(expandIncludes: true);
        var xml = string.IsNullOrWhiteSpace(comment) ? new XElement("member") : XElement.Parse(comment, LoadOptions.PreserveWhitespace);
        foreach (var inherited in xml.Descendants("inheritdoc").ToArray())
        {
            if (inherited.Parent != xml || inherited.Attribute("path") is not null)
                throw new NotSupportedException($"Nested inheritdoc and inheritdoc paths are not supported: {symbol.GetDocumentationCommentId()}.");

            var reference = (string?)inherited.Attribute("cref");
            var target = reference is null ? InheritedSymbol(symbol) :
                DocumentationCommentId.GetFirstSymbolForDeclarationId(reference, compilation);
            if (target is null)
            {
                warnings.Add($"Unresolved inheritdoc on {symbol.GetDocumentationCommentId()}: {reference ?? "no base or interface member"}.");
                continue;
            }

            var parent = Resolve(target, visiting);
            if (!parent.Elements().Any())
            {
                warnings.Add($"No documentation available for inherited member {target.GetDocumentationCommentId()} (used by {symbol.GetDocumentationCommentId()}).");
                continue;
            }

            var localKeys = xml.Elements().Select(SectionKey).ToHashSet(StringComparer.Ordinal);
            foreach (var element in parent.Elements())
            {
                // Local parameter descriptions and remarks take precedence over inherited sections.
                if (!localKeys.Contains(SectionKey(element)))
                    xml.Add(new XElement(element));
            }
            inherited.Remove();
        }

        visiting.Remove(symbol);
        cache[symbol] = new XElement(xml);
        return xml;
    }

    private static ISymbol? InheritedSymbol(ISymbol symbol)
    {
        var overridden = symbol switch
        {
            IMethodSymbol method => (ISymbol?)method.OverriddenMethod,
            IPropertySymbol property => property.OverriddenProperty,
            IEventSymbol @event => @event.OverriddenEvent,
            INamedTypeSymbol type => type.BaseType,
            _ => null
        };
        if (overridden is not null)
            return overridden;
        return symbol.ContainingType?.AllInterfaces.SelectMany(type => type.GetMembers())
            .FirstOrDefault(member => SymbolEqualityComparer.Default.Equals(symbol.ContainingType.FindImplementationForInterfaceMember(member), symbol));
    }

    private static string SectionKey(XElement element) =>
        $"{element.Name}:{(string?)element.Attribute("name") ?? (string?)element.Attribute("cref") ?? (string?)element.Attribute("href")}";

    private static string? Section(XElement xml, string name) => xml.Element(name) is { } element ? Render(element) : null;

    private static Dictionary<string, string> NamedSections(XElement xml, string name) => xml.Elements(name)
        .Where(element => element.Attribute("name") is not null)
        .ToDictionary(element => (string)element.Attribute("name")!, Render, StringComparer.Ordinal);

    private static string Render(XElement element)
    {
        var text = string.Concat(element.Nodes().Select(RenderNode));
        return Regex.Replace(text, @"\n(?:[ \t]*\n)+", "\n\n").Trim();
    }

    private static string RenderNode(XNode node)
    {
        if (node is XText text)
            return Regex.Replace(text.Value, @"\s+", " ");
        if (node is not XElement element)
            return "";
        var textContent = Render(element);
        return element.Name.LocalName switch
        {
            "code" => "\n\n```csharp\n" + element.Value.ReplaceLineEndings("\n").Trim('\r', '\n') + "\n```\n\n",
            "c" => $"`{textContent}`",
            "see" => textContent.Length > 0 ? textContent : $"`{(string?)element.Attribute("langword") ?? (string?)element.Attribute("cref") ?? (string?)element.Attribute("href")}`",
            "paramref" or "typeparamref" => $"`{(string?)element.Attribute("name")}`",
            "para" => $"\n\n{textContent}\n\n",
            "br" => "\n",
            "item" => $"\n- {textContent}",
            _ => textContent
        };
    }
}
