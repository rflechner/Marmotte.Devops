using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// A small syntax highlighter for the code blocks of the guides. It emits the <c>syntax-*</c> classes of the website
/// stylesheet, so the rendered guides look like the code samples of the landing page.
/// </summary>
/// <remarks>
/// It only recognizes comments, strings, keywords and command or method names: enough to make samples readable,
/// without a runtime dependency. Unknown languages are escaped without highlighting.
/// </remarks>
static class Highlighter
{
    private static readonly HashSet<string> CSharpKeywords =
    [
        "abstract", "and", "as", "async", "await", "base", "bool", "break", "case", "catch", "char", "class", "const",
        "continue", "decimal", "default", "do", "double", "else", "enum", "false", "finally", "float", "for",
        "foreach", "if", "in", "init", "int", "interface", "internal", "is", "long", "namespace", "new", "not", "null",
        "object", "or", "out", "override", "params", "private", "protected", "public", "readonly", "record", "ref",
        "return", "sealed", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof",
        "union", "using", "var", "void", "when", "while", "with", "yield",
    ];

    /// <summary>The label shown in the window bar of a code block, from the language of its fence.</summary>
    public static string Label(string language) => language.ToLowerInvariant() switch
    {
        "csharp" or "cs" or "c#" => "C#",
        "sh" or "bash" or "shell" => "Shell",
        "powershell" or "pwsh" or "ps1" => "PowerShell",
        "yaml" or "yml" => "YAML",
        "json" => "JSON",
        "xml" => "XML",
        "text" or "" => "Text",
        _ => language,
    };

    /// <summary>Returns the HTML of <paramref name="code"/>, escaped and highlighted for <paramref name="language"/>.</summary>
    public static string Highlight(string code, string language) => language.ToLowerInvariant() switch
    {
        "csharp" or "cs" or "c#" => CSharp(code),
        "sh" or "bash" or "shell" or "powershell" or "pwsh" or "ps1" => Shell(code),
        "yaml" or "yml" => Yaml(code),
        "json" => Json(code),
        "xml" => Xml(code),
        _ => Escape(code),
    };

    public static string Escape(string text) => text
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;")
        .Replace("\"", "&quot;");

    private static void Span(StringBuilder html, string kind, string text)
        => html.Append("<span class=\"syntax-").Append(kind).Append("\">").Append(Escape(text)).Append("</span>");

    private static string CSharp(string code)
    {
        var html = new StringBuilder();
        var i = 0;
        while (i < code.Length)
        {
            var start = i;
            var c = code[i];
            var atLineStart = i == 0 || code[i - 1] == '\n';

            if (atLineStart && c == '#' && i + 1 < code.Length && code[i + 1] is ':' or '!')
            {
                // File-based app directives (#:package, #:project) and the shebang.
                i = EndOfLine(code, i);
                Span(html, "comment", code[start..i]);
            }
            else if (code.AsSpan(i).StartsWith("//"))
            {
                i = EndOfLine(code, i);
                Span(html, "comment", code[start..i]);
            }
            else if (code.AsSpan(i).StartsWith("/*"))
            {
                var end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? code.Length : end + 2;
                Span(html, "comment", code[start..i]);
            }
            else if (StringPrefixLength(code, i) is > 0 and var prefix)
            {
                var prefixText = code.Substring(i, prefix);
                i = ScanCSharpString(code, i + prefix, interpolated: prefixText.Contains('$'), verbatim: prefixText.Contains('@'));
                Span(html, "string", code[start..i]);
            }
            else if (c == '\'')
            {
                i++;
                while (i < code.Length && code[i] != '\'' && code[i] != '\n')
                    i += code[i] == '\\' ? 2 : 1;
                i = Math.Min(i + 1, code.Length);
                Span(html, "string", code[start..i]);
            }
            else if (char.IsLetter(c) || c == '_')
            {
                while (i < code.Length && (char.IsLetterOrDigit(code[i]) || code[i] == '_'))
                    i++;
                var word = code[start..i];
                if (CSharpKeywords.Contains(word))
                    Span(html, "keyword", word);
                else if (i < code.Length && code[i] == '(')
                    Span(html, "function", word);
                else
                    html.Append(Escape(word));
            }
            else
            {
                html.Append(Escape(c.ToString()));
                i++;
            }
        }

        return html.ToString();
    }

