# Image provenance

Marmotte.Devops reuses the visual identity of Marmotte.ChatUi: a turquoise marmot with a cream muzzle, large incisors, and a red scarf with white patterns.

The images are stored here so the README does not depend on externally hosted images.

## Marmotte.Devops banner and logo

Both current assets were created with the built-in imagegen tool and copied into the repository without further image processing. They preserve the mascot's identity, wooden sign, mountain emblem, turquoise decoration, and transparent background, with **Marmotte.Devops** lettering.

| Asset | Content | Use |
| --- | --- | --- |
| [marmotte-devops-banner.png](marmotte-devops-banner.png) | The mascot typing on a laptop with `build.cs` and `deploy.cs` tabs. **Build** shows **Restore → Build → Test → Pack**; **Deploy** shows **SSH** and **WinRM**. | Main project README banner. |
| [marmotte-devops-logo.png](marmotte-devops-logo.png) | The smiling mascot leaning over the Marmotte.Devops wooden sign. | Standalone project logo for documentation and reuse. |

<img src="marmotte-devops-logo.png" alt="Marmotte.Devops logo with the turquoise mascot and wooden sign" width="480" />

The exact prompts and generation details are recorded in [generation-prompts.md](generation-prompts.md).

## Console mascot

[`marmotte-console.png`](marmotte-console.png)
is a simplified, transparent version of the compact mascot, generated with the
built-in imagegen tool and copied unchanged into this folder. Its large
eyes, cream muzzle, two white incisors, and red scarf with a single white cross
remain readable at small terminal sizes.

`Banner.Show()` renders an embedded 64 by 64 RGBA pixel resource through
Spectre.Console's `Canvas`, with a default display width of 32 columns. This
keeps the library free of image-decoding dependencies. The source PNG and original
mascot are preserved. The exact prompt is recorded in
[generation-prompts.md](generation-prompts.md#console-mascot).

To regenerate the pixel resource after replacing the console PNG, install Pillow
in a Python environment and run `python tools/generate-console-mascot.py` from
the repository root. The resource consists of two little-endian 32-bit integers
(width and height), followed by row-major RGBA bytes. Pixels with alpha below
128 are left transparent when rendered.

## Website concept

[The landing page concept](marmotte-devops-website-concept.png) was generated with the built-in ImageGen tool using the existing banner and compact mascot as visual references, and copied here without further image processing. It presents C# pipeline authoring, local feedback before committing, IDE tooling, and a shared script for local and CI execution. YAML remains the runner entry point. The terminal output is illustrative; the project remains experimental.

The exact prompt is recorded in [website-concept-prompt.md](website-concept-prompt.md).

## Previous Marmotte.Build artwork

The original artwork was developed in two steps: first adapting the [Marmotte.ChatUi banner reference](references/marmotte-chatui-banner.png) to the Marmotte.Build name, then adding a C# build coding scene.

- [Version 1: Marmotte.Build sign](references/marmotte-build-banner-v1.png) is preserved as the input to the current Marmotte.Devops logo.
- [Version 2: Marmotte.Build coding banner](references/marmotte-build-banner-v2.png) is preserved as the input to the current Marmotte.Devops banner.

These historical references retain their original lettering; current project branding uses the Marmotte.Devops assets above.

## Unmodified source assets

These files were copied without modification from the local Marmotte.ChatUi repository:

| Local asset | Source in Marmotte.ChatUi | Use |
| --- | --- | --- |
| [marmotte-chatui-banner.png](references/marmotte-chatui-banner.png) | `docs/images/marmotte-chatui-banner.png` | Original reference for the Marmotte banner family. |
| [marmotte-mascot.png](marmotte-mascot.png) | `docs/images/marmotte-chatui-mascot.png` | Compact mascot retained for reuse. |
| [experimental-proof-of-concept.png](references/experimental-proof-of-concept.png) | `docs/images/references/experimental-proof-of-concept.png` | Experimental project status. |

The [Marmotte.ChatUi visual identity notes](https://github.com/rflechner/Marmotte.ChatUi/blob/main/docs/images/README.md) record the original references and generation history. According to those notes, the compact mascot was generated from the supplied references using imagegen, and the experimental illustration is an unchanged user-supplied reference originating from [CodeSemantic4Llm](https://github.com/rflechner/CodeSemantic4Llm/blob/main/docs/images/experimental-proof-of-concept.png).

The source assets are retained separately from the generated Marmotte.Devops artwork.
