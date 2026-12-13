#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property PublishAot=false

using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

var root = ScriptDirectory();
var generated = Path.Combine(root, "obj", "vsix");
var media = Path.GetFullPath(Path.Combine(root, "..", "vscode", "media"));
var manifest = Path.Combine(root, "extension.vsixmanifest");
var metadata = XDocument.Load(manifest).Root!;
var ns = metadata.Name.Namespace;
var version = metadata.Element(ns + "Metadata")?.Element(ns + "Identity")?.Attribute("Version")?.Value
    ?? throw new InvalidDataException("Missing VSIX identity version.");
var package = Path.Combine(root, $"marmotte-devops-visualstudio-v{version}.vsix");

const string bridge = """

    window.marmottePlanHost = {
      compactPanel: true,
      getState: () => JSON.parse(localStorage.getItem('layout') || '{}'),
      setState: value => localStorage.setItem('layout', JSON.stringify(value)),
      postMessage: value => window.chrome.webview.postMessage(value)
    };
    window.chrome.webview.addEventListener('message', event =>
      window.dispatchEvent(new MessageEvent('message', { data: event.data })));

    """;

const string nonce = "bWFybW90dGU=";
var html = File.ReadAllText(Path.Combine(media, "plan.html")).ReplaceLineEndings("\n")
    .Replace("{{assetSource}}", "'self'")
    .Replace("{{nonce}}", nonce)
    .Replace("{{mascot}}", "mascot.png")
    .Replace("{{hiker}}", "hiker.gif")
    .Replace("{{stylesheet}}", """<link rel="stylesheet" href="plan.css">""")
    .Replace("{{script}}", $"""
        <script nonce="{nonce}" src="bridge.js"></script>
        <script nonce="{nonce}" src="plan.js"></script>
        """);
if (html.Contains("{{")) throw new InvalidDataException("Unresolved plan template placeholder.");

Directory.CreateDirectory(generated);
File.WriteAllText(Path.Combine(generated, "plan.html"), html);
File.WriteAllText(Path.Combine(generated, "bridge.js"), bridge);

// The VSSDK generates the VSIX v3 installation metadata required by <Prerequisites>.
using var build = Process.Start(new ProcessStartInfo("dotnet")
{
    WorkingDirectory = root,
    ArgumentList =
    {
        "build", "Marmotte.VisualStudio.csproj", "-c", "Release",
        "-t:Build;CreateVsixContainer", $"-p:TargetVsixContainer={package}"
    }
})!;
await build.WaitForExitAsync();
if (build.ExitCode != 0) return build.ExitCode;

using var archive = ZipFile.OpenRead(package);
string[] requiredEntries =
[
    "[Content_Types].xml", "extension.vsixmanifest", "manifest.json", "catalog.json",
    "Marmotte.VisualStudio.dll", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll",
    "runtimes/win-x64/native/WebView2Loader.dll", "media/plan.html", "media/bridge.js",
    "media/plan.css", "media/plan.js", "media/mascot.png", "media/hiker.gif"
];
foreach (var entry in requiredEntries)
    if (archive.GetEntry(entry) is not { Length: > 0 })
        throw new InvalidDataException($"Missing or empty VSIX entry: {entry}");

Console.WriteLine(package);
return 0;

static string ScriptDirectory([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
