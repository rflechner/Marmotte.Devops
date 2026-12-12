package dev.marmotte.rider;

import com.intellij.icons.AllIcons;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.ExternalAnnotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.openapi.actionSystem.ActionGroup;
import com.intellij.openapi.actionSystem.ActionUpdateThread;
import com.intellij.openapi.actionSystem.AnActionEvent;
import com.intellij.openapi.actionSystem.DefaultActionGroup;
import com.intellij.openapi.editor.Document;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.editor.markup.GutterIconRenderer;
import com.intellij.openapi.project.DumbAware;
import com.intellij.openapi.project.DumbAwareAction;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.util.TextRange;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.psi.PsiFile;
import org.jetbrains.annotations.NotNull;

import javax.swing.Icon;

public final class TargetAnnotator
    extends ExternalAnnotator<TargetAnnotator.Input, TargetAnnotator.Output> implements DumbAware {
    record Input(Document document, TargetDocuments.Snapshot snapshot) {}
    record Output(Input input, Targets.Analysis analysis) {}

    @Override
    public Input collectInformation(@NotNull PsiFile file, @NotNull Editor editor, boolean hasErrors) {
        if (!TargetDocuments.supports(file.getVirtualFile())) return null;
        return new Input(editor.getDocument(), TargetDocuments.snapshot(editor.getDocument()));
    }

    @Override
    public Output doAnnotate(Input input) {
        return new Output(input, TargetDocuments.analyze(input.document, input.snapshot));
    }

    @Override
    public void apply(@NotNull PsiFile file, Output output, @NotNull AnnotationHolder holder) {
        if (output.input.snapshot.stamp() != output.input.document.getModificationStamp()) return;
        for (var diagnostic : output.analysis.diagnostics())
            holder.newAnnotation(HighlightSeverity.ERROR, diagnostic.message()).range(range(diagnostic.span())).create();
        for (var target : output.analysis.runnable())
            holder.newSilentAnnotation(HighlightSeverity.INFORMATION).range(range(target.call()))
                .gutterIconRenderer(new TargetGutter(file.getProject(), file.getVirtualFile(), target.name().value(),
                    target.call().start())).create();
    }

    private static TextRange range(Targets.Span span) { return new TextRange(span.start(), span.end()); }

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
