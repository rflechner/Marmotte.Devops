package dev.marmotte.rider;

import org.junit.jupiter.api.Test;

import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.List;

import static org.junit.jupiter.api.Assertions.*;

class TargetsTest {
    private static final String IMPORT = "using static Marmotte.Devops.Build.Targets;\n";

    @Test
    void recognizesTheRepositoryScripts() throws IOException {
        assertScript("build.cs", List.of("Clean", "Restore", "GenerateDocumentation", "Build", "Test", "Pack", "Publish", "PromoteNugets"));
        assertScript("build-website.cs", List.of("Clean", "Generate", "Serve"));
        assertScript("samples/AspNetCoreStart/build.cs", List.of("Build", "IntegrationTests"));
        assertScript("samples/Llm/build.cs", List.of("Explain", "ExplainWithTools", "InspectPipeline", "ReleaseNotes", "ExplainWithManualTools"));
    }

    private static void assertScript(String file, List<String> expected) throws IOException {
        var result = Targets.analyze(Files.readString(Path.of("../..").resolve(file)));
        assertTrue(result.isBuild(), file);
        assertEquals(expected, result.runnable().stream().map(t -> t.name().value()).toList(), file);
        assertEquals(List.of(), result.diagnostics(), file);
    }

    @Test
    void locatesWebsiteGutterActionsAndServeDependencies() throws IOException {
        var source = Files.readString(Path.of("../../build-website.cs"));
        var analysis = Targets.analyze(source);
        for (var target : analysis.runnable()) {
            var call = target.call();
            assertEquals("Target", source.substring(call.start(), call.end()));
            assertTrue(source.startsWith("Target(\"" + target.name().value() + "\"", call.start()));
        }
        assertEquals(List.of("Clean", "Generate", "Serve"),
            PlanModel.build(analysis, "Serve", false, null).order());
    }

    @Test
    void linksForwardAcrossCaseUnicodeCrLfAndFileDirectives() {
        var source = ("#:package Marmotte.Devops.Build@*\n" + IMPORT + """
            var rainbow = "🦫";
            Target("Test", ["bUilD"], Work);
            Target("Build", Work);
            """).replace("\n", "\r\n");
        var result = Targets.analyze(source);
        var definition = result.definitions().getFirst();
        assertEquals("\"bUilD\"", source.substring(definition.from().start(), definition.from().end()));
        assertEquals("\"Build\"", source.substring(definition.to().start(), definition.to().end()));
        assertTrue(definition.from().contains(source.indexOf("bUilD")));
        assertFalse(definition.from().contains(definition.from().end()));
        assertTrue(result.diagnostics().isEmpty());
    }

    @Test
    void handlesAliasesArraysEscapesAndReorderedArguments() {
        var source = """
            using Jobs = global::Marmotte.Devops.Build.Targets;
            using Marmotte.Devops.Build;
            Jobs.Target(dependsOn: new string[] { "Bu\\u0069ld", "P\\x0075blish" }, name: @"Deploy", action: DoIt);
            global::Marmotte.Devops.Build.Targets.Target("Build", Work);
            Targets.Target("Publish", new[] { "Build" }, Work);
            Jobs.Target(\"\"\"Pack\"\"\", [ "Publish" ], Work);
            Other.Target("Ignore", Work);
            """;
        var analysis = Targets.analyze(source);
        assertEquals(List.of("Deploy", "Build", "Publish", "Pack"),
            analysis.runnable().stream().map(t -> t.name().value()).toList());
        assertEquals(4, analysis.definitions().size());
        assertEquals(List.of(), analysis.diagnostics());
    }

    @Test
    void ignoresCommentsStringsAndLocalFunctionsThatShadowTheImport() {
        var result = Targets.analyze(IMPORT + """
            // Target("Comment", Work);
            var text = @"Target(""String"", Work)";
            Target("Shadowed", Work);
            void Target(string name, System.Action action) {}
            Marmotte.Devops.Build.Targets.Target("Real", Work);
            """);
        assertEquals(List.of("Real"), result.runnable().stream().map(t -> t.name().value()).toList());
    }

    @Test
    void reportsMissingDuplicateAndCyclicTargets() {
        var result = Targets.analyze(IMPORT + """
            Target("A", ["B", "Missing"], Work);
            Target("B", ["A"], Work);
            Target("Dup", Work);
            Target("dUP", Work);
            """);
        assertEquals(List.of("duplicate-target", "duplicate-target", "unknown-dependency", "dependency-cycle"),
            result.diagnostics().stream().map(Targets.Diagnostic::code).toList());
        assertTrue(result.diagnostics().getLast().message().contains("A → B → A"));
        assertNull(result.find("Dup"));
    }

    @Test
    void doesNotReportMissingTargetsWhenDynamicOrConditionalRegistrationsCanProvideThem() {
        var result = Targets.analyze(IMPORT + """
            Target("Test", ["Generated", "Conditional"], Work);
            Target(computedName, Work);
            #if DEBUG
            Target("Conditional", Work);
            #endif
            """);
        assertEquals(List.of("Test"), result.runnable().stream().map(t -> t.name().value()).toList());
        assertTrue(result.diagnostics().isEmpty());
    }

    @Test
    void highlightsTheFullPlanWithSharedDependenciesAndSupportsRunOnly() {
        var result = Targets.analyze(IMPORT + """
            Target("Test", ["Build", "Lint"], Work);
            Target("Build", ["Clean"], Work);
            Target("Lint", ["Clean"], Work);
            Target("Clean", Work);
            Target("Independent", Work);
            """);
        var plan = PlanModel.build(result, "Test", false, null);
        assertEquals(List.of("Clean", "Build", "Lint", "Test"), plan.order());
        assertEquals(List.of("Test", "Build", "Lint", "Clean", "Independent"), plan.names());
        assertTrue(plan.forest().getFirst().children().getLast().children().getFirst().reference());
        assertEquals(2, plan.forest().size());
        assertEquals(List.of("Test"), PlanModel.build(result, "Test", true, null).order());
        assertTrue(PlanModel.build(result, "", false, null).order().isEmpty());
    }

    @Test
    void keepsRootlessCyclicComponentsVisible() {
        var result = Targets.analyze(IMPORT + """
            Target("A", ["B"], Work);
            Target("B", ["A"], Work);
            """);
        var plan = PlanModel.build(result, "A", false, null);
        assertEquals(List.of("B", "A"), plan.order());
        assertTrue(plan.forest().getFirst().children().getFirst().children().getFirst().reference());
        assertEquals(1, plan.issues());
    }

    @Test
    void preservesWhitespaceAndShellMetacharactersAsLiteralArguments() {
        var path = Path.of("some directory", "build.cs");
        assertEquals(List.of("run", "--file", path.toString(), "--", "--target", "A & echo $HOME", "--no-deps"),
            TargetRunner.arguments(path, "A & echo $HOME", true));
    }
}
