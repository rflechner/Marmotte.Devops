package dev.marmotte.rider;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

record PlanModel(String selected, List<String> names, int issues, List<Tile> tiles,
                 List<Branch> forest, List<String> order, boolean noDeps, ProgressLog.State progress) {
    record Tile(String name, List<String> dependencies) {}
    record Branch(int index, List<Branch> children, boolean reference) {}

    static PlanModel build(Targets.Analysis analysis, String selected, boolean noDeps, ProgressLog.State progress) {
        var root = analysis.find(selected);
        var names = analysis.runnable().stream().map(t -> t.name().value()).toList();
        var tiles = analysis.runnable().stream().map(t -> new Tile(t.name().value(), analysis.graph().get(t).stream()
            .map(edge -> edge.target().name().value()).toList())).toList();
        return new PlanModel(root == null ? null : root.name().value(), names, analysis.diagnostics().size(),
            tiles, forest(tiles), order(analysis, root, noDeps), noDeps, progress);
    }

    private static List<Branch> forest(List<Tile> tiles) {
        Map<String, Integer> indices = new LinkedHashMap<>();
        var dependencies = new HashSet<String>();
        for (int i = 0; i < tiles.size(); i++) {
            indices.put(tiles.get(i).name, i);
            dependencies.addAll(tiles.get(i).dependencies);
        }
        var expanded = new HashSet<String>();
        var forest = new ArrayList<Branch>();
        for (Tile tile : tiles)
            if (!dependencies.contains(tile.name)) forest.add(branch(tile.name, tiles, indices, expanded));
        for (Tile tile : tiles)
            if (!expanded.contains(tile.name)) forest.add(branch(tile.name, tiles, indices, expanded));
        return forest;
    }

    private static Branch branch(String name, List<Tile> tiles, Map<String, Integer> indices, Set<String> expanded) {
        int index = indices.get(name);
        if (!expanded.add(name)) return new Branch(index, null, true);
        return new Branch(index, tiles.get(index).dependencies.stream()
            .map(child -> branch(child, tiles, indices, expanded)).toList(), false);
    }

    private static List<String> order(Targets.Analysis analysis, Targets.Target root, boolean noDeps) {
        if (root == null) return List.of();
        if (noDeps) return List.of(root.name().value());
        record Frame(Targets.Target target, java.util.Iterator<Targets.Edge> dependencies) {}
        var visited = new HashSet<Targets.Target>();
        var ordered = new ArrayList<String>();
        var stack = new ArrayDeque<Frame>();
        visited.add(root);
        stack.push(new Frame(root, analysis.graph().get(root).iterator()));
        while (!stack.isEmpty()) {
            var frame = stack.peek();
            if (!frame.dependencies.hasNext()) ordered.add(stack.pop().target.name().value());
            else {
                var next = frame.dependencies.next().target();
                if (visited.add(next)) stack.push(new Frame(next, analysis.graph().get(next).iterator()));
            }
        }
        return ordered;
    }
}
