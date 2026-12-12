package dev.marmotte.rider;

import com.intellij.openapi.editor.Document;
import com.intellij.openapi.fileEditor.FileDocumentManager;
import com.intellij.openapi.util.Key;
import com.intellij.openapi.vfs.VirtualFile;

final class TargetDocuments {
    record Snapshot(CharSequence text, long stamp) {}
    private record Cached(long stamp, Targets.Analysis analysis) {}
    private static final Key<Cached> ANALYSIS = Key.create("marmotte.targets.analysis");

    static boolean supports(VirtualFile file) {
        return file != null && file.isValid() && file.isInLocalFileSystem() && "cs".equalsIgnoreCase(file.getExtension());
    }

    static boolean supports(Document document) {
        return document != null && supports(FileDocumentManager.getInstance().getFile(document));
    }

    static Snapshot snapshot(Document document) {
        return new Snapshot(document.getImmutableCharSequence(), document.getModificationStamp());
    }

    static Targets.Analysis analyze(Document document, Snapshot snapshot) {
        var cached = document.getUserData(ANALYSIS);
        if (cached != null && cached.stamp == snapshot.stamp) return cached.analysis;
        var analysis = Targets.analyze(snapshot.text.toString());
        if (document.getModificationStamp() == snapshot.stamp)
            document.putUserData(ANALYSIS, new Cached(snapshot.stamp, analysis));
        return analysis;
    }
}
