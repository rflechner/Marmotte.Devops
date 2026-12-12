package dev.marmotte.rider;

import com.intellij.codeInsight.navigation.actions.GotoDeclarationHandler;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.fileEditor.OpenFileDescriptor;
import com.intellij.openapi.project.DumbAware;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.impl.FakePsiElement;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

public final class DependencyNavigation implements GotoDeclarationHandler, DumbAware {
    @Override
    public PsiElement @Nullable [] getGotoDeclarationTargets(@Nullable PsiElement source, int offset, @NotNull Editor editor) {
        if (source == null || !TargetDocuments.supports(editor.getDocument())) return null;
        var document = editor.getDocument();
        var analysis = TargetDocuments.analyze(document, TargetDocuments.snapshot(document));
        for (var definition : analysis.definitions())
            if (definition.from().contains(offset)) return new PsiElement[] {
                new Destination(source.getContainingFile(), definition.to())
            };
        return null;
    }

    private static final class Destination extends FakePsiElement {
        private final PsiFile file;
        private final Targets.Span span;

        private Destination(PsiFile file, Targets.Span span) {
            this.file = file;
            this.span = span;
        }

        @Override public PsiElement getParent() { return file; }
        @Override public PsiFile getContainingFile() { return file; }
        @Override public String getName() { return "Marmotte target"; }
        @Override public TextRange getTextRange() { return new TextRange(span.start(), span.end()); }
        @Override public int getTextOffset() { return span.start(); }
        @Override public boolean isValid() { return file.isValid(); }
        @Override public boolean canNavigate() { return isValid() && file.getVirtualFile() != null; }
        @Override public boolean canNavigateToSource() { return canNavigate(); }
        @Override public void navigate(boolean requestFocus) {
            if (canNavigate()) new OpenFileDescriptor(file.getProject(), file.getVirtualFile(), span.start()).navigate(requestFocus);
        }
    }
}
