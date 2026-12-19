package net.peachpied.rider;

import com.intellij.codeInsight.navigation.actions.GotoDeclarationHandler;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.fileEditor.FileDocumentManager;
import com.intellij.openapi.vfs.LocalFileSystem;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiManager;
import java.io.IOException;
import java.util.ArrayList;

public final class PhpFunctionNavigation implements GotoDeclarationHandler {
    @Override
    public PsiElement[] getGotoDeclarationTargets(PsiElement element, int offset, Editor editor) {
        var project = editor.getProject();
        var doc = editor.getDocument();
        var file = FileDocumentManager.getInstance().getFile(doc);
        if (project == null || file == null || !"php".equalsIgnoreCase(file.getExtension()) ||
            !file.isInLocalFileSystem() || offset < 0 || offset > doc.getTextLength()) return null;

        int line = doc.getLineNumber(offset);
        int start = doc.getLineStartOffset(line);
        String text = doc.getCharsSequence().subSequence(start, doc.getLineEndOffset(line)).toString();
        String call = PhpFunctionIndex.callAt(text, offset - start);
        if (call == null) return null;

        var targets = new ArrayList<PsiElement>();
        String name = call.substring(call.lastIndexOf('\\') + 1);
        try {
            for (var match : PhpFunctionIndex.find(file.toNioPath(), call)) {
                var target = LocalFileSystem.getInstance().findFileByNioFile(match.file());
                if (target == null) continue;
                var psi = PsiManager.getInstance(project).findFile(target);
                if (psi == null) continue;
                var source = psi.getViewProvider().getDocument();
                if (source == null || match.line() < 0 || match.line() >= source.getLineCount()) continue;
                int position = source.getLineStartOffset(match.line()) + match.column();
                if (position >= 0 && position + name.length() <= source.getTextLength() &&
                    name.equalsIgnoreCase(source.getCharsSequence().subSequence(position, position + name.length()).toString()))
                    targets.add(new PhpFunctionTarget(psi, name, position));
            }
        } catch (IOException | NumberFormatException unavailable) {
            return null;
        }
        return targets.isEmpty() ? null : targets.toArray(PsiElement[]::new);
    }
}
