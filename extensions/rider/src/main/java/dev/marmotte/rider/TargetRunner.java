package dev.marmotte.rider;

import com.intellij.execution.configurations.GeneralCommandLine;
import com.intellij.execution.executors.DefaultRunExecutor;
import com.intellij.execution.filters.TextConsoleBuilderFactory;
import com.intellij.execution.process.KillableColoredProcessHandler;
import com.intellij.execution.process.ProcessListener;
import com.intellij.execution.process.ProcessEvent;
import com.intellij.execution.ui.RunContentDescriptor;
import com.intellij.execution.ui.RunContentManager;
import com.intellij.ide.trustedProjects.TrustedProjects;
import com.intellij.notification.NotificationGroupManager;
import com.intellij.notification.NotificationType;
import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.application.ModalityState;
import com.intellij.openapi.application.ReadAction;
import com.intellij.openapi.fileEditor.FileDocumentManager;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.roots.ProjectFileIndex;
import com.intellij.openapi.util.io.FileUtil;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.util.concurrency.AppExecutorUtil;
import org.jetbrains.annotations.NotNull;

import javax.swing.JButton;
import javax.swing.JPanel;
import java.awt.BorderLayout;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ScheduledFuture;
import java.util.concurrent.TimeUnit;
import java.util.function.Consumer;

final class TargetRunner {
    private static final String GROUP = "Marmotte.Devops";

    static boolean canRun(Project project, VirtualFile file) {
        return !project.isDisposed() && TrustedProjects.isProjectTrusted(project) && inProject(project, file);
    }

    private static boolean inProject(Project project, VirtualFile file) {
        if (!TargetDocuments.supports(file)) return false;
        // File-based apps may sit alongside the solution without belonging to a .csproj.
        var base = project.getBasePath();
        return (base != null && FileUtil.isAncestor(base, file.getPath(), true))
            || ProjectFileIndex.getInstance(project).isInContent(file);
    }

    static Session start(Project project, VirtualFile file, String name, boolean noDeps, boolean tracked,
                         Consumer<Session> changed) {
        if (!canRun(project, file)) {
            showNotification(project, "Open the script in a trusted project before running Marmotte targets.", NotificationType.WARNING);
            return null;
        }
        var manager = FileDocumentManager.getInstance();
        var document = manager.getDocument(file);
        if (document == null) return null;
        manager.saveDocument(document);
        if (manager.isDocumentUnsaved(document)) {
            showNotification(project, "Save this script before running a Marmotte target.", NotificationType.WARNING);
            return null;
        }
        final Session session;
        try {
            session = new Session(project, name, noDeps, tracked ? new ProgressLog(name) : null, changed);
        } catch (IOException error) {
            showNotification(project, "Could not create the Marmotte progress file: " + error.getMessage(), NotificationType.ERROR);
            return null;
        }
        var snapshot = TargetDocuments.snapshot(document);
        AppExecutorUtil.getAppExecutorService().execute(() -> {
            try {
                var analysis = TargetDocuments.analyze(document, snapshot);
                if (!analysis.isBuild() || analysis.find(name) == null) {
                    session.fail("This Marmotte target has changed. Use the updated Run action.");
                    return;
                }
                if (!ReadAction.compute(() -> canRun(project, file)) || manager.isDocumentUnsaved(document)
                    || document.getModificationStamp() != snapshot.stamp()) {
                    session.fail("The script or project changed before the target started. Try again.");
                    return;
                }
                session.launch(file.toNioPath());
            } catch (Exception error) {
                session.fail("Could not start the Marmotte target: " + error.getMessage());
            }
        });
        return session;
    }

    static List<String> arguments(Path script, String target, boolean noDeps) {
        var args = new ArrayList<>(List.of("run", "--file", script.toString(), "--", "--target", target));
        if (noDeps) args.add("--no-deps");
        return List.copyOf(args);
    }

    private static void showNotification(Project project, String message, NotificationType type) {
        if (!project.isDisposed())
            NotificationGroupManager.getInstance().getNotificationGroup(GROUP).createNotification(message, type).notify(project);
    }

