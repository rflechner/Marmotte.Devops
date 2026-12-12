# Marmotte.Devops website

The website of Marmotte.Devops: a responsive, static HTML/CSS landing page based on the [website concept](../docs/images/marmotte-devops-website-concept.png), and documentation pages rendered from the guides of [docs](../docs/README.md). It highlights C# pipeline authoring, local feedback before committing, IDE support, and reduced coupling between projects and CI providers by keeping build logic in shared C# scripts.

It is published on GitHub Pages at [rflechner.github.io/Marmotte.Devops](https://rflechner.github.io/Marmotte.Devops/).

## Build and preview locally

The documentation pages are generated: the guides stay in Markdown in `docs/`, readable on GitHub, and [build-website.cs](../build-website.cs) renders them with the layout of this folder. From the repository root, with the .NET 11 SDK, generate the website and serve it with Kestrel:

```powershell
dotnet run --file build-website.cs -- --target Serve
```

Open [http://localhost:8080](http://localhost:8080) in your browser and stop the server with **Ctrl+C**. If port 8080 is already in use, add `--port` with an available port. Run the command again after editing a file; the server does not provide automatic live reload.

Without `--target Serve`, the script only generates the website into `artefacts/website`. See the [website build guide](../tools/website/README.md) for the targets and options.

To work on just the landing pages, serve `website/` over HTTP (for example, `python3 -m http.server 8080 --directory website`). The interactive demo uses JavaScript modules, and links to the reference guides only work in the generated website.

## Files

| File | Purpose |
| --- | --- |
| `index.html` | The English landing page, at the existing root URL. |
| `fr/index.html`, `fr/docs.html` | French landing page and documentation overview. The detailed guides keep their English URLs. |
| `vscode.html`, `rider.html` | Installation and first-run tutorials with French counterparts in `fr/`. Keep the IDE menu and language links aligned across pages. |
| `downloads.js` | Resolves the latest downloadable VSIX and Rider ZIP from GitHub Releases when an installation guide opens. |
| `assets/rider-plan.png` | Screenshot of the Rider plugin’s HTML plan for `Generate` in `build-website.cs`, rendered from the packaged plugin in Chromium. |
| `feedback/` | Shared feedback simulation, canvas projection, styles and localized scenarios. |
| `styles.css` | Layout, theme, syntax highlighting, documentation pages, responsive breakpoints, and accessibility styles. |
| `_layouts/doc.html` | The layout of the documentation pages: header, navigation, outline, and footer. Not published as is. |
| `assets/marmotte-targets.png` | Preview of the VS Code extension showing the execution tree for `Test` in the repository’s `build.cs`. |
| `assets/marmotte-mascot.png` | Unmodified copy of the project's existing mascot from `docs/images/marmotte-mascot.png`. |

## Editing

Keep the copy, section anchors and feedback controls aligned between `index.html` and `fr/index.html`. Edit the guides in `docs/`, and use the French documentation overview to link to those English guides explicitly. The language switch uses ordinary links and both pages work without JavaScript. Theme variables are defined in `styles.css`. The site uses system fonts and has no script or font CDN dependencies.

The feedback demo starts when it enters the viewport and pauses its timer offscreen. With reduced motion or JavaScript disabled, visitors can step through the demo manually or read the static comparison, respectively. Update the example outcomes in both `feedback/en.js` and `feedback/fr.js` when changing the scenario.

The hero code is an excerpt of target definitions; the terminal output beside it is illustrative, shaped like the output of `RunTarget`, and does not execute commands. CI snippets assume the repository has been checked out and the required SDK installed. Local execution does not replace validation of the runner environment.

The directory tree section shows `PathInfo.ToTree(maxDepth: 3)` beside its output for an example publish folder. The preview uses Unix path separators and aqua directory labels, matching the helper's rendering on a color terminal. The [paths guide](../docs/paths-and-globs.md#display-a-directory-tree) covers depth limits and traversal behavior.

The portability section shows GitHub Actions and Azure Pipelines invoking the same script. This illustrates separating core build rules from CI configuration, not automatic provider migration. Triggers, runners, secrets, provider-specific variables, and publishing integrations still require configuration or adaptation.

## Extension downloads

Each guide checks the 100 most recent GitHub releases for the newest published asset for its IDE. Pre-releases are included and labeled. The download link uses the uploaded file URL, so extension versions can differ from the release tag. The original GitHub Releases link stays available if JavaScript is disabled, the API is unavailable or no matching asset exists. Run `node --test tools/website/downloads.test.mjs` from the repository root with Node.js 24 to check selection.

## Publishing

The [Publish website workflow](../.github/workflows/publish-website.yml) generates the website and deploys it to GitHub Pages when `website/`, `docs/` or the generator change on `main`, or when started by hand. In the repository settings, **Pages › Build and deployment › Source** must be set to **GitHub Actions**.

To unpublish the website, use **Unpublish site** in the same settings page, and disable the workflow so the next change does not publish it again.

All asset paths are relative, so the website also works under a URL subdirectory, as on GitHub Pages.

The layout adapts to desktop, tablet, and mobile widths. It includes a keyboard skip link, visible focus states, semantic headings, scrollable code samples and tables, decorative icon labels, and reduced-motion support. The project remains explicitly marked experimental.
