package net.peachpied.rider;

import com.intellij.ide.plugins.PluginManagerCore;
import com.intellij.execution.configurations.PathEnvironmentVariableUtil;
import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.Disposable;
import com.intellij.openapi.diagnostic.Logger;
import com.intellij.openapi.extensions.PluginId;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VirtualFileManager;
import com.intellij.openapi.vfs.newvfs.BulkFileListener;
import com.intellij.openapi.vfs.newvfs.events.VFileEvent;
import com.intellij.util.concurrency.AppExecutorUtil;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;
import java.util.List;
import java.util.concurrent.ScheduledFuture;
import java.util.concurrent.TimeUnit;

public final class PhpIndexService implements Disposable {
    private static final Logger LOG = Logger.getInstance(PhpIndexService.class);
    private final Path root;
    private volatile PhpFunctionIndex index;
    private ScheduledFuture<?> pending;
    private Process active;
    private boolean disposed;

    public PhpIndexService(Project project) {
        root = Path.of(project.getBasePath());
        ApplicationManager.getApplication().getMessageBus().connect(this).subscribe(VirtualFileManager.VFS_CHANGES, new BulkFileListener() {
            @Override public void after(List<? extends VFileEvent> events) {
                for (var event : events) {
                    var path = event.getPath();
                    boolean source = path.endsWith(".php") && !path.contains("/bin/") && !path.contains("/obj/");
                    boolean graph = path.endsWith(".sln") || path.endsWith(".slnx") || path.endsWith("proj")
                        || path.endsWith(".targets") || path.endsWith("/project.assets.json");
                    if ((source || graph) && Path.of(path).startsWith(root)) {
                        schedule(1000);
                        break;
                    }
                }
            }
        });
        schedule(0);
    }

    PhpFunctionIndex current() { return index; }

    private synchronized void schedule(int delay) {
        if (disposed) return;
        if (pending != null) pending.cancel(false);
        pending = AppExecutorUtil.getAppScheduledExecutorService().schedule(this::refresh, delay, TimeUnit.MILLISECONDS);
    }

    private void refresh() {
        try {
            var plugin = PluginManagerCore.getPlugin(PluginId.getId("net.peachpied.rider.php-navigation"));
            var scanner = plugin.getPluginPath().resolve("dotnet/PeachPied.WordPress.Rider.dll");
            var dotnet = PathEnvironmentVariableUtil.findFirst("dotnet");
            if (dotnet == null) throw new IOException("dotnet is missing from Rider’s PATH");
            Process process;
            synchronized (this) {
                if (disposed) return;
                if (active != null) {
                    schedule(1000);
                    return;
                }
                active = process = new ProcessBuilder(dotnet.toString(), "--roll-forward", "Major", scanner.toString(), root.toString())
                    .redirectError(ProcessBuilder.Redirect.INHERIT).start();
            }
            try (var reader = process.inputReader(StandardCharsets.UTF_8)) {
                var next = new PhpFunctionIndex(reader);
                int status = process.waitFor();
                if (status == 0) {
                    index = next;
                    LOG.info("Indexed " + next.fileCount() + " PHP sources");
                } else if (status != 143) LOG.warn("PHP navigation indexer exited with " + status);
            } finally {
                synchronized (this) {
                    process.destroy();
                    active = null;
                }
            }
        } catch (IOException e) {
            LOG.warn("Could not read PHP navigation index", e);
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        }
    }

    @Override public synchronized void dispose() {
        disposed = true;
        if (pending != null) pending.cancel(false);
        if (active != null) active.destroy();
    }
}
