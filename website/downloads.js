// Each extension has its own version and may first appear in a different release.
const filenames = {
  vscode: /^marmotte-(?:devops-vscode-v|targets-)\d[\w.+-]*\.vsix$/,
  visualstudio: /^marmotte-devops-visualstudio-v\d[\w.+-]*\.vsix$/,
  rider: /^marmotte-(?:devops-rider-v|targets-rider-)\d[\w.+-]*\.zip$/,
};

export function latestDownload(releases, extension) {
  const pattern = filenames[extension];
  const published = releases.filter(release => !release.draft && release.published_at)
    .sort((a, b) => b.published_at.localeCompare(a.published_at));
  for (const release of published) {
    const asset = release.assets.find(file => file.state === 'uploaded' && pattern.test(file.name)
      && file.browser_download_url.startsWith('https://github.com/rflechner/Marmotte.Devops/releases/download/'));
    if (asset) return { url: asset.browser_download_url, tag: release.tag_name, prerelease: release.prerelease };
  }
}

async function updateDownload(button) {
  try {
    const response = await fetch('https://api.github.com/repos/rflechner/Marmotte.Devops/releases?per_page=100');
    if (!response.ok) return;
    const download = latestDownload(await response.json(), button.dataset.extension);
    if (!download) return;
    const label = download.prerelease ? button.dataset.preview : button.dataset.stable;
    button.href = download.url;
    button.textContent = label + ' ↓';
    button.title = download.tag;
  } catch {
    // Keep the static GitHub Releases link if the API is unavailable.
  }
}

if (typeof document !== 'undefined') {
  const button = document.querySelector('a[data-extension]');
  if (button) updateDownload(button);
}
