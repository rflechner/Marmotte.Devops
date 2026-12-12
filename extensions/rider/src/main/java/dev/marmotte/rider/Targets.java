package dev.marmotte.rider;

import org.treesitter.TSInputEncoding;
import org.treesitter.TSNode;
import org.treesitter.TSParser;
import org.treesitter.TreeSitterCSharp;

import java.nio.charset.StandardCharsets;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.regex.Pattern;

/** Static, single-file analysis with the same scope as the VS Code extension. */
final class Targets {
    private static final String NAMESPACE = "Marmotte.Devops.Build";
    private static final String TARGETS = NAMESPACE + ".Targets";
    private static final Pattern PREAMBLE = Pattern.compile("\\s+|//[^\\r\\n]*|/\\*[\\s\\S]*?\\*/|#![^\\r\\n]*|#:[^\\r\\n]*");
    private static final Pattern QUALIFIED_TRIVIA = Pattern.compile("/\\*[\\s\\S]*?\\*/|//[^\\r\\n]*|\\s|@");
    private static final Pattern HEX = Pattern.compile("(?:x[0-9a-fA-F]{1,4}|u[0-9a-fA-F]{4}|U[0-9a-fA-F]{8})");
    private static final Map<Character, String> ESCAPES = Map.ofEntries(
        Map.entry('0', "\0"), Map.entry('a', "\u0007"), Map.entry('b', "\b"), Map.entry('e', "\u001b"),
        Map.entry('f', "\f"), Map.entry('n', "\n"), Map.entry('r', "\r"), Map.entry('t', "\t"),
        Map.entry('v', "\u000b"), Map.entry('\'', "'"), Map.entry('"', "\""), Map.entry('\\', "\\")
    );

    record Span(int start, int end) {
        boolean contains(int offset) { return start <= offset && offset < end; }
    }
    record Literal(String value, Span span) {}
    record Target(Literal name, List<Literal> dependencies, Span call) {}
    record Definition(Span from, Span to) {}
    record Diagnostic(String code, String message, Span span) {}
    record Edge(Literal dependency, Target target) {}
    record Analysis(List<Target> runnable, List<Definition> definitions, List<Diagnostic> diagnostics,
                    Map<Target, List<Edge>> graph, boolean isBuild) {
        Target find(String name) {
            return runnable.stream().filter(target -> target.name.value.equals(name)).findFirst().orElse(null);
        }
    }

    static final Analysis EMPTY = new Analysis(List.of(), List.of(), List.of(), Map.of(), false);

    static Analysis analyze(String source) {
        if (!source.contains("Marmotte") || !source.contains("Target")) return EMPTY;
        String masked = maskDirectives(source);
        // Parse UTF-16 bytes so native offsets map directly to editor offsets, even after emoji.
        byte[] bytes = masked.getBytes(StandardCharsets.UTF_16LE);
        try (var language = new TreeSitterCSharp(); var parser = new TSParser()) {
            if (!parser.setLanguage(language)) throw new IllegalStateException("Incompatible C# grammar");
            try (var tree = parser.parse(new byte[8_192], null, (buffer, offset, position) -> {
                int count = Math.min(buffer.length, bytes.length - offset);
                if (count <= 0) return 0;
                System.arraycopy(bytes, offset, buffer, 0, count);
                return count;
            }, TSInputEncoding.TSInputEncodingUTF16LE)) {
                return tree == null ? EMPTY : read(tree.getRootNode(), masked);
            }
        }
    }

    private static String maskDirectives(String source) {
        var matcher = PREAMBLE.matcher(source);
        var masked = new StringBuilder(source);
        int start = 0;
        while (start < source.length() && matcher.region(start, source.length()).lookingAt()) {
            if (source.startsWith("#:", start)) masked.replace(start, matcher.end(), " ".repeat(matcher.end() - start));
            start = matcher.end();
        }
        return masked.toString();
    }

