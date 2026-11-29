# Website concept generation

Generated with the built-in ImageGen tool for the Marmotte.Devops landing page concept. The existing banner and compact mascot are visual references. The copy emphasizes local feedback, developer ownership of pipeline logic, and C# tooling while retaining YAML as the CI runner entry point.

## Prompt

```text
Use case: ui-mockup
Asset type: high-fidelity desktop landing page concept for the existing Marmotte.Devops developer toolkit.
Primary request: Create a polished, distinctive website screenshot that makes the value of writing build pipelines in C# immediately clear compared with putting orchestration logic into YAML. Render one complete coherent page, straight-on, edge-to-edge, approximately 1800 x 2100 pixels. This is a website design, not a laptop photo or a presentation slide.

Input images: Image 1 is the existing Marmotte.Devops banner, a branding reference. Image 2 is the existing compact mascot, a character identity reference. Build the new website around this identity. Preserve the turquoise marmot, cream muzzle, two incisors, expressive eyes, red scarf with white Swiss/alpine motifs. Use one medium-sized mascot in the hero, positioned beside the developer workflow, without obscuring copy or code. A small simplified mascot head may accompany the wordmark. The large wooden banner does not need to appear; adapt its alpine character through very subtle topographic contours and a small mountain motif.

Product facts: Marmotte.Devops is a minimalist, experimental C# toolkit for scripting builds and deployments with .NET file-based apps. Its current build helpers include typed .NET commands, paths, processes, Git, CI variables, and optional sequential targets with dependencies. A developer can edit and execute a build script locally, inspect its output, then call the same script from CI. C# gives IDE completion, refactoring, and compiler checks for code and types; these checks do not prove deployment success. GitHub Actions and Azure Pipelines are supported contexts. Deployment over SSH and WinRM is experimental. There is no hosted cloud dashboard, no visual workflow editor, no automatic parallel or incremental engine. Avoid implying otherwise. Never invent users, customers, stars, performance figures, or maturity claims.

Art direction: sophisticated developer-tool website with warmth and personality. Deep midnight charcoal with a subtle teal tint in the upper two-thirds, warm ivory for the final section, turquoise accents sampled from the mascot, restrained coral from its scarf. Large beautifully kerned contemporary sans-serif headings, excellent hierarchy, sharp readable monospace code, meticulous alignment, generous whitespace, fine rules, restrained 10px corner radii. The mascot is the warm illustrative focal point; the surrounding UI stays disciplined and highly usable. Subtle alpine contour lines behind the hero only. Minimal teal glow around the code example, not a sci-fi neon background. No purple gradients, no excessive glassmorphism, no generic floating 3D objects.

Page structure and exact English copy:

1. Slim navigation with wordmark "Marmotte.Devops" at left; "Why C#", "Build", "Deploy", "Docs" and a quiet outlined "GitHub" button at right. A tiny restrained amber "Experimental" badge.

2. Spacious split hero. Left column has a small eyebrow "C# PIPELINES. FASTER FEEDBACK."
Huge two-part headline, with second sentence in turquoise:
"Code your pipeline."
"Shorten the feedback loop."
Supporting paragraph in readable soft white:
"Write build logic in C#. Run it locally. Bring the same script to CI."
Then two buttons: solid turquoise "Explore the quickstart" with arrow; outlined "View on GitHub".
Small supporting line: "Your language. Your IDE. Your workflow."

Right column: a beautifully designed dark editor and local terminal, with the reference mascot peeking beside the lower outer edge. Make this look like a code example on a marketing page, not a hosted product dashboard. Editor header "build.cs" and compact label "C#". Render these exact code lines in readable syntax-highlighted monospace:
using Marmotte.Devops.Build;
using static Marmotte.Devops.Build.Targets;

Target("Restore", () => Dotnet.Restore());
Target("Build", ["Restore"], () => Dotnet.Build());
Target("Test", ["Build"], () => Dotnet.Test());

return RunTarget(args, defaultTarget: "Test");

Integrated terminal below with exact command:
"$ dotnet run --file build.cs"
Then three small green success lines:
"Restore  passed"
"Build    passed"
"Test     passed"
Small quiet terminal label "LOCAL RUN". The terminal is an illustrative example, with no fabricated durations or metrics.

3. A slim horizontal technical strip under hero, separated by fine rules, labels ".NET" / "C#" / "GitHub Actions" / "Azure Pipelines" and small leading text "Fits your existing toolchain". Use restrained monochrome text, no fake endorsement logos.

4. A generous dark section headed "Feedback before the commit."
Subtitle: "Try the build logic locally, then let CI run the same script."
Design two elegant horizontal workflow rows, emphasizing fewer remote iteration steps without asserting every YAML system requires remote validation:
Muted row label "A common CI edit loop" with nodes "Edit YAML" -> "Commit & push" -> "Wait for CI" -> "Read logs", and a thin subtle return arrow.
Bright turquoise row label "With Marmotte" with nodes "Edit C#" -> "Run locally" -> "Inspect & refine", with a compact return arrow to Edit C#. To the right, separated by extra space and a fine arrow, a quieter final step "Commit when ready".
No timing numbers, no claims of guaranteed speedups.

5. Warm ivory section headed "Pipeline code is application code."
Three evenly spaced editorial columns, each with a simple elegant line icon, title and one short supporting sentence:
"Your IDE, fully involved"
"Completion, navigation, refactoring and compiler checks."
"Logic you can maintain"
"Use functions, loops and reusable C# code."
"Local and CI, connected"
"Run the same script on your machine and your runner."
Underneath place a thin rule and a compact dark inset example strip with left copy:
"Keep YAML for the runner."
"Put the build logic in C#."
Right side has tiny readable monospace, exactly:
steps:
  - run: dotnet run --file build.cs

6. Minimal footer with "Marmotte.Devops" at left, "Build in C#. Iterate locally." in the middle, "Experimental project" at right. If space is constrained, omit decorative elements, never squeeze text.

Constraints: All text in English, spelled accurately, especially Marmotte.Devops. Faithful mascot identity from references. Clear visual distinction between typography, syntax-highlighted code and illustrative art. The entire page should feel implementable, professional, inviting, and tailored to this actual project. No pricing, no fake testimonials or company logos, no imaginary analytics, no service login, no claims of production readiness, no huge forest landscape. Keep all typography readable, no clipped content.
```
