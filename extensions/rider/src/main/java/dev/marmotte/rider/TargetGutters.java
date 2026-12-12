package dev.marmotte.rider;

import com.intellij.icons.AllIcons;
import com.intellij.openapi.Disposable;
import com.intellij.openapi.actionSystem.ActionGroup;
import com.intellij.openapi.actionSystem.ActionUpdateThread;
import com.intellij.openapi.actionSystem.AnActionEvent;
import com.intellij.openapi.actionSystem.DefaultActionGroup;
import com.intellij.openapi.application.ModalityState;
import com.intellij.openapi.application.ReadAction;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.editor.EditorKind;
import com.intellij.openapi.editor.event.DocumentEvent;
import com.intellij.openapi.editor.event.DocumentListener;
import com.intellij.openapi.editor.event.EditorFactoryEvent;
import com.intellij.openapi.editor.event.EditorFactoryListener;
import com.intellij.openapi.editor.markup.GutterIconRenderer;
import com.intellij.openapi.editor.markup.HighlighterLayer;
import com.intellij.openapi.editor.markup.HighlighterTargetArea;
import com.intellij.openapi.editor.markup.RangeHighlighter;
import com.intellij.openapi.fileEditor.FileDocumentManager;
import com.intellij.openapi.project.DumbAware;
import com.intellij.openapi.project.DumbAwareAction;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.util.Disposer;
import com.intellij.openapi.util.Key;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.util.concurrency.AppExecutorUtil;
import org.jetbrains.annotations.NotNull;

import javax.swing.Icon;
import java.util.ArrayList;
import java.util.List;

/** Keep run actions available even when Rider skips highlighting for a standalone script. */
public final class TargetGutters implements EditorFactoryListener, DumbAware {
    private static final Key<Markers> MARKERS = Key.create("marmotte.targets.markers");

    @Override public void editorCreated(@NotNull EditorFactoryEvent event) {
        var editor = event.getEditor();
        if (editor.getEditorKind() != EditorKind.MAIN_EDITOR || editor.getProject() == null) return;
        var file = FileDocumentManager.getInstance().getFile(editor.getDocument());
        if (!TargetDocuments.supports(file)) return;
        var markers = new Markers(editor, file);
        editor.putUserData(MARKERS, markers);
        editor.getDocument().addDocumentListener(markers, markers);
        markers.refresh();
    }

    @Override public void editorReleased(@NotNull EditorFactoryEvent event) {
        var editor = event.getEditor();
        var markers = editor.getUserData(MARKERS);
        if (markers == null) return;
        Disposer.dispose(markers);
    }

    private static final class Markers implements DocumentListener, Disposable {
        private final Editor editor;
        private final VirtualFile file;
        private final List<RangeHighlighter> icons = new ArrayList<>();

        Markers(Editor editor, VirtualFile file) {
            this.editor = editor;
            this.file = file;
        }

        @Override public void documentChanged(@NotNull DocumentEvent event) { refresh(); }

        void refresh() {
            var document = editor.getDocument();
            var snapshot = TargetDocuments.snapshot(document);
            ReadAction.nonBlocking(() -> TargetDocuments.analyze(document, snapshot))
                .coalesceBy(this).expireWith(this)
                .finishOnUiThread(ModalityState.nonModal(), analysis -> {
                    if (editor.isDisposed() || editor.getUserData(MARKERS) != this
                            || document.getModificationStamp() != snapshot.stamp()) return;
                    clear();
                    if (!analysis.isBuild()) return;
                    for (var target : analysis.runnable()) {
                        var call = target.call();
                        var icon = editor.getMarkupModel().addRangeHighlighter(call.start(), call.end(),
                            HighlighterLayer.ADDITIONAL_SYNTAX, null, HighlighterTargetArea.EXACT_RANGE);
                        icon.setGutterIconRenderer(new TargetGutter(editor.getProject(), file,
                            target.name().value(), call.start()));
                        icons.add(icon);
                    }
                }).submit(AppExecutorUtil.getAppExecutorService());
        }

        @Override public void dispose() {
            editor.putUserData(MARKERS, null);
            clear();
        }

        private void clear() {
            icons.forEach(RangeHighlighter::dispose);
            icons.clear();
        }
    }

    private record GutterKey(Project project, VirtualFile file, String name, int offset) {}

    private static final class TargetGutter extends GutterIconRenderer implements DumbAware {
        private final GutterKey key;
        private final ActionGroup actions;

        private TargetGutter(Project project, VirtualFile file, String name, int offset) {
            key = new GutterKey(project, file, name, offset);
            actions = new DefaultActionGroup(
                new RunAction(key, false), new RunAction(key, true),
                new DumbAwareAction("Show plan") {
                    @Override public void actionPerformed(@NotNull AnActionEvent event) {
                        PlanWindow.show(key.project, key.file, key.name);
                    }
                });
        }

        @Override public @NotNull Icon getIcon() { return AllIcons.RunConfigurations.TestState.Run; }
        @Override public String getTooltipText() { return "Marmotte Targets — " + key.name; }
        @Override public boolean isNavigateAction() { return true; }
        @Override public ActionGroup getPopupMenuActions() { return actions; }
        @Override public boolean equals(Object other) { return other instanceof TargetGutter gutter && key.equals(gutter.key); }
        @Override public int hashCode() { return key.hashCode(); }
    }

    private static final class RunAction extends DumbAwareAction {
        private final GutterKey key;
        private final boolean noDeps;

        private RunAction(GutterKey key, boolean noDeps) {
            // Avoid the supplier-based text overload for target names containing mnemonic markers.
            super();
            getTemplatePresentation().setText("Run " + key.name + (noDeps ? " --no-deps" : ""), false);
            this.key = key;
            this.noDeps = noDeps;
        }

        @Override public @NotNull ActionUpdateThread getActionUpdateThread() { return ActionUpdateThread.BGT; }

        @Override public void update(@NotNull AnActionEvent event) {
            event.getPresentation().setEnabled(TargetRunner.canRun(key.project, key.file));
        }

        @Override public void actionPerformed(@NotNull AnActionEvent event) {
            TargetRunner.start(key.project, key.file, key.name, noDeps, false, ignored -> {});
        }
    }
}