    private static Analysis read(TSNode root, String source) {
        boolean staticImport = false;
        var shadowed = new HashSet<String>();
        Set<String> receivers = new HashSet<>(Set.of(TARGETS));
        for (TSNode child : named(root)) {
            if (is(child, "using_directive")) {
                var parts = named(child);
                var alias = child.getChildByFieldName("name");
                String imported = qualified(text(source, last(parts)));
                if (imported.equals(TARGETS)) {
                    if (!alias.isNull()) receivers.add(qualified(text(source, alias)));
                    for (int i = 0; i < child.getChildCount(); i++)
                        if (is(child.getChild(i), "static")) staticImport = true;
                } else if (imported.equals(NAMESPACE) && alias.isNull()) {
                    receivers.add("Targets");
                }
            } else if (is(child, "global_statement")) {
                for (TSNode declaration : named(child))
                    if (is(declaration, "local_function_statement"))
                        shadowed.add(qualified(text(source, declaration.getChildByFieldName("name"))));
            }
        }

        var declarations = new ArrayList<Target>();
        boolean incomplete = false;
        boolean isBuild = false;
        var pending = new ArrayDeque<TSNode>();
        pending.push(root);
        while (!pending.isEmpty()) {
            var call = pending.pop();
            for (int i = call.getNamedChildCount() - 1; i >= 0; i--) pending.push(call.getNamedChild(i));
            if (!is(call, "invocation_expression")) continue;
            var fn = call.getChildByFieldName("function");
            String method;
            if (is(fn, "identifier") && staticImport) {
                method = qualified(text(source, fn));
                if (shadowed.contains(method)) continue;
            } else if (is(fn, "member_access_expression")) {
                method = qualified(text(source, fn.getChildByFieldName("name")));
                if (!method.equals("Target") && !method.equals("RunTarget")) continue;
                if (!receivers.contains(qualified(text(source, fn.getChildByFieldName("expression"))))) continue;
            } else continue;
            if (method.equals("RunTarget")) {
                isBuild = true;
                continue;
            }
            if (!method.equals("Target")) continue;
            if (!is(call.getParent(), "expression_statement") || !is(call.getParent().getParent(), "global_statement")) {
                incomplete = true;
                continue;
            }
            var args = named(call.getChildByFieldName("arguments")).stream().filter(n -> is(n, "argument")).toList();
            var name = literal(argument(source, args, "name", 0), source);
            if (name == null) {
                incomplete = true;
                continue;
            }
            var deps = new ArrayList<Literal>();
            for (TSNode node : dependencyElements(argument(source, args, "dependsOn", 1))) {
                var dependency = literal(node, source);
                if (dependency != null) deps.add(dependency);
            }
            declarations.add(new Target(name, List.copyOf(deps), span(fn)));
        }
        return index(declarations, incomplete, isBuild);
    }

    private static TSNode argument(String source, List<TSNode> args, String name, int slot) {
        for (TSNode arg : args)
            if (qualified(text(source, arg.getChildByFieldName("name"))).equals(name)) return last(named(arg));
        if (args.size() <= slot || !args.get(slot).getChildByFieldName("name").isNull()) return null;
        return last(named(args.get(slot)));
    }

    private static List<TSNode> dependencyElements(TSNode node) {
        if (is(node, "element_binding_expression") || is(node, "collection_expression")) {
            return named(node).stream().map(child -> {
                if (is(child, "argument") || is(child, "collection_element") || is(child, "expression_element")) {
                    var children = named(child);
                    return children.isEmpty() ? child : children.getFirst();
                }
                return child;
            }).toList();
        }
        if (is(node, "implicit_array_creation_expression") || is(node, "array_creation_expression"))
            return named(node).stream().filter(child -> is(child, "initializer_expression"))
                .findFirst().map(Targets::named).orElse(List.of());
        return List.of();
    }

    private static Literal literal(TSNode node, String source) {
        if (node == null || node.isNull() || node.hasError() || node.isMissing()) return null;
        String raw = text(source, node);
        String value;
        if (is(node, "string_literal") && raw.endsWith("\"")) {
            var decoded = new StringBuilder();
            for (TSNode child : named(node)) {
                if (is(child, "string_literal_content")) decoded.append(text(source, child));
                else if (is(child, "escape_sequence")) {
                    String escape = text(source, child).substring(1);
                    if (escape.length() == 1 && ESCAPES.containsKey(escape.charAt(0)))
                        decoded.append(ESCAPES.get(escape.charAt(0)));
                    else if (HEX.matcher(escape).matches()) {
                        long code = Long.parseLong(escape.substring(1), 16);
                        if (code > Character.MAX_CODE_POINT) return null;
                        decoded.appendCodePoint((int) code);
                    } else return null;
                } else return null;
            }
            value = decoded.toString();
        } else if (is(node, "verbatim_string_literal") && raw.endsWith("\"")) {
            value = raw.substring(2, raw.length() - 1).replace("\"\"", "\"");
        } else if (is(node, "raw_string_literal") && !raw.contains("\n") && !raw.contains("\r")) {
            value = named(node).stream().filter(child -> is(child, "raw_string_content"))
                .findFirst().map(child -> text(source, child)).orElse("");
        } else return null;
        return new Literal(value, span(node));
    }

