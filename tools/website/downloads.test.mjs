import assert from 'node:assert/strict';
import test from 'node:test';
import { latestDownload } from '../../website/downloads.js';

const base = 'https://github.com/rflechner/Marmotte.Devops/releases/download/';
const vsix = 'marmotte-devops-vscode-v0.3.5.vsix';
const zip = 'marmotte-devops-rider-v0.1.0.zip';

function release(tag, date, files) {
  return {
    tag_name: tag,
    published_at: date,
    prerelease: tag.includes('-'),
    assets: files.map(name => ({ name, state: 'uploaded', browser_download_url: base + tag + '/' + name })),
  };
}

test('selects the most recently published asset for each IDE, including previews', () => {
  const versions = [
    release('v1', '2026-01-01', [vsix, zip]),
    release('v3', '2026-03-01', ['sources.zip']),
    release('v2-beta', '2026-02-01', [vsix]),
  ];
  assert.deepEqual(latestDownload(versions, 'vscode'), { url: base + 'v2-beta/' + vsix, tag: 'v2-beta', prerelease: true });
  assert.equal(latestDownload(versions, 'rider').url, base + 'v1/' + zip);
});

test('keeps the releases link until a matching upload is published', () => {
  const draft = { ...release('v2', '2026-02-01', [zip]), draft: true };
  const partial = release('v1', '2026-01-01', [zip, vsix]);
  partial.assets[0].state = 'starter';
  assert.equal(latestDownload([draft, partial], 'rider'), undefined);
  assert.equal(latestDownload([], 'vscode'), undefined);
});

test('supports older releases and independent upgrades to the new filenames', () => {
  const versions = [
    release('v1', '2026-01-01', ['marmotte-targets-0.3.4.vsix', 'marmotte-targets-rider-0.1.0.zip']),
    release('v2', '2026-02-01', [vsix, 'marmotte-devops-vscode-v0.3.5.zip']),
  ];
  assert.equal(latestDownload(versions.slice(0, 1), 'vscode').url, base + 'v1/marmotte-targets-0.3.4.vsix');
  assert.equal(latestDownload(versions, 'rider').url, base + 'v1/marmotte-targets-rider-0.1.0.zip');
  assert.equal(latestDownload(versions, 'vscode').url, base + 'v2/' + vsix);
});

test('selects Visual Studio independently of VS Code and skips releases without its VSIX', () => {
  const visualStudio = 'marmotte-devops-visualstudio-v0.1.6.vsix';
  const versions = [
    release('v3', '2026-03-01', [vsix, zip]),
    release('v2-beta', '2026-02-01', [visualStudio]),
    release('v1', '2026-01-01', [vsix]),
  ];
  assert.deepEqual(latestDownload(versions, 'visualstudio'), {
    url: base + 'v2-beta/' + visualStudio, tag: 'v2-beta', prerelease: true,
  });
  assert.equal(latestDownload(versions, 'vscode').url, base + 'v3/' + vsix);
  assert.equal(latestDownload([versions[0]], 'visualstudio'), undefined);
  assert.equal(latestDownload([versions[1]], 'vscode'), undefined);
});
