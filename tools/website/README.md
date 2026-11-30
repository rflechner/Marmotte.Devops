# Website build

[build-website.cs](../../build-website.cs) builds the [Marmotte.Devops website](../../website/README.md) with Marmotte.Devops itself: a file-based app that declares its steps as [targets](../../docs/targets.md), renders the guides of [docs](../../docs/README.md) with [Markdig](https://github.com/xoofx/markdig), and serves the result with Kestrel.

From the repository root, with the .NET 11 SDK:

```sh
dotnet run --file build-website.cs                               # Clean, Generate
dotnet run --file build-website.cs -- --target Serve             # Clean, Generate, then serve on http://localhost:8080/
dotnet run --file build-website.cs -- --target Serve --no-deps   # serve the website already generated
dotnet run --file build-website.cs -- --plan                     # print the plan without running targets
```

| Target | Depends on | Action |
| --- | --- | --- |
| `Clean` | | Deletes the output directory. |
| `Generate` (default) | `Clean` | Writes the website to `artefacts/website`, then checks its links. |
| `Serve` | `Generate` | Serves the website with Kestrel on the loopback address, until Ctrl+C. |

| Option | Meaning |
| --- | --- |
| `--output <dir>` | Write the website to another directory. |
| `--port <port>`, `-p` | The port of `Serve`; `8080` by default. |

`Serve` only listens on `localhost`, and sends `Cache-Control: no-cache`, so a page generated again shows up on refresh. To regenerate while it runs, stop it with Ctrl+C and run it again.

## How it works

The script references the local Marmotte.Devops projects, like the repository's [build.cs](../../build.cs), and includes the two files of this folder:

- [`WebsiteGenerator.cs`](WebsiteGenerator.cs) does the generation.
- [`Highlighter.cs`](Highlighter.cs) highlights code blocks with the `syntax-*` classes of `website/styles.css`, so the guides look like the code samples of the landing page.

The generation has three steps:

1. **Static files.** Everything in `website/` is copied, except `website/README.md` and the `website/_layouts` folder.
2. **Guides.** Each guide listed in `WebsiteGenerator.Pages` is rendered into `docs/<name>.html` with [`website/_layouts/doc.html`](../../website/_layouts/doc.html). The list sets the order and sections of the navigation: add a guide there when you add a Markdown file to `docs/`.
   - The `#` title becomes the page title, and the first top-level paragraph its description.
   - Headings get the same identifiers as on GitHub, so `file.md#heading` links work on both sites.
   - Links to other guides point to their pages. Links to other files of `docs/`, such as images, are copied next to the pages. Links to the rest of the repository point to GitHub, on the `main` branch.
   - Code blocks are shown in a window like the samples of the landing page.
3. **Links check.** Every relative link and image of the generated website must reach a file, and every `#fragment` an element of its page. A guide that links to a missing file, or a broken link anywhere, fails the `Generate` target with a list of the problems.

The [Publish website workflow](../../.github/workflows/publish-website.yml) runs `dotnet run --file build-website.cs` and deploys `artefacts/website` to GitHub Pages when `main` changes.
