#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property PublishAot=false

using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

var root = ScriptDirectory();
var output = Path.Combine(root, "bin", "Release", "net472");
var media = Path.GetFullPath(Path.Combine(root, "..", "vscode", "media"));
var manifest = Path.Combine(root, "extension.vsixmanifest");
var metadata = XDocument.Load(manifest).Root!;
var ns = metadata.Name.Namespace;
var version = metadata.Element(ns + "Metadata")?.Element(ns + "Identity")?.Attribute("Version")?.Value
    ?? throw new InvalidDataException("Missing VSIX identity version.");
var package = Path.Combine(root, $"marmotte-devops-visualstudio-v{version}.vsix");

using var build = Process.Start(new ProcessStartInfo("dotnet")
{
    WorkingDirectory = root,
    ArgumentList = { "build", "Marmotte.VisualStudio.csproj", "-c", "Release" }
})!;
await build.WaitForExitAsync();
if (build.ExitCode != 0) return build.ExitCode;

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

const string contentTypes = """
    <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
      <Default Extension="dll" ContentType="application/octet-stream"/>
      <Default Extension="vsixmanifest" ContentType="text/xml"/>
      <Default Extension="html" ContentType="text/html"/>
      <Default Extension="js" ContentType="application/javascript"/>
      <Default Extension="css" ContentType="text/css"/>
      <Default Extension="png" ContentType="image/png"/>
      <Default Extension="gif" ContentType="image/gif"/>
    </Types>
    """;

using (var archive = new ZipArchive(File.Create(package), ZipArchiveMode.Create))
{
    void WriteText(string name, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(text);
    }

    WriteText("[Content_Types].xml", contentTypes);
    archive.CreateEntryFromFile(manifest, Path.GetFileName(manifest));

    // Visual Studio supplies the editor, Roslyn and Newtonsoft.Json assemblies.
    foreach (var name in new[] { "Marmotte.VisualStudio.dll", "Microsoft.Web.WebView2.Core.dll",
        "Microsoft.Web.WebView2.Wpf.dll", "runtimes/win-x64/native/WebView2Loader.dll" })
        archive.CreateEntryFromFile(Path.Combine(output, name), name);

    WriteText("media/plan.html", html);
    WriteText("media/bridge.js", bridge);
    foreach (var name in new[] { "plan.css", "plan.js", "mascot.png", "hiker.gif" })
        archive.CreateEntryFromFile(Path.Combine(media, name), $"media/{name}");
}

Console.WriteLine(package);
return 0;

static string ScriptDirectory([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
