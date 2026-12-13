"""Build the VSIX with the editor assemblies supplied by Visual Studio."""
from pathlib import Path
from subprocess import run
from xml.etree import ElementTree
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parent
run(["dotnet", "build", "-c", "Release"], cwd=root, check=True)
output = root / "bin/Release/net472"
media = root.parent / "vscode/media"
manifest = root / "extension.vsixmanifest"
version = ElementTree.parse(manifest).find(".//{*}Identity").get("Version")
package = root / f"marmotte-devops-visualstudio-v{version}.vsix"

bridge = """
window.marmottePlanHost = {
  compactPanel: true,
  getState: () => JSON.parse(localStorage.getItem('layout') || '{}'),
  setState: value => localStorage.setItem('layout', JSON.stringify(value)),
  postMessage: value => window.chrome.webview.postMessage(value)
};
window.chrome.webview.addEventListener('message', event =>
  window.dispatchEvent(new MessageEvent('message', { data: event.data })));
"""
html = (media / "plan.html").read_text(encoding="utf-8")
for key, value in {
    "assetSource": "'self'", "nonce": "bWFybW90dGU=", "mascot": "mascot.png", "hiker": "hiker.gif",
    "stylesheet": '<link rel="stylesheet" href="plan.css">',
    "script": '<script nonce="bWFybW90dGU=" src="bridge.js"></script>\n'
              '<script nonce="bWFybW90dGU=" src="plan.js"></script>',
}.items():
    html = html.replace("{{" + key + "}}", value)
assert "{{" not in html

types = {"dll": "application/octet-stream", "vsixmanifest": "text/xml", "html": "text/html",
         "js": "application/javascript", "css": "text/css", "png": "image/png", "gif": "image/gif"}
with ZipFile(package, "w", ZIP_DEFLATED) as archive:
    archive.writestr("[Content_Types].xml",
        '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">' +
        ''.join(f'<Default Extension="{ext}" ContentType="{mime}"/>' for ext, mime in types.items()) +
        '</Types>')
    archive.write(manifest, manifest.name)
    for name in ("Marmotte.VisualStudio.dll", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll",
                 "runtimes/win-x64/native/WebView2Loader.dll"):
        archive.write(output / name, name)
    archive.writestr("media/plan.html", html)
    archive.writestr("media/bridge.js", bridge)
    for name in ("plan.css", "plan.js", "mascot.png", "hiker.gif"):
        archive.write(media / name, "media/" + name)
print(package)
