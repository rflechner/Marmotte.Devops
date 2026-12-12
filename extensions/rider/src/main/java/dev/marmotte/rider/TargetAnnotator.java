package dev.marmotte.rider;

import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.ExternalAnnotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.openapi.editor.Document;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.project.DumbAware;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.PsiFile;
import org.jetbrains.annotations.NotNull;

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
    }

    private static TextRange range(Targets.Span span) { return new TextRange(span.start(), span.end()); }
}
