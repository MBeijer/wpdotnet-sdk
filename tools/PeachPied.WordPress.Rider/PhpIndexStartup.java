package net.peachpied.rider;

import com.intellij.openapi.project.Project;
import com.intellij.openapi.startup.ProjectActivity;
import kotlin.Unit;
import kotlin.coroutines.Continuation;

public final class PhpIndexStartup implements ProjectActivity {
    @Override public Object execute(Project project, Continuation<? super Unit> continuation) {
        if (project.getBasePath() != null) project.getService(PhpIndexService.class);
        return Unit.INSTANCE;
    }
}
