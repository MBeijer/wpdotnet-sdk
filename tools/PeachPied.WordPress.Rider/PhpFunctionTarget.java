package net.peachpied.rider;

import com.intellij.openapi.util.TextRange;
import com.intellij.openapi.fileEditor.OpenFileDescriptor;
import com.intellij.psi.PsiFile;
import com.intellij.psi.impl.FakePsiElement;

// Rider may present PHP as a single plain-text element. Anchor the target
// to the actual identifier even when the file has no PHP syntax tree.
final class PhpFunctionTarget extends FakePsiElement {
    private final PsiFile file;
    private final String name;
    private final int offset;

    PhpFunctionTarget(PsiFile file, String name, int offset) {
        this.file = file;
        this.name = name;
        this.offset = offset;
    }

    @Override public boolean canNavigate() { return file.isValid(); }
    @Override public boolean canNavigateToSource() { return canNavigate(); }
    @Override public void navigate(boolean focus) {
        new OpenFileDescriptor(file.getProject(), file.getVirtualFile(), offset).navigate(focus);
    }
    @Override public String getLocationString() { return file.getVirtualFile().getPresentableUrl(); }
    @Override public PsiFile getParent() { return file; }
    @Override public String getName() { return name; }
    @Override public int getTextOffset() { return offset; }
    @Override public TextRange getTextRange() { return TextRange.from(offset, name.length()); }
}
