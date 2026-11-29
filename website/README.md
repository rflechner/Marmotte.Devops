# Marmotte.Devops website mockup

A responsive, static HTML/CSS implementation of the [website concept](../docs/images/marmotte-devops-website-concept.png). It highlights C# pipeline authoring, local feedback before committing, IDE support, and reduced coupling between projects and CI providers by keeping build logic in shared C# scripts.

## Run on localhost

Install Python 3 if it is not already available. From the repository root, run:

```powershell
python -m http.server 8080 --bind 127.0.0.1 --directory website
```

On Windows, `py -3` can replace `python`:

```powershell
py -3 -m http.server 8080 --bind 127.0.0.1 --directory website
```

Open [http://127.0.0.1:8080](http://127.0.0.1:8080) in your browser. Stop the server with **Ctrl+C**. If port 8080 is already in use, replace it with an available port in both the command and URL.

If your terminal is already in the `website` directory, omit `--directory website`. Refresh the browser after editing a file; the server does not provide automatic live reload.

You can also open `index.html` directly in a browser. All page assets are local, and no JavaScript, package installation, .NET SDK, or build step is needed to display the website. The .NET SDK requirement shown on the page applies to running the toolkit, not hosting this mockup.

## Files

| File | Purpose |
| --- | --- |
| `index.html` | Semantic page content, inline SVG icons, navigation, and code examples. |
| `styles.css` | Layout, theme, syntax highlighting, responsive breakpoints, and accessibility styles. |
| `assets/marmotte-mascot.png` | Unmodified copy of the project's existing mascot from `docs/images/marmotte-mascot.png`. |

## Editing and hosting

Edit the copy and repository links in `index.html`. Adjust colors, fonts, spacing, and breakpoints in `styles.css`; theme variables are defined in `:root`. The page uses system fonts and makes no requests to font or script CDNs.

Navigation links lead to page sections or the GitHub repository. The hero code is an excerpt of target definitions; the quickstart and documentation links provide the repository context. Terminal output is illustrative and does not execute commands. CI snippets assume the repository has been checked out and the required SDK installed. Local execution does not replace validation of the runner environment.

The portability section shows GitHub Actions and Azure Pipelines invoking the same script. This illustrates separating core build rules from CI configuration, not automatic provider migration. Triggers, runners, secrets, provider-specific variables, and publishing integrations still require configuration or adaptation.

To host elsewhere, serve this directory as static content, keeping `assets/` beside `index.html`. All local asset paths are relative, so the page also works under a URL subdirectory. The Python server is intended for local preview. No deployment is configured by this mockup.

The layout adapts to desktop, tablet, and mobile widths. It includes a keyboard skip link, visible focus states, semantic headings, scrollable code samples, decorative icon labels, and reduced-motion support. The project remains explicitly marked experimental.
