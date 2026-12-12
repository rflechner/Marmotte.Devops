using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Marmotte.Devops;

/// <summary>
/// Builds the website: copies the landing page of <c>website/</c> and renders the guides of <c>docs/</c> as HTML pages
/// with <c>website/_layouts/doc.html</c>, then checks every relative link of the result.
/// </summary>
/// <param name="root">The root of the repository.</param>
/// <param name="output">The directory to write the website to. Existing files are overwritten, not deleted.</param>
sealed class WebsiteGenerator(PathInfo root, PathInfo output)
{
    private const string RepositoryUrl = "https://github.com/rflechner/Marmotte.Devops";
    private static readonly Uri WebsiteUrl = new("https://rflechner.github.io/Marmotte.Devops/");
    private const string SourceBranch = "main";

    private readonly PathInfo _websiteDirectory = root / "website";
    private readonly PathInfo _docsDirectory = root / "docs";

    private readonly MarkdownPipeline _pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .UseAutoLinks()
        .UseListExtras()
        .UseTaskLists()
        .Build();

    /// <summary>
    /// The guides, in the order of the navigation. Sources are relative to <c>docs/</c>, outputs to the <c>docs/</c>
    /// folder of the website. Add a guide here when you add a Markdown file to <c>docs/</c>.
    /// </summary>
    public static IReadOnlyList<DocPage> Pages { get; } =
    [
        new("README.md", "index.html", "Overview", "Start here"),
        new("getting-started.md", "getting-started.html", "Getting started", "Start here"),
        new("mcp.md", "mcp.html", "MCP for coding agents", "Start here"),
        new("targets.md", "targets.html", "Targets", "Build"),
        new("running-commands.md", "running-commands.html", "Running commands", "Build"),
        new("docker.md", "docker.html", "Docker", "Build"),
        new("aspnetcore.md", "aspnetcore.html", "ASP.NET Core", "Build"),
        new("paths-and-globs.md", "paths-and-globs.html", "Paths and globs", "Build"),
        new("command-line-arguments.md", "command-line-arguments.html", "Command-line arguments", "Build"),
        new("git.md", "git.html", "Git", "Build"),
        new("llm.md", "llm.html", "LLM calls", "Build"),
        new("github-actions.md", "github-actions.html", "GitHub Actions", "CI integrations"),
        new("azure-pipelines.md", "azure-pipelines.html", "Azure Pipelines", "CI integrations"),
        new("ssh-deploy.md", "ssh-deploy.html", "SSH deployment", "Deploy"),
        new("windows-remoting-poc.md", "windows-remoting.html", "Windows remoting (not ready)", "Deploy"),
        new("samples.md", "samples.html", "All samples", "Samples"),
        new("sample-aspnetcore-integration-tests.md", "sample-aspnetcore-integration-tests.html", "Two APIs and integration tests", "Samples"),
        new("sample-llm-release-notes.md", "sample-llm-release-notes.html", "LLM release notes", "Samples"),
        new("contributing.md", "contributing.html", "Contributing and releases", "Project"),
    ];

    /// <summary>Generates the website into the output directory.</summary>
    /// <exception cref="InvalidOperationException">A guide is invalid, or the website has broken links.</exception>
    public void Generate()
    {
        Directory.CreateDirectory(output);
        CopyStaticFiles();

        var layout = File.ReadAllText(_websiteDirectory / "_layouts" / "doc.html");
        foreach (var page in Pages)
        {
            var target = output / "docs" / page.Output;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, RenderPage(page, layout));
            Console.WriteLine($"docs/{page.Source} -> {Path.GetRelativePath(root, target).Replace('\\', '/')}");
        }

        var errors = CheckLinks();
        if (errors.Count > 0)
            throw new InvalidOperationException($"{errors.Count} broken link(s):{Environment.NewLine}{string.Join(Environment.NewLine, errors)}");