    private static void later(Runnable runnable) {
        ApplicationManager.getApplication().invokeLater(runnable, ModalityState.nonModal());
    }

    static final class Session {
        private final Project project;
        private final String name;
        private final boolean noDeps;
        private final ProgressLog progress;
        private final Consumer<Session> changed;
        private volatile KillableColoredProcessHandler handler;
        private ScheduledFuture<?> poller;

        private Session(Project project, String name, boolean noDeps, ProgressLog progress, Consumer<Session> changed) {
            this.project = project;
            this.name = name;
            this.noDeps = noDeps;
            this.progress = progress;
            this.changed = changed;
        }

        ProgressLog.State state() { return progress == null ? null : progress.snapshot(); }

        void stop(String runId) {
            if (progress != null && progress.stop(runId)) {
                if (handler != null) handler.destroyProcess();
                changed.accept(this);
            }
        }

        private void launch(Path script) throws com.intellij.execution.ExecutionException {
            var command = new GeneralCommandLine("dotnet").withParameters(arguments(script, name, noDeps))
                .withWorkDirectory(script.getParent().toFile()).withCharset(StandardCharsets.UTF_8);
            if (progress != null) command.withEnvironment(ProgressLog.ENV, progress.file.toString());
            var process = new KillableColoredProcessHandler(command);
            process.addProcessListener(new ProcessListener() {
                @Override public void processTerminated(@NotNull ProcessEvent event) { finish(event.getExitCode()); }
            });
            if (progress != null)
                poller = AppExecutorUtil.getAppScheduledExecutorService().scheduleWithFixedDelay(() -> {
                    if (progress.poll() != null) later(() -> changed.accept(this));
                }, 150, 150, TimeUnit.MILLISECONDS);
            handler = process;
            later(() -> showConsole(process));
        }

        private void showConsole(KillableColoredProcessHandler process) {
            if (project.isDisposed() || (progress != null && progress.snapshot().stopping())) {
                // Starting notification is still needed for the termination listener and temporary-file cleanup.
                process.startNotify();
                process.destroyProcess();
                return;
            }
            try {
                var console = TextConsoleBuilderFactory.getInstance().createBuilder(project).getConsole();
                console.attachToProcess(process);
                var panel = new JPanel(new BorderLayout());
                panel.add(console.getComponent(), BorderLayout.CENTER);
                var stop = new JButton("Stop");
                stop.addActionListener(event -> {
                    if (progress != null) stop(progress.runId);
                    else process.destroyProcess();
                    stop.setEnabled(false);
                });
                process.addProcessListener(new ProcessListener() {
                    @Override public void processTerminated(@NotNull ProcessEvent event) {
                        later(() -> stop.setEnabled(false));
                    }
                });
                var controls = new JPanel(new java.awt.FlowLayout(java.awt.FlowLayout.LEADING));
                controls.add(stop);
                panel.add(controls, BorderLayout.NORTH);
                var title = "Marmotte.Devops · " + name + (noDeps ? " --no-deps" : "");
                var descriptor = new RunContentDescriptor(console, process, panel, title);
                var executor = DefaultRunExecutor.getRunExecutorInstance();
                var content = RunContentManager.getInstance(project);
                content.showRunContent(executor, descriptor);
                content.toFrontRunContent(executor, descriptor);
                process.startNotify();
            } catch (RuntimeException error) {
                if (!process.isStartNotified()) process.startNotify();
                process.destroyProcess();
                showNotification(project, "Could not show the Marmotte run console: " + error.getMessage(), NotificationType.ERROR);
            }
        }

        private void fail(String message) {
            finish(1);
            later(() -> showNotification(project, message, NotificationType.ERROR));
        }

        private void finish(int exitCode) {
            if (poller != null) poller.cancel(false);
            if (progress != null) {
                progress.finish(exitCode);
                later(() -> changed.accept(this));
            }
        }
    }
}
