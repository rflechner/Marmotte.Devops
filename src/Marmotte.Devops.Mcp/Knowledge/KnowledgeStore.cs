using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Marmotte.Devops.Mcp.Knowledge;

internal sealed class KnowledgeStore
{
    private const int PageCharacters = 7000;
    private const int SectionCharacters = 1800;
    private readonly Dictionary<string, KnowledgeEntry> entries;
    private readonly Dictionary<string, MethodImplementation> implementations;
    private readonly Dictionary<string, string> versions;
    private readonly ILookup<string, KnowledgeEntry> members;
    private readonly SearchDocument[] documents;
    private readonly string indexHash;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "of", "to", "for", "with", "and", "in", "how", "using", "create",
        "comment", "un", "une", "des", "le", "la", "les", "de", "du", "pour", "avec", "faire", "creer", "et", "en"
    };

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["publier"] = "publish", ["publication"] = "publish", ["publishing"] = "publish",
        ["deployer"] = "deploy", ["deploiement"] = "deploy", ["deployment"] = "deploy",
        ["copier"] = "upload", ["envoyer"] = "upload", ["televerser"] = "upload",
        ["fichier"] = "files", ["fichiers"] = "files", ["file"] = "files",
        ["projet"] = "project", ["projets"] = "project", ["projects"] = "project",
        ["targets"] = "target", ["cibles"] = "target", ["cible"] = "target",
        ["dependances"] = "dependencies", ["dependency"] = "dependencies",
        ["compiler"] = "build", ["compilation"] = "build", ["construire"] = "build", ["pipeline"] = "build",
        ["executer"] = "execute", ["execution"] = "execute", ["commande"] = "command", ["commands"] = "command"
    };

    internal KnowledgeStore(KnowledgeBase knowledge)
    {
        if (knowledge.SchemaVersion != 2)
            throw new InvalidOperationException("Unsupported knowledge schema. Regenerate the index with generate-knowledge.cs.");
        entries = knowledge.Entries.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
        implementations = knowledge.Implementations.ToDictionary(method => method.Id, StringComparer.Ordinal);
        versions = knowledge.Projects.ToDictionary(project => project.Name, project => project.Version, StringComparer.Ordinal);
        members = knowledge.Entries.Where(entry => entry.ContainingTypeId is not null).ToLookup(entry => entry.ContainingTypeId!);
        documents = knowledge.Entries.Select(entry => new SearchDocument(entry, Terms(ShortName(entry)),
            Terms(entry.Documentation?.Summary ?? entry.Title),
            Terms(entry.Content ?? string.Join(' ', entry.Documentation?.Parameters.Values ?? [])))).ToArray();
        indexHash = Hash(JsonSerializer.Serialize(knowledge));
    }

    internal static KnowledgeStore LoadEmbedded()
    {
        using var stream = typeof(KnowledgeStore).Assembly.GetManifestResourceStream("Marmotte.Devops.Mcp.knowledge.json")
            ?? throw new InvalidOperationException("The embedded knowledge index is missing. Rebuild the MCP project.");
        var knowledge = JsonSerializer.Deserialize<KnowledgeBase>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("The embedded knowledge index is empty.");
        return new KnowledgeStore(knowledge);
    }

    internal SearchResult Search(string query, int limit = 5)
    {
        query = ValidateText(query, nameof(query), 300);
        if (limit is < 1 or > 10)
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 10.");
        var terms = Terms(query);
        if (terms.Count == 0)
            return new([], 0);

        var ranked = documents.Select(document => (document.Entry, Score: Score(document, query, terms)))
            .Where(item => item.Score > 0).OrderByDescending(item => item.Score).ThenBy(item => item.Entry.Id, StringComparer.Ordinal);
        var groups = ranked.GroupBy(item => GroupId(item.Entry, query))
            .Select(group =>
            {
                var first = group.First();
                var entry = entries.GetValueOrDefault(group.Key) ?? first.Entry;
                return (Score: first.Score, Hit: Hit(entry, group.Where(item => item.Entry.Id != entry.Id)
                    .Select(item => ShortName(item.Entry)).Distinct().Take(3).ToArray()));
            }).OrderByDescending(item => item.Score).ThenBy(item => item.Hit.Id, StringComparer.Ordinal).ToArray();
        return new(groups.Take(limit).Select(item => item.Hit).ToArray(), groups.Length);
    }

    internal KnowledgePage GetApi(string symbol, bool includeCode = false, string? cursor = null)
    {
        symbol = ValidateText(symbol, nameof(symbol), 4096);
        var matches = entries.Values.Where(entry => entry.Project is not null &&
            (entry.Id == symbol || string.Equals(entry.Name, symbol, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(ShortName(entry), symbol, StringComparison.OrdinalIgnoreCase))).ToArray();

        if (matches.Length == 0 && includeCode && implementations.TryGetValue(symbol, out var helper))
        {
            var sections = new List<KnowledgeSection>();
            AddCode(sections, helper);
            return Paginate(new KnowledgePage
            {
                Id = helper.Id, Title = helper.Name, Namespace = helper.Namespace, Signature = helper.Signature,
                Version = versions[helper.Project], Sources = [helper.Source],
                Message = "Implementation detail, not a public API. Follow called_method IDs with include_code=true."
            }, sections, $"api:{symbol}:{includeCode}", cursor);
        }

        if (matches.Length == 0)
            return new KnowledgePage { Status = "not_found", Message = "Use search_docs to find an API name or ID." };
        if (matches.Length > 1)
            return Paginate(new KnowledgePage { Status = "ambiguous", Title = symbol,
                Message = "Several overloads match. Call get_api with an exact ID from these candidates." },
                matches.OrderBy(entry => entry.Id, StringComparer.Ordinal)
                    .Select(entry => new KnowledgeSection("candidate", ShortName(entry), entry.Signature!, entry.Id)).ToList(),
                $"api:{symbol}:{includeCode}", cursor);

        var selected = matches[0];
        var parts = new List<KnowledgeSection>();
        if (selected.Documentation is { } documentation)
        {
            AddText(parts, "summary", "Summary", documentation.Summary);
            foreach (var parameter in documentation.Parameters)
                AddText(parts, "parameter", parameter.Key, parameter.Value);
            foreach (var parameter in documentation.TypeParameters)
                AddText(parts, "type_parameter", parameter.Key, parameter.Value);
            AddText(parts, "returns", "Returns", documentation.Returns);
            AddText(parts, "value", "Value", documentation.Value);
            AddText(parts, "remarks", "Remarks", documentation.Remarks);
            foreach (var exception in documentation.Exceptions)
                AddText(parts, "exception", exception.Target ?? "Exception", exception.Text);
            foreach (var example in documentation.Examples)
                AddText(parts, "example", "Example", example);
        }
        foreach (var id in selected.RelatedIds.Where(entries.ContainsKey))
            parts.Add(new("related_type", ShortName(entries[id]), Preview(entries[id].Documentation?.Summary, 250), id));

        if (selected.Kind == "type")
            AddMembers(parts, selected);
        if (includeCode)
        {
            if (implementations.TryGetValue(selected.Id, out var method))
                AddCode(parts, method);
            else
                parts.Add(new("code_unavailable", "Implementation", "No explicit method body is indexed for this entry. Select a method ID to inspect its implementation."));
        }
        return Paginate(new KnowledgePage
        {
            Id = selected.Id, Title = ShortName(selected), Version = versions[selected.Project!],
            Namespace = selected.Namespace, Signature = selected.Signature, Sources = selected.Sources.Take(3).ToArray()
        }, parts, $"api:{symbol}:{includeCode}", cursor);
    }

    internal KnowledgePage ReadDoc(string id, string? cursor = null)
    {
        id = ValidateText(id, nameof(id), 4096);
        if (!entries.TryGetValue(id, out var entry) || entry.Content is null)
            return new KnowledgePage { Status = "not_found", Message = "Use a guide or sample ID returned by search_docs." };
        var parts = new List<KnowledgeSection>();
        AddText(parts, entry.Kind, entry.Title, entry.Content);
        return Paginate(new KnowledgePage { Id = id, Title = entry.Title,
            Version = string.Join(", ", versions.Select(pair => $"{pair.Key} {pair.Value}")), Sources = entry.Sources }, parts, "doc:" + id, cursor);
    }

    internal KnowledgePage GetStarted() => new()
    {
        Title = "Getting started with Marmotte.Devops",
        Version = string.Join(", ", versions.Select(pair => $"{pair.Key} {pair.Value}")),
        Sections =
        [
            new("overview", "Purpose", "Marmotte.Devops is an experimental C# toolkit for build and deployment scripts. Use the .NET 11 SDK. Build scripts reference Marmotte.Devops.Build; it brings the shared Marmotte.Devops APIs. Documentation describes the bundled version."),
            new("example", "Minimal build script", "#!/usr/bin/env dotnet\n#:property TargetFramework=net11.0\n#:package Marmotte.Devops.Build@" + versions["Marmotte.Devops.Build"].Split('+')[0] +
                "\n\nusing Marmotte.Devops.DotnetCli;\nusing static Marmotte.Devops.Build.Targets;\n\nTarget(\"Restore\", () => Dotnet.Restore());\nTarget(\"Build\", [\"Restore\"], () => Dotnet.Build());\nreturn await RunTarget(args, defaultTarget: \"Build\");"),
            new("usage", "Run", "Save as build.cs, then run: dotnet run --file build.cs. Install the documented package version from the feed where it was published, or choose an available version and check API compatibility."),
            new("conventions", "Results and paths", "Return command results from target actions so failures stop the build. Use Runtime.GetScriptDirectory() for paths relative to the script. Configure options with o => o with { ... }."),
            new("guide", "Complete getting-started guide", "Read this guide with read_doc.", "guide:docs/getting-started.md"),
            new("usage", "Find details", "Use search_docs for tasks; get_api for exact signatures and inherited options. Pass include_code=true to inspect a method, then follow called_method IDs to inspect helpers. Code is shown as documentation and is never executed.")
        ]
    };

    private void AddMembers(List<KnowledgeSection> parts, KnowledgeEntry type)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        for (KnowledgeEntry? current = type; current is not null && visited.Add(current.Id);
             current = current.BaseTypeId is { } baseId ? entries.GetValueOrDefault(baseId) : null)
        {
            foreach (var member in members[current.Id].OrderBy(entry => entry.Kind == "property" ? 0 : 1)
                         .ThenBy(entry => entry.Name, StringComparer.Ordinal).ThenBy(entry => entry.Id, StringComparer.Ordinal))
            {
                var name = member.Name ?? member.Title;
                var key = member.Kind is "property" or "field" ? name[(name.LastIndexOf('.') + 1)..] : member.Id;
                if (!hidden.Add(key))
                    continue;
                parts.Add(new("member", ShortName(member), member.Signature + "\n" + Preview(member.Documentation?.Summary, 200),
                    member.Id, ShortName(current)));
            }
        }
    }

    private void AddCode(List<KnowledgeSection> parts, MethodImplementation method)
    {
        parts.Add(new("implementation_note", "Source", $"{method.Source.Path}:{method.Source.Line}. Code is a snapshot of the documented version. Multi-part code fragments must be joined in order."));
        AddText(parts, "code", method.Name, method.Code);
        foreach (var id in method.Calls)
            if (implementations.TryGetValue(id, out var called))
                parts.Add(new("called_method", called.Name, called.Signature, id));
    }

    private KnowledgePage Paginate(KnowledgePage page, IReadOnlyList<KnowledgeSection> sections, string context, string? cursor)
    {
        var key = Hash(indexHash + context);
        var offset = 0;
        if (cursor is not null)
        {
            var components = cursor.Split(':');
            if (components.Length != 2 || components[0] != key || !int.TryParse(components[1], out offset) || offset < 0 || offset >= sections.Count)
                throw new ArgumentException("Invalid or outdated cursor. Reuse nextCursor with the same tool arguments.", nameof(cursor));
        }
        var output = new List<KnowledgeSection>();
        var size = 0;
        while (offset < sections.Count && output.Count < 12)
        {
            var section = sections[offset];
            var length = JsonSerializer.Serialize(section).Length;
            if (output.Count > 0 && size + length > PageCharacters)
                break;
            output.Add(section);
            size += length;
            offset++;
        }
        return page with { Sections = output, NextCursor = offset < sections.Count ? $"{key}:{offset}" : null };
    }

    private static void AddText(List<KnowledgeSection> parts, string kind, string name, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        var chunks = new List<string>();
        while (text.Length > SectionCharacters)
        {
            var end = text.LastIndexOf('\n', SectionCharacters - 1, SectionCharacters);
            end = end >= SectionCharacters / 2 ? end + 1 : SectionCharacters;
            chunks.Add(text[..end]);
            text = text[end..];
        }
        chunks.Add(text);
        for (var index = 0; index < chunks.Count; index++)
            parts.Add(new(kind, name, chunks[index], Part: index + 1, Parts: chunks.Count));
    }

    private string GroupId(KnowledgeEntry entry, string query)
    {
        if (IsExact(entry, query))
            return entry.Id;
        if (entry.Kind is "property" or "field" && entry.ContainingTypeId is { } owner && entries.ContainsKey(owner))
            return owner;
        return entry.Kind == "method" ? "method:" + entry.Name : entry.Id;
    }

    private static int Score(SearchDocument document, string query, HashSet<string> terms)
    {
        if (IsExact(document.Entry, query))
            return 10000;
        var nameMatches = terms.Count(document.Name.Contains);
        var summaryMatches = terms.Count(document.Summary.Contains);
        var bodyMatches = terms.Count(document.Body.Contains);
        var matched = terms.Count(term => document.Name.Contains(term) || document.Summary.Contains(term) || document.Body.Contains(term));
        if (matched != terms.Count)
            return 0;
        var score = nameMatches * 50 + summaryMatches * 12 + bodyMatches * 3 + matched * 30 / terms.Count;
        if (matched == terms.Count && document.Entry.Content is not null && terms.Count > 1)
            score += 60;
        return score;
    }

    private static bool IsExact(KnowledgeEntry entry, string query) => entry.Id == query ||
        string.Equals(entry.Name, query, StringComparison.OrdinalIgnoreCase) || string.Equals(ShortName(entry), query, StringComparison.OrdinalIgnoreCase);

    private static string ShortName(KnowledgeEntry entry) => entry.Name is { } name && entry.Namespace is { } ns && name.StartsWith(ns + ".", StringComparison.Ordinal)
        ? name[(ns.Length + 1)..] : entry.Name ?? entry.Title;

    private static KnowledgeHit Hit(KnowledgeEntry entry, IReadOnlyList<string>? matchedMembers = null) => new(
        entry.Id, entry.Kind, ShortName(entry), Preview(entry.Documentation?.Summary ?? entry.Content, 300),
        entry.Content is null ? "get_api" : "read_doc", matchedMembers ?? []);

    private static string Preview(string? text, int length)
    {
        text = Regex.Replace(text ?? "", @"\s+", " ").Trim();
        return text.Length <= length ? text : text[..length] + "…";
    }

    private static HashSet<string> Terms(string text)
    {
        text = Regex.Replace(text, "([a-z])([A-Z])", "$1 $2").Normalize(NormalizationForm.FormD);
        text = new string(text.Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        return Regex.Matches(text, @"[a-z0-9]+")
            .Select(match => Aliases.GetValueOrDefault(match.Value, match.Value)).Where(term => !StopWords.Contains(term)).ToHashSet(StringComparer.Ordinal);
    }

    private static string ValidateText(string text, string name, int maximum)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > maximum)
            throw new ArgumentException($"{name} must contain between 1 and {maximum} characters.", name);
        return text.Trim();
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16];
    private sealed record SearchDocument(KnowledgeEntry Entry, HashSet<string> Name, HashSet<string> Summary, HashSet<string> Body);
}
