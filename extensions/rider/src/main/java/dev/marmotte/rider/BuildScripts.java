package dev.marmotte.rider;

import com.intellij.openapi.editor.Document;
import com.intellij.openapi.fileEditor.FileDocumentManager;
import com.intellij.openapi.progress.ProgressManager;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.roots.ProjectFileIndex;
import com.intellij.openapi.vfs.LocalFileSystem;
import com.intellij.openapi.vfs.VFileProperty;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.openapi.vfs.VirtualFileManager;

import java.util.ArrayDeque;
import java.util.Arrays;
import java.util.Comparator;
import java.util.function.Function;
import java.util.function.Predicate;

/** Resolve the active script first, then search project directories breadth-first. */
final class BuildScripts {
    record Script(VirtualFile file, Document document, Targets.Analysis analysis) {}

    private record Fallback(long structure, VirtualFile file) {}

    private final Project project;
    private volatile Fallback cached;

    BuildScripts(Project project) { this.project = project; }

    void invalidate() { cached = null; }

    Script resolve(VirtualFile active) {
        var current = read(active);
        if (current != null) return current;
        // Avoid walking the project again on every keystroke in an unrelated file.
        long structure = VirtualFileManager.getInstance().getStructureModificationCount();
        var previous = cached;
        if (previous != null && previous.structure == structure) {
            if (previous.file == null) return null;
            var fallback = read(previous.file);
            if (fallback != null) return fallback;
        }
        var result = search();
        cached = new Fallback(structure, result == null ? null : result.file);
        return result;
    }

    private Script search() {
        var base = project.getBasePath();
        if (base == null) return null;
        var root = LocalFileSystem.getInstance().findFileByPath(base);
        if (root == null) return null;
        return search(root, ProjectFileIndex.getInstance(project)::isExcluded, BuildScripts::read);
    }

    static Script search(VirtualFile root, Predicate<VirtualFile> excluded, Function<VirtualFile, Script> load) {
        var directories = new ArrayDeque<VirtualFile>();
        directories.add(root);
        while (!directories.isEmpty()) {
            ProgressManager.checkCanceled();
            var directory = directories.remove();
            var file = directory.findChild("build.cs");
            if (file != null && !excluded.test(file)) {
                var build = load.apply(file);
                if (build != null) return build;
            }
            Arrays.stream(directory.getChildren())
                .filter(VirtualFile::isDirectory)
                .filter(child -> !child.is(VFileProperty.SYMLINK) && !excluded.test(child))
                .sorted(Comparator.comparing(VirtualFile::getName))
                .forEach(directories::add);
        }
        return null;
    }

    private static Script read(VirtualFile file) {
        if (!TargetDocuments.supports(file) || file.isDirectory()) return null;
        var document = FileDocumentManager.getInstance().getDocument(file);
        if (document == null) return null;
        var analysis = TargetDocuments.analyze(document, TargetDocuments.snapshot(document));
        return analysis.isBuild() ? new Script(file, document, analysis) : null;
    }
}
