package dev.marmotte.rider;

import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.openapi.vfs.local.CoreLocalFileSystem;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.io.TempDir;

import java.io.IOException;
import java.io.UncheckedIOException;
import java.nio.file.Files;
import java.nio.file.Path;

import static org.junit.jupiter.api.Assertions.*;

class BuildScriptsTest {
    private static final String IMPORT = "using static Marmotte.Devops.Build.Targets;\n";
    private static final String HELPER = IMPORT + "Target(\"Test\", Work);\n";
    private static final String BUILD = HELPER + "return await RunTarget(args, \"Test\");";

    @Test
    void requiresAnInvocationOfTheMarmotteRunner() {
        assertTrue(Targets.analyze(BUILD).isBuild());
        assertTrue(Targets.analyze(IMPORT + "await RunTarget(name);").isBuild());
        assertTrue(Targets.analyze("using Jobs = Marmotte.Devops.Build.Targets; await Jobs.RunTarget(name);").isBuild());
        assertTrue(Targets.analyze("await global::Marmotte.Devops.Build.Targets.RunTarget(name);").isBuild());
        assertFalse(Targets.analyze(HELPER).isBuild());
        assertFalse(Targets.analyze(HELPER + "// RunTarget(args)\nvar text = \"RunTarget()\";").isBuild());
        assertFalse(Targets.analyze(HELPER + "Other.RunTarget(args);").isBuild());
        assertFalse(Targets.analyze(HELPER + "RunTarget(); void RunTarget() {}").isBuild());
    }

    @Test
    void prefersRootThenShallowestValidBuild(@TempDir Path root) throws IOException {
        write(root, "a/deep/build.cs", BUILD);
        write(root, "z/build.cs", BUILD);
        write(root, "build.cs", HELPER);
        assertEquals("z", find(root).file().getParent().getName());
        write(root, "build.cs", BUILD);
        assertEquals(root.resolve("build.cs"), find(root).file().toNioPath());
    }

    @Test
    void ignoresOtherScriptNamesExcludedFoldersAndRegistrationOnlyFiles(@TempDir Path root) throws IOException {
        write(root, "build-website.cs", BUILD);
        write(root, "excluded/build.cs", BUILD);
        write(root, "src/build.cs", HELPER);
        assertNull(find(root));
    }

    private static void write(Path root, String path, String source) throws IOException {
        var file = root.resolve(path);
        Files.createDirectories(file.getParent());
        Files.writeString(file, source);
    }

    private static BuildScripts.Script find(Path path) {
        var root = new CoreLocalFileSystem().findFileByNioFile(path);
        return BuildScripts.search(root, file -> file.getName().equals("excluded"), BuildScriptsTest::read);
    }

    private static BuildScripts.Script read(VirtualFile file) {
        try {
            var analysis = Targets.analyze(Files.readString(file.toNioPath()));
            return analysis.isBuild() ? new BuildScripts.Script(file, null, analysis) : null;
        } catch (IOException e) {
            throw new UncheckedIOException(e);
        }
    }
}