    /// <summary>The length of a string literal prefix at <paramref name="i"/>: <c>"</c>, <c>$"</c>, <c>@"</c>, <c>$@"</c> or <c>@$"</c>; 0 otherwise.</summary>
    private static int StringPrefixLength(string code, int i)
    {
        var length = 0;
        while (length < 2 && i + length < code.Length && code[i + length] is '$' or '@')
            length++;
        if (i + length < code.Length && code[i + length] == '"')
        {
            // A $ or @ glued to an identifier is not a prefix.
            return i > 0 && (char.IsLetterOrDigit(code[i - 1]) || code[i - 1] == '_') && length > 0 ? 0 : length + 1;
        }

        return 0;
    }

    /// <summary>Returns the index after the closing quote of a string whose content starts at <paramref name="i"/>.</summary>
    private static int ScanCSharpString(string code, int i, bool interpolated, bool verbatim)
    {
        var depth = 0;
        while (i < code.Length)
        {
            var c = code[i];
            if (depth > 0)
            {
                // Inside an interpolation hole: skip nested strings, track braces.
                if (StringPrefixLength(code, i) is > 0 and var prefix)
                {
                    var prefixText = code.Substring(i, prefix);
                    i = ScanCSharpString(code, i + prefix, prefixText.Contains('$'), prefixText.Contains('@'));
                    continue;
                }

                if (c == '{') depth++;
                else if (c == '}') depth--;
                i++;
                continue;
            }

            if (!verbatim && c == '\\') { i += 2; continue; }
            if (!verbatim && c == '\n') return i;
            if (c == '"')
            {
                if (verbatim && i + 1 < code.Length && code[i + 1] == '"') { i += 2; continue; }
                return i + 1;
            }

            if (interpolated && c == '{')
            {
                if (i + 1 < code.Length && code[i + 1] == '{') { i += 2; continue; }
                depth = 1;
            }

            i++;
        }

        return i;
    }

    private static int EndOfLine(string code, int i)
    {
        var end = code.IndexOf('\n', i);
        return end < 0 ? code.Length : end;
    }

    private static readonly Regex ShellToken = new(
        """(?<comment>(?<=^|\s)#.*$)|(?<string>"(?:[^"\\\n]|\\.)*"|'[^'\n]*')|(?<variable>\$[\w:]+|\$\{?\w+\}?)|(?<command>(?<=^[ \t]*|\|[ \t]*)[\w.\-\\/~]+)""",
        RegexOptions.Multiline);

    private static string Shell(string code) => Tokens(code, ShellToken, group => group switch
    {
        "comment" => "comment",
        "string" => "string",
        "variable" => "keyword",
        "command" => "function",
        _ => null,
    });

    private static readonly Regex YamlToken = new(
        """(?<comment>(?<=^|\s)#.*$)|(?<key>(?<=^[ \t]*(?:-[ \t]+)?)[\w.\-]+(?=:(?:\s|$)))|(?<string>"(?:[^"\\\n]|\\.)*"|'[^'\n]*')""",
        RegexOptions.Multiline);

    private static string Yaml(string code) => Tokens(code, YamlToken, group => group switch
    {
        "comment" => "comment",
        "key" => "function",
        "string" => "string",
        _ => null,
    });

    private static readonly Regex JsonToken = new("""(?<key>"(?:[^"\\\n]|\\.)*"(?=\s*:))|(?<string>"(?:[^"\\\n]|\\.)*")|(?<keyword>\b(?:true|false|null)\b)""");

    private static string Json(string code) => Tokens(code, JsonToken, group => group switch
    {
        "key" => "function",
        "string" => "string",
        "keyword" => "keyword",
        _ => null,
    });

    private static readonly Regex XmlToken = new("""(?<comment><!--[\s\S]*?-->)|(?<tag>(?<=</?)[\w.:\-]+)|(?<string>"[^"]*")""");

    private static string Xml(string code) => Tokens(code, XmlToken, group => group switch
    {
        "comment" => "comment",
        "tag" => "function",
        "string" => "string",
        _ => null,
    });

    /// <summary>Escapes <paramref name="code"/> and wraps the matches of <paramref name="token"/> in the class of their named group.</summary>
    private static string Tokens(string code, Regex token, Func<string, string?> kindOf)
    {
        var html = new StringBuilder();
        var position = 0;
        foreach (Match match in token.Matches(code))
        {
            var group = match.Groups.Values.Skip(1).FirstOrDefault(g => g.Success && !int.TryParse(g.Name, out _));
            if (group is null || kindOf(group.Name) is not { } kind)
                continue;

            html.Append(Escape(code[position..match.Index]));
            Span(html, kind, match.Value);
            position = match.Index + match.Length;
        }

        html.Append(Escape(code[position..]));
        return html.ToString();
    }
}
