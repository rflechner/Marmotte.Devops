#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property PublishAot=false

using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

var root = ScriptDirectory();
var version = ManifestVersion(XDocument.Load(Path.Combine(root, "extension.vsixmanifest")));
var package = Path.Combine(root, $"marmotte-devops-visualstudio-v{version}.vsix");

// The VSSDK generates the VSIX v3 installation metadata required by <Prerequisites>.
// Rebuild so a version-only change cannot reuse a stale intermediate manifest.
using var build = Process.Start(new ProcessStartInfo("dotnet")
{
    WorkingDirectory = root,
    ArgumentList =
    {
        "build", "Marmotte.VisualStudio.csproj", "-c", "Release",
        "-t:Rebuild;CreateVsixContainer", $"-p:TargetVsixContainer={package}"
    }
})!;
await build.WaitForExitAsync();
if (build.ExitCode != 0) return build.ExitCode;

using var archive = ZipFile.OpenRead(package);
string[] requiredEntries =
[
    "[Content_Types].xml", "extension.vsixmanifest", "manifest.json", "catalog.json", "Marmotte.VisualStudio.dll",
    "Marmotte.Terminal.exe"
];
foreach (var entry in requiredEntries)
    if (archive.GetEntry(entry) is not { Length: > 0 })
        throw new InvalidDataException($"Missing or empty VSIX entry: {entry}");

using var stream = archive.GetEntry("extension.vsixmanifest")!.Open();
var packagedVersion = ManifestVersion(XDocument.Load(stream));
if (packagedVersion != version)
    throw new InvalidDataException($"Expected VSIX version {version}, found {packagedVersion}.");

Console.WriteLine(package);
return 0;

static string ScriptDirectory([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

static string ManifestVersion(XDocument manifest)
{
    var ns = manifest.Root!.Name.Namespace;
    return manifest.Root.Element(ns + "Metadata")?.Element(ns + "Identity")?.Attribute("Version")?.Value
        ?? throw new InvalidDataException("Missing VSIX identity version.");
}