        Console.WriteLine($"Website generated in {output}.");
    }

    /// <summary>Copies the static website, without the layouts and the website's own README.</summary>
    private void CopyStaticFiles()
    {
        foreach (var file in Directory.EnumerateFiles(_websiteDirectory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(_websiteDirectory, file).Replace('\\', '/');
            if (relative.StartsWith("_layouts/", StringComparison.Ordinal) || relative == "README.md")
                continue;

            Copy(file, output / relative);
        }
    }

    private string RenderPage(DocPage page, string layout)
    {
        var document = Markdown.Parse(File.ReadAllText(_docsDirectory / page.Source), _pipeline);

        var heading = document.Descendants<HeadingBlock>().FirstOrDefault(block => block.Level == 1)
            ?? throw new InvalidOperationException($"docs/{page.Source} has no # title.");
        var title = PlainText(heading.Inline);
        document.Remove(heading);

        // The first paragraph of the page itself, not one of a note at the top.
        var description = document.OfType<ParagraphBlock>().Select(paragraph => PlainText(paragraph.Inline)).FirstOrDefault() ?? title;
        if (description.Length > 160)
            description = description[..157].TrimEnd() + "...";

        var outline = AssignHeadingIds(document);

        foreach (var link in document.Descendants<LinkInline>())
        {
            if (link.Url is not { } url) continue;
            link.Url = RewriteLink(url, page);
            if (!link.IsImage && Uri.TryCreate(link.Url, UriKind.Absolute, out var destination)
                && destination.Scheme is "http" or "https" && !WebsiteUrl.IsBaseOf(destination))
            {
                var attributes = link.GetAttributes();
                attributes.AddProperty("target", "_blank");
                attributes.AddProperty("rel", "noopener noreferrer");
            }
        }

        var content = RenderHtml(document)
            .Replace("<table>", "<div class=\"table-scroll\"><table>")
            .Replace("</table>", "</table></div>");

        return layout
            .Replace("{{page_title}}", Highlighter.Escape(page.NavigationTitle))
            .Replace("{{title}}", Highlighter.Escape(title))
            .Replace("{{description}}", Highlighter.Escape(description))
            .Replace("{{section}}", Highlighter.Escape(page.Section))
            .Replace("{{navigation}}", Navigation(page))
            .Replace("{{outline}}", Outline(outline))
            .Replace("{{pager}}", Pager(page))
            .Replace("{{edit_url}}", $"{RepositoryUrl}/blob/{SourceBranch}/docs/{page.Source}")
            .Replace("{{content}}", content);
    }

    /// <summary>
    /// Rewrites a link of a guide for the website: guides become their pages, files of <c>docs/</c> are copied next to
    /// them, and the other files of the repository link to GitHub.
    /// </summary>
    private string RewriteLink(string url, DocPage page)
    {
        if (url.StartsWith('#') || Uri.TryCreate(url, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https" or "mailto")
            return url;

        var hash = url.IndexOf('#');
        var path = hash < 0 ? url : url[..hash];
        var fragment = hash < 0 ? "" : url[hash..];

        var fullPath = Path.GetFullPath(Path.Combine(_docsDirectory, Path.GetDirectoryName(page.Source) ?? "", Uri.UnescapeDataString(path)));
        var repositoryPath = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
        if (repositoryPath.StartsWith("../", StringComparison.Ordinal))
            throw new InvalidOperationException($"docs/{page.Source} links outside the repository: {url}");

        if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
            throw new InvalidOperationException($"docs/{page.Source} links to a missing file: {url}");

        if (repositoryPath.StartsWith("docs/", StringComparison.Ordinal))
        {
            var docsPath = repositoryPath["docs/".Length..];
            if (Pages.FirstOrDefault(candidate => candidate.Source == docsPath) is { } linked)
                return RelativeUrl(page.Output, linked.Output) + fragment;

            if (File.Exists(fullPath) && !docsPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            {
                Copy(fullPath, output / "docs" / docsPath);
                return RelativeUrl(page.Output, docsPath) + fragment;
            }
        }

        var kind = Directory.Exists(fullPath) ? "tree" : "blob";
        return $"{RepositoryUrl}/{kind}/{SourceBranch}/{repositoryPath}{fragment}";
    }

    private static string RelativeUrl(string from, string to)
    {
        var fromDirectory = Path.GetDirectoryName(from) ?? "";
        return Path.GetRelativePath(fromDirectory.Length == 0 ? "." : fromDirectory, to).Replace('\\', '/');
    }

    private static void Copy(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
    }

    private string RenderHtml(MarkdownDocument document)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var renderer = new HtmlRenderer(writer);
        _pipeline.Setup(renderer);
        renderer.ObjectRenderers.Replace<CodeBlockRenderer>(new WindowCodeBlockRenderer());
        renderer.Render(document);
        writer.Flush();
        return writer.ToString();
    }

    /// <summary>
    /// Gives every heading the identifier GitHub gives it, so that links between guides work on both sites.
    /// Returns the level 2 headings, for the outline of the page.
    /// </summary>
    private static List<(string Id, string Text)> AssignHeadingIds(MarkdownDocument document)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var outline = new List<(string, string)>();
        foreach (var heading in document.Descendants<HeadingBlock>())
        {
            var text = PlainText(heading.Inline);
            var slug = GitHubSlug(text);
            var id = slug;
            for (var suffix = 1; !used.Add(id); suffix++)
                id = $"{slug}-{suffix}";

            heading.GetAttributes().Id = id;
            if (heading.Level == 2)
                outline.Add((id, text));
        }

        return outline;
    }

    /// <summary>The anchor algorithm of GitHub: lower case, letters, marks, numbers, '_' and '-' kept, spaces turned into '-'.</summary>
    private static string GitHubSlug(string text)
    {
        var slug = new StringBuilder();
        foreach (var rune in text.Trim().ToLowerInvariant().EnumerateRunes())
        {
            if (rune.Value == ' ')
            {
                slug.Append('-');
                continue;
            }

            var category = Rune.GetUnicodeCategory(rune);
            var kept = rune.Value == '-'
                || Rune.IsLetterOrDigit(rune)
                || category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
                    or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber or UnicodeCategory.ConnectorPunctuation;
            if (kept)
                slug.Append(rune.ToString());
        }

        return slug.ToString();
    }

    private static string PlainText(ContainerInline? container)
    {
        var text = new StringBuilder();
        Append(container?.FirstChild);
        return text.ToString().Trim();

        void Append(Inline? inline)
        {
            for (; inline is not null; inline = inline.NextSibling)
            {
                switch (inline)
                {
                    case LiteralInline literal: text.Append(literal.Content.ToString()); break;
                    case CodeInline code: text.Append(code.Content); break;
                    case HtmlEntityInline entity: text.Append(entity.Transcoded.ToString()); break;
                    case LineBreakInline: text.Append(' '); break;
                    case ContainerInline nested: Append(nested.FirstChild); break;
                }
            }
        }
    }

    private static string Navigation(DocPage current)
    {
        var html = new StringBuilder();
        foreach (var section in Pages.GroupBy(page => page.Section))
        {
            html.Append("<p class=\"doc-nav-title\">").Append(Highlighter.Escape(section.Key)).Append("</p><ul>");
            foreach (var page in section)
            {
                var currentAttribute = page == current ? " aria-current=\"page\"" : "";
                html.Append("<li><a href=\"").Append(RelativeUrl(current.Output, page.Output)).Append('"').Append(currentAttribute).Append('>')
                    .Append(Highlighter.Escape(page.NavigationTitle)).Append("</a></li>");
            }

            html.Append("</ul>");
        }

        return html.ToString();
    }

    private static string Outline(List<(string Id, string Text)> headings)
    {
        if (headings.Count == 0)
            return "";

        var html = new StringBuilder("<p class=\"doc-nav-title\">On this page</p><ul>");
        foreach (var (id, text) in headings)
            html.Append("<li><a href=\"#").Append(Uri.EscapeDataString(id)).Append("\">").Append(Highlighter.Escape(text)).Append("</a></li>");
        return html.Append("</ul>").ToString();
    }

    private static string Pager(DocPage current)
    {
        var index = Pages.ToList().IndexOf(current);
        var html = new StringBuilder();
        if (index > 0)
            html.Append(PagerLink(Pages[index - 1], "Previous", "doc-pager-previous"));
        if (index < Pages.Count - 1)
            html.Append(PagerLink(Pages[index + 1], "Next", "doc-pager-next"));
        return html.ToString();

        string PagerLink(DocPage page, string label, string cssClass)
            => $"<a class=\"{cssClass}\" href=\"{RelativeUrl(current.Output, page.Output)}\"><span>{label}</span>{Highlighter.Escape(page.NavigationTitle)}</a>";
    }

    /// <summary>Every relative link of the website must reach a file, and every fragment an element of the target page.</summary>
    private List<string> CheckLinks()
    {
        var reference = new Regex("""(?:href|src)="(?<url>[^"]*)""");
        var identifiers = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();

        foreach (var file in Directory.EnumerateFiles(output, "*.html", SearchOption.AllDirectories))
        {
            foreach (Match match in reference.Matches(File.ReadAllText(file)))
            {
                var url = System.Net.WebUtility.HtmlDecode(match.Groups["url"].Value);
                if (url.Length == 0 || url.StartsWith("//", StringComparison.Ordinal) || Regex.IsMatch(url, "^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase))
                    continue;

                var hash = url.IndexOf('#');
                var path = hash < 0 ? url : url[..hash];
                var fragment = hash < 0 ? "" : Uri.UnescapeDataString(url[(hash + 1)..]);

                var target = path.Length == 0 ? file : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, Uri.UnescapeDataString(path)));
                if (path.EndsWith('/') || Directory.Exists(target))
                    target = Path.Combine(target, "index.html");

                var from = Path.GetRelativePath(output, file).Replace('\\', '/');
                if (!File.Exists(target))
                {
                    problems.Add($"  - {from}: missing {url}");
                    continue;
                }

                if (fragment.Length == 0 || !target.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!identifiers.TryGetValue(target, out var ids))
                {
                    ids = [.. Regex.Matches(File.ReadAllText(target), """\sid="(?<id>[^"]*)""").Select(id => System.Net.WebUtility.HtmlDecode(id.Groups["id"].Value))];
                    identifiers[target] = ids;
                }

                if (!ids.Contains(fragment))
                    problems.Add($"  - {from}: no element with id \"{fragment}\" for {url}");
            }
        }

        return problems;
    }
}

/// <summary>A guide of docs/ and its page on the website.</summary>
/// <param name="Source">The Markdown file, relative to docs/.</param>
/// <param name="Output">The HTML page, relative to the docs/ folder of the website.</param>
/// <param name="NavigationTitle">The title of the page in the navigation and in the browser tab.</param>
/// <param name="Section">The navigation section of the page.</param>
record DocPage(string Source, string Output, string NavigationTitle, string Section);

/// <summary>Renders code blocks like the code windows of the landing page, with a title bar and highlighting.</summary>
sealed class WindowCodeBlockRenderer : HtmlObjectRenderer<CodeBlock>
{
    protected override void Write(HtmlRenderer renderer, CodeBlock block)
    {
        var language = (block as FencedCodeBlock)?.Info?.Trim() ?? "";
        var code = block.Lines.ToString();

        renderer.Write("<div class=\"doc-code\"><div class=\"window-bar\"><span class=\"window-dots\" aria-hidden=\"true\"><i></i><i></i><i></i></span><span class=\"language-label\">")
            .Write(Highlighter.Escape(Highlighter.Label(language)))
            .Write("</span></div><pre tabindex=\"0\"><code>")
            .Write(Highlighter.Highlight(code, language))
            .Write("</code></pre></div>")
            .WriteLine();
    }
}
