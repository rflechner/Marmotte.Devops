package dev.marmotte.rider;

import com.google.gson.Gson;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParseException;
import com.google.gson.JsonParser;
import com.intellij.ide.util.PropertiesComponent;
import com.intellij.openapi.Disposable;
import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.application.ModalityState;
import com.intellij.openapi.application.ReadAction;
import com.intellij.openapi.editor.Document;
import com.intellij.openapi.editor.EditorFactory;
import com.intellij.openapi.editor.event.DocumentEvent;
import com.intellij.openapi.editor.event.DocumentListener;
import com.intellij.openapi.fileEditor.FileDocumentManager;
import com.intellij.openapi.fileEditor.FileEditorManager;
import com.intellij.openapi.fileEditor.FileEditorManagerEvent;
import com.intellij.openapi.fileEditor.FileEditorManagerListener;
import com.intellij.openapi.project.DumbAware;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.util.Disposer;
import com.intellij.openapi.util.Key;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.openapi.vfs.VirtualFileManager;
import com.intellij.openapi.vfs.newvfs.BulkFileListener;
import com.intellij.openapi.vfs.newvfs.events.VFileEvent;
import com.intellij.openapi.wm.ToolWindow;
import com.intellij.openapi.wm.ToolWindowFactory;
import com.intellij.openapi.wm.ToolWindowManager;
import com.intellij.ui.components.JBLabel;
import com.intellij.ui.content.ContentFactory;
import com.intellij.ui.jcef.JBCefApp;
import com.intellij.ui.jcef.JBCefBrowser;
import com.intellij.ui.jcef.JBCefBrowserBase;
import com.intellij.ui.jcef.JBCefJSQuery;
import com.intellij.util.concurrency.AppExecutorUtil;
import org.jetbrains.annotations.NotNull;

