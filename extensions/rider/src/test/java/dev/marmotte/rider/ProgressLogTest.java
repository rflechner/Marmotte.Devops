package dev.marmotte.rider;

import org.junit.jupiter.api.Test;

import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.StandardOpenOption;

import static org.junit.jupiter.api.Assertions.*;

class ProgressLogTest {
    @Test
    void readsEventsWrittenBeforeTheFirstPollAndWaitsForPartialLines() throws IOException {
        var log = new ProgressLog("Tést");
        try {
            append(log, "{\"name\":\"Tést\",\"status\":\"Running\"}\n");
            append(log, "not json\n{\"name\":\"Tést\",\"status\":\"Succeeded\",\"durationMs\":");
            var running = log.poll();
            assertEquals("Running", running.results().get("Tést"));
            assertNotNull(running.startedAt());
            assertNull(log.poll());
            append(log, "42}\r\n");
            var done = log.finish(0);
            assertFalse(done.active());
            assertEquals("Succeeded", done.outcome());
            assertEquals("Succeeded", done.results().get("Tést"));
            assertEquals(42d, done.durations().get("Tést"));
            assertFalse(Files.exists(log.file));
        } finally {
            log.finish(1);
        }
    }

    @Test
    void cancelsOnlyTheMatchingRunAndRetainsCompletedSteps() throws IOException {
        var log = new ProgressLog("Test");
        try {
            append(log, """
                {"name":"Build","status":"Succeeded","durationMs":7}
                {"name":"Test","status":"Running"}
                """);
            assertFalse(log.stop("stale-run"));
            assertTrue(log.stop(log.runId));
            assertTrue(log.snapshot().stopping());
            var done = log.finish(1);
            assertEquals("Canceled", done.outcome());
            assertEquals("Canceled", done.results().get("Test"));
            assertEquals("Succeeded", done.results().get("Build"));
            assertEquals(7d, done.durations().get("Build"));
            assertFalse(log.stop(log.runId));
        } finally {
            log.finish(1);
        }
    }

    @Test
    void fallsBackToProcessExitWhenTheRunnerDoesNotReportEvents() throws IOException {
        var log = new ProgressLog("Test");
        try {
            var done = log.finish(12);
            assertEquals("Failed", done.outcome());
            assertTrue(done.results().isEmpty());
        } finally {
            log.finish(1);
        }
    }

    private static void append(ProgressLog log, String text) throws IOException {
        Files.writeString(log.file, text, StandardOpenOption.APPEND);
    }
}
