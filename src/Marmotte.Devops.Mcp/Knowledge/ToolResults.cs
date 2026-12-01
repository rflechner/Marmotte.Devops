namespace Marmotte.Devops.Mcp.Knowledge;

internal sealed record KnowledgeHit(string Id, string Kind, string Name, string Summary, string ReadWith,
    IReadOnlyList<string> MatchedMembers);
internal sealed record SearchResult(IReadOnlyList<KnowledgeHit> Results, int TotalResults);

internal sealed record KnowledgeSection(string Kind, string Name, string Text, string? Id = null,
    string? DeclaredOn = null, int Part = 1, int Parts = 1);

internal sealed record KnowledgePage
{
    public string Status { get; init; } = "ok";
    public string? Message { get; init; }
    public string? Id { get; init; }
    public string? Title { get; init; }
    public string? Version { get; init; }
    public string? Namespace { get; init; }
    public string? Signature { get; init; }
    public IReadOnlyList<SourceLocation> Sources { get; init; } = [];
    public IReadOnlyList<KnowledgeSection> Sections { get; init; } = [];
    public string? NextCursor { get; init; }
}
