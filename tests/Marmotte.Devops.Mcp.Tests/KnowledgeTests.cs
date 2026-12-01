using System.Text.Json;
using Marmotte.Devops.Mcp.Knowledge;
using Xunit;

namespace Marmotte.Devops.Mcp.Tests;

public class KnowledgeTests
{
    private static readonly KnowledgeStore Store = KnowledgeStore.LoadEmbedded();

    [Fact]
    public void Exact_symbol_search_ranks_the_method_first()
    {
        var result = Store.Search("Dotnet.Publish");
        Assert.Equal("Dotnet.Publish", result.Results[0].Name);
        Assert.Equal("method", result.Results[0].Kind);
        Assert.Equal("get_api", result.Results[0].ReadWith);
        Assert.InRange(result.Results.Count, 1, 5);
    }

    [Theory]
    [InlineData("publier projet", "publish")]
    [InlineData("envoyer fichiers ssh", "ssh")]
    [InlineData("targets dependencies", "target")]
    [InlineData("executer commande", "command")]
    public void Task_search_finds_relevant_documentation(string query, string expected)
    {
        var result = Store.Search(query);
        Assert.Contains(result.Results, hit => (hit.Name + " " + hit.Summary).Contains(expected, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Results, hit => hit.Kind is "guide" or "sample");
    }

    [Fact]
    public void Broad_option_search_groups_properties_by_type()
    {
        var result = Store.Search("configuration");
        Assert.DoesNotContain(result.Results, hit => hit.Kind is "property" or "field");
        Assert.Contains(result.Results, hit => hit.Kind == "type" && hit.MatchedMembers.Count > 0);
    }

    [Fact]
    public void Type_reference_includes_options_from_both_base_types()
    {
        var sections = AllApiSections("Dotnet.PublishOptions");
        Assert.Contains(sections, section => section.Name == "MSBuildCommandOptions.Properties" && section.DeclaredOn == "MSBuildCommandOptions");
        Assert.Contains(sections, section => section.Name == "CommandOptions.AdditionalArguments" && section.DeclaredOn == "CommandOptions");
        Assert.Contains(sections, section => section.Name == "Dotnet.PublishOptions.Configuration");
        var ids = sections.Where(section => section.Kind == "member").Select(section => section.Id).ToArray();
        Assert.Equal(ids.Length, ids.Distinct().Count());
    }

    [Fact]
    public void Method_reference_links_options_without_sending_code_by_default()
    {
        var sections = AllApiSections("Dotnet.Publish");
        Assert.DoesNotContain(sections, section => section.Kind == "code");
        Assert.Contains(sections, section => section.Kind == "related_type" && section.Name == "Dotnet.PublishOptions");
        Assert.Contains(sections, section => section.Kind == "parameter" && section.Name == "configure");
    }

    [Fact]
    public void Method_source_can_be_followed_into_a_private_helper()
    {
        var sections = AllApiSections("Dotnet.Publish", includeCode: true);
        Assert.Contains(sections, section => section.Kind == "code" && section.Text.Contains("=> RunCommandAsync"));
        var call = Assert.Single(sections, section => section.Kind == "called_method" && section.Name.EndsWith(".RunCommandAsync"));
        Assert.Equal("not_found", Store.GetApi(call.Id!).Status);
        var helper = AllApiSections(call.Id!, includeCode: true);
        Assert.Contains(helper, section => section.Kind == "code" && section.Text.Contains("options.ToArguments"));
        Assert.DoesNotContain(Store.Search("RunCommandAsync").Results, hit => hit.Id == call.Id);
    }

    [Fact]
    public void Overloads_require_an_exact_id()
    {
        var result = Store.GetApi("Shell.Execute");
        Assert.Equal("ambiguous", result.Status);
        Assert.True(result.Sections.Count > 1);
        var selected = Store.GetApi(result.Sections[0].Id!);
        Assert.Equal("ok", selected.Status);
        Assert.Equal(result.Sections[0].Id, selected.Id);
    }

    [Fact]
    public void Code_pagination_preserves_the_complete_method()
    {
        var method = ReadIndex().Implementations.MaxBy(method => method.Code.Length)!;
        var sections = AllApiSections(method.Id, includeCode: true).Where(section => section.Kind == "code").ToArray();
        Assert.True(sections.Length > 1);
        Assert.Equal(method.Code, string.Concat(sections.Select(section => section.Text)));
        Assert.Equal(Enumerable.Range(1, sections.Length), sections.Select(section => section.Part));
        Assert.All(sections, section => Assert.Equal(sections.Length, section.Parts));
    }

    [Fact]
    public void Document_pagination_preserves_code_blocks_and_full_content()
    {
        var document = ReadIndex().Entries.Where(entry => entry.Content is not null).MaxBy(entry => entry.Content!.Length)!;
        var output = new List<KnowledgeSection>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var result = Store.ReadDoc(document.Id, cursor);
            output.AddRange(result.Sections);
            cursor = result.NextCursor;
            Assert.True(++pages < 100);
            Assert.True(JsonSerializer.Serialize(result).Length < 14000);
        } while (cursor is not null);
        Assert.True(pages > 1);
        Assert.Equal(document.Content, string.Concat(output.Select(section => section.Text)));
    }

    [Fact]
    public void Cursor_cannot_be_reused_for_another_query_or_view()
    {
        var cursor = Store.GetApi("Dotnet").NextCursor;
        Assert.NotNull(cursor);
        Assert.Throws<ArgumentException>(() => Store.GetApi("Shell", cursor: cursor));
        Assert.Throws<ArgumentException>(() => Store.GetApi("Dotnet", includeCode: true, cursor: cursor));
        Assert.Throws<ArgumentException>(() => Store.ReadDoc("guide:docs/targets.md", "invalid"));
    }

    [Fact]
    public void Invalid_inputs_and_unknown_symbols_do_not_dump_the_index()
    {
        Assert.Throws<ArgumentException>(() => Store.Search(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => Store.Search("build", 11));
        Assert.Empty(Store.Search("qzxwNonexistentSymbol").Results);
        Assert.Equal("not_found", Store.GetApi("Unknown.Api").Status);
        Assert.Equal("not_found", Store.ReadDoc("../../arbitrary-file").Status);
    }

    private static List<KnowledgeSection> AllApiSections(string symbol, bool includeCode = false)
    {
        var sections = new List<KnowledgeSection>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var result = Store.GetApi(symbol, includeCode, cursor);
            Assert.Equal("ok", result.Status);
            Assert.True(JsonSerializer.Serialize(result).Length < 14000);
            sections.AddRange(result.Sections);
            cursor = result.NextCursor;
            Assert.True(++pages < 100);
        } while (cursor is not null);
        return sections;
    }

    private static KnowledgeBase ReadIndex()
    {
        using var stream = typeof(KnowledgeStore).Assembly.GetManifestResourceStream("Marmotte.Devops.Mcp.knowledge.json")!;
        return JsonSerializer.Deserialize<KnowledgeBase>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }
}
