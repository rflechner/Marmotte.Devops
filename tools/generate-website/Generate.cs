#!/usr/bin/env dotnet
// Builds the website into artefacts/website: copies website/ and renders the guides of docs/ as HTML pages.
// Usage: dotnet run tools/generate-website/Generate.cs [-- --output DIR]
// See README.md next to this file.
#:property PublishAot=false
#:package Markdig
#:project ../../src/Marmotte.Devops/Marmotte.Devops.csproj
#:include "Highlighter.cs"

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Marmotte.Devops;

const string repositoryUrl = "https://github.com/rflechner/Marmotte.Devops";
const string sourceBranch = "main";

PathInfo root = Path.GetFullPath(Path.Combine(Runtime.GetScriptDirectory(), "..", ".."));
PathInfo websiteDirectory = root / "website";
PathInfo docsDirectory = root / "docs";
PathInfo output = Path.GetFullPath(Args.ParseCommandLineArgs(args).GetStringOrDefault("--output", null) ?? root / "artefacts" / "website");

// The guides, in the order of the navigation. Sources are relative to docs/, outputs to the docs/ folder of the website.
DocPage[] pages =
[
    new("README.md", "index.html", "Overview", "Start here"),
    new("getting-started.md", "getting-started.html", "Getting started", "Start here"),
    new("targets.md", "targets.html", "Targets", "Build"),
    new("running-commands.md", "running-commands.html", "Running commands", "Build"),
    new("paths-and-globs.md", "paths-and-globs.html", "Paths and globs", "Build"),
    new("command-line-arguments.md", "command-line-arguments.html", "Command-line arguments", "Build"),
    new("git.md", "git.html", "Git", "Build"),
    new("ci-variables.md", "ci-variables.html", "CI variables", "Build"),
    new("ssh-deploy.md", "ssh-deploy.html", "SSH deployment", "Deploy"),
    new("windows-remoting-poc.md", "windows-remoting.html", "Windows remoting (not ready)", "Deploy"),
    new("contributing.md", "contributing.html", "Contributing and releases", "Project"),
];

if (output.IsDirectory)
    Directory.Delete(output, recursive: true);
Directory.CreateDirectory(output);

// 1. The static website, without the layouts and the website's own README.
foreach (var file in Directory.EnumerateFiles(websiteDirectory, "*", SearchOption.AllDirectories))
{
    var relative = Path.GetRelativePath(websiteDirectory, file).Replace('\\', '/');
    if (relative.StartsWith("_layouts/", StringComparison.Ordinal) || relative == "README.md")
        continue;

    Copy(file, output / relative);
}

// 2. The guides.
var layout = File.ReadAllText(websiteDirectory / "_layouts" / "doc.html");
var pipeline = new MarkdownPipelineBuilder()
    .UsePipeTables()
    .UseEmphasisExtras()
    .UseAutoLinks()
    .UseListExtras()
    .UseTaskLists()
    .Build();

foreach (var page in pages)
{
    var document = Markdown.Parse(File.ReadAllText(docsDirectory / page.Source), pipeline);

    var heading = document.Descendants<HeadingBlock>().FirstOrDefault(block => block.Level == 1)
        ?? throw new InvalidOperationException($"docs/{page.Source} has no # title.");
    var title = PlainText(heading.Inline);
    document.Remove(heading);

    var description = document.Descendants<ParagraphBlock>().Select(paragraph => PlainText(paragraph.Inline)).FirstOrDefault() ?? title;
    if (description.Length > 160)
        description = description[..157].TrimEnd() + "...";

    var outline = AssignHeadingIds(document);

    foreach (var link in document.Descendants<LinkInline>())
    {
        if (link.Url is { } url)
            link.Url = RewriteLink(url, page);
    }

    var content = RenderHtml(document)
        .Replace("<table>", "<div class=\"table-scroll\"><table>")
        .Replace("</table>", "</table></div>");

    var html = layout
        .Replace("{{page_title}}", Highlighter.Escape(page.NavigationTitle))
        .Replace("{{title}}", Highlighter.Escape(title))
        .Replace("{{description}}", Highlighter.Escape(description))
        .Replace("{{section}}", Highlighter.Escape(page.Section))
        .Replace("{{navigation}}", Navigation(page))
        .Replace("{{outline}}", Outline(outline))
        .Replace("{{pager}}", Pager(page))
        .Replace("{{edit_url}}", $"{repositoryUrl}/blob/{sourceBranch}/docs/{page.Source}")
        .Replace("{{content}}", content);

    var target = output / "docs" / page.Output;
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    File.WriteAllText(target, html);
    Console.WriteLine($"docs/{page.Source} -> {Path.GetRelativePath(root, target).Replace('\\', '/')}");
}