    private static Analysis index(List<Target> declarations, boolean incomplete, boolean isBuild) {
        Map<String, List<Target>> byName = new LinkedHashMap<>();
        var definitions = new ArrayList<Definition>();
        var diagnostics = new ArrayList<Diagnostic>();
        Map<Target, List<Edge>> graph = new LinkedHashMap<>();
        for (Target target : declarations) {
            if (!target.name.value.isBlank())
                byName.computeIfAbsent(key(target.name.value), ignored -> new ArrayList<>()).add(target);
        }
        for (var group : byName.values()) {
            if (group.size() > 1)
                for (Target target : group)
                    diagnostics.add(new Diagnostic("duplicate-target",
                        "Target \"%s\" is declared more than once.".formatted(target.name.value), target.name.span));
        }
        for (Target target : declarations) {
            var edges = new ArrayList<Edge>();
            for (Literal dependency : target.dependencies) {
                var matches = byName.get(key(dependency.value));
                if (matches != null && matches.size() == 1) {
                    var destination = matches.getFirst();
                    edges.add(new Edge(dependency, destination));
                    definitions.add(new Definition(dependency.span, destination.name.span));
                } else if (matches == null && !incomplete) {
                    diagnostics.add(new Diagnostic("unknown-dependency",
                        "Target \"%s\" depends on unknown target \"%s\".".formatted(target.name.value, dependency.value),
                        dependency.span));
                }
            }
            graph.put(target, List.copyOf(edges));
        }
        var runnable = declarations.stream().filter(t -> byName.getOrDefault(key(t.name.value), List.of()).size() == 1).toList();
        reportCycles(runnable, graph, diagnostics);
        return new Analysis(runnable, List.copyOf(definitions), List.copyOf(diagnostics), Map.copyOf(graph), isBuild);
    }

    private static void reportCycles(List<Target> runnable, Map<Target, List<Edge>> graph, List<Diagnostic> diagnostics) {
        record Frame(Target target, java.util.Iterator<Edge> edges) {}
        var visited = new HashSet<Target>();
        var active = new LinkedHashMap<Target, Integer>();
        var stack = new ArrayDeque<Frame>();
        for (Target root : runnable) {
            if (!visited.add(root)) continue;
            stack.push(new Frame(root, graph.get(root).iterator()));
            active.put(root, 0);
            while (!stack.isEmpty()) {
                var frame = stack.peek();
                if (!frame.edges.hasNext()) {
                    active.remove(stack.pop().target);
                    continue;
                }
                var edge = frame.edges.next();
                var start = active.get(edge.target);
                if (start != null) {
                    var names = new ArrayList<>(active.keySet().stream().skip(start).map(t -> t.name.value).toList());
                    names.add(edge.target.name.value);
                    diagnostics.add(new Diagnostic("dependency-cycle", "Dependency cycle: " + String.join(" → ", names) + ".",
                        edge.dependency.span));
                } else if (visited.add(edge.target)) {
                    active.put(edge.target, stack.size());
                    stack.push(new Frame(edge.target, graph.get(edge.target).iterator()));
                }
            }
        }
    }

    private static String key(String name) {
        var key = new StringBuilder();
        name.codePoints().forEach(cp -> {
            String character = Character.toString(cp);
            String upper = character.toUpperCase(Locale.ROOT);
            key.append(upper.length() == character.length() ? upper : character);
        });
        return key.toString();
    }

    private static List<TSNode> named(TSNode node) {
        var result = new ArrayList<TSNode>();
        for (int i = 0; i < node.getNamedChildCount(); i++) {
            var child = node.getNamedChild(i);
            if (!is(child, "comment")) result.add(child);
        }
        return result;
    }

    private static TSNode last(List<TSNode> nodes) { return nodes.isEmpty() ? null : nodes.getLast(); }
    private static boolean is(TSNode node, String type) { return node != null && !node.isNull() && type.equals(node.getType()); }
    private static String qualified(String text) {
        return QUALIFIED_TRIVIA.matcher(text).replaceAll("").replaceFirst("^global::", "");
    }
    private static Span span(TSNode node) { return new Span(node.getStartByte() / 2, node.getEndByte() / 2); }
    private static String text(String source, TSNode node) {
        if (node == null || node.isNull()) return "";
        var span = span(node);
        return source.substring(span.start, span.end);
    }
}
