using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Marmotte.VisualStudio;

internal sealed class Graph
{
    internal sealed class Target(SyntaxToken token)
    {
        internal readonly SyntaxToken Token = token;
        internal string Name => Token.ValueText;
        internal readonly List<SyntaxToken> Dependencies = new();
        internal readonly List<Target> Children = new();
    }

    private const string Namespace = "Marmotte.Devops.Build";
    private const string Type = Namespace + ".Targets";
    internal readonly List<Target> Targets = new();
    internal readonly List<(TextSpan Span, string Message)> Errors = new();
    internal readonly Dictionary<TextSpan, TextSpan> Links = new();

    internal static Graph Parse(string source)
    {
        var graph = new Graph();
        if (!source.Contains("Marmotte") || !source.Contains("Target")) return graph;
        var root = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview))
            .GetCompilationUnitRoot();
        var receivers = new HashSet<string> { Type };
        foreach (var import in root.Usings)
        {
            if (import.Name == null) continue;
            var name = Qualified(import.Name);
            if (name == Type && import.Alias != null) receivers.Add(import.Alias.Name.Identifier.ValueText);
            if (name == Type && import.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)) receivers.Add("");
            if (name == Namespace && import.Alias == null) receivers.Add("Targets");
        }

        var statements = root.Members.OfType<GlobalStatementSyntax>().Select(g => g.Statement).ToList();
        if (statements.OfType<LocalFunctionStatementSyntax>().Any(f => f.Identifier.ValueText == "Target"))
            receivers.Remove("");

        var declarations = new List<Target>();
        bool incomplete = false;
        foreach (var statement in statements)
        {
            if (statement is not ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call } ||
                !IsTarget(call, receivers)) continue;

            var args = call.ArgumentList.Arguments;
            ExpressionSyntax Argument(string name, int index) =>
                args.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == name)?.Expression ??
                (args.Count > index && args[index].NameColon == null ? args[index].Expression : null);

            if (Argument("name", 0) is not LiteralExpressionSyntax literal ||
                !literal.IsKind(SyntaxKind.StringLiteralExpression) || string.IsNullOrWhiteSpace(literal.Token.ValueText))
            {
                incomplete = true;
                continue;
            }

            var target = new Target(literal.Token);
            declarations.Add(target);
            IEnumerable<ExpressionSyntax> dependencies = Argument("dependsOn", 1) switch
            {
                CollectionExpressionSyntax collection => collection.Elements.OfType<ExpressionElementSyntax>()
                    .Select(element => element.Expression),
                ArrayCreationExpressionSyntax array when array.Initializer != null => array.Initializer.Expressions,
                ImplicitArrayCreationExpressionSyntax array => array.Initializer.Expressions,
                _ => Array.Empty<ExpressionSyntax>()
            };
            foreach (var item in dependencies.OfType<LiteralExpressionSyntax>())
                if (item.IsKind(SyntaxKind.StringLiteralExpression)) target.Dependencies.Add(item.Token);
        }
        // Bound the work done on the editor thread for large scripts.
        if (declarations.Count > 200)
        {
            graph.Errors.Add((declarations[200].Token.Span, "Preview limited to 200 targets."));
            declarations.RemoveRange(200, declarations.Count - 200);
            incomplete = true;
        }
        graph.Resolve(declarations, incomplete);
        return graph;
    }

    private static string Qualified(SyntaxNode node) =>
        string.Concat(node.DescendantTokens().Select(t => t.ValueText)).Replace("global::", "");

    private static bool IsTarget(InvocationExpressionSyntax call, HashSet<string> receivers) =>
        call.Expression switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == "Target" && receivers.Contains(""),
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText == "Target" &&
                receivers.Contains(Qualified(member.Expression)),
            _ => false
        };

    private void Resolve(List<Target> declarations, bool incomplete)
    {
        var groups = declarations.ToLookup(t => t.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            if (group.Count() == 1) Targets.Add(group.First());
            else foreach (var target in group)
                Errors.Add((target.Token.Span, $"Duplicate target '{target.Name}'."));
        }

        foreach (var target in Targets)
        foreach (var token in target.Dependencies)
        {
            var matches = groups[token.ValueText];
            if (matches.Count() == 1)
            {
                var child = matches.First();
                Links[token.Span] = child.Token.Span;
                target.Children.Add(child);
            }
            else if (!incomplete && !matches.Any())
                Errors.Add((token.Span, $"Unknown dependency '{token.ValueText}'."));
        }

        var visited = new HashSet<Target>();
        var path = new HashSet<Target>();
        void Visit(Target target)
        {
            if (!visited.Add(target)) return;
            path.Add(target);
            foreach (var token in target.Dependencies)
            {
                if (!Links.ContainsKey(token.Span)) continue;
                var child = groups[token.ValueText].First();
                if (path.Contains(child)) Errors.Add((token.Span, $"Dependency cycle through '{child.Name}'."));
                else Visit(child);
            }
            path.Remove(target);
        }
        Targets.ForEach(Visit);
    }

    internal List<Step> Plan(string selected, bool noDeps, bool tree = false)
    {
        var order = new List<Step>();
        var root = Targets.Find(t => t.Name == selected);
        if (root == null) return order;

        var visited = new HashSet<Target>();
        void Visit(Target target)
        {
            if (!visited.Add(target)) return;
            if (!noDeps) target.Children.ForEach(Visit);
            order.Add(new Step(target, order.Count + 1));
        }
        Visit(root);
        if (!tree || noDeps) return order;

        // A shared dependency keeps its original step number. Expand each subtree only once.
        var numbers = order.ToDictionary(s => s.Target, s => s.Number);
        var branches = new List<Step>();
        visited.Clear();
        void Branch(Target target, int depth)
        {
            bool first = visited.Add(target);
            branches.Add(new Step(target, numbers[target], depth, !first));
            if (first) foreach (var child in target.Children) Branch(child, depth + 1);
        }
        Branch(root, 0);
        return branches;
    }

    internal sealed class Step(Target target, int number, int depth = 0, bool reference = false)
    {
        internal Target Target { get; } = target;
        internal int Number { get; } = number;
        internal int Depth { get; } = depth;
        internal bool Reference { get; } = reference;
    }
}
