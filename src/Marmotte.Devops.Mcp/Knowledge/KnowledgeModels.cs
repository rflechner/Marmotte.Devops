namespace Marmotte.Devops.Mcp.Knowledge;

internal sealed record KnowledgeBase(int SchemaVersion, IReadOnlyList<KnowledgeProject> Projects,
    IReadOnlyList<KnowledgeEntry> Entries, IReadOnlyList<string> Warnings, IReadOnlyList<MethodImplementation> Implementations);
internal sealed record KnowledgeProject(string Name, string Version, string Source);
internal sealed record SourceLocation(string Path, int Line);
internal sealed record DocumentationReference(string? Target, string Text);
internal sealed record ApiDocumentation(string? Summary, string? Remarks, string? Returns, string? Value,
    IReadOnlyDictionary<string, string> Parameters, IReadOnlyDictionary<string, string> TypeParameters,
    IReadOnlyList<string> Examples, IReadOnlyList<DocumentationReference> Exceptions, IReadOnlyList<DocumentationReference> SeeAlso, string Xml);
internal sealed record KnowledgeEntry(string Id, string Kind, string Title, IReadOnlyList<SourceLocation> Sources)
{
    public string? Project { get; init; }
    public string? Namespace { get; init; }
    public string? Name { get; init; }
    public string? Signature { get; init; }
    public string? ContainingTypeId { get; init; }
    public string? BaseType { get; init; }
    public string? BaseTypeId { get; init; }
    public IReadOnlyList<string>? Interfaces { get; init; }
    public IReadOnlyList<string> RelatedIds { get; init; } = [];
    public ApiDocumentation? Documentation { get; init; }
    public string? Content { get; init; }
}

internal sealed record MethodImplementation(string Id, string Name, string Project, string Namespace,
    string Signature, string Code, SourceLocation Source, IReadOnlyList<string> Calls);
