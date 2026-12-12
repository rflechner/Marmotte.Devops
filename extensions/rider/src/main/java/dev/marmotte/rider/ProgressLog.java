package dev.marmotte.rider;

import com.google.gson.JsonObject;
import com.google.gson.JsonParser;

import java.io.IOException;
import java.io.RandomAccessFile;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.Set;
import java.util.UUID;

/** Reads complete JSONL events from one isolated build invocation. */
final class ProgressLog {
    static final String ENV = "MARMOTTE_TARGET_PROGRESS";
    private static final Set<String> STATUSES = Set.of("Running", "Succeeded", "Failed", "Canceled", "Skipped");

    record State(String name, String runId, boolean stopping, boolean active, String outcome, Long startedAt,
                 Map<String, String> results, Map<String, Double> durations) {}

    final Path file;
    final String runId = UUID.randomUUID().toString();
    private final String name;
    private final Map<String, String> results = new LinkedHashMap<>();
    private final Map<String, Double> durations = new LinkedHashMap<>();
    private long offset;
    private Long startedAt;
    private boolean stopping;
    private boolean active = true;
    private String outcome;

    ProgressLog(String name) throws IOException {
        this.name = name;
        file = Files.createTempFile("marmotte-targets-", ".jsonl");
    }

    synchronized State snapshot() {
        return new State(name, runId, active && stopping, active, outcome, startedAt,
            new LinkedHashMap<>(results), new LinkedHashMap<>(durations));
    }

    synchronized boolean stop(String requestedId) {
        if (!active || stopping || !runId.equals(requestedId)) return false;
        stopping = true;
        return true;
    }

    synchronized State poll() {
        return active && readEvents() ? snapshot() : null;
    }

    synchronized State finish(int code) {
        if (!active) return snapshot();
        readEvents();
        active = false;
        outcome = stopping || results.containsValue("Canceled") ? "Canceled" : code == 0 ? "Succeeded" : "Failed";
        results.replaceAll((target, status) -> !status.equals("Running") ? status :
            outcome.equals("Succeeded") ? "Unknown" : outcome);
        try {
            Files.deleteIfExists(file);
        } catch (IOException ignored) {
            file.toFile().deleteOnExit();
        }
        return snapshot();
    }

    private boolean readEvents() {
        boolean changed = false;
        try (var input = new RandomAccessFile(file.toFile(), "r")) {
            input.seek(offset);
            String line;
            while ((line = input.readLine()) != null) {
                long end = input.getFilePointer();
                input.seek(end - 1);
                int terminator = input.read();
                if (terminator != '\n' && terminator != '\r') break;
                offset = end;
                try {
                    var json = JsonParser.parseString(new String(line.getBytes(StandardCharsets.ISO_8859_1),
                        StandardCharsets.UTF_8)).getAsJsonObject();
                    changed |= record(json);
                } catch (IllegalStateException | IllegalArgumentException | com.google.gson.JsonParseException ignored) {
                    // Ignore a malformed event without dropping later lines.
                }
            }
        } catch (IOException ignored) {
            // The process may still be starting or the progress file may be unavailable.
        }
        return changed;
    }

    private boolean record(JsonObject json) {
        var target = json.get("name");
        var status = json.get("status");
        if (target == null || !target.isJsonPrimitive() || !target.getAsJsonPrimitive().isString() ||
            status == null || !status.isJsonPrimitive() || !status.getAsJsonPrimitive().isString() ||
            !STATUSES.contains(status.getAsString())) return false;
        results.put(target.getAsString(), status.getAsString());
        startedAt = status.getAsString().equals("Running") ? System.currentTimeMillis() : null;
        var duration = json.get("durationMs");
        if (duration != null && duration.isJsonPrimitive() && duration.getAsJsonPrimitive().isNumber()) {
            double ms = duration.getAsDouble();
            if (Double.isFinite(ms) && ms >= 0) durations.put(target.getAsString(), ms);
        }
        return true;
    }
}
