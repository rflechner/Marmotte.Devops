# generate-website

Builds the [Marmotte.Devops website](../../website/README.md) into `artefacts/website`: the landing page of `website/`, and one HTML page for each guide of [docs](../../docs/README.md), with the same look.

It is a [file-based app](https://learn.microsoft.com/dotnet/core/sdk/file-based-apps) that uses [Markdig](https://github.com/xoofx/markdig) and the `PathInfo` and `Args` helpers of Marmotte.Devops. From the repository root:

```sh
dotnet run tools/generate-website/Generate.cs
```

Then serve the result locally:

```sh
python -m http.server 8080 --bind 127.0.0.1 --directory artefacts/website
```

Open [http://127.0.0.1:8080](http://127.0.0.1:8080). Pass `--output DIR` after `--` to write the website elsewhere.

## How it works

1. **Static files.** Everything in `website/` is copied, except `website/README.md` and the `website/_layouts` folder.
2. **Guides.** Each guide listed in the `pages` array of [`Generate.cs`](Generate.cs) is rendered into `docs/<name>.html` with [`website/_layouts/doc.html`](../../website/_layouts/doc.html). The array sets the order and sections of the navigation: add a guide there when you add a Markdown file to `docs/`.
   - The `#` title becomes the page title, and the first paragraph its description.
   - Headings get the same identifiers as on GitHub, so `file.md#heading` links work on both sites.
   - Links to other guides point to their pages. Links to other files of `docs/`, such as images, are copied next to the pages. Links to the rest of the repository point to GitHub, on the `main` branch.
   - Code blocks are shown in a window like the samples of the landing page, highlighted by [`Highlighter.cs`](Highlighter.cs) with the `syntax-*` classes of `website/styles.css`.
3. **Links check.** Every relative link and image of the generated website must reach a file, and every `#fragment` an element of its page. A guide that links to a missing file, or a broken link anywhere, fails the generation with a list of the problems.

The [Publish website workflow](../../.github/workflows/publish-website.yml) runs the generator and deploys `artefacts/website` to GitHub Pages when `main` changes.