import javax.swing.SwingConstants;
import java.io.IOException;
import java.io.UncheckedIOException;
import java.nio.charset.StandardCharsets;
import java.util.Base64;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Objects;
import java.util.UUID;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class PlanWindow implements ToolWindowFactory, DumbAware {
    private static final String ID = "Marmotte Targets";
    private static final Key<View> VIEW = Key.create("marmotte.targets.plan");

    static void show(Project project, VirtualFile file, String name) {
        var tool = ToolWindowManager.getInstance(project).getToolWindow(ID);
        if (tool == null) return;
        tool.activate(() -> {
            var content = tool.getContentManager().getContent(0);
            var view = content == null ? null : content.getUserData(VIEW);
            if (view != null) view.show(file, name);
        });
    }

    @Override public void createToolWindowContent(@NotNull Project project, @NotNull ToolWindow toolWindow) {
        var factory = ContentFactory.getInstance();
        if (!JBCefApp.isSupported()) {
            var label = new JBLabel("The Marmotte plan requires Rider's bundled browser.", SwingConstants.CENTER);
            toolWindow.getContentManager().addContent(factory.createContent(label, "", false));
            return;
        }
        var view = new View(project);
        var content = factory.createContent(view.browser.getComponent(), "", false);
        content.putUserData(VIEW, view);
        content.setDisposer(view);
        toolWindow.getContentManager().addContent(content);
    }

    private static final class View implements Disposable {
        private static final String STATE_KEY = "marmotte.plan.layout";
        private static final Gson JSON = new Gson();
        private final Project project;
        private final JBCefBrowser browser = new JBCefBrowser();
        private final JBCefJSQuery query = JBCefJSQuery.create((JBCefBrowserBase) browser);
        private boolean ready;
        private boolean disposed;
        private VirtualFile active;
        private VirtualFile file;
        private String requested;
        private boolean resolving;
        private final BuildScripts scripts;
        private Document document;
        private String selected = "";
        private boolean noDeps;
        private Targets.Analysis analysis = Targets.EMPTY;
        private final Map<VirtualFile, TargetRunner.Session> sessions = new HashMap<>();
        private TargetRunner.Session session;

        private View(Project project) {
            this.project = project;
            scripts = new BuildScripts(project);
            Disposer.register(this, browser);
            Disposer.register(browser, query);
            query.addHandler(raw -> {
                if (raw.length() <= 65_536) ApplicationManager.getApplication().invokeLater(() -> message(raw));
                return null;
            });
            EditorFactory.getInstance().getEventMulticaster().addDocumentListener(new DocumentListener() {
                @Override public void documentChanged(@NotNull DocumentEvent event) {
                    var changed = FileDocumentManager.getInstance().getFile(event.getDocument());
                    if (!TargetDocuments.supports(changed)) return;
                    boolean candidate = changed.getName().equalsIgnoreCase("build.cs");
                    if (candidate) scripts.invalidate();
                    if (candidate || event.getDocument() == document || changed.equals(active)) refresh();
                }
            }, this);
            var connection = project.getMessageBus().connect(this);
            connection.subscribe(VirtualFileManager.VFS_CHANGES, new BulkFileListener() {
                @Override public void after(@NotNull List<? extends VFileEvent> events) {
                    for (var event : events) {
                        if (event.getPath().endsWith("/build.cs") || (file != null && !file.isValid())) {
                            scripts.invalidate();
                            refresh();
                            return;
                        }
                    }
                }
            });
            connection.subscribe(FileEditorManagerListener.FILE_EDITOR_MANAGER,
                new FileEditorManagerListener() {
                    @Override public void selectionChanged(@NotNull FileEditorManagerEvent event) {
                        show(event.getNewFile(), null);
                    }
                });
            var editor = FileEditorManager.getInstance(project).getSelectedEditor();
            show(editor == null ? null : editor.getFile(), null);
            var saved = preferences(PropertiesComponent.getInstance(project).getValue(STATE_KEY, "{}"));
            var bridge = planBridge(query.inject("JSON.stringify(message)"), saved);
            browser.loadHTML(html(bridge));
        }

        private void show(VirtualFile next, String name) {
            active = next;
            requested = name;
            refresh();
        }

        private void refresh() {
            var current = active;
            resolving = true;
            ReadAction.nonBlocking(() -> scripts.resolve(current))
                .coalesceBy(this).expireWith(this)
                .finishOnUiThread(ModalityState.nonModal(), script -> {
                    if (!Objects.equals(active, current)) return;
                    resolving = false;
                    var next = script == null ? null : script.file();
                    if (!Objects.equals(file, next)) {
                        file = next;
                        session = sessions.get(file);
                        selected = session == null ? "" : session.state().name();
                        noDeps = false;
                    }
                    document = script == null ? null : script.document();
                    analysis = script == null ? Targets.EMPTY : script.analysis();
                    if (requested != null && Objects.equals(file, current)) {
                        selected = requested;
                        noDeps = false;
                    }
                    requested = null;
                    sendPlan();
                }).submit(AppExecutorUtil.getAppExecutorService());
        }

        private void message(String raw) {
            if (disposed || project.isDisposed()) return;
            final JsonObject data;
            try {
                var value = JsonParser.parseString(raw);
                if (!value.isJsonObject()) return;
                data = value.getAsJsonObject();
            } catch (JsonParseException ignored) {
                return;
            }
            switch (string(data.get("type"))) {
                case "ready" -> {
                    ready = true;
                    sendPlan();
                }
                case "select" -> {
                    var name = string(data.get("name"));
                    if (name.isEmpty() || analysis.find(name) != null) {
                        selected = name;
                        noDeps = false;
                        sendPlan();
                    }
                }
                case "run" -> {
                    if (file == null || !scriptPath().equals(string(data.get("script")))) return;
                    var name = string(data.get("name"));
                    var solo = data.get("noDeps");
                    if (solo != null && solo.isJsonPrimitive() && solo.getAsJsonPrimitive().isBoolean())
                        run(name, solo.getAsBoolean());
                }
                case "stop" -> {
                    if (session != null) session.stop(string(data.get("runId")));
                }
                case "preferences" -> {
                    var state = data.get("state");
                    if (state != null && state.isJsonObject())
                        PropertiesComponent.getInstance(project).setValue(STATE_KEY, JSON.toJson(preferences(state)));
                }
                default -> { }
            }
        }

        private void run(String name, boolean withoutDependencies) {
            if (resolving || file == null || analysis.find(name) == null || (session != null && session.state().active())) return;
            var next = TargetRunner.start(project, file, name, withoutDependencies, true, changed -> {
                if (!disposed && session == changed) send(Map.of("type", "progress", "progress", changed.state()));
            });
            if (next != null) {
                sessions.put(file, next);
                session = next;
                selected = name;
                noDeps = withoutDependencies;
                sendPlan();
            }
        }

        private void sendPlan() {
            if (!ready || disposed || resolving) return;
            if (file == null) {
                send(Map.of("type", "noBuild"));
                return;
            }
            var plan = PlanModel.build(analysis, selected, noDeps, session == null ? null : session.state());
            var data = JSON.toJsonTree(plan).getAsJsonObject();
            data.addProperty("script", scriptPath());
            send(data);
        }

        private String scriptPath() {
            var base = project.getBasePath();
            var path = file.getPath();
            return base != null && path.startsWith(base + "/") ? path.substring(base.length() + 1) : path;
        }

        private void send(Object data) {
            if (!ready || disposed) return;
            // Gson escapes strings for a JS literal. Target names are never interpolated into the HTML.
            var cef = browser.getCefBrowser();
            cef.executeJavaScript("window.dispatchEvent(new MessageEvent('message', {data: "
                + JSON.toJson(data) + "}));", cef.getURL(), 0);
        }

        @Override public void dispose() { disposed = true; }
    }

    static String planBridge(String postMessage, JsonObject saved) {
        return """
            window.marmottePlanHost = {
                compactPanel: true,
                postMessage: message => { %s },
                getState: () => (%s),
                setState: state => window.marmottePlanHost.postMessage({type: 'preferences', state}),
            };
            """.formatted(postMessage, saved);
    }

    private static String string(JsonElement value) {
        return value != null && value.isJsonPrimitive() && value.getAsJsonPrimitive().isString() ? value.getAsString() : "";
    }

    private static JsonObject preferences(String raw) {
        try {
            return preferences(JsonParser.parseString(raw));
        } catch (JsonParseException ignored) {
            return new JsonObject();
        }
    }

    private static JsonObject preferences(JsonElement value) {
        var result = new JsonObject();
        if (!value.isJsonObject()) return result;
        var source = value.getAsJsonObject();
        for (String key : new String[] {"tree", "depth", "fixedZoom"}) {
            var field = source.get(key);
            if (field != null && field.isJsonPrimitive() && field.getAsJsonPrimitive().isBoolean())
                result.addProperty(key, field.getAsBoolean());
        }
        var zoom = source.get("zoom");
        if (zoom != null && zoom.isJsonPrimitive() && zoom.getAsJsonPrimitive().isNumber()) {
            int amount = zoom.getAsInt();
            if (amount >= 50 && amount <= 180) result.addProperty("zoom", amount);
        }
        return result;
    }

    private static String html(String bridge) {
        String nonce = UUID.randomUUID().toString();
        var values = Map.of(
            "assetSource", "data:", "nonce", nonce,
            "stylesheet", "<style nonce=\"" + nonce + "\">" + text("plan.css") + "</style>",
            "script", "<script nonce=\"" + nonce + "\">" + bridge + "\n" + text("plan.js") + "</script>",
            "mascot", image("mascot.png", "png"),
            "hiker", image("hiker.gif", "gif")
        );
        return Pattern.compile("\\{\\{(\\w+)}}").matcher(text("plan.html"))
            .replaceAll(match -> Matcher.quoteReplacement(values.get(match.group(1))));
    }

    private static String image(String name, String format) {
        return "data:image/" + format + ";base64," + Base64.getEncoder().encodeToString(resource(name));
    }

    private static String text(String name) { return new String(resource(name), StandardCharsets.UTF_8); }

    private static byte[] resource(String name) {
        try (var stream = PlanWindow.class.getResourceAsStream("/plan/" + name)) {
            if (stream == null) throw new IllegalStateException("Missing plan asset: " + name);
            return stream.readAllBytes();
        } catch (IOException error) {
            throw new UncheckedIOException(error);
        }
    }
}