// 3. Every relative link of the website must reach a file, and every fragment an element of the target page.
var errors = CheckLinks();
foreach (var error in errors)
    Console.Error.WriteLine(error);

if (errors.Count > 0)
{
    Console.Error.WriteLine($"{errors.Count} broken link(s).");
    return 1;
}

Console.WriteLine($"Website generated in {output}.");
return 0;

// Rewrites a link of a guide for the website: guides become their pages, files of docs/ are copied next to them,
// and the other files of the repository link to GitHub.
string RewriteLink(string url, DocPage page)
{
    if (url.StartsWith('#') || Uri.TryCreate(url, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https" or "mailto")
        return url;

    var hash = url.IndexOf('#');
    var path = hash < 0 ? url : url[..hash];
    var fragment = hash < 0 ? "" : url[hash..];

    var fullPath = Path.GetFullPath(Path.Combine(docsDirectory, Path.GetDirectoryName(page.Source) ?? "", Uri.UnescapeDataString(path)));
    var repositoryPath = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
    if (repositoryPath.StartsWith("../", StringComparison.Ordinal))
        throw new InvalidOperationException($"docs/{page.Source} links outside the repository: {url}");

    if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
        throw new InvalidOperationException($"docs/{page.Source} links to a missing file: {url}");

    if (repositoryPath.StartsWith("docs/", StringComparison.Ordinal))
    {
        var docsPath = repositoryPath["docs/".Length..];
        if (pages.FirstOrDefault(candidate => candidate.Source == docsPath) is { } linked)
            return RelativeUrl(page.Output, linked.Output) + fragment;

        if (File.Exists(fullPath) && !docsPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            Copy(fullPath, output / "docs" / docsPath);
            return RelativeUrl(page.Output, docsPath) + fragment;
        }
    }

    var kind = Directory.Exists(fullPath) ? "tree" : "blob";
    return $"{repositoryUrl}/{kind}/{sourceBranch}/{repositoryPath}{fragment}";
}

static string RelativeUrl(string from, string to)
{
    var fromDirectory = Path.GetDirectoryName(from) ?? "";
    return Path.GetRelativePath(fromDirectory.Length == 0 ? "." : fromDirectory, to).Replace('\\', '/');
}

void Copy(string source, string target)
{
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    File.Copy(source, target, overwrite: true);
}

string RenderHtml(MarkdownDocument document)
{
    using var writer = new StringWriter(CultureInfo.InvariantCulture);
    var renderer = new HtmlRenderer(writer);
    pipeline.Setup(renderer);
    renderer.ObjectRenderers.Replace<CodeBlockRenderer>(new WindowCodeBlockRenderer());
    renderer.Render(document);
    writer.Flush();
    return writer.ToString();
}

// Gives every heading the identifier GitHub gives it, so that links between guides work on both sites.
// Returns the level 2 headings, for the outline of the page.
static List<(string Id, string Text)> AssignHeadingIds(MarkdownDocument document)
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

// The anchor algorithm of GitHub: lower case, letters, marks, numbers, '_' and '-' kept, spaces turned into '-'.
static string GitHubSlug(string text)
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

static string PlainText(ContainerInline? container)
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

string Navigation(DocPage current)
{
    var html = new StringBuilder();
    foreach (var section in pages.GroupBy(page => page.Section))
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

static string Outline(List<(string Id, string Text)> headings)
{
    if (headings.Count == 0)
        return "";

    var html = new StringBuilder("<p class=\"doc-nav-title\">On this page</p><ul>");
    foreach (var (id, text) in headings)
        html.Append("<li><a href=\"#").Append(Uri.EscapeDataString(id)).Append("\">").Append(Highlighter.Escape(text)).Append("</a></li>");
    return html.Append("</ul>").ToString();
}

string Pager(DocPage current)
{
    var index = Array.IndexOf(pages, current);
    var html = new StringBuilder();
    if (index > 0)
        html.Append(PagerLink(pages[index - 1], "Previous", "doc-pager-previous"));
    if (index < pages.Length - 1)
        html.Append(PagerLink(pages[index + 1], "Next", "doc-pager-next"));
    return html.ToString();

    string PagerLink(DocPage page, string label, string cssClass)
        => $"<a class=\"{cssClass}\" href=\"{RelativeUrl(current.Output, page.Output)}\"><span>{label}</span>{Highlighter.Escape(page.NavigationTitle)}</a>";
}

List<string> CheckLinks()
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
                problems.Add($"{from}: missing {url}");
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
                problems.Add($"{from}: no element with id \"{fragment}\" for {url}");
        }
    }

    return problems;
}

/// <summary>A guide of docs/ and its page on the website.</summary>
/// <param name="Source">The Markdown file, relative to docs/.</param>
/// <param name="Output">The HTML page, relative to the docs/ folder of the website.</param>
/// <param name="NavigationTitle">The title of the page in the navigation.</param>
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
