package dev.marmotte.rider;

import com.google.gson.JsonParser;
import org.junit.jupiter.api.Test;

import static org.junit.jupiter.api.Assertions.assertTrue;

class PlanWindowTest {
    @Test
    void returnsSavedPreferencesAsAnObjectExpression() {
        var saved = JsonParser.parseString("""
            {"tree":true,"depth":true,"zoom":80}
            """).getAsJsonObject();
        var bridge = PlanWindow.planBridge("", saved);

        // Bare braces after => would parse as a block and break the entire script.
        assertTrue(bridge.contains("getState: () => (" + saved + ")"));
    }
}
