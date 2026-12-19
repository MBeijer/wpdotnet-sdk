package net.peachpied.rider;

import com.intellij.codeInsight.navigation.actions.GotoDeclarationHandler;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.fileEditor.FileDocumentManager;
import com.intellij.openapi.vfs.LocalFileSystem;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiManager;
import java.util.ArrayList;

public final class PhpFunctionNavigation implements GotoDeclarationHandler {
    @Override
    public PsiElement[] getGotoDeclarationTargets(PsiElement element, int offset, Editor editor) {
        var project = editor.getProject();
        var doc = editor.getDocument();
        var file = FileDocumentManager.getInstance().getFile(doc);
        if (project == null || project.getBasePath() == null || file == null ||
            !"php".equalsIgnoreCase(file.getExtension()) || !file.isInLocalFileSystem()) return null;

        var index = project.getService(PhpIndexService.class).current();
        if (index == null) return null;
        var targets = new ArrayList<PsiElement>();
        for (var match : index.find(file.toNioPath(), doc.getCharsSequence(), offset)) {
            var target = LocalFileSystem.getInstance().findFileByNioFile(match.file());
            if (target == null) continue;
            var psi = PsiManager.getInstance(project).findFile(target);
            if (psi == null) continue;
            var source = psi.getViewProvider().getDocument();
            String name = match.name();
            int position = match.offset();
            if (source != null && position >= 0 && position + name.length() <= source.getTextLength() &&
                name.equalsIgnoreCase(source.getCharsSequence().subSequence(position, position + name.length()).toString()))
                targets.add(new PhpFunctionTarget(psi, name, position));
        }
        return targets.isEmpty() ? null : targets.toArray(PsiElement[]::new);
    }
}
