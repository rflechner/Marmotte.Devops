using System.ComponentModel;
using Marmotte.Devops.Mcp.Knowledge;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Mcp;

[McpServerToolType]
internal sealed class KnowledgeTools(KnowledgeStore knowledge)
{
    [McpServerTool(Name = "get_started", ReadOnly = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Start here when unfamiliar with Marmotte.Devops: prerequisites, a minimal build script, conventions, and links to further documentation. Reads the bundled library version.")]
    public KnowledgePage GetStarted() => knowledge.GetStarted();

    [McpServerTool(Name = "search_docs", ReadOnly = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Find Marmotte.Devops APIs, guides, and examples by task or symbol. Accepts English terms and common French aliases. Returns short ranked results, grouping options by their declaring type. Use get_api for API results and read_doc for guide/sample IDs.")]
    public SearchResult SearchDocs(
        [Description("Task or symbol, for example 'Dotnet.Publish', 'publish project', or 'envoyer fichiers ssh'. Maximum 300 characters.")] string query,
        [Description("Maximum number of results, from 1 to 10. Defaults to 5.")] int limit = 5) => knowledge.Search(query, limit);

    [McpServerTool(Name = "get_api", ReadOnly = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read an exact Marmotte.Devops API name or ID, including parameters, related types, and inherited members. Short names such as Dotnet.Publish are accepted. Overloads return candidate IDs. Set include_code=true to inspect source; follow called_method IDs to inspect private helpers. Code is documentation only, never executed. Follow nextCursor with identical arguments until null for complete results.")]
    public KnowledgePage GetApi(
        [Description("Short or fully qualified API name, or an exact ID returned by these tools. Implementation-only helpers require an exact called_method ID and include_code=true.")] string symbol,
        [Description("Include source code and references to called methods. False keeps the result focused on public documentation.")] bool include_code = false,
        [Description("Continuation returned as nextCursor. Keep symbol and include_code unchanged when continuing.")] string? cursor = null)
        => knowledge.GetApi(symbol, include_code, cursor);

    [McpServerTool(Name = "read_doc", ReadOnly = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read a guide or C# sample found by search_docs. Long documents are returned as ordered parts; follow nextCursor with the same ID to read the rest. Join part text in order to recover complete code examples.")]
    public KnowledgePage ReadDoc(
        [Description("Exact guide: or sample: ID returned by search_docs or get_started.")] string id,
        [Description("Continuation returned as nextCursor, keeping the same ID.")] string? cursor = null) => knowledge.ReadDoc(id, cursor);
}
